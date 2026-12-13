using System.Buffers.Binary;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;

namespace VerbaFabula.Desktop;

internal sealed record RemoteAdapter(string Id, string Label, IPAddress Address, int PrefixLength)
{
    internal int InterfaceIndex { get; init; }
    internal string NetworkName { get; init; } = Label;
    internal string InterfaceName { get; init; } = "";
    internal IPNetwork Subnet { get; } = GetSubnet(Address, PrefixLength);

    private static IPNetwork GetSubnet(IPAddress address, int prefixLength)
    {
        Span<byte> bytes = stackalloc byte[4];
        var network = BinaryPrimitives.ReadUInt32BigEndian(address.GetAddressBytes()) & (uint.MaxValue << (32 - prefixLength));
        BinaryPrimitives.WriteUInt32BigEndian(bytes, network);
        return new IPNetwork(new IPAddress(bytes), prefixLength);
    }

    internal bool Contains(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        return address.AddressFamily == AddressFamily.InterNetwork && Subnet.Contains(address);
    }
}

internal sealed partial class RemoteNetwork
{
    internal static IReadOnlyList<RemoteAdapter> Adapters()
    {
        try
        {
            var profiles = GetProfiles();
            var result = new List<RemoteAdapter>();
            foreach (var adapter in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (adapter.OperationalStatus != OperationalStatus.Up ||
                    adapter.NetworkInterfaceType is not (NetworkInterfaceType.Ethernet or NetworkInterfaceType.Wireless80211) ||
                    !Guid.TryParse(adapter.Id, out var id) || !profiles.TryGetValue(id, out var profile) ||
                    !adapter.Supports(NetworkInterfaceComponent.IPv4))
                    continue;

                var properties = adapter.GetIPProperties();
                foreach (var ip in properties.UnicastAddresses)
                {
                    if (ip.Address.AddressFamily != AddressFamily.InterNetwork ||
                        ip.DuplicateAddressDetectionState != DuplicateAddressDetectionState.Preferred ||
                        ip.PrefixLength is < 1 or > 31 || IPAddress.IsLoopback(ip.Address)) continue;
                    result.Add(new RemoteAdapter($"{id:N}-{profile.Id:N}", $"{profile.Name} · {adapter.Name} · {ip.Address}",
                        ip.Address, ip.PrefixLength)
                    {
                        InterfaceIndex = properties.GetIPv4Properties().Index,
                        NetworkName = profile.Name,
                        InterfaceName = adapter.Name
                    });
                }
            }
            return result;
        }
        catch (Exception error) when (error is COMException or NetworkInformationException or InvalidCastException)
        {
            // A network whose current profile cannot be verified is never eligible.
            return [];
        }
    }

    // Windows Network List Manager. The connected network ID is part of a selection
    // so the same Wi-Fi card on a different SSID cannot inherit an active listener.
    internal static Dictionary<Guid, (Guid Id, string Name)> GetProfiles()
    {
        var manager = (IManager)Activator.CreateInstance(Type.GetTypeFromCLSID(
            new Guid("DCB00C01-570F-4A9B-8D69-199FDBA5723B"), throwOnError: true)!)!;
        var connections = manager.GetNetworkConnections();
        var profiles = new Dictionary<Guid, (Guid, string)>();
        var seen = new HashSet<Guid>();
        while (true)
        {
            connections.Next(1, out var connection, out var count);
            if (count == 0) return profiles;
            var id = connection.GetAdapterId();
            var network = connection.GetNetwork();
            if (!seen.Add(id) || network.GetCategory() != 1) profiles.Remove(id);
            else profiles[id] = (network.GetNetworkId(), network.GetName());
        }
    }

    // netlistmgr.h, dual COM vtables through the last method used by each caller.
    [ComImport, Guid("DCB00000-570F-4A9B-8D69-199FDBA5723B"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
    private interface IManager
    {
        object GetNetworks(int flags);
        INetwork GetNetwork(Guid id);
        IConnections GetNetworkConnections();
    }

    [ComImport, Guid("DCB00006-570F-4A9B-8D69-199FDBA5723B"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
    private interface IConnections
    {
        object GetEnumerator();
        void Next(uint requested, out IConnection connection, out uint count);
    }

    [ComImport, Guid("DCB00005-570F-4A9B-8D69-199FDBA5723B"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
    private interface IConnection
    {
        INetwork GetNetwork();
        bool IsConnectedToInternet();
        bool IsConnected();
        int GetConnectivity();
        Guid GetConnectionId();
        Guid GetAdapterId();
    }

    [ComImport, Guid("DCB00002-570F-4A9B-8D69-199FDBA5723B"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
    private interface INetwork
    {
        [return: MarshalAs(UnmanagedType.BStr)] string GetName();
        void SetName(string name);
        string GetDescription();
        void SetDescription(string description);
        Guid GetNetworkId();
        int GetDomainType();
        IConnections GetNetworkConnections();
        void GetTimeCreatedAndConnected(out uint low, out uint high, out uint connectedLow, out uint connectedHigh);
        bool IsConnectedToInternet();
        bool IsConnected();
        int GetConnectivity();
        int GetCategory();
    }
}
