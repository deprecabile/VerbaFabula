using System.Buffers.Binary;
using System.IO;
using System.Net;
using System.Text;

namespace VerbaFabula.Desktop;

// RFC 6762/6763. A DNS-SD service alone does not answer a browser's direct
// A query. Serve both names on one interface, including Android's one-shot DNS.
internal sealed class RemoteDns(string label, IPAddress address, int port)
{
    internal const string Service = "_https._tcp.local";
    private const int A = 1, Ptr = 12, Txt = 16, Srv = 33, Any = 255;
    private readonly string instance = label + "." + Service;
    internal string Host { get; } = label + ".local";

    internal byte[] Probe()
    {
        var packet = new Packet();
        packet.Header(0, 0, 2, 0, 2, 0);
        packet.Question(Host, Any);
        packet.Question(instance, Any);
        Records(packet, [A, Srv], 120, flush: false);
        return packet.ToArray();
    }

    internal byte[] Announce(int ttl)
    {
        var packet = new Packet();
        packet.Header(0, 0x8400, 0, 4, 0, 0);
        Records(packet, [Ptr, Srv, Txt, A], ttl, flush: true);
        return packet.ToArray();
    }

    private void Records(Packet packet, IEnumerable<int> types, int ttl, bool flush)
    {
        foreach (int type in types)
        {
            var data = new Packet();
            switch (type)
            {
                case Ptr: data.Name(instance); break;
                case Srv:
                    data.Number(0);
                    data.Number(0);
                    data.Number(port);
                    data.Name(Host);
                    break;
                case Txt: data.WriteByte(0); break;
                case A: data.Write(address.GetAddressBytes()); break;
            }
            packet.Name(type == A ? Host : type == Ptr ? Service : instance);
            packet.Number(type);
            packet.Number(flush && type != Ptr ? 0x8001 : 1);
            packet.Number(0);
            packet.Number(ttl);
            packet.Number((int)data.Length);
            packet.Write(data.ToArray());
        }
    }

    internal readonly record struct Match(bool Conflict, bool Unicast, byte[]? Answer);

    internal Match Read(ReadOnlySpan<byte> bytes, IPAddress source, bool legacy, bool probing)
    {
        if (bytes.Length < 12 || source.Equals(address)) return default;
        try { return Parse(bytes, legacy, probing); }
        catch (InvalidDataException) { return default; }
    }

