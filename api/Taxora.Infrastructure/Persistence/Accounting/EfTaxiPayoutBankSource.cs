using System.Data;
using Microsoft.EntityFrameworkCore;
using Taxora.Api.Data;
using Taxora.Application.Accounting;

namespace Taxora.Infrastructure.Persistence.Accounting;

// Internal read-only bank adapter. Repeatable read keeps membership, rows,
// current reviews, existing claims and account mappings in one snapshot.
// An oversized result is rejected, never truncated into a unique match.
public sealed class EfTaxiPayoutBankSource(DbContextOptions<TaxoraDb> options) : ITaxiPayoutBankSource
{
    public async Task<TaxiPayoutBankResult> ReadAsync(TaxiPayoutBankRequest request, CancellationToken ct)
    {
        if (request.OrganizationId == Guid.Empty || request.ActorId == Guid.Empty ||
            request.Earliest == default || request.Latest < request.Earliest ||
            request.Latest.DayNumber - request.Earliest.DayNumber > FindTaxiPayouts.MaxWindowDays ||
            request.Amounts is not { Count: > 0 and <= FindTaxiPayouts.MaxCandidates } ||
            request.Amounts.Any(a => a <= 0m || !Taxora.Api.Accounting.ExpensePostingPolicy.IsValidMoney(a)))
            return new(TaxiPayoutReadError.InvalidRequest);

        await using var db = new TaxoraDb(options);
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        return await ReadWithinSnapshotAsync(db,request,ct);
    }

    internal static async Task<TaxiPayoutBankResult> ReadWithinSnapshotAsync(TaxoraDb db,TaxiPayoutBankRequest request,CancellationToken ct)
    {
        if(db.Database.CurrentTransaction is null) throw new InvalidOperationException("Taxi bank read requires a transaction.");
        var org = request.OrganizationId;
        if (!await db.OrganizationMembers.AsNoTracking().AnyAsync(m => m.OrganizationId == org &&
            m.UserId == request.ActorId && (m.Role == "owner" || m.Role == "admin" || m.Role == "viewer"), ct))
            return new(TaxiPayoutReadError.NotAuthorized);

        var amounts = request.Amounts.Distinct().ToArray();
        var rows = await (from t in db.BankImportTransactions.AsNoTracking()
            join b in db.BankImportBatches.AsNoTracking() on t.BatchId equals b.Id
            join a in db.BankImportAccounts.AsNoTracking() on b.AccountId equals a.Id
            where a.OrganizationId == org && t.Amount > 0m && amounts.Contains(t.Amount) &&
                t.BookingDate >= request.Earliest && t.BookingDate <= request.Latest
            orderby t.Id
            select new { Transaction = t, Account = a }).Take(FindTaxiPayouts.MaxRows + 1).ToListAsync(ct);
        if (rows.Count > FindTaxiPayouts.MaxRows) return new(TaxiPayoutReadError.IncompleteBankSnapshot);
        var ids = rows.Select(r => r.Transaction.Id).ToArray();
        var accounts = rows.Select(r => r.Account.Id).Distinct().ToArray();
        var claimed = await db.BankSettlementSources.AsNoTracking().Where(s => s.OrganizationId == org &&
            ids.Contains(s.TransactionId)).Select(s => s.TransactionId).ToListAsync(ct);
        var linked = await db.BankDocumentLinks.AsNoTracking().Where(l => ids.Contains(l.TransactionId) &&
            l.ReleasedAt == null).Select(l => l.TransactionId).ToListAsync(ct);
        var reviewed = await db.BankTransactionReviews.AsNoTracking().Where(r => ids.Contains(r.TransactionId))
            .Select(r => r.TransactionId).Distinct().ToListAsync(ct);
        var reserved = await db.TaxiPayoutReservations.AsNoTracking().Where(r=>r.OrganizationId==org &&
            r.ReleasedAt==null && ids.Contains(r.TransactionId)).Select(r=>r.TransactionId).ToListAsync(ct);
        var unavailable = claimed.Concat(linked).Concat(reviewed).Concat(reserved).ToHashSet();
        // Existing review semantics apply to expenses; any review of a
        // positive transaction is not silently overridden in this pilot.
        var mappings = await db.BankLedgerMappings.AsNoTracking().Where(m =>
            m.OrganizationId == org && accounts.Contains(m.BankAccountId))
            .ToDictionaryAsync(m => m.BankAccountId, m => m.LedgerAccount, ct);
        return new(TaxiPayoutReadError.None, Array.AsReadOnly(rows.Select(r =>
            new TaxiPayoutBankRow(org, r.Transaction.Id, r.Account.Id, r.Transaction.Amount,
                r.Transaction.BookingDate, r.Transaction.Description, !unavailable.Contains(r.Transaction.Id),
                r.Account.Kind == "business", mappings.GetValueOrDefault(r.Account.Id))).ToArray()));
    }
}
