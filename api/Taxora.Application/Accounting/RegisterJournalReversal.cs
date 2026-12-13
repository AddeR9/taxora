namespace Taxora.Application.Accounting;

public enum JournalCorrectionError
{
    None, InvalidRequest, NotAuthorized, NotFound, AlreadyReversed,
    StaleRevision, PeriodLocked, UnsupportedCorrection, Conflict
}

public sealed record RegisterJournalReversalRequest(Guid OrganizationId, Guid ActorId,
    Guid OriginalEntryId, Guid ReversalId, Guid ExpectedPeriodRevision,
    DateOnly AccountingDate, string Reason, bool Confirmed);

public sealed record ReplaceJournalEntryRequest(RegisterJournalReversalRequest Correction,
    Guid ReplacementId, string ExpenseAccount, bool ConfirmedUnchangedPaymentAndVat);

public sealed record JournalCorrectionResult(JournalCorrectionError Error,
    Guid? ReversalId = null, long? ReversalNumber = null,
    Guid? ReplacementId = null, long? ReplacementNumber = null);

public interface IJournalCorrectionStore
{
    Task<JournalCorrectionResult> RegisterAsync(RegisterJournalReversalRequest request,
        ReplaceJournalEntryRequest? replacement, DateTimeOffset now, CancellationToken ct);
}

public sealed class RegisterJournalReversal(IJournalCorrectionStore store, TimeProvider clock)
{
    internal static bool Valid(RegisterJournalReversalRequest request, DateTimeOffset now) =>
        request.Confirmed && request.OrganizationId != Guid.Empty && request.ActorId != Guid.Empty &&
        request.OriginalEntryId != Guid.Empty && request.ReversalId != Guid.Empty &&
        request.ReversalId != request.OriginalEntryId && request.ExpectedPeriodRevision != Guid.Empty &&
        request.AccountingDate != default && now != default &&
        !string.IsNullOrWhiteSpace(request.Reason) && request.Reason.Length <= 500 &&
        request.Reason == request.Reason.Trim() && !request.Reason.Any(char.IsControl);

    internal static Task<JournalCorrectionResult> Invalid() =>
        Task.FromResult(new JournalCorrectionResult(JournalCorrectionError.InvalidRequest));

    public Task<JournalCorrectionResult> ExecuteAsync(RegisterJournalReversalRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        var now = clock.GetUtcNow();
        return Valid(request, now) ? store.RegisterAsync(request, null, now, ct) : Invalid();
    }
}

public sealed class ReplaceJournalEntry(IJournalCorrectionStore store, TimeProvider clock)
{
    public Task<JournalCorrectionResult> ExecuteAsync(ReplaceJournalEntryRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        var now = clock.GetUtcNow();
        return request.Correction is not null && RegisterJournalReversal.Valid(request.Correction, now) &&
            request.ConfirmedUnchangedPaymentAndVat && request.ReplacementId != Guid.Empty &&
            request.ReplacementId != request.Correction.OriginalEntryId &&
            request.ReplacementId != request.Correction.ReversalId &&
            Taxora.Api.Accounting.ExpensePostingPolicy.IsExpenseAccount(request.ExpenseAccount)
            ? store.RegisterAsync(request.Correction, request, now, ct) : RegisterJournalReversal.Invalid();
    }
}
