using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace VerbaFabula.Desktop;

internal sealed partial class RemoteNetwork
{
    private readonly Lock authorityLock = new();

    internal byte[] PublicCa()
    {
        using var authority = OpenAuthority();
        return authority.RawData;
    }

    internal string Fingerprint => Convert.ToHexString(SHA256.HashData(PublicCa()));

    private X509Certificate2 OpenAuthority()
    {
        lock (authorityLock)
        {
            Directory.CreateDirectory(dataDir);
            var path = Path.Combine(dataDir, "autorita.dpapi");
            try
            {
                var clear = ProtectedData.Unprotect(File.ReadAllBytes(path), null, DataProtectionScope.CurrentUser);
                try
                {
                    return X509CertificateLoader.LoadPkcs12(clear, null, X509KeyStorageFlags.EphemeralKeySet);
                }
                finally { CryptographicOperations.ZeroMemory(clear); }
            }
            catch (FileNotFoundException)
            {
                // Never silently replace an existing trust anchor if loading fails.
                using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
                var request = new CertificateRequest("CN=VerbaFabula CA locale", key, HashAlgorithmName.SHA256);
                request.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, true, 0, true));
                request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign, true));
                request.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(request.PublicKey, false));
                var now = DateTimeOffset.UtcNow;
                using var cert = request.CreateSelfSigned(now.AddMinutes(-10), now.AddYears(10));
                byte[] pfx = cert.Export(X509ContentType.Pkcs12);
                try
                {
                    var encrypted = ProtectedData.Protect(pfx, null, DataProtectionScope.CurrentUser);
                    var temp = path + "." + Guid.NewGuid().ToString("N");
                    try
                    {
                        File.WriteAllBytes(temp, encrypted);
                        File.Move(temp, path);
                    }
                    finally { File.Delete(temp); }
                    return X509CertificateLoader.LoadPkcs12(pfx, null, X509KeyStorageFlags.EphemeralKeySet);
                }
                finally { CryptographicOperations.ZeroMemory(pfx); }
            }
        }
    }

    internal X509Certificate2 IssueCertificate(string host, IPAddress address)
    {
        using var authority = OpenAuthority();
        var now = DateTimeOffset.UtcNow;
        var expires = new DateTimeOffset(authority.NotAfter.ToUniversalTime()).AddMinutes(-1);
        if (expires <= now.AddDays(1))
            throw new InvalidOperationException("La CA locale sta per scadere. Rinnova la configurazione HTTPS.");
        if (expires > now.AddDays(90)) expires = now.AddDays(90);
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest($"CN={host}", key, HashAlgorithmName.SHA256);
        var names = new SubjectAlternativeNameBuilder();
        names.AddDnsName(host);
        names.AddIpAddress(address);
        request.CertificateExtensions.Add(names.Build());
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, true));
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(new OidCollection { new("1.3.6.1.5.5.7.3.1") }, false));
        request.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(request.PublicKey, false));
        request.CertificateExtensions.Add(X509AuthorityKeyIdentifierExtension.CreateFromCertificate(authority, true, false));
        using var issued = request.Create(authority, now.AddMinutes(-5), expires, RandomNumberGenerator.GetBytes(16));
        using var signed = issued.CopyWithPrivateKey(key);

        // Schannel requires a named key. Import into the user's key set for the
        // lifetime of this certificate only, without installing any trusted root.
        byte[] pfx = signed.Export(X509ContentType.Pkcs12);
        try { return X509CertificateLoader.LoadPkcs12(pfx, null, X509KeyStorageFlags.UserKeySet); }
        finally { CryptographicOperations.ZeroMemory(pfx); }
    }
}
