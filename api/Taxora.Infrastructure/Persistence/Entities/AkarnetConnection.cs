namespace Taxora.Api.Data;

// En Taxora-inloggning => en koppling. Extern identifierare får bara skrivas av serverns
// betrodda Åkarnet-connector efter verifierad inloggning (aldrig från React eller POST-body).
public sealed class AkarnetConnection
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid UserId { get; set; }
    // V5 transitional owner. Legacy UserId remains until all APIs use organization authorization.
    public Guid? OrganizationId { get; set; }
    public string? ExternalAccountKey { get; set; }
    public string Status { get; set; } = "pending_auth";
    // Referens till krypterad server-side lagring; aldrig cookies i databasen som klartext.
    public string? SessionSecretReference { get; set; }
    public long SessionVersion { get; set; } = 0;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? LastAuthenticatedAt { get; set; }
    public DateTimeOffset? LastExportedAt { get; set; }
}
