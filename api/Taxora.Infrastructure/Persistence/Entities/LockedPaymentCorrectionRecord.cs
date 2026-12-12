namespace Taxora.Api.Data;

// Append-only intention. Null replacement fields mean undo is requested.
public sealed class LockedPaymentCorrectionRecord
{
    public Guid Id { get; set; }
    public Guid OrganizationId { get; set; }
    public Guid EventId { get; set; }
    public Guid RequestedBy { get; set; }
    public DateTimeOffset RequestedAt { get; set; }
    public DateOnly? ReplacementPaymentDate { get; set; }
    public decimal? ReplacementAmount { get; set; }
    public Guid? WithdrawnBy { get; set; }
    public DateTimeOffset? WithdrawnAt { get; set; }
}
