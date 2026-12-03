using Microsoft.Extensions.Configuration;

namespace Taxora.Api.Connections;

// Read-only compatibility transport for historical cloud: reports.
// Does not start browser sessions, collect reports, or require Playwright in the API.
public sealed class LegacyCloudReportReader(HttpClient http, IConfiguration config)
{
    private Uri Endpoint()
    {
        var raw = config["AkarnetCloud:BrokerPrivateUrl"] ?? "";
        if (!Uri.TryCreate(raw, UriKind.Absolute, out var url) ||
            url.Scheme != "http" || url.Host.EndsWith(".railway.internal",
                StringComparison.OrdinalIgnoreCase) is false ||
            !string.IsNullOrEmpty(url.Query) || !string.IsNullOrEmpty(url.UserInfo))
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
}
