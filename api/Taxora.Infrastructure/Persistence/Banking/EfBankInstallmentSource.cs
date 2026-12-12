using Microsoft.EntityFrameworkCore;
using Taxora.Api.Accounting;
using Taxora.Api.Data;
using Taxora.Application.Payments;
using static Taxora.Api.Accounting.BankTransactionQueries;

namespace Taxora.Infrastructure.Persistence.Banking;

public sealed class EfBankInstallmentSource(TaxoraDb db)
{
    // Bounded complete tenant snapshot. Even ineligible documents/rows can
    // cause ambiguity; do not silently discard competitors before matching.
    public async Task<BankInstallmentSuggestions> ReadAsync(Guid org,DateOnly today,CancellationToken ct,bool explicitSelection=false,Guid? selectedDocumentId=null)
    {
        var documents=await db.AccountingDocuments.AsNoTracking().Where(d=>d.OrganizationId==org && d.ExcludedAt==null &&
            (d.Kind=="invoice" || d.Kind=="receipt") && d.Currency=="SEK" && d.DocumentDate!=null &&
            d.GrossAmount>0m && d.Supplier!=null && d.IncomeStatementJson==null)
            .Take(5001).ToListAsync(ct);
        var rows=await OwnedTransactions(db,org).Where(t=>t.Amount<0m && t.BookingDate<=today)
            .Select(t=>new BankMatchPayment(t.Id,t.BookingDate,t.Description,t.Amount)).Take(10001).ToListAsync(ct);
        if(documents.Count>5000 || rows.Count>10000) return new(false,[]);
        IReadOnlyList<InstallmentMatch> matches;
        if(explicitSelection)
        {
            // The owner chooses the exact invoice and rows. No automatic subset
            // selection. Include plausible individual debits, then validate the sum on write.
            var byMerchant=rows.GroupBy(r=>MerchantIdentityPolicy.MatchingKey(r.Description))
                .ToDictionary(g=>g.Key,g=>g.ToArray());
            matches=documents.Where(d=>d.Kind=="invoice" && (!selectedDocumentId.HasValue || d.Id==selectedDocumentId))
                .Select(d=>{
                    var key=MerchantIdentityPolicy.MatchingKey(d.Supplier!);
                    var candidates=key.Length>0 && byMerchant.TryGetValue(key,out var same)?same:[];
                    return new InstallmentMatch(d.Id,candidates.Where(r=>-r.Amount<d.GrossAmount &&
                        r.BookingDate>=d.DocumentDate!.Value).Select(r=>r.Id).ToArray());
                }).Where(m=>m.TransactionIds.Count is >=2 and <=100).ToArray();
        }
        else matches=BankInstallmentMatching.Find(rows,documents.Where(d=>DocumentAssessment.ReadHint(d)?.IsTestDocument!=true)
            .Select(d=>new InstallmentInvoice(d.Id,d.Supplier!,d.DocumentDate!.Value,d.GrossAmount!.Value)));
        var docIds=matches.Select(m=>m.DocumentId).ToArray();
        var rowIds=matches.SelectMany(m=>m.TransactionIds).Distinct().ToArray();
        var reservedDocs=(await db.BankDocumentLinks.AsNoTracking().Where(l=>docIds.Contains(l.DocumentId))
            .Select(l=>l.DocumentId).Distinct().ToListAsync(ct)).ToHashSet();
        reservedDocs.UnionWith(await db.SettlementDocuments.AsNoTracking().Where(d=>d.OrganizationId==org && docIds.Contains(d.DocumentId))
            .Select(d=>d.DocumentId).ToListAsync(ct));
        reservedDocs.UnionWith(await db.AccountingEvents.AsNoTracking().Where(d=>d.OrganizationId==org && docIds.Contains(d.DocumentId))
            .Select(d=>d.DocumentId).ToListAsync(ct));
        var reservedRows=(await db.BankDocumentLinks.AsNoTracking().Where(l=>rowIds.Contains(l.TransactionId))
            .Select(l=>l.TransactionId).Distinct().ToListAsync(ct)).ToHashSet();
        reservedRows.UnionWith(await db.BankSettlementSources.AsNoTracking().Where(s=>s.OrganizationId==org && rowIds.Contains(s.TransactionId))
            .Select(s=>s.TransactionId).ToListAsync(ct));
        reservedRows.UnionWith(await db.Payments.AsNoTracking().Where(p=>p.OrganizationId==org && rowIds.Contains(p.EvidenceId))
            .Select(p=>p.EvidenceId).ToListAsync(ct));
        var reviews=await db.BankTransactionReviews.AsNoTracking().Where(r=>rowIds.Contains(r.TransactionId) &&
            !db.BankTransactionReviews.Any(o=>o.TransactionId==r.TransactionId && o.Version>r.Version))
            .ToDictionaryAsync(r=>r.TransactionId,ct);
        var docs=documents.ToDictionary(d=>d.Id);var bank=rows.ToDictionary(r=>r.Id);
        var result=new List<BankInstallmentGroup>();
        foreach(var match in matches)
        {
            var doc=docs[match.DocumentId];
            if(reservedDocs.Contains(doc.Id) || doc.Kind!="invoice" || doc.Revision==Guid.Empty ||
                doc.Status!="needs_review" || doc.PostingJson!=null || doc.ReviewedAt!=null ||
                doc.AnalysisState!="sorted" || doc.PostingHintState!="done" ||
                DocumentAssessment.ReadHint(doc) is not {IsTestDocument:false} hint ||
                !OwnerCategoryPolicy.IsSupported(hint.Category) || OwnerCategoryOverride.Describe(doc) is null) continue;
            var eligible=match.TransactionIds.Where(id=>!reservedRows.Contains(id) && reviews.TryGetValue(id,out var r) &&
                r.Decision=="business" && r.BusinessAmount==-bank[id].Amount).ToArray();
            if(eligible.Length<2 || (!explicitSelection && eligible.Length!=match.TransactionIds.Count)) continue;
            result.Add(new(doc.Id,doc.Revision,doc.Supplier!,doc.DocumentDate!.Value,today,eligible.Select(id=>
                new BankInstallmentRow(id,reviews[id].Version,bank[id].BookingDate,-bank[id].Amount)).ToArray(),doc.GrossAmount));
        }
        return new(true,result);
    }
}
