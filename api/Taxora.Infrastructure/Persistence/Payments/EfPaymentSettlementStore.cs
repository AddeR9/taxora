using System.Data;
using Microsoft.EntityFrameworkCore;
using Taxora.Api.Data;
using Taxora.Application.Payments;
using Taxora.Domain.Payments;

namespace Taxora.Infrastructure.Persistence.Payments;

// An independent context per operation keeps failed writes and transaction scope
// isolated from unrelated request changes. No automatic replay after a conflict.
public sealed class EfPaymentSettlementStore(DbContextOptions<TaxoraDb> options) : IPaymentSettlementStore
{
    public async Task<SettlementWriteResult> ConfirmAsync(SettlementConfirmation command,
        Func<SettlementSnapshot, PaymentAllocationResult> decide, CancellationToken ct)
    {
        await using var db = new TaxoraDb(options);
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        try
        {
            if (!await IsOwnerAsync(db, command.OrganizationId, command.ActorId, ct))
                return new(SettlementWriteError.NotAuthorized);

            var paymentRow = await db.Payments.AsNoTracking().SingleOrDefaultAsync(p =>
                p.OrganizationId == command.OrganizationId && p.Id == command.PaymentId, ct);
            if (paymentRow is null) return new(SettlementWriteError.NotFound);
            // Owner-attested full payments are changed only through their source lifecycle.
            if (await db.ManualPaymentSources.AnyAsync(s => s.OrganizationId == command.OrganizationId &&
                (s.PaymentId == command.PaymentId || s.DocumentId == command.DocumentId), ct))
                return new(SettlementWriteError.Rejected);

            // There is no authoritative current-revision pointer yet. Reject
            // ambiguous histories instead of guessing that any revision is current.
            var documents = await db.SettlementDocuments.AsNoTracking().Where(d =>
                d.OrganizationId == command.OrganizationId && d.DocumentId == command.DocumentId)
                .Take(2).ToListAsync(ct);
            if (documents.Count == 0) return new(SettlementWriteError.NotFound);
            if (documents.Count != 1 || documents[0].Revision != command.DocumentRevision)
                return new(SettlementWriteError.RevisionUnavailable);

            // Complete union, including released history and every affected
            // document revision. Never filter to active or requested revision only.
            var rows = await ReadHistory(db, command.OrganizationId)
                .Where(x => x.Allocation.PaymentId == command.PaymentId ||
                    x.Allocation.DocumentId == command.DocumentId).ToListAsync(ct);

            Payment payment;
            SettlementDocument document;
            PaymentAllocation[] history;
            try
            {
                payment = PaymentPersistenceMapper.ToDomain(paymentRow);
                document = PaymentPersistenceMapper.ToDomain(documents[0]);
                history = rows.Select(Restore).ToArray();
            }
            catch (Exception ex) when ((ex is ArgumentException or InvalidOperationException) && !PostgresWriteConflict.IsConflict(ex))
            { return new(SettlementWriteError.InvalidHistory); }

            var result = decide(new(payment, document, history));
            if (result.Error != PaymentAllocationError.None)
                return new(SettlementWriteError.Rejected, result.Error);
            var allocation = result.Allocation;
            if (allocation is null || !allocation.IsActive || allocation.Id != command.AllocationId ||
                allocation.ConfirmedBy != command.ActorId || allocation.ConfirmedAt != command.ConfirmedAt ||
                allocation.Amount != command.Amount)
                return new(SettlementWriteError.InvalidHistory);

            PaymentAllocationRecord record;
            try { record = PaymentPersistenceMapper.ToRecord(allocation, payment, document); }
            catch (Exception ex) when ((ex is ArgumentException or InvalidOperationException) && !PostgresWriteConflict.IsConflict(ex))
            { return new(SettlementWriteError.InvalidHistory); }

            db.PaymentAllocations.Add(record);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return new(SettlementWriteError.None);
        }
        catch (Exception ex) when (PostgresWriteConflict.IsConflict(ex))
        { return new(SettlementWriteError.Conflict); }
    }

