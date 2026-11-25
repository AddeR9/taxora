using System.Security.Cryptography;
using System.Text;

namespace Taxora.Api.Auth;

/// <summary>
/// Optional staging-only preview gate; must be explicitly configured in Railway.
/// Keeps anonymous visitors from triggering email codes or exploring a beta UI.
/// Internal browser broker callbacks still require their own strong worker secret.
/// </summary>
public static class StagingPreviewGate
{
    public static WebApplication UseStagingPreviewGate(this WebApplication app)
    {
        var password = app.Configuration["Staging:PreviewPassword"];
        if (string.IsNullOrWhiteSpace(password)) return app;
        if (Encoding.UTF8.GetByteCount(password) < 20)
            throw new InvalidOperationException("Staging preview password too short.");
        var expected = SHA256.HashData(Encoding.UTF8.GetBytes("taxora:" + password));
        var worker = app.Configuration["AkarnetCloud:WorkerSecret"] ?? "";

        app.Use(async (context, next) =>
        {
            var path = context.Request.Path.Value ?? "";
            // Staging uses a public, data-free launch page so the Android
            // installer can validate the start URL without Basic credentials.
            if ((HttpMethods.IsGet(context.Request.Method) || HttpMethods.IsHead(context.Request.Method)) &&
                path == "/manifest.webmanifest")
            {
                context.Request.Path = "/staging.webmanifest";
                await next();
                return;
            }
            // Browser installation fetches public metadata without Basic credentials.
            // Exact paths only; never bypass the gate for application pages or APIs.
            if ((HttpMethods.IsGet(context.Request.Method) || HttpMethods.IsHead(context.Request.Method)) &&
                path is "/install.html" or "/taxora-icon.svg" or "/taxora-maskable.svg"
                    or "/taxora-192.png" or "/taxora-512.png" or "/taxora-maskable-512.png"
                    or "/apple-touch-icon.png" or "/sw.js")
            {
                await next();
                return;
            }
            if (path.Equals("/api/health", StringComparison.OrdinalIgnoreCase))
            {
                await next();
                return;
            }
            if ((path.StartsWith("/api/account/akarnet/cloud-login/",
                    StringComparison.OrdinalIgnoreCase) ||
                 path.StartsWith("/api/account/akarnet/cloud-sync/",
                    StringComparison.OrdinalIgnoreCase)) &&
                Encoding.UTF8.GetByteCount(worker) >= 32 &&
                SecureEquals(worker, context.Request.Headers["X-Taxora-Worker-Key"].ToString()))
            {
                await next();
                return;
            }
            var authorization = context.Request.Headers.Authorization.ToString();
            var valid = false;
            if (authorization.StartsWith("Basic ", StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    var decoded = Convert.FromBase64String(authorization[6..].Trim());
                    if (decoded.Length <= 256)
                        valid = CryptographicOperations.FixedTimeEquals(
                            expected, SHA256.HashData(decoded));
                    CryptographicOperations.ZeroMemory(decoded);
                }
                catch (FormatException) { /* invalid header */ }
            }
            if (!valid)
            {
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                context.Response.Headers.WWWAuthenticate = "Basic realm=\"Taxora Staging\", charset=\"UTF-8\"";
                context.Response.Headers.CacheControl = "no-store";
                return;
            }
            await next();
        });
        return app;
    }

    private static bool SecureEquals(string expected, string provided) =>
        Encoding.UTF8.GetByteCount(provided) >= 32 &&
        CryptographicOperations.FixedTimeEquals(
            SHA256.HashData(Encoding.UTF8.GetBytes(expected)),
            SHA256.HashData(Encoding.UTF8.GetBytes(provided)));
}
