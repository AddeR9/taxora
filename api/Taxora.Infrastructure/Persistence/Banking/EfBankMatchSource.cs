using Microsoft.EntityFrameworkCore;
using Taxora.Api.Accounting;
using Taxora.Api.Data;
using Taxora.Application.Banking;
using Taxora.Infrastructure.Persistence.Payments;
using static Taxora.Api.Accounting.BankTransactionQueries;

namespace Taxora.Infrastructure.Persistence.Banking;

public sealed class EfBankMatchSource(TaxoraDb db)
{
    public async Task<BankMatchCandidates> ReadAsync(Guid org, DateOnly start, DateOnly end, CancellationToken ct, bool includeManualPayments = false)
    {
        var window=BankDocumentMatching.SearchWindow(start,end);
        var documents=await db.AccountingDocuments.AsNoTracking().Where(d=>d.OrganizationId==org&&d.ExcludedAt==null&&
            (d.Kind=="receipt"||d.Kind=="invoice")&&d.IncomeStatementJson==null&& (d.AnalysisState=="sorted"||d.AnalysisState=="manual"||d.AnalysisState=="review")&&d.Currency=="SEK"&&
            ((d.DocumentDate!=null&&d.DocumentDate>=window.DocumentStart&&d.DocumentDate<window.DocumentEnd)||
             (d.Kind=="invoice"&&d.Period!=null&&d.Period>=window.DocumentStart&&d.Period<window.DocumentEnd))&&d.Supplier!=null&&d.GrossAmount>0)
            .Take(5001).ToListAsync(ct);
        var payments=await OwnedTransactions(db,org).Where(t=>t.Amount<0&&t.BookingDate>=window.PaymentStart&&t.BookingDate<window.PaymentEnd)
            .Select(t=>new BankMatchPayment(t.Id,t.BookingDate,t.Description,t.Amount)).Take(10001).ToListAsync(ct);
        // Never use a truncated candidate set to claim a unique match.
        var matchAvailable=documents.Count<=5000&&payments.Count<=10000;
        var today=DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeBySystemTimeZoneId(DateTimeOffset.UtcNow,"Europe/Stockholm").DateTime);
        var manual = new List<RecordedPaymentCandidate>();
        if (matchAvailable && includeManualPayments)
        {
            var ids = documents.Select(d => d.Id).ToArray();
            var active = await (from a in db.PaymentAllocations.AsNoTracking()
                join s in db.ManualPaymentSources.AsNoTracking()
                    on new { a.OrganizationId, a.PaymentId, a.DocumentId, a.DocumentRevision }
                    equals new { s.OrganizationId, s.PaymentId, s.DocumentId, s.DocumentRevision }
                join p in db.Payments.AsNoTracking() on a.PaymentId equals p.Id
                where a.OrganizationId == org && p.OrganizationId == org && ids.Contains(a.DocumentId) &&
                    a.ReleasedAt == null && a.Direction == 0 && p.Direction == 0 &&
                    p.EvidenceId == p.Id && a.Amount == p.Amount &&
                    !db.AccountingEvents.Any(e => e.OrganizationId == org && e.DocumentId == a.DocumentId &&
                        db.PaymentAllocations.Any(x=>x.OrganizationId==org && x.Id==e.AllocationId && x.ReleasedAt==null)) &&
                    !db.BankDocumentLinks.Any(l => l.DocumentId == a.DocumentId && l.SupplementalPaymentId == null &&
                        (l.ReleasedAt==null || !db.BankDocumentLinks.Any(s=>s.DocumentId==l.DocumentId &&
                            s.TransactionId==l.TransactionId && s.DocumentRevision==l.DocumentRevision &&
                            s.ReviewVersion==l.ReviewVersion && s.SupplementalPaymentId!=null && s.ConfirmedAt>=l.ReleasedAt)))
                select new { a.DocumentId, a.DocumentRevision, a.PaymentId, p.PaymentDate, a.Amount })
                .Take(5001).ToListAsync(ct);
            if (active.Count > 5000) return new(new Dictionary<Guid,BankMatchHint>(),new Dictionary<Guid,Guid>(),false);
            var byId = documents.ToDictionary(d => d.Id);
            foreach (var a in active)
            {
                var d = byId[a.DocumentId];
                if (d.Revision == a.DocumentRevision && a.Amount>0m && d.GrossAmount >= a.Amount &&
                    d.Status == "needs_review" && d.PostingJson == null && d.ReviewedAt == null &&
                    d.AnalysisState == "sorted" && d.PostingHintState == "done" &&
                    DocumentAssessment.ReadHint(d) is { IsTestDocument: false } && a.PaymentDate <= today)
                    manual.Add(new(a.PaymentId,d.Id,d.Supplier!,a.PaymentDate,a.Amount));
            }
        }
        var matches=matchAvailable?BankDocumentMatching.Find(payments,documents.Select(d=>
        {
            // Only a current invoice-date proposal may extend the date window.
            // Failed or pending hint analysis must not supply a due-date anchor.
            var due=d.PostingHintState=="done"?DocumentAssessment.DescribeDates(d).DueDate:null;
            var hint=DocumentAssessment.ReadHint(d);
            // Do not match explicitly marked test originals.
            return new BankMatchDocument(d.Id,d.DocumentDate,d.Supplier!,hint?.IsTestDocument==true?0m:d.GrossAmount!.Value,due,
                d.Kind=="invoice"&&d.PostingHintState is (null or "done")?d.Period:null,
                DocumentAssessment.ProposePayment(d,today)?.ProposedPaymentDate);
        })).ToDictionary(x=>x.Key,x=>x.Value):new Dictionary<Guid,BankMatchHint>();
        var supplemental = new Dictionary<Guid,RecordedPaymentMatch>();
        // Include existing settlements in ambiguity detection, then suppress their
        // legacy suggestions. Match recorded allocations by payment identity.
        if (matchAvailable)
        {
            var ids = documents.Select(d => d.Id).ToArray();
            var settled = (await db.SettlementDocuments.AsNoTracking().Where(d =>
                d.OrganizationId == org && ids.Contains(d.DocumentId)).Select(d => d.DocumentId)
                .ToListAsync(ct)).ToHashSet();
            var legacy = matches;
            matches = legacy.Where(m=>m.Value.DocumentId is not Guid id || !settled.Contains(id))
                .ToDictionary(m=>m.Key,m=>m.Value);
            foreach(var (bankId,match) in RecordedPaymentMatching.Find(payments,manual))
            {
                if(match is null || (legacy.TryGetValue(bankId,out var prior) &&
                    (prior.State!="suggested" || prior.DocumentId!=match.DocumentId)))
                {
                    matches[bankId]=new("ambiguous");
                    continue;
                }
                matches[bankId]=new("suggested",match.DocumentId,"manual_payment");
                supplemental.Add(bankId,match);
            }
        }
        return new(matches,documents.ToDictionary(d=>d.Id,d=>d.Revision),matchAvailable)
        {
            SupplementalPayments = supplemental.ToDictionary(p=>p.Key,p=>p.Value.PaymentId),
            SupplementalPaymentDates = supplemental.ToDictionary(p=>p.Key,p=>p.Value.PaymentDate)
        };
    }
}
