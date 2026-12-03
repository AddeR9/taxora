namespace Taxora.Api.Data;

public sealed class AgencyNotice
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid UserId { get; set; }
    public Guid LinkId { get; set; }
    public Guid SourceId { get; set; }
    public required string Kind { get; set; }
    public required string GroupKey { get; set; }
    public DateOnly? Period { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset ObservedAt { get; set; }
    public DateTimeOffset? ReadAt { get; set; }
    public DateTimeOffset? PushHandledAt { get; set; }
}
