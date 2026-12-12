using Microsoft.EntityFrameworkCore;
using Taxora.Api.Accounting;
using Taxora.Api.Data;
using Taxora.Application.Payments;
using static Taxora.Api.Accounting.BankTransactionQueries;

namespace Taxora.Infrastructure.Persistence.Banking;

public sealed class EfManualBankPaymentSource(TaxoraDb db)
{
    public async Task<IReadOnlyList<ManualBankPaymentCandidate>> ReadAsync(Guid org,Guid bankId,int reviewVersion,
        DateOnly today,CancellationToken ct)
    {
        var bank=await OwnedTransactions(db,org).AsNoTracking().SingleOrDefaultAsync(t=>t.Id==bankId,ct);
        if(bank is null || bank.Amount>=0 || bank.BookingDate>today ||
            await db.BankDocumentLinks.AnyAsync(l=>l.TransactionId==bankId && l.ReleasedAt==null,ct) ||
            await db.BankSettlementSources.AnyAsync(s=>s.TransactionId==bankId,ct) ||
            await db.Payments.AnyAsync(p=>p.OrganizationId==org && p.EvidenceId==bankId,ct)) return [];
        var review=await db.BankTransactionReviews.AsNoTracking().Where(r=>r.TransactionId==bankId)
            .OrderByDescending(r=>r.Version).FirstOrDefaultAsync(ct);
        if(review is null || review.Version!=reviewVersion || review.Decision!="business" || review.BusinessAmount!=-bank.Amount) return [];
        var merchant=MerchantIdentityPolicy.MatchingKey(bank.Description);
        if(merchant.Length==0) return [];
        var rows=await (from a in db.PaymentAllocations.AsNoTracking()
            join s in db.ManualPaymentSources.AsNoTracking()
                on new {a.OrganizationId,a.PaymentId,a.DocumentId,a.DocumentRevision} equals new {s.OrganizationId,s.PaymentId,s.DocumentId,s.DocumentRevision}
            join p in db.Payments.AsNoTracking() on a.PaymentId equals p.Id
            join d in db.AccountingDocuments.AsNoTracking() on a.DocumentId equals d.Id
            where a.OrganizationId==org && p.OrganizationId==org && d.OrganizationId==org &&
                a.ReleasedAt==null && a.Direction==0 && p.Direction==0 && p.EvidenceId==p.Id &&
                a.Amount==p.Amount && p.Amount==-bank.Amount && p.PaymentDate<=today &&
                a.DocumentRevision==d.Revision && d.ExcludedAt==null && d.Currency=="SEK" &&
                d.Supplier!=null && d.GrossAmount>=a.Amount && d.Status=="needs_review" &&
                d.PostingJson==null && d.ReviewedAt==null && d.AnalysisState=="sorted" && d.PostingHintState=="done" &&
                !db.BankDocumentLinks.Any(l=>l.ReleasedAt==null && (l.SupplementalPaymentId==p.Id ||
                    (l.DocumentId==d.Id && l.SupplementalPaymentId==null))) &&
                !db.BankDocumentLinks.Any(l=>l.TransactionId==bankId && l.SupplementalPaymentId!=null &&
                    l.SupplementalPaymentId!=p.Id && db.PaymentAllocations.Any(x=>x.PaymentId==l.SupplementalPaymentId && x.ReleasedAt==null)) &&
                !db.AccountingEvents.Any(e=>e.OrganizationId==org && e.DocumentId==d.Id &&
                    db.PaymentAllocations.Any(x=>x.Id==e.AllocationId && x.ReleasedAt==null))
            select new {Document=d,Payment=p}).Take(501).ToListAsync(ct);
        if(rows.Count>500) return [];
        return rows.Where(x=>MerchantIdentityPolicy.MatchingKey(x.Document.Supplier!)==merchant &&
                DocumentAssessment.ReadHint(x.Document) is {IsTestDocument:false})
            .Select(x=>new ManualBankPaymentCandidate(x.Document.Id,x.Document.Revision,x.Payment.Id,x.Document.Supplier!,
                x.Payment.PaymentDate,x.Payment.Amount)).OrderBy(x=>x.PaymentDate).ThenBy(x=>x.PaymentId).ToArray();
    }
}
