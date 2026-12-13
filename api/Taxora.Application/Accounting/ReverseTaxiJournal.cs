namespace Taxora.Application.Accounting;

// Internal withdrawal of an erroneous registration, not a payment/refund.
// The bank reservation stays consumed and the period requires reconciliation.
public sealed record ReverseTaxiJournalRequest(Guid OrganizationId, Guid ActorId, Guid ReservationId,
    Guid CollectionReversalId, Guid? FeeReversalId, Guid PayoutReversalId, Guid ExpectedPeriodRevision,
    DateOnly AccountingDate, string Reason, bool Confirmed);
public sealed record TaxiJournalReversalResult(JournalCorrectionError Error, IReadOnlyList<long>? RegistrationNumbers = null);
public interface ITaxiJournalReversalStore
{
    Task<TaxiJournalReversalResult> ReverseAsync(ReverseTaxiJournalRequest request,DateTimeOffset now,CancellationToken ct);
}
public sealed class ReverseTaxiJournal(ITaxiJournalReversalStore store,TimeProvider clock)
{
    public static bool Valid(ReverseTaxiJournalRequest r,DateTimeOffset now) =>
        r is not null && r.Confirmed && r.OrganizationId!=Guid.Empty && r.ActorId!=Guid.Empty &&
        r.ReservationId!=Guid.Empty && r.ExpectedPeriodRevision!=Guid.Empty && r.CollectionReversalId!=Guid.Empty &&
        r.PayoutReversalId!=Guid.Empty && r.PayoutReversalId!=r.CollectionReversalId &&
        (r.FeeReversalId is null || (r.FeeReversalId!=Guid.Empty && r.FeeReversalId!=r.CollectionReversalId &&
            r.FeeReversalId!=r.PayoutReversalId)) &&
        r.AccountingDate!=default && now!=default && !string.IsNullOrWhiteSpace(r.Reason) &&
        r.Reason.Length<=500 && r.Reason==r.Reason.Trim() && !r.Reason.Any(char.IsControl);
    public Task<TaxiJournalReversalResult> ExecuteAsync(ReverseTaxiJournalRequest request,CancellationToken ct)
    {
        var now=clock.GetUtcNow();
        return Valid(request,now)?store.ReverseAsync(request,now,ct):
            Task.FromResult(new TaxiJournalReversalResult(JournalCorrectionError.InvalidRequest));
    }
}
