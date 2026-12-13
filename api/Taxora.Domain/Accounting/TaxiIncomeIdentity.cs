namespace Taxora.Domain.Accounting;

// Stable external identities, independent of file hash, period and revision.
// Trusted adapters must establish real provider account and event identifiers.
// Never fabricate a key from amount/date or a monthly aggregate.
public sealed record TaxiIncomeIdentityKey(TaxiIncomeProvider Provider, string ProviderAccountKey,
    TaxiIncomeEventKind Kind, string ExternalEventKey)
{
    public bool IsValid => Enum.IsDefined(Provider) && Enum.IsDefined(Kind) &&
        ValidKey(ProviderAccountKey) && ValidKey(ExternalEventKey);
    private static bool ValidKey(string? value) => value is { Length: > 0 and <= 200 } &&
        value.All(c => c is >= '!' and <= '~');
}

public sealed record TaxiIncomeIdentity(Guid Id, TaxiIncomeReportOrigin Origin,
    TaxiIncomeIdentityKey Key, Guid EvidenceId)
{
    public bool IsValid => Id != Guid.Empty && EvidenceId != Guid.Empty &&
        Origin is not null && Origin.OrganizationId != Guid.Empty &&
        Origin.ReportId != Guid.Empty && Origin.SourceRevision != Guid.Empty &&
        Key is not null && Key.IsValid;
}
