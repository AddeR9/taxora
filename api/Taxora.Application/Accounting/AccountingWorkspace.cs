using Taxora.Domain.Accounting;

namespace Taxora.Application.Accounting;

public enum AccountingWorkspaceError
{
    None, InvalidRequest, NotAuthorized, NotFound, AlreadyExists,
    StaleRevision, PeriodLocked, InvalidProposal, Conflict
}

public sealed record AccountingWorkspaceResult(AccountingWorkspaceError Error,
    Guid? Id = null, Guid? Revision = null);

public sealed record OpenFiscalYearRequest(Guid OrganizationId, Guid ActorId,
    Guid FiscalYearId, int Year, bool Confirmed);
public sealed record LockFiscalPeriodRequest(Guid OrganizationId, Guid ActorId,
    Guid FiscalYearId, int Month, Guid ExpectedRevision, Guid NewRevision, bool Confirmed);
public sealed record SavePostingProposalRequest(Guid OrganizationId, Guid ActorId,
    Guid EventId, Guid PostingId, Guid FiscalYearId, int Month, Guid ExpectedRevision,
    DateOnly AccountingDate, string RuleVersion, IReadOnlyList<PostingLine> Lines, bool Confirmed);

// All commands use a serializable transaction, owner scope and persisted evidence.
// These are internal working proposals, not statutory closing or ledger posting.
public interface IAccountingWorkspaceStore
{
    Task<AccountingWorkspaceResult> OpenYearAsync(OpenFiscalYearRequest request,
        CancellationToken ct);
    Task<AccountingWorkspaceResult> LockPeriodAsync(LockFiscalPeriodRequest request,
        DateTimeOffset now, CancellationToken ct);
    Task<AccountingWorkspaceResult> SaveProposalAsync(SavePostingProposalRequest request,
        DateTimeOffset now, CancellationToken ct);
}

public sealed class AccountingWorkspace(IAccountingWorkspaceStore store, TimeProvider clock)
{
    public Task<AccountingWorkspaceResult> OpenYearAsync(OpenFiscalYearRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        return ValidScope(request.OrganizationId, request.ActorId, request.Confirmed) &&
            request.FiscalYearId != Guid.Empty && request.Year is >= 1 and <= 9999
            ? store.OpenYearAsync(request, ct) : Invalid();
    }

    public Task<AccountingWorkspaceResult> LockPeriodAsync(LockFiscalPeriodRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        var now = clock.GetUtcNow();
        return ValidScope(request.OrganizationId, request.ActorId, request.Confirmed) &&
            request.FiscalYearId != Guid.Empty && request.Month is >= 1 and <= 12 &&
            request.ExpectedRevision != Guid.Empty && request.NewRevision != Guid.Empty &&
            request.NewRevision != request.ExpectedRevision && now != default
            ? store.LockPeriodAsync(request, now, ct) : Invalid();
    }

    public Task<AccountingWorkspaceResult> SaveProposalAsync(SavePostingProposalRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        var now = clock.GetUtcNow();
        if (!ValidScope(request.OrganizationId, request.ActorId, request.Confirmed) ||
            request.EventId == Guid.Empty || request.PostingId == Guid.Empty ||
            request.FiscalYearId == Guid.Empty || request.Month is < 1 or > 12 ||
            request.ExpectedRevision == Guid.Empty || request.AccountingDate == default ||
            request.Lines is null || request.Lines.Count is < 2 or > 1000 ||
            request.Lines.Any(x => x is null) || now == default)
            return Invalid();
        // Copy caller-owned collection before crossing the async boundary.
        return store.SaveProposalAsync(request with { Lines = request.Lines.ToArray() }, now, ct);
    }

    private static bool ValidScope(Guid organizationId, Guid actorId, bool confirmed) =>
        confirmed && organizationId != Guid.Empty && actorId != Guid.Empty;

    private static Task<AccountingWorkspaceResult> Invalid() =>
        Task.FromResult(new AccountingWorkspaceResult(AccountingWorkspaceError.InvalidRequest));
}
