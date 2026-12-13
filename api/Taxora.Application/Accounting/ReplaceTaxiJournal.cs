namespace Taxora.Application.Accounting;

// Internal account-only correction. No new amounts or bank account can be
// supplied. The caller must establish the account mapping and unchanged facts.
public sealed record ReplaceTaxiJournalRequest(Guid OrganizationId, Guid ActorId, Guid ReservationId,
    Guid CollectionReplacementId, Guid? FeeReplacementId, Guid PayoutReplacementId,
    Guid ExpectedPeriodRevision, DateOnly AccountingDate, string SalesAccount, string? FeeAccount,
    bool ConfirmedAccountsAndUnchangedFacts);
public interface ITaxiJournalReplacementStore
{
    Task<TaxiJournalReversalResult> ReplaceAsync(ReplaceTaxiJournalRequest request,DateTimeOffset now,CancellationToken ct);
}
public sealed class ReplaceTaxiJournal(ITaxiJournalReplacementStore store,TimeProvider clock)
{
    private static bool Account(string? code,string prefixes) => code is {Length:4} &&
        prefixes.Contains(code[0]) && code.All(c=>c is >= '0' and <= '9');
    public static bool Valid(ReplaceTaxiJournalRequest r,DateTimeOffset now) =>
        r is not null && r.ConfirmedAccountsAndUnchangedFacts && r.OrganizationId!=Guid.Empty &&
        r.ActorId!=Guid.Empty && r.ReservationId!=Guid.Empty && r.ExpectedPeriodRevision!=Guid.Empty &&
        r.CollectionReplacementId!=Guid.Empty && r.PayoutReplacementId!=Guid.Empty &&
        r.CollectionReplacementId!=r.PayoutReplacementId && Account(r.SalesAccount,"3") &&
        ((r.FeeReplacementId is null && r.FeeAccount is null) ||
        (r.FeeReplacementId is Guid f && f!=Guid.Empty && f!=r.CollectionReplacementId &&
            f!=r.PayoutReplacementId && Account(r.FeeAccount,"4567"))) &&
        r.AccountingDate!=default && now!=default;
    public Task<TaxiJournalReversalResult> ExecuteAsync(ReplaceTaxiJournalRequest request,CancellationToken ct)
    {
        var now=clock.GetUtcNow();
        return Valid(request,now)?store.ReplaceAsync(request,now,ct):
            Task.FromResult(new TaxiJournalReversalResult(JournalCorrectionError.InvalidRequest));
    }
}
