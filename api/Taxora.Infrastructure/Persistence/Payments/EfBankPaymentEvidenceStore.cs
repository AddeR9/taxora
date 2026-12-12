using System.Data;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Taxora.Api.Data;
using Taxora.Application.Payments;
using Taxora.Infrastructure.Persistence.Banking;
using static Taxora.Api.Accounting.BankTransactionQueries;

namespace Taxora.Infrastructure.Persistence.Payments;

public sealed class EfBankPaymentEvidenceStore(DbContextOptions<TaxoraDb> options) : IBankPaymentEvidenceStore
{
    public async Task<AttachBankEvidenceError> AttachAsync(AttachBankEvidenceRequest request, DateTimeOffset now, CancellationToken ct)
    {
        await using var db = new TaxoraDb(options);
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable,ct);
        try
        {
            if (!await db.OrganizationMembers.AnyAsync(m => m.OrganizationId == request.OrganizationId &&
                m.UserId == request.ActorId && m.Role == "owner",ct))
                return AttachBankEvidenceError.NotAuthorized;
            var bank = await OwnedTransactions(db,request.OrganizationId)
                .SingleOrDefaultAsync(t => t.Id == request.TransactionId,ct);
            if (bank is null || !await db.AccountingDocuments.AnyAsync(d => d.Id == request.DocumentId &&
                d.OrganizationId == request.OrganizationId,ct))
                return AttachBankEvidenceError.NotFound;
            // Same lock order as manual registration/correction; the insert guard also
            // serializes against bank review writes on the transaction row.
            if (await db.AccountingDocuments.Where(d => d.Id == request.DocumentId &&
                d.OrganizationId == request.OrganizationId && d.Revision == request.DocumentRevision)
                .ExecuteUpdateAsync(s => s.SetProperty(d => d.Revision,d => d.Revision),ct) != 1)
                return AttachBankEvidenceError.SourceChanged;
            var review = await db.BankTransactionReviews.AsNoTracking().Where(r => r.TransactionId == bank.Id)
                .OrderByDescending(r => r.Version).FirstOrDefaultAsync(ct);
            if (bank.Amount >= 0m || review is null || review.Version != request.ReviewVersion ||
                review.Decision != "business" || review.BusinessAmount != -bank.Amount ||
                await db.BankDocumentLinks.AnyAsync(l => l.ReleasedAt == null &&
                    (l.TransactionId == bank.Id || l.SupplementalPaymentId == request.PaymentId ||
                     (l.DocumentId==request.DocumentId && l.SupplementalPaymentId==null)),ct) ||
                await db.BankSettlementSources.AnyAsync(s => s.TransactionId == bank.Id,ct) ||
                await db.BankDocumentLinks.AnyAsync(l => l.TransactionId == bank.Id &&
                    l.SupplementalPaymentId != null && l.SupplementalPaymentId != request.PaymentId &&
                    db.PaymentAllocations.Any(a => a.PaymentId == l.SupplementalPaymentId && a.ReleasedAt == null),ct))
                return AttachBankEvidenceError.SourceChanged;
            var paymentId=request.PaymentId;
            if(request.ExplicitSelection)
            {
                var today=DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeBySystemTimeZoneId(now,"Europe/Stockholm").DateTime);
                var choices=await new EfManualBankPaymentSource(db).ReadAsync(request.OrganizationId,bank.Id,request.ReviewVersion,today,ct);
                if(!choices.Any(c=>c.DocumentId==request.DocumentId && c.DocumentRevision==request.DocumentRevision &&
                    c.PaymentId==paymentId && c.PaymentDate==request.ConfirmedPaymentDate))
                    return AttachBankEvidenceError.SourceChanged;
            }
            else
            {
                var start = new DateOnly(bank.BookingDate.Year,bank.BookingDate.Month,1);
                if (start.Year < 2000 || start.Year >= 9999) return AttachBankEvidenceError.SourceChanged;
                var candidates = await new EfBankMatchSource(db).ReadAsync(request.OrganizationId,start,start.AddMonths(1),ct,true);
                if (!candidates.Available || !candidates.Matches.TryGetValue(bank.Id,out var match) ||
                    match.State != "suggested" || match.MatchBasis != "manual_payment" || match.DocumentId != request.DocumentId ||
                    !candidates.SupplementalPayments.TryGetValue(bank.Id,out var candidateId) || candidateId != paymentId ||
                    !candidates.SupplementalPaymentDates.TryGetValue(bank.Id,out var actualDate) ||
                    (request.ConfirmedPaymentDate ?? bank.BookingDate) != actualDate)
                    return AttachBankEvidenceError.SourceChanged;
            }
            db.BankDocumentLinks.Add(new BankDocumentLink
            {
                Id = request.LinkId, TransactionId = bank.Id, DocumentId = request.DocumentId,
                DocumentRevision = request.DocumentRevision, ReviewVersion = request.ReviewVersion,
                SupplementalPaymentId = paymentId, ExplicitSelection=request.ExplicitSelection, ConfirmedByUserId = request.ActorId, ConfirmedAt = now
            });
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return AttachBankEvidenceError.None;
        }
        catch (Exception ex) when (PostgresWriteConflict.IsConflict(ex) ||
            ex is DbUpdateException { InnerException: PostgresException { SqlState: "23514", ConstraintName: "CK_BankDocumentLinks_ManualPaymentGuard" } })
        { return AttachBankEvidenceError.Conflict; }
    }
}
