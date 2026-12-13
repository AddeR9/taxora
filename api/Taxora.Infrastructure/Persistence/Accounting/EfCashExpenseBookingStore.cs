using System.Data;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Taxora.Api.Accounting;
using Taxora.Api.Data;
using Taxora.Application.Accounting;
using Taxora.Domain.Accounting;
using Taxora.Infrastructure.Persistence.Payments;

namespace Taxora.Infrastructure.Persistence.Accounting;

// Atomic fresh recognition of a single already-confirmed ordinary cash expense.
// Shared journal admission revalidates the authoritative evidence before commit.
// Existing independently prepared events/proposals require their existing path;
// never silently replace them, synthesize payment evidence or book a draft.
public sealed class EfCashExpenseBookingStore(DbContextOptions<TaxoraDb> options) : ICashExpenseBookingStore
{
    public async Task<JournalRegistrationResult> BookAsync(BookCashExpenseRequest request,
        DateTimeOffset now, CancellationToken ct)
    {
        var r = request.Registration;
        var org = r.OrganizationId;
        await using var db = new TaxoraDb(options);
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        try
        {
            if (!await db.OrganizationMembers.AnyAsync(m => m.OrganizationId == org &&
                m.UserId == r.ActorId && m.Role == "owner", ct))
                return new(JournalRegistrationError.NotAuthorized);

            var doc = await db.AccountingDocuments.AsNoTracking().SingleOrDefaultAsync(d =>
                d.OrganizationId == org && d.Id == request.DocumentId, ct);
            if (doc is null) return new(JournalRegistrationError.NotFound);
            if (doc.Revision != r.DocumentRevision || doc.GrossAmount != request.ExpectedGross ||
                DocumentAssessment.ReadHint(doc)?.ExpenseAccount != request.ExpectedExpenseAccount)
                return new(JournalRegistrationError.StaleRevision);

            // Lock current source before registering economic evidence, same lock
            // as payment correction and ordinary journal admission.
            var locked = await db.AccountingDocuments.Where(d => d.OrganizationId == org &&
                d.Id == doc.Id && d.Revision == r.DocumentRevision)
                .ExecuteUpdateAsync(set => set.SetProperty(d => d.Revision, d => d.Revision), ct);
            if (locked != 1) return new(JournalRegistrationError.Conflict);

            if (await db.JournalEntries.AnyAsync(j => j.OrganizationId == org && j.DocumentId == doc.Id, ct) ||
                await db.AccountingEvents.AnyAsync(e => e.OrganizationId == org &&
                    e.AllocationId == request.AllocationId, ct))
                return new(JournalRegistrationError.AlreadyRegistered);

            var allocation = await db.PaymentAllocations.AsNoTracking().SingleOrDefaultAsync(a =>
                a.OrganizationId == org && a.Id == request.AllocationId, ct);
            var payment = await db.Payments.AsNoTracking().SingleOrDefaultAsync(p =>
                p.OrganizationId == org && p.Id == request.PaymentId, ct);
            var snapshots = await db.SettlementDocuments.AsNoTracking().Where(d =>
                d.OrganizationId == org && d.DocumentId == doc.Id).Take(2).ToArrayAsync(ct);
            if (allocation is null || payment is null) return new(JournalRegistrationError.NotFound);
            if (allocation.DocumentId != doc.Id || allocation.DocumentRevision != r.DocumentRevision ||
                allocation.PaymentId != payment.Id || allocation.Amount != request.ExpectedGross ||
                payment.Amount != request.ExpectedGross || payment.PaymentDate != request.ExpectedPaymentDate ||
                snapshots.Length != 1 || snapshots[0].Revision != r.DocumentRevision ||
                snapshots[0].GrossAmount != request.ExpectedGross)
                return new(JournalRegistrationError.StaleRevision);

            var yearRow = await db.FiscalYears.AsNoTracking().SingleOrDefaultAsync(y =>
                y.OrganizationId == org && y.Id == request.FiscalYearId, ct);
            var periodRow = await db.FiscalPeriods.AsNoTracking().SingleOrDefaultAsync(p =>
                p.OrganizationId == org && p.FiscalYearId == request.FiscalYearId &&
                p.Month == payment.PaymentDate.Month, ct);
            if (yearRow is null || periodRow is null) return new(JournalRegistrationError.NotFound);
            if (periodRow.LockedAt != null) return new(JournalRegistrationError.PeriodLocked);
            if (yearRow.Year != payment.PaymentDate.Year || periodRow.Revision != r.ExpectedPeriodRevision)
                return new(JournalRegistrationError.StaleRevision);
            if (doc.VatAmount is not decimal vat || allocation.ReleasedAt != null)
                return new(JournalRegistrationError.UnsupportedEvidence);

            var paymentValue = PaymentPersistenceMapper.ToDomain(payment);
            var documentValue = PaymentPersistenceMapper.ToDomain(snapshots[0]);
            var allocationValue = PaymentPersistenceMapper.ToDomain(allocation, paymentValue, documentValue);
            var economic = AccountingEvent.FromSettlement(r.EventId, paymentValue, documentValue, allocationValue);
            var period = AccountingWorkspaceMapper.ToDomain(periodRow, AccountingWorkspaceMapper.ToDomain(yearRow));
            var facts = new CashExpenseFacts(org, doc.Id, doc.Revision, request.ExpectedGross, vat,
                r.DeductibleVat, request.ExpectedExpenseAccount, r.PaymentAccount,
                r.ConfirmedOrdinaryDomesticExpense, r.ConfirmedNoPriorRecognition);
            var recognition = CashRecognitionPolicy.ProposeExpense(r.PostingId, economic, facts, period, r.ExpectedPeriodRevision);
            if (recognition.Error != CashRecognitionError.None || recognition.Proposal is not { } proposal)
                return new(JournalRegistrationError.UnsupportedEvidence);

            // Intermediate writes are invisible outside the transaction. Existing
            // journal admission checks source eligibility, amounts, active links,
            // prior legacy recognition, explicit confirmations and current period.
            db.AccountingEvents.Add(AccountingEventPersistenceMapper.ToRecord(economic, r.ActorId, now));
            await db.SaveChangesAsync(ct);
            var records = AccountingWorkspaceMapper.ToRecords(proposal.Confirm(r.ActorId, now), period);
            db.PostingProposals.Add(records.Header);
            db.PostingProposalLines.AddRange(records.Lines);
            await db.SaveChangesAsync(ct);

            var result = await EfJournalRegistrationStore.RegisterWithinTransactionAsync(db, r, now, ct);
            if (result.Error != JournalRegistrationError.None) return result;
            await tx.CommitAsync(ct);
            return result;
        }
        catch (Exception ex) when (PostgresWriteConflict.IsConflict(ex))
        { return new(JournalRegistrationError.Conflict); }
        catch (Exception ex) when (ex is PostgresException { SqlState: "23514" } ||
            ex is DbUpdateException { InnerException: PostgresException { SqlState: "23514" } } ||
            ex is ArgumentException or InvalidOperationException or OverflowException)
        { return new(JournalRegistrationError.UnsupportedEvidence); }
    }
}
