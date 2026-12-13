using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Security.Principal;
using VerbaFabula.Web;

namespace VerbaFabula.Desktop;

internal enum FirewallState { Ready, Incomplete, Unknown }

internal sealed partial class RemoteNetwork
{
    private const string FirewallSwitch = "--remote-firewall";
    private const string HttpsRule = "VerbaFabula - HTTPS (rete privata)";
    private const string SetupRule = "VerbaFabula - Certificato CA (rete privata)";
    private const string MdnsRule = "VerbaFabula - mDNS (rete privata)";

    internal sealed record FirewallRule(string Name, int Protocol, int Port, string Addresses);

    internal static FirewallRule[] RequiredRules(int port) =>
    [
        new(HttpsRule, 6, port, "LocalSubnet"),
        new(SetupRule, 6, RemoteServer.SetupPortFor(port), "LocalSubnet"),
        new(MdnsRule, 17, 5353, "LocalSubnet,224.0.0.251")
    ];

    // Windows may return a dotted subnet mask and /32 on individual addresses.
    internal static bool MatchesAddresses(FirewallRule expected, IPNetwork subnet, string local, string remote)
    {
        var addresses = local.Split(',', StringSplitOptions.TrimEntries)
            .Select(a => a is "224.0.0.251/255.255.255.255" or "224.0.0.251/32" ? "224.0.0.251" : a);
        if (!addresses.ToHashSet(StringComparer.OrdinalIgnoreCase).SetEquals(expected.Addresses.Split(','))) return false;
        var mask = new IPAddress((uint)IPAddress.HostToNetworkOrder(-1 << (32 - subnet.PrefixLength)));
        return remote == subnet.ToString() || remote == $"{subnet.BaseAddress}/{mask}";
    }

    internal static FirewallState CheckFirewall(RemoteAdapter adapter, int port)
    {
        try
        {
            string exe = Executable();
            dynamic policy = Activator.CreateInstance(Type.GetTypeFromProgID("HNetCfg.FwPolicy2", true)!)!;
            var required = RequiredRules(port).ToDictionary(r => r.Name);
            foreach (dynamic rule in policy.Rules)
            {
                string name = rule.Name;
                if (!required.TryGetValue(name, out var expected)) continue;
                Array? interfaces = rule.Interfaces as Array;
                if (interfaces is null || interfaces.Length != 1 ||
                    !string.Equals(interfaces.GetValue(0) as string, adapter.InterfaceName, StringComparison.OrdinalIgnoreCase) ||
                    !rule.Enabled || rule.Profiles != 2 || rule.Direction != 1 || rule.Action != 1 ||
                    rule.EdgeTraversal || rule.Protocol != expected.Protocol ||
                    rule.LocalPorts != expected.Port.ToString(CultureInfo.InvariantCulture) ||
                    !string.Equals((string?)rule.ApplicationName, exe, StringComparison.OrdinalIgnoreCase) ||
                    !MatchesAddresses(expected, adapter.Subnet, (string)rule.LocalAddresses, (string)rule.RemoteAddresses))
                    return FirewallState.Incomplete;
                required.Remove(name);
                if (required.Count == 0) return FirewallState.Ready;
            }
            return FirewallState.Incomplete;
        }
        catch (Exception) { return FirewallState.Unknown; }
    }

    internal async Task FirewallAsync(RemoteAdapter? adapter, int port, bool add)
    {
        var start = new ProcessStartInfo(Executable()) { UseShellExecute = true, Verb = "runas" };
        start.ArgumentList.Add(FirewallSwitch);
        start.ArgumentList.Add(add ? "add" : "remove");
        if (add)
        {
            if (adapter is null || !ValidPort(port))
                throw new InvalidOperationException("Scegli una rete privata e una porta valida.");
            start.ArgumentList.Add(adapter.Id);
            start.ArgumentList.Add(adapter.Address.ToString());
            start.ArgumentList.Add(port.ToString(CultureInfo.InvariantCulture));
        }
        try
        {
            using var helper = Process.Start(start) ?? throw new InvalidOperationException("Avvio della configurazione non riuscito.");
            await helper.WaitForExitAsync();
            if (helper.ExitCode != 0)
                throw new InvalidOperationException("Configurazione firewall non riuscita. Verifica rete e autorizzazioni di Windows.");
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            throw new InvalidOperationException("Configurazione firewall annullata.");
        }
    }

    private static string Executable()
    {
        // Never grant an inbound exception to a shared framework host.
        var path = Environment.ProcessPath;
        return path is not null && Path.GetFileName(path).Equals("VerbaFabula.exe", StringComparison.OrdinalIgnoreCase)
            ? path : throw new InvalidOperationException("Avvia VerbaFabula.exe per configurare il firewall.");
    }

    internal static bool TryFirewall(string[] args, out int exitCode)
    {
        exitCode = 1;
        if (args.Length == 0 || args[0] != FirewallSwitch) return false;
        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            if (!new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator)) return true;
            if (args is [_, "remove"]) ApplyRules(null, 0);
            else if (args is [_, "add", var id, var ip, var value] &&
                int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var port) &&
                ValidPort(port))
            {
                // Recompute the entire rule from the OS, accepting no paths, ranges or interface names.
                var adapter = Adapters().Single(a => a.Id == id && a.Address.ToString() == ip);
                ApplyRules(adapter, port);
            }
            else return true;
            exitCode = 0;
        }
        catch (Exception) { /* The caller reports a failure without disclosing elevated diagnostics. */ }
        return true;
    }

    private static void ApplyRules(RemoteAdapter? adapter, int port)
    {
        var exe = Executable();
        dynamic policy = Activator.CreateInstance(Type.GetTypeFromProgID("HNetCfg.FwPolicy2", true)!)!;
        dynamic rules = policy.Rules;
        rules.Remove(HttpsRule);
        rules.Remove(SetupRule);
        rules.Remove(MdnsRule);
        if (adapter is null) return;

        try
        {
            foreach (var spec in RequiredRules(port)) Add(spec);
        }
        catch
        {
            rules.Remove(HttpsRule);
            rules.Remove(SetupRule);
            rules.Remove(MdnsRule);
            throw;
        }

        void Add(FirewallRule spec)
        {
            dynamic rule = Activator.CreateInstance(Type.GetTypeFromProgID("HNetCfg.FWRule", true)!)!;
            rule.Name = spec.Name;
            rule.ApplicationName = exe;
            rule.Profiles = 2; // NET_FW_PROFILE2_PRIVATE
            rule.Interfaces = new object[] { adapter.InterfaceName };
            rule.Direction = 1; // NET_FW_RULE_DIR_IN
            rule.Protocol = spec.Protocol;
            rule.LocalPorts = spec.Port.ToString(CultureInfo.InvariantCulture);
            rule.LocalAddresses = spec.Addresses;
            rule.RemoteAddresses = adapter.Subnet.ToString();
            rule.Action = 1; // NET_FW_ACTION_ALLOW
            rule.EdgeTraversal = false;
            rule.Enabled = true;
            rules.Add(rule);
        }
    }
}