    private Match Parse(ReadOnlySpan<byte> bytes, bool legacy, bool probing)
    {
        int id = Number(bytes, 0), flags = Number(bytes, 2);
        if ((flags & 0x780f) != 0) return default;
        bool response = (flags & 0x8000) != 0;
        // A one-shot client may ask a question from an ephemeral port, but only
        // an mDNS peer on port 5353 can compete for a name (RFC 6762 §6).
        if (legacy && (response || probing)) return default;
        int questions = Number(bytes, 4), answers = Number(bytes, 6), authority = Number(bytes, 8);
        int count = answers + authority + Number(bytes, 10);
        if (questions > 32 || count > 128) return default;
        int position = 12;
        var requested = new HashSet<int>();
        var echo = new List<(string Name, int Type)>();
        bool unicast = true;
        for (int i = 0; i < questions; i++)
        {
            var name = Name(bytes, ref position);
            int type = Number(bytes, position), cls = Number(bytes, position + 2);
            position += 4;
            if (response || probing || (cls & 0x7fff) is not (1 or Any)) continue;
            if (Equal(name, Host) && type is A or Any) requested.Add(A);
            else if (Equal(name, Service) && type is Ptr or Any) requested.Add(Ptr);
            else if (Equal(name, instance) && type is Srv or Txt or Any)
            {
                if (type != Txt) requested.Add(Srv);
                if (type != Srv) requested.Add(Txt);
            }
            else continue;
            if ((cls & 0x8000) == 0) unicast = false;
            if (legacy) echo.Add((name, type));
        }
        for (int i = 0; i < count; i++)
        {
            var name = Name(bytes, ref position);
            int type = Number(bytes, position);
            int cls = Number(bytes, position + 2) & 0x7fff;
            int ttl = Number(bytes, position + 4) | Number(bytes, position + 6);
            int length = Number(bytes, position + 8);
            position += 10;
            if (position + length > bytes.Length) return default;
            var data = bytes.Slice(position, length);
            position += length;
            if (cls != 1 || ttl == 0 || (!response && !(probing && i >= answers && i < answers + authority))) continue;
            if (type == A && length == 4 && Equal(name, Host) && !data.SequenceEqual(address.GetAddressBytes()))
            {
                // In a simultaneous probe the lexicographically later address wins.
                if (response || data.SequenceCompareTo(address.GetAddressBytes()) > 0) return new(true, false, null);
            }
            if (type == Srv && response && Equal(name, instance) && length >= 7)
            {
                // The target may be compressed relative to the whole message.
                // A proxy announcing the same SRV data does not own a competing name.
                int target = position - length + 6;
                var host = Name(bytes, ref target);
                if (target == position && (Number(data, 0) != 0 || Number(data, 2) != 0 ||
                    Number(data, 4) != port || !Equal(host, Host)))
                    return new(true, false, null);
            }
        }
        if (response || requested.Count == 0) return default;

        var additional = new HashSet<int>();
        if (requested.Contains(Ptr)) additional.UnionWith([Srv, Txt, A]);
        if (requested.Contains(Srv)) additional.Add(A);
        additional.ExceptWith(requested);
        var packet = new Packet();
        packet.Header(legacy ? id : 0, 0x8400, echo.Count, requested.Count, 0, additional.Count);
        foreach ((string name, int type) in echo) packet.Question(name, type);
        Records(packet, requested, legacy ? 10 : 120, !legacy);
        Records(packet, additional, legacy ? 10 : 120, !legacy);
        return new(false, legacy || unicast, packet.ToArray());
    }

    private static bool Equal(string a, string b) => a.Equals(b, StringComparison.OrdinalIgnoreCase);

    private static int Number(ReadOnlySpan<byte> bytes, int index)
    {
        if (index + 2 > bytes.Length) throw new InvalidDataException();
        return BinaryPrimitives.ReadUInt16BigEndian(bytes[index..]);
    }

    private static string Name(ReadOnlySpan<byte> bytes, ref int position)
    {
        var name = new StringBuilder();
        int cursor = position, end = -1;
        // Bound the entire walk, including jumps through compressed labels.
        for (int steps = 0; steps < 128 && cursor < bytes.Length; steps++)
        {
            int size = bytes[cursor++];
            if (size == 0)
            {
                position = end < 0 ? cursor : end;
                return name.ToString();
            }
            if (size >= 192)
            {
                int pointer = Number(bytes, cursor - 1) & 0x3fff;
                if (pointer < 12 || pointer >= cursor - 1) break;
                if (end < 0) end = cursor + 1;
                cursor = pointer;
                continue;
            }
            if (size > 63 || cursor + size > bytes.Length || name.Length + size >= 254) break;
            var labelBytes = bytes.Slice(cursor, size);
            if (labelBytes.Contains((byte)'.')) break;
            if (name.Length != 0) name.Append('.');
            name.Append(Encoding.ASCII.GetString(labelBytes));
            cursor += size;
        }
        throw new InvalidDataException();
    }

    private sealed class Packet : MemoryStream
    {
        internal void Header(params int[] fields)
        {
            foreach (int field in fields) Number(field);
        }

        internal void Number(int number)
        {
            WriteByte((byte)(number >> 8));
            WriteByte((byte)number);
        }

        internal void Name(string name)
        {
            foreach (var part in name.Split('.'))
            {
                WriteByte((byte)part.Length);
                Write(Encoding.ASCII.GetBytes(part));
            }
            WriteByte(0);
        }

        internal void Question(string name, int type)
        {
            Name(name);
            Number(type);
            Number(1);
        }
    }
}
