using System.Data;
using Microsoft.EntityFrameworkCore;
using Taxora.Api.Data;
using Taxora.Application.Banking;
using static Taxora.Api.Accounting.BankTransactionQueries;

namespace Taxora.Api.Accounting;

// All counts are preliminary bank review facts, not journal balances.
public sealed class EfBankCostSource(TaxoraDb db) : IBankCostSource
{
    public async Task<BankCostFacts> ReadAsync(Guid organizationId, CancellationToken ct)
    {
        await using var tx=db.Database.CurrentTransaction is null
            ? await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead,ct) : null;
        var owned=from t in OwnedTransactions(db,organizationId).Where(t=>t.Amount<0)
            join b in db.BankImportBatches.AsNoTracking() on t.BatchId equals b.Id
            select new {Transaction=t,BankSource=b.WorkbookFormat=="skandia-v1"?"skandia":"unknown"};
        var months=await owned.GroupBy(t=>new {t.Transaction.BookingDate.Year,t.Transaction.BookingDate.Month,t.BankSource})
            .Select(g=>new {g.Key.Year,g.Key.Month,g.Key.BankSource,Count=g.Count()}).ToListAsync(ct);
        var latest=db.BankTransactionReviews.AsNoTracking().Where(r=>!db.BankTransactionReviews.Any(o=>o.TransactionId==r.TransactionId&&o.Version>r.Version));
        var totals=await (from t in owned join r in latest on t.Transaction.Id equals r.TransactionId
            where (r.Decision=="business"||r.Decision=="mixed") && r.BusinessAmount!=null
            group r by new {t.Transaction.BookingDate.Year,t.Transaction.BookingDate.Month,t.BankSource} into g
            select new {g.Key.Year,g.Key.Month,g.Key.BankSource,Count=g.Count(),Amount=g.Sum(r=>r.BusinessAmount??0m)}).ToListAsync(ct);
        var linked=await (from t in owned join r in latest on t.Transaction.Id equals r.TransactionId
            join l in db.BankDocumentLinks.AsNoTracking() on t.Transaction.Id equals l.TransactionId
            join d in db.AccountingDocuments.AsNoTracking() on l.DocumentId equals d.Id
            where l.ReleasedAt==null&&l.ReviewVersion==r.Version&&d.OrganizationId==organizationId&&d.ExcludedAt==null&&d.IncomeStatementJson==null&&(d.AnalysisState=="sorted"||d.AnalysisState=="manual"||d.AnalysisState=="review")&&d.Revision==l.DocumentRevision
                &&(r.Decision=="business"||r.Decision=="mixed")&&r.BusinessAmount!=null
            group r by new {t.Transaction.BookingDate.Year,t.Transaction.BookingDate.Month,t.BankSource} into g
            select new {g.Key.Year,g.Key.Month,g.Key.BankSource,Count=g.Count(),Amount=g.Sum(r=>r.BusinessAmount??0m)}).ToListAsync(ct);
        if(tx is not null)await tx.CommitAsync(ct);
        var confirmedBySource=totals.ToDictionary(x=>(x.Year,x.Month,x.BankSource));
        var linkedBySource=linked.ToDictionary(x=>(x.Year,x.Month,x.BankSource));
        var sources=months.Select(m=>{
            var c=confirmedBySource.GetValueOrDefault((m.Year,m.Month,m.BankSource));
            var l=linkedBySource.GetValueOrDefault((m.Year,m.Month,m.BankSource));
            return new BankSourceMonth(m.Year,m.Month,m.BankSource,m.Count,c?.Count??0,c?.Amount??0m,l?.Count??0,l?.Amount??0m);
        }).ToArray();
        var groups=sources.GroupBy(x=>(x.Year,x.Month)).ToArray();
        return new(groups.Select(g=>new BankMonthCount(g.Key.Year,g.Key.Month,g.Sum(x=>x.TransactionCount))).ToArray(),
            groups.Select(g=>new BankMonthAmount(g.Key.Year,g.Key.Month,g.Sum(x=>x.ConfirmedCount),g.Sum(x=>x.ConfirmedAmount))).ToArray(),
            groups.Select(g=>new BankMonthAmount(g.Key.Year,g.Key.Month,g.Sum(x=>x.LinkedCount),g.Sum(x=>x.LinkedAmount))).ToArray(),sources);
    }
}
