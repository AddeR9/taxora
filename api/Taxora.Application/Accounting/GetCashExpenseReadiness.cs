using Taxora.Domain.Accounting;

namespace Taxora.Application.Accounting;

public enum CashExpenseReadinessError { None, InvalidRequest, NotAuthorized }

// EvidenceComplete is deliberately NOT permission to post. Verified treatment,
// legacy recognition boundaries and authorization of definitive booking remain separate.
public enum CashExpenseReadinessState
{
    NotFound, Excluded, Processing, OutsidePilot, NeedsEvidence, AwaitingPayment,
    SystemReview, EvidenceComplete, Booked, Reversed
}

public enum CashExpenseReadinessReason
{
    None, MissingOrInaccessibleDocument, ExcludedDocument, AnalysisPending, NonOrdinaryDocument,
    MissingDocumentFacts, AnalysisOrClassificationUnresolved, LegacyRecognition,
    UnsupportedDocumentTreatment, NoConfirmedPayment, MultipleAllocations, SettlementMismatch,
    BankLinkedPayment, UnsupportedPaymentSource, ExistingAccountingEvent,
    MissingFiscalPeriod, LockedFiscalPeriod, AccountingTreatmentNotEstablished,
    DefinitiveEntry, DefinitiveReversal
}

public sealed record GetCashExpenseReadinessRequest(Guid OrganizationId, Guid ActorId,
    IReadOnlyList<Guid> DocumentIds);

public sealed record CashExpenseReadinessItem(Guid DocumentId, Guid? DocumentRevision,
    CashExpenseReadinessState State, CashExpenseReadinessReason Reason,
    DateOnly? PaymentDate = null, decimal? Gross = null, decimal? StatedVat = null,
    string? ExpenseAccountHint = null, Guid? AllocationId = null, Guid? PaymentId = null,
    Guid? FiscalYearId = null, Guid? PeriodRevision = null, Guid? JournalEntryId = null,
    long? RegistrationNumber = null, Guid? ReversalId = null, Guid? ReplacementId = null,
    CashExpenseTreatmentAssessment? Treatment = null,
    PaymentAccountSuggestion? PaymentAccount = null,
    TaxiVatAssessment? VatAssessment = null);

public sealed record CashExpenseReadinessResult(CashExpenseReadinessError Error,
    IReadOnlyList<CashExpenseReadinessItem>? Items = null);

public interface ICashExpenseReadinessReader
{
    Task<CashExpenseReadinessResult> ReadAsync(GetCashExpenseReadinessRequest request,
        DateTimeOffset now, CancellationToken ct);
}

// One bounded batch of the current workspace's documents; no write, no new
// confirmations, no automatic classification of an unconfirmed payment.
public sealed class GetCashExpenseReadiness(ICashExpenseReadinessReader reader, TimeProvider clock)
{
    public Task<CashExpenseReadinessResult> ExecuteAsync(GetCashExpenseReadinessRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        var now = clock.GetUtcNow();
        if (request.OrganizationId == Guid.Empty || request.ActorId == Guid.Empty ||
            request.DocumentIds is null || request.DocumentIds.Count is < 1 or > 200 ||
            request.DocumentIds.Any(id => id == Guid.Empty) ||
            request.DocumentIds.Distinct().Count() != request.DocumentIds.Count || now == default)
            return Task.FromResult(new CashExpenseReadinessResult(CashExpenseReadinessError.InvalidRequest));
        return reader.ReadAsync(request with { DocumentIds = Array.AsReadOnly(request.DocumentIds.ToArray()) }, now, ct);
    }
}
