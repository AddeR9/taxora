namespace Taxora.Application.Accounting;

public enum AccountingJournalError { None, InvalidRequest, NotAuthorized, InconsistentJournal }
public enum JournalEntryKind { Original = 0, Reversal = 1, Replacement = 2 }

// Registration number is the stable keyset cursor within the organization/year.
// Month null reads the entire fiscal year in registration order, not date order.
public sealed record GetAccountingJournalRequest(Guid OrganizationId, Guid ActorId,
    int FiscalYear, int? Month = null, long AfterRegistrationNumber = 0, int PageSize = 50);

public sealed record AccountingJournalLine(int LineNumber, string Account, decimal Debit, decimal Credit);

public sealed record AccountingJournalEntry(Guid Id, Guid FiscalYearId, int FiscalYear, int Month,
    long RegistrationNumber, JournalEntryKind Kind, DateOnly AccountingDate, DateOnly EconomicDate,
    string Description, string? CorrectionReason, string RuleVersion,
    Guid DocumentId, Guid DocumentRevision, Guid RegisteredBy, DateTimeOffset RegisteredAt,
    Guid? OriginalEntryId, long? OriginalRegistrationNumber, Guid? ReversalId, Guid? ReplacementId,
    decimal TotalDebit, decimal TotalCredit, IReadOnlyList<AccountingJournalLine> Lines);

public sealed record AccountingJournalPage(IReadOnlyList<AccountingJournalEntry> Entries,
    long? NextAfterRegistrationNumber);

public sealed record AccountingJournalResult(AccountingJournalError Error, AccountingJournalPage? Page = null);

public interface IAccountingJournalReader
{
    Task<AccountingJournalResult> ReadAsync(GetAccountingJournalRequest request, CancellationToken ct);
}

// Read-only use case. Actor and organization must be resolved from authenticated
// server context when an HTTP endpoint is added; no agency grant is implied.
public sealed class GetAccountingJournal(IAccountingJournalReader reader)
{
    public Task<AccountingJournalResult> ExecuteAsync(GetAccountingJournalRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.OrganizationId == Guid.Empty || request.ActorId == Guid.Empty ||
            request.FiscalYear is < 1 or > 9999 || request.Month is < 1 or > 12 ||
            request.AfterRegistrationNumber < 0 || request.PageSize is < 1 or > 200)
            return Task.FromResult(new AccountingJournalResult(AccountingJournalError.InvalidRequest));
        return reader.ReadAsync(request, ct);
    }
}
