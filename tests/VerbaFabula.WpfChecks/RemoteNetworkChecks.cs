using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using VerbaFabula.Desktop;

internal static class RemoteNetworkChecks
{
    internal static async Task RunAsync(string temp)
    {
        var local = IPAddress.Parse("192.168.7.129");
        var other = IPAddress.Parse("192.168.7.130");
        var adapter = new RemoteAdapter("id", "test", local, 25);
        Check(adapter.Subnet.ToString() == "192.168.7.128/25" && adapter.Contains(other) &&
            adapter.Contains(other.MapToIPv6()) && !adapter.Contains(IPAddress.IPv6Loopback) &&
            !adapter.Contains(IPAddress.Parse("192.168.7.127")), "limiti della sottorete");
        Check(RemoteNetwork.TryFirewall(["--remote-firewall", "add", "x", "x", "0"], out int code) && code != 0,
            "parametri non validi del gestore firewall");
        CheckDns(local, other);
        await CheckValidationAsync();
        await MeasureNetworkAsync();
        await CheckCertificatesAsync(Path.Combine(temp, "certificati"), local, other);
        Console.WriteLine("OK mDNS, sottorete, autorità HTTPS privata e rinnovo del certificato.");
    }

    private static async Task CheckValidationAsync()
    {
        int calls = 0;
        var validation = new RemoteNetwork.NetworkValidation(() => Interlocked.Increment(ref calls) == 1);
        var pending = Enumerable.Range(0, 8).Select(_ => validation.Next()).ToArray();
        var allowed = await Task.WhenAll(pending.Select(check => Task.Run(() => check.Value)));
        Check(calls == 1 && allowed.All(value => value), "verifica condivisa fra richieste contemporanee");
        Check(!validation.Next().Value && calls == 2, "nessuna cache del profilo privato");
        var previous = validation.Next();
        Check(validation.Next(changed: true) != previous, "cambio indirizzo durante un controllo");
        var failure = new RemoteNetwork.NetworkValidation(() => throw new COMException());
        Check(!failure.Next().Value, "profilo non verificabile");

        var monitor = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var answers = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var lifetime = new RemoteNetwork.NetworkLifetime { Monitor = monitor.Task, Answers = answers.Task };
        var cancellations = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(lifetime.Cancel)));
        Check(cancellations.Count(value => value) == 1 && lifetime.Token.IsCancellationRequested, "sospensione unica");
        var closing = lifetime.DisposeAsync().AsTask();
        monitor.SetResult();
        Check(!closing.IsCompleted, "attesa del risponditore");
        answers.SetResult();
        await closing.WaitAsync(TimeSpan.FromSeconds(5));
        Check(!lifetime.Cancel(), "notifica tardiva dopo lo stop");
    }

    private static async Task MeasureNetworkAsync()
    {
        // Measurements are informational. Never print adapter names, IPs or profiles.
        await Task.Run(() =>
        {
            static double Measure(Action action)
            {
                var watch = Stopwatch.StartNew();
                action();
                return watch.Elapsed.TotalMilliseconds;
            }
            try
            {
                _ = RemoteNetwork.Adapters();
                var profiles = Measure(() => RemoteNetwork.GetProfiles());
                var adapters = Measure(() => NetworkInterface.GetAllNetworkInterfaces());
                int count = 0;
                bool Validate()
                {
                    Interlocked.Increment(ref count);
                    return RemoteNetwork.Adapters().Count != 0;
                }
                var shared = new RemoteNetwork.NetworkValidation(Validate);
                var single = Measure(() => _ = shared.Next().Value);
                var separate = Measure(() => Parallel.For(0, 8, _ => Validate()));
                count = 0;
                var concurrent = Measure(() => Parallel.For(0, 8, i => { _ = shared.Next().Value; }));
                Console.WriteLine($"Rete: profili COM {profiles:F2} ms, schede {adapters:F2} ms, singola {single:F2} ms, " +
                    $"8 in parallelo {separate:F2} ms, con condivisione {concurrent:F2} ms ({count} verifiche).");
            }
            catch (Exception ex) when (ex is COMException or InvalidCastException or NetworkInformationException)
            {
                Console.WriteLine("Misure rete non disponibili su questo PC.");
            }
        });
    }

    private static void CheckDns(IPAddress local, IPAddress other)
    {
        var dns = new RemoteDns("verbafabula", local, 8443);
        var rival = new RemoteDns("verbafabula", other, 8443);
        var distinct = new RemoteDns("verbafabula-2", other, 8443);
        byte[] query = [0xab, 0xcd, 1, 0, 0, 1, 0, 0, 0, 0, 0, 0,
            11, .. "verbafabula"u8, 5, .. "local"u8, 0, 0, 1, 0, 1];
        var legacy = dns.Read(query, other, true, false);
        Check(legacy.Unicast && legacy.Answer is [0xab, 0xcd, 0x84, 0, 0, 1, 0, 1, .., 192, 168, 7, 129],
            "risposta A alla richiesta unicast del tablet");
        var multicast = dns.Read(query, other, false, false);
        Check(!multicast.Unicast && multicast.Answer is [0, 0, 0x84, 0, 0, 0, 0, 1, .., 192, 168, 7, 129],
            "risposta multicast");
        byte[] discover = [0, 0, 0, 0, 0, 1, 0, 0, 0, 0, 0, 0,
            6, .. "_https"u8, 4, .. "_tcp"u8, 5, .. "local"u8, 0, 0, 12, 0, 1];
        var service = dns.Read(discover, other, false, false);
        var standard = new RemoteDns("verbafabula", local, 443).Read(discover, other, false, false);
        Check(standard.Answer.AsSpan().IndexOf(new byte[] { 0x01, 0xbb, 11, (byte)'v' }) >= 0,
            "porta HTTPS standard nel record SRV");
        var budget = new RemoteNetwork.ResponseBudget();
        Check(budget.Allow(service.Unicast, 1000) && !budget.Allow(service.Unicast, 1001) &&
            budget.Allow(legacy.Unicast, 1001) && budget.Allow(legacy.Unicast, 1002) &&
            budget.Allow(service.Unicast, 1020), "richieste dirette subito dopo l’annuncio multicast");
        Check(!dns.Read(rival.Announce(120), other, true, false).Conflict &&
            !dns.Read(rival.Announce(120), other, true, true).Conflict &&
            !dns.Read(rival.Probe(), other, true, true).Conflict,
            "annunci e sonde da porte effimere non possono sottrarre un nome mDNS");
        Check(service.Answer is [0, 0, 0x84, 0, 0, 0, 0, 1, 0, 0, 0, 3, ..] &&
            service.Answer.AsSpan().IndexOf(new byte[] { 0x20, 0xfb, 11, (byte)'v' }) >= 0, "record PTR, SRV, TXT e A");
        Check(dns.Read(rival.Probe(), other, false, true).Conflict &&
            !rival.Read(dns.Probe(), local, false, true).Conflict &&
            dns.Read(rival.Announce(120), other, false, true).Conflict &&
            !dns.Read(distinct.Announce(120), other, false, true).Conflict &&
            !dns.Read(rival.Announce(0), other, false, true).Conflict, "collisioni e ritiro");
        Check(dns.Read(query, other, false, true).Answer is null, "nessuna risposta durante la verifica del nome");
        Check(!dns.Read(dns.Announce(120), other, false, false).Conflict, "annuncio SRV equivalente da un proxy");
        // A question at offset 12 supplies the compressed target for the SRV answer.
        byte[] srv = [.. query, 11, .. "verbafabula"u8, 6, .. "_https"u8, 4, .. "_tcp"u8, 5, .. "local"u8, 0,
            0, 33, 0x80, 1, 0, 0, 0, 120, 0, 8, 0, 0, 0, 0, 0x20, 0xfb, 0xc0, 12];
        srv[2] = 0x84;
        srv[7] = 1;
        Check(!dns.Read(srv, other, false, false).Conflict, "destinazione SRV compressa");
        foreach (int offset in new[] { 7, 5, 3 })
        {
            srv[^offset]++;
            Check(dns.Read(srv, other, false, false).Conflict, "priorità, peso o porta SRV differenti");
            srv[^offset]--;
        }
        srv[13] = (byte)'x';
        Check(dns.Read(srv, other, false, false).Conflict, "destinazione SRV differente");
        srv[^1] = 0;
        Check(!dns.Read(srv, other, false, false).Conflict && !dns.Read(srv[..^1], other, false, false).Conflict,
            "destinazione SRV non valida o troncata");
        for (int i = 0; i < query.Length; i++)
            Check(dns.Read(query.AsSpan(0, i), other, false, false).Answer is null, "richiesta troncata");
        query[12] = 0xc0;
        query[13] = 12;
        Check(dns.Read(query, other, false, false) == default, "puntatore DNS circolare");
    }

    private static async Task CheckCertificatesAsync(string directory, IPAddress local, IPAddress other)
    {
        await using var network = new RemoteNetwork(directory);
        Check(!network.Allows(local), "accesso disabilitato all'avvio");
        using var ca = X509CertificateLoader.LoadCertificate(network.PublicCa());
        Check(!ca.HasPrivateKey && ca.GetCertHashString(HashAlgorithmName.SHA256) == network.Fingerprint,
            "esportazione della sola CA pubblica");
        using var first = network.IssueCertificate("verbafabula.local", local);
        await using var another = new RemoteNetwork(directory);
        using var second = another.IssueCertificate("verbafabula-2.local", other);
        using var chain = new X509Chain();
        var policy = chain.ChainPolicy;
        policy.TrustMode = X509ChainTrustMode.CustomRootTrust;
        policy.CustomTrustStore.Add(ca);
        policy.RevocationMode = X509RevocationMode.NoCheck;
        policy.DisableCertificateDownloads = true;
        policy.ApplicationPolicy.Add(new Oid("1.3.6.1.5.5.7.3.1"));
        Check(first.HasPrivateKey && chain.Build(first) && first.MatchesHostname("verbafabula.local") &&
            first.MatchesHostname(local.ToString()) && !first.MatchesHostname(other.ToString()), "catena e SAN");
        Check(chain.Build(second) && second.MatchesHostname(other.ToString()) && second.MatchesHostname("verbafabula-2.local") &&
            another.Fingerprint == network.Fingerprint && second.SerialNumber != first.SerialNumber, "rinnovo sulla medesima CA");
        var path = Path.Combine(directory, "autorita.dpapi");
        File.WriteAllBytes(path, [1, 2, 3]);
        try
        {
            network.PublicCa();
            throw new InvalidOperationException("CA danneggiata sostituita.");
        }
        catch (CryptographicException) { }
        Check(File.ReadAllBytes(path) is [1, 2, 3], "CA danneggiata conservata");
    }

    private static void Check(bool success, string scenario)
    {
        if (!success) throw new InvalidOperationException($"Rete locale: {scenario}.");
    }
}
