using Amazon.S3;
using Amazon.S3.Model;

namespace Taxora.Api.Accounting;

public interface IAccountingObjectStore
{
    bool IsConfigured { get; }
    Task PutAsync(string key, byte[] content, string contentType, CancellationToken ct);
    Task<byte[]> ReadAsync(string key, CancellationToken ct);
}

// No public URLs or client-side credentials; originals are accessed through authorized API endpoints.
public sealed class S3AccountingObjectStore(IConfiguration configuration) : IAccountingObjectStore
{
    private string? Setting(string key) => configuration["AccountingStorage:" + key];
    public bool IsConfigured =>
        Uri.TryCreate(Setting("Endpoint"), UriKind.Absolute, out var endpoint) &&
        endpoint.Scheme == Uri.UriSchemeHttps &&
        new[] { "Bucket", "Region", "AccessKeyId", "SecretAccessKey" }.All(k => !string.IsNullOrWhiteSpace(Setting(k)));

    private AmazonS3Client Client() => new(Setting("AccessKeyId"), Setting("SecretAccessKey"),
        new AmazonS3Config
        {
            ServiceURL = Setting("Endpoint"),
            AuthenticationRegion = Setting("Region"),
            ForcePathStyle = false
        });

    public async Task PutAsync(string key, byte[] content, string contentType, CancellationToken ct)
    {
        using var client = Client();
        using var stream = new MemoryStream(content, writable: false);
        await client.PutObjectAsync(new PutObjectRequest
        {
            BucketName = Setting("Bucket"),
            Key = key,
            InputStream = stream,
            ContentType = contentType,
            UseChunkEncoding = false
        }, ct);
    }

    public async Task<byte[]> ReadAsync(string key, CancellationToken ct)
    {
        using var client = Client();
        using var response = await client.GetObjectAsync(Setting("Bucket"), key, ct);
        using var buffer = new MemoryStream();
        // Only this service may write originals. Refuse an unexpectedly large object.
        var chunk = new byte[81920];
        int n;
        while ((n = await response.ResponseStream.ReadAsync(chunk, ct)) != 0)
        {
            if (buffer.Length + n > 25 * 1024 * 1024) throw new InvalidDataException("Document exceeds limit.");
            await buffer.WriteAsync(chunk.AsMemory(0, n), ct);
        }
        return buffer.ToArray();
    }
}
