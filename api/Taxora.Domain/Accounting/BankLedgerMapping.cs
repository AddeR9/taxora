namespace Taxora.Domain.Accounting;

// Explicit account configuration, not proof of settlement or posting authority.
// Initial pilot supports a narrow bank-account range only.
public sealed record BankLedgerMapping(Guid Id, Guid OrganizationId, Guid BankAccountId,
    string LedgerAccount, Guid AssignedBy, DateTimeOffset AssignedAt)
{
    public static bool IsSupportedAccount(string? account) =>
        account is { Length: 4 } && account.StartsWith("193",StringComparison.Ordinal) &&
        account[3] is >= '0' and <= '9';
}
