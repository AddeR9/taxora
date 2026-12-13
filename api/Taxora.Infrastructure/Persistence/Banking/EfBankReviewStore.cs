using Microsoft.EntityFrameworkCore;
using Npgsql;
using Taxora.Api.Data;
using Taxora.Application.Banking;
using static Taxora.Api.Accounting.BankTransactionQueries;

namespace Taxora.Infrastructure.Persistence.Banking;

public sealed class EfBankReviewStore(TaxoraDb db) : IBankReviewStore
{
    public async Task<IReadOnlyList<BankReviewFact>?> ReadAsync(Guid organizationId, BankReviewScope scope,
        IReadOnlyList<Guid> transactionIds, CancellationToken ct)
    {
        var ids = transactionIds.ToArray();
        var query = OwnedTransactions(db, organizationId).Where(t => ids.Contains(t.Id));

        switch (scope)
        {
            case BankReviewScope.Batch batch:
                if (!await (from b in db.BankImportBatches
                    join a in db.BankImportAccounts on b.AccountId equals a.Id
                    where b.Id == batch.Id && a.OrganizationId == organizationId
                    select b.Id).AnyAsync(ct))
                    return null;
                query = query.Where(t => t.BatchId == batch.Id);
                break;
            case BankReviewScope.Month month:
                var end = month.Start.AddMonths(1);
                query = query.Where(t => t.Amount < 0 && t.BookingDate >= month.Start && t.BookingDate < end);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(scope));
        }

        var rows = await query.Select(t => new { t.Id, t.Amount }).ToListAsync(ct);
        if (rows.Count != ids.Length)
            return null;

        var versions = await db.BankTransactionReviews.AsNoTracking().Where(r => ids.Contains(r.TransactionId))
            .GroupBy(r => r.TransactionId)
            .Select(g => new { Id = g.Key, Version = g.Max(r => r.Version) })
            .ToDictionaryAsync(r => r.Id, r => r.Version, ct);
        return rows.Select(t => new BankReviewFact(t.Id, t.Amount, versions.GetValueOrDefault(t.Id))).ToArray();
    }

    public async Task<bool> AppendAsync(Guid userId, IReadOnlyList<BankReviewDecision> decisions, CancellationToken ct)
    {
        var reviews = decisions.Select(row => new BankTransactionReview
        {
            TransactionId = row.TransactionId,
            Version = row.Version,
            Decision = row.Decision,
            Category = row.Category,
            BusinessAmount = row.BusinessAmount,
            ReviewedByUserId = userId
        }).ToArray();
        db.BankTransactionReviews.AddRange(reviews);

        // A single SaveChanges transaction and unique transaction/version index preserve atomicity.
        try
        {
            await db.SaveChangesAsync(ct);
            return true;
        }
        catch (DbUpdateException e) when (e.InnerException is PostgresException pg &&
            (pg.SqlState is "23505" or "40001" or "40P01" ||
                (pg.SqlState == "23514" && pg.ConstraintName is "CK_BankReview_SupplementalPaymentGuard" or "CK_TaxiPayoutReservation_BankGuard")))
        {
            foreach (var review in reviews)
                db.Entry(review).State = EntityState.Detached;
            return false;
        }
    }
}
