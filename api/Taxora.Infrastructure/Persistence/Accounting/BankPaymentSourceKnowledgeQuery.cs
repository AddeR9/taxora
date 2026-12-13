using Microsoft.EntityFrameworkCore;
using Taxora.Api.Data;
using Taxora.Domain.Accounting;

namespace Taxora.Infrastructure.Persistence.Accounting;

// Internal batch projection inside the caller's authorized snapshot. Use only
// current persisted reconciliation links, never AI suggestions or merchant names.
internal static class BankPaymentSourceKnowledgeQuery
{
    internal static async Task<Dictionary<Guid,PaymentSourceKnowledge>> ReadAsync(TaxoraDb db,
        Guid org, IReadOnlyCollection<AccountingDocument> documents, DateTimeOffset now,CancellationToken ct)
    {
        var ids=documents.Select(d=>d.Id).ToArray();
        var legalForm=await db.Organizations.AsNoTracking().Where(o=>o.Id==org)
            .Select(o=>o.LegalForm).SingleOrDefaultAsync(ct);
        var links=await db.BankDocumentLinks.AsNoTracking().Where(l=>ids.Contains(l.DocumentId) &&
            l.ReleasedAt==null).ToListAsync(ct);
        var transactionIds=links.Select(l=>l.TransactionId).Distinct().ToArray();
        var bankRows=await (from t in db.BankImportTransactions.AsNoTracking()
            join b in db.BankImportBatches.AsNoTracking() on t.BatchId equals b.Id
            join a in db.BankImportAccounts.AsNoTracking() on b.AccountId equals a.Id
            where a.OrganizationId==org && transactionIds.Contains(t.Id)
            select new {Transaction=t,Account=a}).ToDictionaryAsync(x=>x.Transaction.Id,ct);
        var reviews=await db.BankTransactionReviews.AsNoTracking().Where(r=>transactionIds.Contains(r.TransactionId))
            .ToListAsync(ct);
        var latest=reviews.GroupBy(r=>r.TransactionId).ToDictionary(g=>g.Key,g=>g.OrderByDescending(r=>r.Version).First());
        var byDoc=links.ToLookup(l=>l.DocumentId);
        var allocations=await db.PaymentAllocations.AsNoTracking().Where(a=>a.OrganizationId==org &&
            ids.Contains(a.DocumentId) && a.ReleasedAt==null).ToListAsync(ct);
        var allocationByDoc=allocations.ToLookup(a=>a.DocumentId);
        var paymentIds=allocations.Select(a=>a.PaymentId).Distinct().ToArray();
        var payments=await db.Payments.AsNoTracking().Where(p=>p.OrganizationId==org && paymentIds.Contains(p.Id))
            .ToDictionaryAsync(p=>p.Id,ct);
        var allAllocations=await db.PaymentAllocations.AsNoTracking().Where(a=>a.OrganizationId==org &&
            paymentIds.Contains(a.PaymentId) && a.ReleasedAt==null).ToListAsync(ct);
        var byPayment=allAllocations.ToLookup(a=>a.PaymentId);
        var bankSources=await db.BankSettlementSources.AsNoTracking().Where(s=>s.OrganizationId==org &&
            paymentIds.Contains(s.PaymentId)).ToListAsync(ct);
        var sourceByPayment=bankSources.ToLookup(s=>s.PaymentId);
        var result=new Dictionary<Guid,PaymentSourceKnowledge>();
        foreach(var doc in documents)
        {
            var observations=new List<PaymentSourceObservation>();
            var active=allocationByDoc[doc.Id].ToArray();
            foreach(var l in byDoc[doc.Id])
            {
                bankRows.TryGetValue(l.TransactionId,out var row);
                latest.TryGetValue(l.TransactionId,out var review);
                var full=row is not null && review is not null && l.DocumentRevision==doc.Revision &&
                    l.ConfirmedAt<=now && review.ReviewedAt<=now && l.ReviewVersion==review.Version &&
                    doc.Currency=="SEK" && doc.GrossAmount is decimal gross && gross>0m &&
                    row.Transaction.Amount==-gross && review.Decision=="business" &&
                    review.BusinessAmount==gross && doc.ExcludedAt==null;
                // When a settlement exists, the link must identify that exact
                // single full payment. A historical legacy match alone is not
                // sufficient to establish payment source knowledge.
                var exact=false;
                if(full && active.Length==1 && payments.TryGetValue(active[0].PaymentId,out var p))
                {
                    var a=active[0];
                    var sources=sourceByPayment[p.Id].ToArray();
                    exact=a.DocumentRevision==doc.Revision && a.Direction==0 && p.Direction==0 &&
                        a.Amount==doc.GrossAmount && p.Amount==doc.GrossAmount &&
                        a.ConfirmedAt<=now && byPayment[p.Id].Count()==1 &&
                        ((l.SupplementalPaymentId==p.Id && p.EvidenceId==p.Id && sources.Length==0) ||
                         (l.SupplementalPaymentId==null && p.EvidenceId==l.TransactionId && sources.Length==1 &&
                          sources[0].LinkId==l.Id && sources[0].TransactionId==l.TransactionId &&
                          sources[0].ReviewVersion==l.ReviewVersion));
                }
                observations.Add(new(row?.Account.Id??Guid.Empty,l.Id,l.TransactionId,l.ReviewVersion,
                    row?.Account.Kind??"",full&&exact));
            }
            result[doc.Id]=PaymentSourceKnowledgePolicy.Assess(legalForm,observations);
        }
        return result;
    }
}
