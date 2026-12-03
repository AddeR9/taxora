namespace Taxora.Api.Accounting;

public interface IAccountingObjectStore
{
    bool IsConfigured { get; }
    Task PutAsync(string key, byte[] content, string contentType, CancellationToken ct);
    Task<byte[]> ReadAsync(string key, CancellationToken ct);
}
