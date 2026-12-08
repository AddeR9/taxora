using System.Data;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Taxora.Api.Data;
using Taxora.Api.Accounting;
using Taxora.Application.Payments;
using Taxora.Domain.Accounting;
using Taxora.Domain.Payments;
using Taxora.Infrastructure.Persistence.Accounting;
using static Taxora.Api.Accounting.BankTransactionQueries;

namespace Taxora.Infrastructure.Persistence.Payments;

// Explicit, isolated bridge. Do not register in portal DI until source lifecycle,
// overlapping import deduplication and recognition policy are complete.
public sealed class EfVerifiedBankSettlementStore(DbContextOptions<TaxoraDb> options) : IVerifiedBankSettlementStore
{
    public async Task<BankSettlementImportResult> ImportAsync(ImportVerifiedBankSettlementRequest request,
        DateTimeOffset now, CancellationToken ct)
    {
        await using var db = new TaxoraDb(options);
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        try
        {
            if (!await db.OrganizationMembers.AnyAsync(m => m.OrganizationId == request.OrganizationId &&
                m.UserId == request.ActorId && m.Role == "owner", ct))
                return new(BankSettlementImportError.NotAuthorized);

            var bank = await OwnedTransactions(db, request.OrganizationId).AsNoTracking()
                .SingleOrDefaultAsync(t => t.Id == request.TransactionId, ct);
            var document = await db.AccountingDocuments.AsNoTracking().SingleOrDefaultAsync(d =>
                d.OrganizationId == request.OrganizationId && d.Id == request.DocumentId, ct);
            if (bank is null || document is null) return new(BankSettlementImportError.NotFound);
            var link = await db.BankDocumentLinks.AsNoTracking().SingleOrDefaultAsync(l =>
                l.Id == request.LinkId && l.TransactionId == bank.Id && l.DocumentId == document.Id, ct);
            var review = await db.BankTransactionReviews.AsNoTracking().Where(r => r.TransactionId == bank.Id)
                .OrderByDescending(r => r.Version).FirstOrDefaultAsync(ct);
            if (link is null || link.ReleasedAt != null || link.DocumentRevision != request.DocumentRevision ||
                document.Revision != request.DocumentRevision || link.ReviewVersion != request.ReviewVersion ||
                review is null || review.Version != request.ReviewVersion)
                return new(BankSettlementImportError.SourceChanged);

            // Never promote mixed, private, ambiguous or non-SEK amounts, receipts,
            // income statements from a legacy match. Gross settlement is not cost recognition.
            if (bank.Amount >= 0m || document.Kind != "invoice" || document.Currency != "SEK" ||
                document.ExcludedAt != null || document.IncomeStatementJson != null ||
                document.AnalysisState is not ("sorted" or "manual" or "review") ||
                string.IsNullOrWhiteSpace(document.Supplier) ||
                document.GrossAmount != -bank.Amount || review.Decision != "business" ||
                (review.BusinessAmount.HasValue && review.BusinessAmount.Value != -bank.Amount) ||
                DocumentAssessment.ReadHint(document)?.IsTestDocument == true)
                return new(BankSettlementImportError.UnsupportedEvidence);

            if (await db.Payments.AnyAsync(p => p.OrganizationId == request.OrganizationId &&
                    p.EvidenceId == bank.Id, ct) ||
                await db.SettlementDocuments.AnyAsync(d => d.OrganizationId == request.OrganizationId &&
                    d.DocumentId == document.Id, ct) ||
                await db.BankSettlementSources.AnyAsync(s => s.LinkId == link.Id || s.TransactionId == bank.Id, ct))
                return new(BankSettlementImportError.AlreadyImported);

            var amount = new SekAmount(-bank.Amount);
            var payment = new Payment(request.PaymentId, request.OrganizationId, bank.Id,
                PaymentDirection.Outgoing, amount, request.VerifiedPaymentDate);
            var settlement = new SettlementDocument(document.Id, request.OrganizationId,
                document.Revision, payment.Direction, amount);
            var decision = PaymentAllocationPolicy.Confirm(payment, settlement, document.Revision, amount,
                request.AllocationId, request.ActorId, now, []);
            if (decision.Error != PaymentAllocationError.None || decision.Allocation is null)
                return new(BankSettlementImportError.UnsupportedEvidence);

            var economic = AccountingEvent.FromSettlement(request.EventId, payment, settlement, decision.Allocation);
            db.Payments.Add(PaymentPersistenceMapper.ToRecord(payment));
            db.SettlementDocuments.Add(PaymentPersistenceMapper.ToRecord(settlement));
            db.PaymentAllocations.Add(PaymentPersistenceMapper.ToRecord(decision.Allocation, payment, settlement));
            db.AccountingEvents.Add(AccountingEventPersistenceMapper.ToRecord(economic, request.ActorId, now));
            db.BankSettlementSources.Add(new BankSettlementSourceRecord
            {
                OrganizationId = request.OrganizationId, PaymentId = payment.Id, Direction = (int)payment.Direction,
                LinkId = link.Id, TransactionId = bank.Id, ReviewVersion = link.ReviewVersion
            });
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return new(BankSettlementImportError.None, economic.Id);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException pg && IsConflict(pg))
        { return new(BankSettlementImportError.Conflict); }
        catch (PostgresException ex) when (IsConflict(ex))
        { return new(BankSettlementImportError.Conflict); }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or OverflowException)
        { return new(BankSettlementImportError.UnsupportedEvidence); }
    }

    private static bool IsConflict(PostgresException ex) => ex.SqlState is "23505" or "40001" or "40P01";
}
