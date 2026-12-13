namespace Taxora.Application.Accounting;

public enum JournalRegistrationError
{
    None, InvalidRequest, NotAuthorized, NotFound, AlreadyRegistered,
    StaleRevision, PeriodLocked, UnsupportedEvidence, Conflict
}

public sealed record RegisterJournalEntryRequest(Guid OrganizationId, Guid ActorId,
    Guid PostingId, Guid EventId, Guid DocumentRevision, Guid ExpectedPeriodRevision,
    Guid JournalEntryId, string Description, string PaymentAccount, decimal DeductibleVat,
    bool Confirmed, bool ConfirmedCashMethod, bool ConfirmedOrdinaryDomesticExpense,
    bool ConfirmedNoPriorRecognition);

public sealed record JournalRegistrationResult(JournalRegistrationError Error,
    Guid? Id = null, long? RegistrationNumber = null);

public interface IJournalRegistrationStore
{
    // Revalidate authoritative evidence, allocate number and commit lines/header
    // in the same transaction. No success before commit.
    Task<JournalRegistrationResult> RegisterAsync(RegisterJournalEntryRequest request,
        DateTimeOffset now, CancellationToken ct);
}

// Internal use case; deliberately not wired to HTTP or monthly confirmation yet.
public sealed class RegisterJournalEntry(IJournalRegistrationStore store, TimeProvider clock)
{
    public Task<JournalRegistrationResult> ExecuteAsync(RegisterJournalEntryRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        var now = clock.GetUtcNow();
        if (!IsValid(request, now))
            return Task.FromResult(new JournalRegistrationResult(JournalRegistrationError.InvalidRequest));

        return store.RegisterAsync(request, now, ct);
    }
    internal static bool IsValid(RegisterJournalEntryRequest request, DateTimeOffset now) =>
        !(!request.Confirmed || !request.ConfirmedCashMethod ||
            !request.ConfirmedOrdinaryDomesticExpense || !request.ConfirmedNoPriorRecognition ||
            request.OrganizationId == Guid.Empty || request.ActorId == Guid.Empty ||
            request.PostingId == Guid.Empty || request.EventId == Guid.Empty ||
            request.DocumentRevision == Guid.Empty || request.ExpectedPeriodRevision == Guid.Empty ||
            request.JournalEntryId == Guid.Empty || now == default ||
            string.IsNullOrWhiteSpace(request.Description) || request.Description.Length > 500 ||
            request.Description != request.Description.Trim() || request.Description.Any(char.IsControl) ||
            request.PaymentAccount is not ("1930" or "1910" or "2018") ||
            request.DeductibleVat < 0m || request.DeductibleVat > 9999999999999999.99m ||
            decimal.Round(request.DeductibleVat, 2) != request.DeductibleVat);
}
