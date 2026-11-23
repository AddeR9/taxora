using System.Net.Http.Json;
using System.Text.Json;

namespace Taxora.Api.Connections;

/// <summary>Private network only. No browser credential is ever returned to React.</summary>
public sealed class AkarnetCloudBrowserClient(HttpClient http, IConfiguration config)
{
    private Uri Endpoint()
    {
        var raw = config["AkarnetCloud:BrokerPrivateUrl"] ?? "";
        if (!Uri.TryCreate(raw, UriKind.Absolute, out var url))
            throw new InvalidOperationException("cloud_broker_not_configured");

        // Railway and local Compose run the exact same private HTTP protocol.
        // The Docker DNS alias is permitted ONLY through an explicit local
        // opt-in, never by simply accepting arbitrary external HTTP URLs.
        var railwayHost = url.Host.EndsWith(".railway.internal",
            StringComparison.OrdinalIgnoreCase);
        var localDockerHost =
            string.Equals(config["CloudLocal:EnablePrivateNetwork"], "true",
                StringComparison.OrdinalIgnoreCase) &&
            string.IsNullOrWhiteSpace(config["RAILWAY_SERVICE_ID"]) &&
            url.Host.Equals("akarnet-worker", StringComparison.OrdinalIgnoreCase) &&
            url.Port == 8080;
        if (url.Scheme != "http" || (!railwayHost && !localDockerHost) ||
            url.AbsolutePath != "/" || !string.IsNullOrEmpty(url.Query) ||
            !string.IsNullOrEmpty(url.Fragment) || !string.IsNullOrEmpty(url.UserInfo))
            throw new InvalidOperationException("cloud_broker_not_configured");
        return url;
    }

    private HttpRequestMessage Request(HttpMethod method, string path)
    {
        var secret = config["AkarnetCloud:WorkerSecret"];
        if (string.IsNullOrWhiteSpace(secret) || secret.Length < 32)
            throw new InvalidOperationException("cloud_broker_not_configured");
        var request = new HttpRequestMessage(method, new Uri(Endpoint(), path));
        request.Headers.TryAddWithoutValidation("X-Taxora-Worker-Key", secret);
        return request;
    }

    public async Task<string?> StartAsync(Guid grantId, Guid orgId, Guid userId,
        string token, string device, CancellationToken ct)
    {
        using var req = Request(HttpMethod.Post, "/v1/sessions");
        req.Content = JsonContent.Create(new {
            grantId, organizationId = orgId, userId, grantToken = token, device
        });
        using var response = await http.SendAsync(req, ct);
        if (!response.IsSuccessStatusCode) return null;
        using var json = await response.Content.ReadFromJsonAsync<JsonDocument>(cancellationToken: ct);
        if (json is null || !json.RootElement.TryGetProperty("sessionId", out var v)) return null;
        var value = v.GetString();
        return value is { Length: 43 } && value.All(c =>
            c is >= 'A' and <= 'Z' or >= 'a' and <= 'z' or >= '0' and <= '9' or '-' or '_')
            ? value : null;
    }

    public async Task<bool> StartCollectionAsync(Guid orgId, Guid userId,
        Guid runId, string period, CancellationToken ct)
    {
        using var req = Request(HttpMethod.Post, "/v1/collection");
        req.Content = JsonContent.Create(new {
            organizationId = orgId, userId, runId, period
        });
        using var response = await http.SendAsync(req, ct);
        return response.StatusCode == System.Net.HttpStatusCode.Accepted;
    }

