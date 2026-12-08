namespace Taxora.Api.Data;

// V5 foundation: taxi operator (sole proprietor or AB), not driver/taximeter.
// An organisation is NOT legally verified merely because a Taxora user created it.
public sealed class Organization
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string DisplayName { get; set; } = "Åkeri – komplettera företagsuppgifter";
    // Selected UI source; changing it never revokes an existing provider session.
    public string? SelectedReportingCenterId { get; set; }
    // An organisation number may be a personal identifier for a sole trader.
    public string? OrganizationNumber { get; set; }
    public string? LegalForm { get; set; } // sole_proprietorship / limited_company / other
    public string ProfileStatus { get; set; } = "needs_details";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}
