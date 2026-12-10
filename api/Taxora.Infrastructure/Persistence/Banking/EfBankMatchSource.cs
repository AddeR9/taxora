using Microsoft.EntityFrameworkCore;
using Taxora.Api.Accounting;
using Taxora.Api.Data;
using Taxora.Application.Banking;
using static Taxora.Api.Accounting.BankTransactionQueries;

namespace Taxora.Infrastructure.Persistence.Banking;

public sealed class EfBankMatchSource(TaxoraDb db)
{
    public async Task<BankMatchCandidates> ReadAsync(Guid org, DateOnly start, DateOnly end, CancellationToken ct)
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
        })):new Dictionary<Guid,BankMatchHint>();
        // Include existing settlements in ambiguity detection, then suppress their
        // suggestions. Never propose a second link as if it were a new payment.
        if (matchAvailable)
        {
            var ids = documents.Select(d => d.Id).ToArray();
            var settled = (await db.SettlementDocuments.AsNoTracking().Where(d =>
                d.OrganizationId == org && ids.Contains(d.DocumentId)).Select(d => d.DocumentId)
                .ToListAsync(ct)).ToHashSet();
            matches = matches.Where(m => m.Value.DocumentId is not Guid id || !settled.Contains(id))
                .ToDictionary(m => m.Key,m => m.Value);
        }
        return new(matches,documents.ToDictionary(d=>d.Id,d=>d.Revision),matchAvailable);
    }
}
