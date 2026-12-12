using Taxora.Api.Accounting;

namespace Taxora.Application.Banking;

public sealed record BankLinkInput(Guid TransactionId, int ReviewVersion, Guid DocumentId, Guid DocumentRevision);
public sealed record BankLinkReview(int Version, string Decision);
public sealed record BankMatchCandidates(IReadOnlyDictionary<Guid, BankMatchHint> Matches,
    IReadOnlyDictionary<Guid, Guid> Revisions, bool Available)
{
    // Keyed by bank transaction ID, not document ID: a document can have multiple payments.
    public IReadOnlyDictionary<Guid, Guid> SupplementalPayments { get; init; } = new Dictionary<Guid, Guid>();
    public IReadOnlyDictionary<Guid, DateOnly> SupplementalPaymentDates { get; init; } = new Dictionary<Guid, DateOnly>();
}
public sealed record BankLinkEvidence(IReadOnlyDictionary<Guid, BankLinkReview> Reviews, BankMatchCandidates Candidates);
public enum BankLinkError { None, InvalidRequest, NotFound, LinkChanged, IndividualReviewRequired }
public sealed record BankLinkResult(BankLinkError Error, int Count = 0);

public interface IBankReconciliationStore
{
    // Scope/reservation reads, validation and append must run inside one serializable transaction.
    // The callback is a pure application decision; it must not perform I/O.
    Task<BankLinkError> ConfirmAsync(Guid organizationId, Guid userId, DateOnly start,
        IReadOnlyList<BankLinkInput> links, Func<BankLinkEvidence, BankLinkError> validate, CancellationToken ct);
    Task<bool> ReleaseAsync(Guid organizationId, Guid userId, Guid linkId, CancellationToken ct);
}

public sealed class ConfirmBankDocumentLinks(IBankReconciliationStore store)
{
    public async Task<BankLinkResult> ExecuteAsync(Guid organizationId, Guid userId, DateOnly start,
        bool confirmed, IReadOnlyList<BankLinkInput>? links, CancellationToken ct)
    {
        if (!confirmed || links is null || links.Count == 0 || links.Count > 5000 ||
            links.Any(link => link is null) ||
            links.Select(link => link.TransactionId).Distinct().Count() != links.Count ||
            links.Select(link => link.DocumentId).Distinct().Count() != links.Count)
            return new(BankLinkError.InvalidRequest);

        var error = await store.ConfirmAsync(organizationId, userId, start, links,
            evidence => Validate(links, evidence), ct);
        return new(error, error == BankLinkError.None ? links.Count : 0);
    }

    private static BankLinkError Validate(IReadOnlyList<BankLinkInput> links, BankLinkEvidence evidence)
    {
        var candidates = evidence.Candidates;
        if (!candidates.Available) return BankLinkError.LinkChanged;
        foreach (var link in links)
        {
            if (!evidence.Reviews.TryGetValue(link.TransactionId, out var review) ||
                review.Version != link.ReviewVersion || review.Decision is not ("business" or "mixed") ||
                !candidates.Matches.TryGetValue(link.TransactionId, out var hint) ||
                hint.State != "suggested" || hint.DocumentId != link.DocumentId ||
                !candidates.Revisions.TryGetValue(link.DocumentId, out var revision) || revision != link.DocumentRevision)
                return BankLinkError.LinkChanged;
            if (hint.MatchBasis is not null && links.Count != 1)
                return BankLinkError.IndividualReviewRequired;
        }
        return BankLinkError.None;
    }
}

public sealed class ReleaseBankDocumentLink(IBankReconciliationStore store)
{
    public async Task<BankLinkResult> ExecuteAsync(Guid organizationId, Guid userId, Guid linkId,
        bool confirmed, CancellationToken ct)
    {
        if (!confirmed) return new(BankLinkError.InvalidRequest);
        return await store.ReleaseAsync(organizationId, userId, linkId, ct)
            ? new(BankLinkError.None, 1)
            : new(BankLinkError.NotFound);
    }
}
