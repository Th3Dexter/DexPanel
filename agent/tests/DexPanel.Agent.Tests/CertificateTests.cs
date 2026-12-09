using System.Net;
using System.Security.Cryptography.X509Certificates;
using DexPanel.Agent.Security;

namespace DexPanel.Agent.Tests;

public sealed class CertificateTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"dexpanel-certs-{Guid.NewGuid():N}");
    private static readonly IPAddress Lan = IPAddress.Parse("192.168.1.50");

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    [Fact]
    public void First_run_creates_a_root_and_a_server_certificate_iOS_accepts()
    {
        var r = new CertificateManager(_dir).Ensure(Lan, "DEX-PC");
        using var leaf = r.ServerCertificate;
        using var ca = X509CertificateLoader.LoadCertificateFromFile(Path.Combine(_dir, "ca.cer"));

        Assert.True(r.CaCreated);
        Assert.True(r.LeafIssued);
        Assert.True(leaf.HasPrivateKey);
        Assert.False(ca.HasPrivateKey); // the served file is public only
        Assert.True(CertificateManager.SanContains(leaf, Lan));

        // iOS rules for user-trusted roots: ≤ 825 days (we use 397), serverAuth EKU, SAN present.
        Assert.True((leaf.NotAfter - leaf.NotBefore).TotalDays <= CertificateManager.LeafValidityDays + 1);
        var eku = leaf.Extensions.OfType<X509EnhancedKeyUsageExtension>().Single();
        Assert.Contains(eku.EnhancedKeyUsages.Cast<System.Security.Cryptography.Oid>(), o => o.Value == "1.3.6.1.5.5.7.3.1");
        Assert.True(leaf.Extensions.OfType<X509BasicConstraintsExtension>().Single().CertificateAuthority is false);

        // Chains to our root and nothing else.
        using var chain = new X509Chain();
        chain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
        chain.ChainPolicy.CustomTrustStore.Add(ca);
        chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
        Assert.True(chain.Build(leaf), string.Join("; ", chain.ChainStatus.Select(s => s.StatusInformation)));
    }

    [Fact]
    public void Root_cannot_vouch_for_public_addresses_or_websites()
    {
        new CertificateManager(_dir).Ensure(Lan, "DEX-PC").ServerCertificate.Dispose();
        using var ca = X509CertificateLoader.LoadPkcs12FromFile(Path.Combine(_dir, "ca.pfx"), null);
        using var caPublic = X509CertificateLoader.LoadCertificateFromFile(Path.Combine(_dir, "ca.cer"));

        Assert.True(ca.Extensions.Cast<X509Extension>().Single(e => e.Oid?.Value == "2.5.29.30").Critical);

        bool Chains(X509Certificate2 leaf)
        {
            using var chain = new X509Chain();
            chain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
            chain.ChainPolicy.CustomTrustStore.Add(caPublic);
            chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
            return chain.Build(leaf);
        }

        using var lan = CertificateManager.IssueLeaf(ca, IPAddress.Parse("10.1.2.3"), "DEX-PC", DateTimeOffset.UtcNow);
        using var rogue = CertificateManager.IssueLeaf(ca, IPAddress.Parse("8.8.8.8"), "google", DateTimeOffset.UtcNow);
        Assert.True(Chains(lan));
        Assert.False(Chains(rogue)); // name constraints: outside the permitted private ranges
    }

    [Fact]
    public void Restart_reuses_both_certificates()
    {
        var m = new CertificateManager(_dir);
        string thumb;
        using (var first = m.Ensure(Lan, "DEX-PC").ServerCertificate) thumb = first.Thumbprint;

        var second = m.Ensure(Lan, "DEX-PC");
        using var leaf = second.ServerCertificate;
        Assert.False(second.CaCreated);
        Assert.False(second.LeafIssued);
        Assert.Equal(thumb, leaf.Thumbprint);
    }

    [Fact]
    public void New_IP_gets_a_new_server_certificate_from_the_same_root()
    {
        var m = new CertificateManager(_dir);
        var a = m.Ensure(Lan, "DEX-PC");
        a.ServerCertificate.Dispose();

        var b = m.Ensure(IPAddress.Parse("192.168.1.77"), "DEX-PC");
        using var leaf = b.ServerCertificate;

        Assert.True(b.LeafIssued);
        Assert.False(b.CaCreated);
        Assert.Equal(a.CaThumbprint, b.CaThumbprint); // the phone keeps trusting it
        Assert.True(CertificateManager.SanContains(leaf, IPAddress.Parse("192.168.1.77")));
    }

    [Fact]
    public void Certificate_is_renewed_before_it_expires()
    {
        var m = new CertificateManager(_dir);
        m.Ensure(Lan, "DEX-PC").ServerCertificate.Dispose();

        var later = DateTimeOffset.UtcNow.AddDays(CertificateManager.LeafValidityDays - 10);
        var r = m.Ensure(Lan, "DEX-PC", later);
        using var leaf = r.ServerCertificate;
        Assert.True(r.LeafIssued);
        Assert.True(leaf.NotAfter > later.UtcDateTime.AddDays(300));
    }
}