    public async Task<SettlementWriteResult> ReleaseAsync(SettlementRelease command,
        Func<PaymentAllocation, PaymentAllocation> release, CancellationToken ct)
    {
        await using var db = new TaxoraDb(options);
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        try
        {
            if (!await IsOwnerAsync(db, command.OrganizationId, command.ActorId, ct))
                return new(SettlementWriteError.NotAuthorized);
            var row = await ReadHistory(db, command.OrganizationId).SingleOrDefaultAsync(
                x => x.Allocation.Id == command.AllocationId, ct);
            if (row is null) return new(SettlementWriteError.NotFound);
            if (await db.ManualPaymentSources.AnyAsync(s => s.OrganizationId == command.OrganizationId &&
                (s.PaymentId == row.Allocation.PaymentId || s.DocumentId == row.Allocation.DocumentId), ct))
                return new(SettlementWriteError.Rejected);

            PaymentAllocation allocation;
            PaymentAllocationRecord updated;
            try
            {
                allocation = Restore(row);
                if (!allocation.IsActive) return new(SettlementWriteError.AlreadyReleased);
                // Registration reads the active allocation in its own serializable
                // transaction; this predicate read and release update cannot both
                // commit against a competing event registration.
                if (await db.AccountingEvents.AnyAsync(e => e.OrganizationId == command.OrganizationId &&
                    e.AllocationId == command.AllocationId, ct))
                    return new(SettlementWriteError.EventRegistered);
                if (command.ReleasedAt < allocation.ConfirmedAt)
                    return new(SettlementWriteError.InvalidRequest);
                var released = release(allocation);
                if (released.IsActive || released.Id != allocation.Id ||
                    released.OrganizationId != allocation.OrganizationId ||
                    released.PaymentId != allocation.PaymentId || released.DocumentId != allocation.DocumentId ||
                    released.DocumentRevision != allocation.DocumentRevision ||
                    released.Amount != allocation.Amount || released.ConfirmedBy != allocation.ConfirmedBy ||
                    released.ConfirmedAt != allocation.ConfirmedAt ||
                    released.ReleasedBy != command.ActorId || released.ReleasedAt != command.ReleasedAt)
                    return new(SettlementWriteError.InvalidHistory);
                updated = PaymentPersistenceMapper.ToRecord(released,
                    PaymentPersistenceMapper.ToDomain(row.Payment), PaymentPersistenceMapper.ToDomain(row.Document));
            }
            catch (Exception ex) when ((ex is ArgumentException or InvalidOperationException) && !PostgresWriteConflict.IsConflict(ex))
            { return new(SettlementWriteError.InvalidHistory); }

            // Only release fields may change; confirmation evidence remains intact.
            var changed = await db.PaymentAllocations.Where(a => a.OrganizationId == command.OrganizationId &&
                a.Id == command.AllocationId && a.ReleasedAt == null)
                .ExecuteUpdateAsync(set => set.SetProperty(a => a.ReleasedBy, updated.ReleasedBy)
                    .SetProperty(a => a.ReleasedAt, updated.ReleasedAt), ct);
            if (changed != 1) return new(SettlementWriteError.Conflict);
            await tx.CommitAsync(ct);
            return new(SettlementWriteError.None);
        }
        catch (Exception ex) when (PostgresWriteConflict.IsConflict(ex))
        { return new(SettlementWriteError.Conflict); }
    }

    private static Task<bool> IsOwnerAsync(TaxoraDb db, Guid organizationId, Guid actorId, CancellationToken ct) =>
        db.OrganizationMembers.AnyAsync(m => m.OrganizationId == organizationId &&
            m.UserId == actorId && m.Role == "owner", ct);

    private sealed class HistoryRow
    {
        public required PaymentAllocationRecord Allocation { get; init; }
        public required PaymentRecord Payment { get; init; }
        public required SettlementDocumentRecord Document { get; init; }
    }

    private static IQueryable<HistoryRow> ReadHistory(TaxoraDb db, Guid organizationId) =>
        from a in db.PaymentAllocations.AsNoTracking()
        where a.OrganizationId == organizationId
        join p in db.Payments.AsNoTracking()
            on new { a.OrganizationId, Id = a.PaymentId, a.Direction } equals new { p.OrganizationId, p.Id, p.Direction }
        join d in db.SettlementDocuments.AsNoTracking()
            on new { a.OrganizationId, a.DocumentId, Revision = a.DocumentRevision, a.Direction }
            equals new { d.OrganizationId, d.DocumentId, d.Revision, d.Direction }
        select new HistoryRow { Allocation = a, Payment = p, Document = d };

    private static PaymentAllocation Restore(HistoryRow row) =>
        PaymentPersistenceMapper.ToDomain(row.Allocation, PaymentPersistenceMapper.ToDomain(row.Payment),
            PaymentPersistenceMapper.ToDomain(row.Document));
}
