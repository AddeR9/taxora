namespace Taxora.Api.Data;

/// <summary>
/// A durable, truthful record of ONE scheduled/user-triggered report collection attempt.
/// Workers—not the browser—set these states. The record is not itself proof
/// that the Åkarnet account has authenticated or that a report is valid.
/// </summary>
public sealed class SyncRun
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid OrganizationId { get; set; }
    public string Provider { get; set; } = "akarnet";
    public DateOnly Period { get; set; }
    // first_connection, reauthentication, scheduled, automatic_retry
    public string Trigger { get; set; } = "scheduled";
    // queued, awaiting_login, fetching, validating, completed, completed_empty, failed
    public string State { get; set; } = "queued";
    // Stable error code only, not credentials, personal data or exception details
    public string? FailureCode { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? FinishedAt { get; set; }
}
