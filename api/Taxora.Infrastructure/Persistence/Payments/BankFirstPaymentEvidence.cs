using Microsoft.EntityFrameworkCore;
using Taxora.Api.Data;
using static Taxora.Api.Accounting.BankTransactionQueries;

namespace Taxora.Infrastructure.Persistence.Payments;

internal static class BankFirstPaymentEvidence
{
    // Released legacy links remain blocking unless a successor supplemental
    // link for the same source and revision proves they were converted.
    internal static IQueryable<BankDocumentLink> Unconverted(TaxoraDb db, Guid documentId) =>
        db.BankDocumentLinks.Where(l => l.DocumentId == documentId && l.SupplementalPaymentId == null &&
            (l.ReleasedAt == null || !db.BankDocumentLinks.Any(s => s.DocumentId == l.DocumentId &&
                s.TransactionId == l.TransactionId && s.DocumentRevision == l.DocumentRevision &&
                s.ReviewVersion == l.ReviewVersion && s.SupplementalPaymentId != null &&
                s.ConfirmedAt >= l.ReleasedAt)));

    internal sealed record Candidate(BankDocumentLink Link, DateOnly BookingDate);

    internal static async Task<Candidate?> ReadAsync(TaxoraDb db, AccountingDocument doc, CancellationToken ct)
    {
        var links = await Unconverted(db,doc.Id).AsNoTracking().Take(2).ToListAsync(ct);
        if (links.Count != 1 || links[0].ReleasedAt != null || links[0].DocumentRevision != doc.Revision)
            return null;
        var link = links[0];
        var bank = await OwnedTransactions(db,doc.OrganizationId).SingleOrDefaultAsync(t=>t.Id==link.TransactionId,ct);
        if (bank is null || bank.Amount >= 0m || doc.GrossAmount != -bank.Amount ||
            doc.DocumentDate is not DateOnly issue || bank.BookingDate < issue ||
            await db.BankSettlementSources.AnyAsync(s=>s.TransactionId==bank.Id || s.LinkId==link.Id,ct) ||
            await db.Payments.AnyAsync(p=>p.OrganizationId==doc.OrganizationId && p.EvidenceId==bank.Id,ct) ||
            await db.BankDocumentLinks.AnyAsync(l=>l.TransactionId==bank.Id && l.SupplementalPaymentId!=null &&
                db.PaymentAllocations.Any(a=>a.PaymentId==l.SupplementalPaymentId && a.ReleasedAt==null),ct))
            return null;
        var review = await db.BankTransactionReviews.AsNoTracking().Where(r=>r.TransactionId==bank.Id)
            .OrderByDescending(r=>r.Version).FirstOrDefaultAsync(ct);
        return review is not null && review.Version==link.ReviewVersion && review.Decision=="business" &&
            review.BusinessAmount==-bank.Amount ? new(link,bank.BookingDate) : null;
    }
}
