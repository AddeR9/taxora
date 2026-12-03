using Microsoft.EntityFrameworkCore;
using Taxora.Api.Data;
using Taxora.Application.Banking;
using static Taxora.Api.Accounting.BankTransactionQueries;

namespace Taxora.Api.Accounting;

// Temporary EF adapter; query predicates and separate read semantics are unchanged.
internal sealed class EfBankCostSource(TaxoraDb db) : IBankCostSource
{
    public async Task<BankCostFacts> ReadAsync(Guid organizationId, CancellationToken ct)
    {
        var owned=OwnedTransactions(db,organizationId).Where(t=>t.Amount<0);
        var months=await owned.GroupBy(t=>new {t.BookingDate.Year,t.BookingDate.Month})
            .Select(g=>new BankMonthCount(g.Key.Year,g.Key.Month,g.Count())).ToListAsync(ct);
        var latest=db.BankTransactionReviews.AsNoTracking().Where(r=>!db.BankTransactionReviews.Any(o=>o.TransactionId==r.TransactionId&&o.Version>r.Version));
        var totals=await (from t in owned join r in latest on t.Id equals r.TransactionId
            where (r.Decision=="business"||r.Decision=="mixed") && r.BusinessAmount!=null
            group r by new {t.BookingDate.Year,t.BookingDate.Month} into g
            select new BankMonthAmount(g.Key.Year,g.Key.Month,g.Count(),g.Sum(r=>r.BusinessAmount??0m))).ToListAsync(ct);
        var linked=await (from t in owned join r in latest on t.Id equals r.TransactionId
            join l in db.BankDocumentLinks.AsNoTracking() on t.Id equals l.TransactionId
            join d in db.AccountingDocuments.AsNoTracking() on l.DocumentId equals d.Id
            where l.ReleasedAt==null&&l.ReviewVersion==r.Version&&d.OrganizationId==organizationId&&d.ExcludedAt==null&&d.IncomeStatementJson==null&&(d.AnalysisState=="sorted"||d.AnalysisState=="manual"||d.AnalysisState=="review")&&d.Revision==l.DocumentRevision
                &&(r.Decision=="business"||r.Decision=="mixed")&&r.BusinessAmount!=null
            group r by new {t.BookingDate.Year,t.BookingDate.Month} into g
            select new BankMonthAmount(g.Key.Year,g.Key.Month,g.Count(),g.Sum(r=>r.BusinessAmount??0m))).ToListAsync(ct);
        return new(months, totals, linked);
    }
}
