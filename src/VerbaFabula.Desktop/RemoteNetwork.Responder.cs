using System.Net;
using System.Net.Sockets;

namespace VerbaFabula.Desktop;

internal sealed partial class RemoteNetwork
{
    // Separate short bursts of one-shot lookups from multicast traffic. Each
    // budget replenishes at 50 responses per second with no per-client state.
    internal sealed class ResponseBudget
    {
        private const int IntervalMs = 20, DirectBurst = 8;
        private long unicast = long.MinValue;
        private long multicast = long.MinValue;

        internal bool Allow(bool direct, long now)
        {
            ref long next = ref (direct ? ref unicast : ref multicast);
            if (next > now) return false;
            int available = direct ? DirectBurst : 1;
            next = Math.Max(next, now - (available - 1) * IntervalMs) + IntervalMs;
            return true;
        }
    }

    private sealed class Responder(Socket socket, RemoteAdapter adapter, RemoteDns dns) : IDisposable
    {
        private static readonly IPEndPoint Group = new(IPAddress.Parse("224.0.0.251"), 5353);
        private static readonly IPEndPoint Any = new(IPAddress.Any, Group.Port);
        private readonly byte[] buffer = new byte[9000];
        private bool announced;
        internal string Host => dns.Host;

        internal static async Task<Responder?> ProbeAsync(RemoteAdapter adapter, int port)
        {
            Socket? socket = null;
            try
            {
                socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
                socket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                socket.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.PacketInformation, true);
                socket.Bind(Any);
                socket.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastInterface, adapter.Address.GetAddressBytes());
                socket.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastTimeToLive, 255);
                socket.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.AddMembership,
                    new MulticastOption(Group.Address, adapter.Address));
                await Task.Delay(Random.Shared.Next(251));
                for (int number = 1; number <= 10; number++)
                {
                    Validate(adapter);
                    var label = number == 1 ? "verbafabula" : $"verbafabula-{number}";
                    var responder = new Responder(socket, adapter, new RemoteDns(label, adapter.Address, port));
                    if (await responder.ConflictAsync()) continue;
                    socket = null; // ownership passes to the selected responder
                    return responder;
                }
            }
            catch (SocketException) { /* Multicast is optional. HTTPS by IP still works. */ }
            finally { socket?.Dispose(); }
            return null;
        }

        private async Task<bool> ConflictAsync()
        {
            byte[] probe = dns.Probe();
            for (int attempt = 0; attempt < 3; attempt++)
            {
                await socket.SendToAsync(probe, SocketFlags.None, Group);
                using var timeout = new CancellationTokenSource(TimeSpan.FromMilliseconds(250));
                try
                {
                    while (!timeout.IsCancellationRequested)
                    {
                        var (_, match) = await ReceiveAsync(true, timeout.Token);
                        if (match.Conflict) return true;
                    }
                }
                catch (OperationCanceledException) when (timeout.IsCancellationRequested) { }
            }
            return false;
        }

        private async Task<(IPEndPoint Sender, RemoteDns.Match Match)> ReceiveAsync(bool probing, CancellationToken token)
        {
            SocketReceiveMessageFromResult result;
            try
            {
                result = await socket.ReceiveMessageFromAsync(buffer.AsMemory(), SocketFlags.None, Any, token)
                    .ConfigureAwait(false);
            }
            catch (SocketException ex) when (ex.SocketErrorCode is SocketError.MessageSize or SocketError.ConnectionReset)
            {
                return (Any, default);
            }
            var sender = (IPEndPoint)result.RemoteEndPoint;
            var info = result.PacketInformation;
            if (info.Interface != adapter.InterfaceIndex || !adapter.Contains(sender.Address) ||
                (!info.Address.Equals(Group.Address) && !info.Address.Equals(adapter.Address)) ||
                (result.SocketFlags & SocketFlags.Truncated) != 0)
                return (sender, default);
            var match = dns.Read(buffer.AsSpan(0, result.ReceivedBytes), sender.Address, sender.Port != Group.Port, probing);
            return (sender, match);
        }

        internal async Task AnnounceAsync(CancellationToken token)
        {
            await socket.SendToAsync(dns.Announce(120), SocketFlags.None, Group, token).ConfigureAwait(false);
            announced = true;
        }

        internal async Task RunAsync(CancellationToken token)
        {
            var budget = new ResponseBudget();
            var repeatAt = Environment.TickCount64 + 1000;
            using var initial = CancellationTokenSource.CreateLinkedTokenSource(token);
            initial.CancelAfter(1000);
            while (!token.IsCancellationRequested)
            {
                if (Environment.TickCount64 >= repeatAt || initial.IsCancellationRequested)
                {
                    if (repeatAt != long.MaxValue)
                    {
                        await AnnounceAsync(token).ConfigureAwait(false);
                        repeatAt = long.MaxValue;
                    }
                }
                try
                {
                    var (sender, match) = await ReceiveAsync(false, repeatAt == long.MaxValue ? token : initial.Token)
                        .ConfigureAwait(false);
                    if (match.Conflict) return;
                    if (match.Answer is null || !budget.Allow(match.Unicast, Environment.TickCount64)) continue;
                    await socket.SendToAsync(match.Answer, SocketFlags.None, match.Unicast ? sender : Group, token)
                        .ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (initial.IsCancellationRequested && !token.IsCancellationRequested) { }
            }
        }

        internal void Goodbye()
        {
            if (!announced) return;
            try { socket.SendTo(dns.Announce(0), Group); }
            catch (SocketException) { /* The network may have disappeared already. */ }
        }

        public void Dispose() => socket.Dispose();
    }
}
