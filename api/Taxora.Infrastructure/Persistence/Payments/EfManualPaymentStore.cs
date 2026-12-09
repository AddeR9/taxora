using System.Data;
using Microsoft.EntityFrameworkCore;
using Taxora.Api.Accounting;
using Taxora.Api.Data;
using Taxora.Application.Payments;
using Taxora.Domain.Payments;

namespace Taxora.Infrastructure.Persistence.Payments;

// Initial isolated adapter. Do not expose through the portal before manual corrections,
// current-revision coordination and bank/manual evidence reconciliation are implemented.
public sealed class EfManualPaymentStore(DbContextOptions<TaxoraDb> options) : IManualPaymentStore
{
    public async Task<ManualPaymentResult> RegisterAsync(RegisterManualPaymentRequest request, DateTimeOffset now, CancellationToken ct)
    {
        await using var db = new TaxoraDb(options);
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        try
        {
            if (!await db.OrganizationMembers.AnyAsync(m => m.OrganizationId == request.OrganizationId &&
                m.UserId == request.ActorId && m.Role == "owner", ct))
                return new(ManualPaymentError.NotAuthorized);

            var document = await db.AccountingDocuments.AsNoTracking().SingleOrDefaultAsync(d =>
                d.OrganizationId == request.OrganizationId && d.Id == request.DocumentId, ct);
            if (document is null) return new(ManualPaymentError.NotFound);
            if (document.Revision != request.DocumentRevision) return new(ManualPaymentError.SourceChanged);

            var hint = DocumentAssessment.ReadHint(document);
            if (document.Kind is not ("receipt" or "invoice") || document.Currency != "SEK" ||
                document.Status != "needs_review" || document.ExcludedAt != null || document.ReviewedAt != null ||
                document.PostingJson != null || document.IncomeStatementJson != null ||
                document.AnalysisState != "sorted" || document.PostingHintState != "done" ||
                document.DocumentDate is not DateOnly date || request.PaymentDate < date ||
                document.GrossAmount != request.Amount || hint is null ||
                !OwnerCategoryPolicy.IsSupported(hint.Category) || OwnerCategoryOverride.Describe(document) is null)
                return new(ManualPaymentError.UnsupportedEvidence);

            // One full outgoing payment per ordinary document in this first adapter.
            // Reject every existing settlement revision and even released legacy links:
            // a later source-reconciliation workflow must resolve those histories.
            if (await db.SettlementDocuments.AnyAsync(d => d.OrganizationId == request.OrganizationId &&
                    d.DocumentId == document.Id, ct) ||
                await db.BankDocumentLinks.AnyAsync(l => l.DocumentId == document.Id, ct) ||
                await db.ManualPaymentSources.AnyAsync(s => s.OrganizationId == request.OrganizationId &&
                    s.DocumentId == document.Id, ct) ||
                await db.Payments.AnyAsync(p => p.OrganizationId == request.OrganizationId &&
                    p.EvidenceId == request.PaymentId, ct))
                return new(ManualPaymentError.AlreadyRegistered);

            var amount = new SekAmount(request.Amount);
            var payment = new Payment(request.PaymentId, request.OrganizationId, request.PaymentId,
                PaymentDirection.Outgoing, amount, request.PaymentDate);
            var settlement = new SettlementDocument(document.Id, request.OrganizationId, document.Revision,
                payment.Direction, amount);
            var decision = PaymentAllocationPolicy.Confirm(payment, settlement, document.Revision, amount,
                request.AllocationId, request.ActorId, now, []);
            if (decision.Error != PaymentAllocationError.None || decision.Allocation is null)
                return new(ManualPaymentError.UnsupportedEvidence);

            db.Payments.Add(PaymentPersistenceMapper.ToRecord(payment));
            db.SettlementDocuments.Add(PaymentPersistenceMapper.ToRecord(settlement));
            db.PaymentAllocations.Add(PaymentPersistenceMapper.ToRecord(decision.Allocation, payment, settlement));
            db.ManualPaymentSources.Add(new ManualPaymentSourceRecord
            {
                OrganizationId = request.OrganizationId, PaymentId = payment.Id, Direction = (int)payment.Direction,
                DocumentId = document.Id, DocumentRevision = document.Revision
            });
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return new(ManualPaymentError.None, payment.Id, decision.Allocation.Id);
        }
        catch (Exception ex) when (PostgresWriteConflict.IsConflict(ex))
        { return new(ManualPaymentError.Conflict); }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or OverflowException)
        { return new(ManualPaymentError.UnsupportedEvidence); }
    }
}
