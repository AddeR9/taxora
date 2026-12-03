namespace Taxora.Api.Data;

public sealed class EmailLoginCode
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public required string NormalizedEmail { get; set; }
    public required string CodeHash { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset ExpiresAt { get; set; }
    public bool Consumed { get; set; }
    public int FailedAttempts { get; set; }
}
