namespace Taxora.Api.Data;

// Owner-confirmed identity only. Not a liability balance, vehicle, payment or journal.
public sealed class BusinessLoan
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid OrganizationId { get; set; }
    public required string Label { get; set; }
    public required string NormalizedLabel { get; set; }
    public required string Lender { get; set; }
    public string? ReferenceSuffix { get; set; }
    public Guid? VehicleId { get; set; }
    public Guid Revision { get; set; } = Guid.NewGuid();
    public Guid CreatedByUserId { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? ArchivedAt { get; set; }
}
