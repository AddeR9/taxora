using System.Data;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Taxora.Api.Data;
using Taxora.Application.Accounting;
using Taxora.Domain.Accounting;
using Taxora.Infrastructure.Persistence.Payments;

namespace Taxora.Infrastructure.Persistence.Accounting;

// Internal settlement events only; no ledger posting or tax recognition.
public sealed class EfAccountingEventStore(DbContextOptions<TaxoraDb> options) : IAccountingEventStore
{
    public async Task<AccountingEventRegistrationResult> RegisterAsync(SettlementEventRegistration command,
        Func<SettlementEventEvidence, AccountingEvent> create, CancellationToken ct)
    {
        var request = command.Request;
        await using var db = new TaxoraDb(options);
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        try
        {
            if (!await db.OrganizationMembers.AnyAsync(m => m.OrganizationId == request.OrganizationId &&
                m.UserId == request.ActorId && m.Role == "owner", ct))
                return new(AccountingEventRegistrationError.NotAuthorized);

            var row = await db.PaymentAllocations.AsNoTracking().SingleOrDefaultAsync(a =>
                a.OrganizationId == request.OrganizationId && a.Id == request.AllocationId, ct);
            if (row is null) return new(AccountingEventRegistrationError.NotFound);
            if (await db.AccountingEvents.AnyAsync(e => e.OrganizationId == request.OrganizationId &&
                e.AllocationId == request.AllocationId, ct))
                return new(AccountingEventRegistrationError.AlreadyRegistered);
            if (row.ReleasedAt != null) return new(AccountingEventRegistrationError.ReleasedAllocation);

            // Match the exact stored revision and reject ambiguity; the source
            // ingestion/current-revision pointer is a later integration step.
            var documents = await db.SettlementDocuments.AsNoTracking().Where(d =>
                d.OrganizationId == request.OrganizationId && d.DocumentId == row.DocumentId)
                .Take(2).ToListAsync(ct);
            if (documents.Count != 1 || documents[0].Revision != row.DocumentRevision ||
                row.DocumentRevision != request.DocumentRevision)
                return new(AccountingEventRegistrationError.RevisionUnavailable);
            var paymentRow = await db.Payments.AsNoTracking().SingleOrDefaultAsync(p =>
                p.OrganizationId == request.OrganizationId && p.Id == row.PaymentId, ct);
            if (paymentRow is null) return new(AccountingEventRegistrationError.InvalidEvidence);

            AccountingEventRecord record;
            try
            {
                var payment = PaymentPersistenceMapper.ToDomain(paymentRow);
                var document = PaymentPersistenceMapper.ToDomain(documents[0]);
                var allocation = PaymentPersistenceMapper.ToDomain(row, payment, document);
                var value = create(new(payment, document, allocation));
                // Never accept a substituted snapshot from the callback.
                var expected = AccountingEvent.FromSettlement(request.EventId, payment, document, allocation);
                if (value is null || !Matches(value, expected))
                    return new(AccountingEventRegistrationError.InvalidEvidence);
                record = AccountingEventPersistenceMapper.ToRecord(value, request.ActorId, command.RegisteredAt);
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
            { return new(AccountingEventRegistrationError.InvalidEvidence); }

            db.AccountingEvents.Add(record);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return new(AccountingEventRegistrationError.None, AccountingEventPersistenceMapper.ToDomain(record));
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException pg && IsConflict(pg))
        { return new(AccountingEventRegistrationError.Conflict); }
        catch (PostgresException ex) when (IsConflict(ex))
        { return new(AccountingEventRegistrationError.Conflict); }
    }

    private static bool Matches(AccountingEvent a, AccountingEvent b) =>
        a.Id == b.Id && a.OrganizationId == b.OrganizationId && a.PaymentId == b.PaymentId &&
        a.PaymentEvidenceId == b.PaymentEvidenceId && a.AllocationId == b.AllocationId &&
        a.DocumentId == b.DocumentId && a.DocumentRevision == b.DocumentRevision &&
        a.Direction == b.Direction && a.Amount == b.Amount && a.OccurredOn == b.OccurredOn &&
        a.EvidenceConfirmedBy == b.EvidenceConfirmedBy && a.EvidenceConfirmedAt == b.EvidenceConfirmedAt;

    private static bool IsConflict(PostgresException ex) => ex.SqlState is "23505" or "40001" or "40P01";
}
