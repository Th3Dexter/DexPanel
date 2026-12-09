using System.Formats.Asn1;
using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace DexPanel.Agent.Security;

/// <summary>
/// Local HTTPS without a public CA. On first run the agent creates:
///   ca.cer / ca.pfx      – a private root certificate (10 years). Only the public ca.cer is ever
///                          served; it is installed and trusted once on the iPhone.
///   server.pfx           – the agent's TLS certificate, signed by that root, for the LAN IP and
///                          host name. Re-issued automatically when it nears expiry or the IP
///                          changes; the phone keeps trusting it because the root stays the same.
/// Leaf validity is 397 days and carries serverAuth + SAN, as iOS requires for user-trusted roots.
/// </summary>
public sealed class CertificateManager(string directory)
{
    public const int LeafValidityDays = 397;
    public const int RenewBeforeDays = 30;
    private const string CaFile = "ca.pfx";
    private const string CaPublicFile = "ca.cer";
    private const string LeafFile = "server.pfx";

    public string Directory { get; } = directory;
    public string CaPublicPath => Path.Combine(Directory, CaPublicFile);

    public sealed record Result(X509Certificate2 ServerCertificate, string CaThumbprint, bool CaCreated, bool LeafIssued);

    public Result Ensure(IPAddress address, string hostname, DateTimeOffset? now = null)
    {
        System.IO.Directory.CreateDirectory(Directory);
        var at = now ?? DateTimeOffset.UtcNow;

        var (ca, caCreated) = LoadOrCreateCa(hostname, at);
        using (ca)
        {
            var leafPath = Path.Combine(Directory, LeafFile);
            X509Certificate2? leaf = File.Exists(leafPath) ? TryLoad(leafPath) : null;

            var issued = false;
            if (leaf is null || caCreated || NeedsRenewal(leaf, ca, address, at))
            {
                leaf?.Dispose();
                leaf = IssueLeaf(ca, address, hostname, at);
                WriteAtomically(leafPath, leaf.Export(X509ContentType.Pkcs12));
                issued = true;
                // Reload from PFX so the private key works with the OS TLS stack (SChannel on Windows).
                leaf.Dispose();
                leaf = X509CertificateLoader.LoadPkcs12FromFile(leafPath, null);
            }

            return new Result(leaf, ca.Thumbprint, caCreated, issued);
        }
    }

    /// <summary>True when the certificate is close to expiry, not from our CA, or lacks the current IP.</summary>
    public static bool NeedsRenewal(X509Certificate2 leaf, X509Certificate2 ca, IPAddress address, DateTimeOffset now)
    {
        if (leaf.NotAfter.ToUniversalTime() <= now.UtcDateTime.AddDays(RenewBeforeDays)) return true;
        if (leaf.NotBefore.ToUniversalTime() > now.UtcDateTime.AddMinutes(5)) return true;
        if (!string.Equals(leaf.Issuer, ca.Subject, StringComparison.Ordinal)) return true;
        return !SanContains(leaf, address);
    }

    public static bool SanContains(X509Certificate2 cert, IPAddress address)
    {
        foreach (var ext in cert.Extensions)
        {
            if (ext is X509SubjectAlternativeNameExtension san && san.EnumerateIPAddresses().Any(a => a.Equals(address)))
                return true;
        }
        return false;
    }

