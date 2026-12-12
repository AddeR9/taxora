using System.Data;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Taxora.Api.Data;
using Taxora.Application.Banking;
using static Taxora.Api.Accounting.BankTransactionQueries;

namespace Taxora.Infrastructure.Persistence.Banking;

public sealed class EfBankReconciliationStore(TaxoraDb db, EfBankMatchSource candidates) : IBankReconciliationStore
{
    public async Task<BankLinkError> ConfirmAsync(Guid organizationId, Guid userId, DateOnly start,
        IReadOnlyList<BankLinkInput> links, Func<BankLinkEvidence, BankLinkError> validate, CancellationToken ct)
    {
        var end = start.AddMonths(1);
        var ids = links.Select(link => link.TransactionId).ToArray();
        var docIds = links.Select(link => link.DocumentId).ToArray();
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var pending = new List<BankDocumentLink>();
        try
        {
            var owned = await OwnedTransactions(db, organizationId)
                .Where(t => t.Amount < 0 && t.BookingDate >= start && t.BookingDate < end && ids.Contains(t.Id))
                .Select(t => t.Id).ToListAsync(ct);
            if (owned.Count != ids.Length) return BankLinkError.NotFound;
            var latest = await db.BankTransactionReviews.AsNoTracking().Where(r => ids.Contains(r.TransactionId))
                .Where(r => !db.BankTransactionReviews.Any(o => o.TransactionId == r.TransactionId && o.Version > r.Version))
                .ToDictionaryAsync(r => r.TransactionId, ct);
            if (await db.BankDocumentLinks.AnyAsync(l => l.ReleasedAt == null &&
                (ids.Contains(l.TransactionId) || docIds.Contains(l.DocumentId)), ct))
                return BankLinkError.LinkChanged;

            if (await db.SettlementDocuments.AnyAsync(d => d.OrganizationId == organizationId &&
                docIds.Contains(d.DocumentId), ct))
                return BankLinkError.LinkChanged;
            var matches = await candidates.ReadAsync(organizationId, start, end, ct);
            var reviews = latest.ToDictionary(pair => pair.Key, pair => new BankLinkReview(pair.Value.Version, pair.Value.Decision));
            var error = validate(new(reviews, matches));
            if (error != BankLinkError.None) return error;

            foreach (var link in links)
                pending.Add(new BankDocumentLink
                {
                    TransactionId = link.TransactionId,
                    DocumentId = link.DocumentId,
                    ReviewVersion = link.ReviewVersion,
                    DocumentRevision = link.DocumentRevision,
                    ConfirmedByUserId = userId
                });

            db.BankDocumentLinks.AddRange(pending);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return BankLinkError.None;
        }
        catch (DbUpdateException e) when (e.InnerException is PostgresException pg && Retryable(pg))
        {
            foreach (var link in pending) db.Entry(link).State = EntityState.Detached;
            return BankLinkError.LinkChanged;
        }
        catch (PostgresException e) when (Retryable(e))
        {
            foreach (var link in pending) db.Entry(link).State = EntityState.Detached;
            return BankLinkError.LinkChanged;
        }
    }

    public async Task<bool> ReleaseAsync(Guid organizationId, Guid userId, Guid linkId, CancellationToken ct)
    {
        var owned = OwnedTransactions(db, organizationId);
        var changed = await db.BankDocumentLinks.Where(l => l.Id == linkId && l.ReleasedAt == null &&
            owned.Any(t => t.Id == l.TransactionId) &&
            !db.BankSettlementSources.Any(s => s.LinkId == l.Id))
            .ExecuteUpdateAsync(set => set.SetProperty(l => l.ReleasedAt, (DateTimeOffset?)DateTimeOffset.UtcNow)
                .SetProperty(l => l.ReleasedByUserId, (Guid?)userId), ct);
        return changed == 1;
    }

    private static bool Retryable(PostgresException e) => e.SqlState is "23505" or "40001" or "40P01" ||
        (e.SqlState == "23514" && e.ConstraintName == "CK_BankDocumentLinks_ManualPaymentGuard");
}