    /// <summary>Read an encrypted-at-rest report through private worker network.
    /// Caller must already have authorized this org and run in PostgreSQL.</summary>
    public async Task<byte[]?> DownloadReportAsync(Guid orgId, Guid runId,
        CancellationToken ct)
    {
        using var req = Request(HttpMethod.Get,
            $"/v1/reports/{orgId:D}/{runId:D}");
        using var response = await http.SendAsync(req,
            HttpCompletionOption.ResponseHeadersRead, ct);
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound) return null;
        if (!response.IsSuccessStatusCode ||
            response.Content.Headers.ContentLength is > 52428800)
            return null;
        await using var source = await response.Content.ReadAsStreamAsync(ct);
        await using var dest = new MemoryStream();
        var buffer = new byte[65536];
        while (true)
        {
            var n = await source.ReadAsync(buffer, ct);
            if (n == 0) break;
            if (dest.Length + n > 52428800) return null;
            await dest.WriteAsync(buffer.AsMemory(0, n), ct);
        }
        return dest.Length is > 0 and <= 52428800 ? dest.ToArray() : null;
    }

    public async Task<bool> HasSessionAsync(Guid orgId, CancellationToken ct)
    {
        using var req = Request(HttpMethod.Get,
            "/v1/sessions/status?organizationId=" + orgId.ToString("D"));
        using var response = await http.SendAsync(req, ct);
        if (!response.IsSuccessStatusCode) return false;
        var result = await response.Content.ReadFromJsonAsync<JsonDocument>(cancellationToken: ct);
        using (result)
            return result?.RootElement.TryGetProperty("hasSession", out var value) == true &&
                value.ValueKind == JsonValueKind.True;
    }

    public async Task<byte[]?> ScreenshotAsync(string sessionId, Guid orgId,
        Guid userId, CancellationToken ct)
    {
        using var req = Request(HttpMethod.Get,
            $"/v1/sessions/{sessionId}/screenshot?organizationId={orgId:D}&userId={userId:D}");
        using var response = await http.SendAsync(req,
            HttpCompletionOption.ResponseHeadersRead, ct);
        if (response.StatusCode == System.Net.HttpStatusCode.BadRequest)
        {
            try
            {
                using var error = await response.Content.ReadFromJsonAsync<JsonDocument>(
                    cancellationToken: ct);
                if (error?.RootElement.TryGetProperty("message", out var code) == true &&
                    code.GetString() == "login_redirect_not_allowed")
                    throw new InvalidOperationException("login_redirect_not_allowed");
            }
            catch (System.Text.Json.JsonException) { /* unexpected worker response */ }
        }
        // 404 means the worker no longer knows this session; only then should
        // the portal stop polling. A screenshot temporarily failing during
        // an identity-provider navigation is NOT evidence of session expiry.
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound) return null;
        if (!response.IsSuccessStatusCode)
            throw new HttpRequestException("browser_screenshot_temporarily_unavailable");
        if (response.Content.Headers.ContentType?.MediaType != "image/jpeg" ||
            response.Content.Headers.ContentLength is > 3_000_000)
            throw new HttpRequestException("invalid_browser_image_response");
        var bytes = await response.Content.ReadAsByteArrayAsync(ct);
        if (bytes.Length is <= 0 or > 3_000_000)
            throw new HttpRequestException("invalid_browser_image_response");
        return bytes;
    }

    public async Task<bool> CommandAsync(string sessionId, Guid orgId,
        Guid userId, object command, string kind, CancellationToken ct)
    {
        using var req = Request(HttpMethod.Post, $"/v1/sessions/{sessionId}/{kind}");
        req.Content = JsonContent.Create(command);
        using var response = await http.SendAsync(req, ct);
        return response.IsSuccessStatusCode;
    }

    public async Task CloseAsync(string sessionId, Guid orgId, Guid userId, CancellationToken ct)
    {
        using var req = Request(HttpMethod.Delete, $"/v1/sessions/{sessionId}");
        req.Content = JsonContent.Create(new { organizationId = orgId, userId });
        using var _ = await http.SendAsync(req, ct);
    }

    public async Task<string?> FinishAsync(string sessionId, Guid orgId, Guid userId,
        CancellationToken ct)
    {
        using var req = Request(HttpMethod.Post, $"/v1/sessions/{sessionId}/finish");
        req.Content = JsonContent.Create(new { organizationId = orgId, userId });
        using var response = await http.SendAsync(req, ct);
        if (!response.IsSuccessStatusCode) return null;
        var result = await response.Content.ReadFromJsonAsync<JsonDocument>(cancellationToken: ct);
        using (result)
            return result?.RootElement.TryGetProperty("status", out var value) == true
                ? value.GetString() : null;
    }
}
