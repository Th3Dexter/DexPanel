using System.Net;
using System.Security.Cryptography.X509Certificates;
using DexPanel.Agent.Configuration;

namespace DexPanel.Agent.Endpoints;

/// <summary>
/// First-time iPhone setup, reachable over plain HTTP: a short instruction page and the public
/// root certificate (never the private key). The pairing token is NOT shown here — it is only
/// printed on the PC (console or `--show-pairing`), so someone else on the Wi-Fi can't pair.
/// </summary>
public static class SetupEndpoints
{
    public sealed record SetupInfo(string CaPublicPath, string CaSha256, IPAddress Address, int HttpsPort);

    public static void MapSetup(this WebApplication app, SetupInfo info)
    {
        app.MapGet("/ca.cer", () =>
        {
            if (!File.Exists(info.CaPublicPath)) return Results.NotFound();
            // This MIME type makes iOS Safari offer to install the certificate as a profile.
            return Results.File(info.CaPublicPath, "application/x-x509-ca-cert", "DexPanel-CA.cer");
        });

        app.MapGet("/setup", () => Results.Content(Page(info), "text/html; charset=utf-8"));
    }

    public static string FormatFingerprint(X509Certificate2 cert) =>
        string.Join(' ', Convert.ToHexString(cert.GetCertHash(System.Security.Cryptography.HashAlgorithmName.SHA256))
            .Chunk(2).Select(c => new string(c)));

    private static string Page(SetupInfo i)
    {
        var https = $"https://{i.Address}:{i.HttpsPort}/";
        return $$"""
            <!doctype html>
            <html lang="en"><head>
            <meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1, viewport-fit=cover">
            <meta name="color-scheme" content="dark"><title>DexPanel setup</title>
            <style>
              body{margin:0;background:#000;color:#e8e8e8;font:15px/1.5 -apple-system,system-ui,sans-serif;padding:max(env(safe-area-inset-top),20px) 20px 40px}
              main{max-width:560px;margin:0 auto}
              h1{font-size:13px;letter-spacing:.14em;text-transform:uppercase;color:#8a8a8a;font-weight:500}
              ol{padding-left:20px} li{margin:12px 0}
              a.btn{display:inline-block;margin:6px 0;padding:10px 16px;border:1px solid #2a2a2a;border-radius:10px;color:#fff;text-decoration:none}
              code{font:12px ui-monospace,monospace;color:#bdbdbd;word-break:break-all}
              .muted{color:#8a8a8a;font-size:13px}
            </style></head><body><main>
            <h1>DexPanel · iPhone setup</h1>
            <p>Do this once, so Safari trusts the secure (HTTPS) connection to your PC.</p>
            <ol>
              <li><a class="btn" href="/ca.cer">Download the DexPanel certificate</a><br>
                  <span class="muted">Safari asks to allow a configuration profile → Allow.</span></li>
              <li>Settings → General → VPN &amp; Device Management → <b>DexPanel Local CA</b> → Install.</li>
              <li>Settings → General → About → Certificate Trust Settings → switch on <b>DexPanel Local CA</b>.</li>
              <li>Open the <b>pairing link</b> shown on the PC (starts with <code>{{https}}#pair=</code>).<br>
                  <span class="muted">On the PC: <code>DexPanel.Agent --show-pairing</code></span></li>
              <li>Share → <b>Add to Home Screen</b>, then start DexPanel from the home screen.</li>
            </ol>
            <p class="muted">Check before trusting: the certificate's SHA-256 fingerprint shown on the iPhone must be<br>
            <code>{{i.CaSha256}}</code></p>
            </main></body></html>
            """;
    }
}