    private (X509Certificate2 Ca, bool Created) LoadOrCreateCa(string hostname, DateTimeOffset now)
    {
        var path = Path.Combine(Directory, CaFile);
        if (File.Exists(path) && TryLoad(path) is { } existing)
        {
            if (existing.HasPrivateKey && existing.NotAfter > now.UtcDateTime.AddDays(60))
            {
                if (!File.Exists(CaPublicPath)) WritePublic(existing);
                return (existing, false);
            }
            existing.Dispose(); // unusable or expiring: replace (the phone must trust the new root once)
        }

        using var key = RSA.Create(3072);
        var req = new CertificateRequest($"CN=DexPanel Local CA ({Sanitize(hostname)}), O=DexPanel", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        req.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, true, 0, true));
        req.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign | X509KeyUsageFlags.CrlSign, true));
        req.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(req.PublicKey, false));
        req.CertificateExtensions.Add(BuildNameConstraints(hostname));

        using var created = req.CreateSelfSigned(now.AddMinutes(-5), now.AddYears(10));
        WriteAtomically(path, created.Export(X509ContentType.Pkcs12));
        WritePublic(created);
        return (X509CertificateLoader.LoadPkcs12FromFile(path, null), true);
    }

    /// <summary>
    /// Name constraints make the root useless outside the home network: even if its private key
    /// were stolen, it could only vouch for private IP addresses and *.local names — never for a
    /// real website. (RFC 5280 §4.2.1.10, marked critical.)
    /// </summary>
    internal static X509Extension BuildNameConstraints(string hostname)
    {
        var w = new AsnWriter(AsnEncodingRules.DER);
        using (w.PushSequence())
        {
            using (w.PushSequence(new Asn1Tag(TagClass.ContextSpecific, 0, isConstructed: true)))
            {
                foreach (var (net, mask) in new (byte[], byte[])[]
                {
                    ([10, 0, 0, 0], [255, 0, 0, 0]),
                    ([172, 16, 0, 0], [255, 240, 0, 0]),
                    ([192, 168, 0, 0], [255, 255, 0, 0]),
                    ([127, 0, 0, 0], [255, 0, 0, 0]),
                })
                {
                    using (w.PushSequence())
                        w.WriteOctetString([.. net, .. mask], new Asn1Tag(TagClass.ContextSpecific, 7));
                }

                foreach (var dns in new[] { "local", Sanitize(hostname).ToLowerInvariant() }.Where(d => d.Length > 0).Distinct())
                {
                    using (w.PushSequence())
                        w.WriteCharacterString(UniversalTagNumber.IA5String, dns, new Asn1Tag(TagClass.ContextSpecific, 2));
                }
            }
        }
        return new X509Extension(new Oid("2.5.29.30"), w.Encode(), critical: true);
    }

    internal static X509Certificate2 IssueLeaf(X509Certificate2 ca, IPAddress address, string hostname, DateTimeOffset now)
    {
        using var key = RSA.Create(2048);
        var req = new CertificateRequest($"CN={address}, O=DexPanel", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);

        var san = new SubjectAlternativeNameBuilder();
        san.AddIpAddress(address);
        var host = Sanitize(hostname);
        if (host.Length > 0)
        {
            san.AddDnsName(host.ToLowerInvariant());
            san.AddDnsName(host.ToLowerInvariant() + ".local");
        }
        req.CertificateExtensions.Add(san.Build());
        req.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        req.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyEncipherment, true));
        req.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid("1.3.6.1.5.5.7.3.1")], false)); // serverAuth
        req.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(req.PublicKey, false));
        req.CertificateExtensions.Add(X509AuthorityKeyIdentifierExtension.CreateFromCertificate(ca, true, false));

        var serial = RandomNumberGenerator.GetBytes(16);
        serial[0] &= 0x7F; // positive
        var notAfter = now.AddDays(LeafValidityDays);
        if (notAfter > ca.NotAfter) notAfter = ca.NotAfter;

        using var signed = req.Create(ca, now.AddMinutes(-5), notAfter, serial);
        return signed.CopyWithPrivateKey(key);
    }

    /// <summary>PEM: accepted by iOS, Windows and tools such as Node (NODE_EXTRA_CA_CERTS).</summary>
    private void WritePublic(X509Certificate2 ca) =>
        WriteAtomically(CaPublicPath, System.Text.Encoding.ASCII.GetBytes(ca.ExportCertificatePem() + "\n"));

    private static X509Certificate2? TryLoad(string path)
    {
        try
        {
            return X509CertificateLoader.LoadPkcs12FromFile(path, null);
        }
        catch (CryptographicException)
        {
            return null; // corrupt file: regenerate
        }
    }

    private static void WriteAtomically(string path, byte[] bytes)
    {
        var tmp = path + ".tmp";
        File.WriteAllBytes(tmp, bytes);
        File.Move(tmp, path, overwrite: true);
    }

    private static string Sanitize(string name) =>
        new([.. name.Where(c => char.IsAsciiLetterOrDigit(c) || c == '-')]);
}
