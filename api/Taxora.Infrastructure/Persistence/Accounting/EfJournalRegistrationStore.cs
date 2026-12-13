using System.Data;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Taxora.Api.Accounting;
using Taxora.Api.Data;
using Taxora.Application.Accounting;
using Taxora.Domain.Accounting;
using Taxora.Domain.Payments;
using Taxora.Infrastructure.Persistence.Payments;

namespace Taxora.Infrastructure.Persistence.Accounting;

// Narrow pilot: a full owner-attested ordinary domestic cash expense without
// active bank links. Never post arbitrary/manual-rule proposals or year-end items.
public sealed class EfJournalRegistrationStore(DbContextOptions<TaxoraDb> options) : IJournalRegistrationStore
{
    public async Task<JournalRegistrationResult> RegisterAsync(RegisterJournalEntryRequest request,
        DateTimeOffset now, CancellationToken ct)
    {
        await using var db = new TaxoraDb(options);
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        try
        {
            var result = await RegisterWithinTransactionAsync(db, request, now, ct);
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
    // Shared admission, not a transaction boundary. Caller owns commit/rollback.
    internal static async Task<JournalRegistrationResult> RegisterWithinTransactionAsync(TaxoraDb db,
        RegisterJournalEntryRequest request, DateTimeOffset now, CancellationToken ct)
    {
        if (db.Database.CurrentTransaction is null)
            throw new InvalidOperationException("Journal admission requires an explicit transaction.");
        var org = request.OrganizationId;
        if (!await db.OrganizationMembers.AnyAsync(m => m.OrganizationId == org &&
            m.UserId == request.ActorId && m.Role == "owner", ct))
            return new(JournalRegistrationError.NotAuthorized);

        var header = await db.PostingProposals.AsNoTracking().SingleOrDefaultAsync(p =>
            p.OrganizationId == org && p.Id == request.PostingId, ct);
        if (header is null) return new(JournalRegistrationError.NotFound);
        if (header.EventId != request.EventId || header.PeriodRevision != request.ExpectedPeriodRevision)
            return new(JournalRegistrationError.StaleRevision);
        if (await db.JournalEntries.AnyAsync(j => j.OrganizationId == org &&
            (j.PostingId == header.Id || j.EventId == header.EventId || j.Id == request.JournalEntryId), ct))
            return new(JournalRegistrationError.AlreadyRegistered);
        if (header.CancelledAt != null || header.RuleVersion != CashRecognitionPolicy.RuleVersion ||
            now < header.ConfirmedAt)
            return new(JournalRegistrationError.UnsupportedEvidence);

        var economicRow = await db.AccountingEvents.AsNoTracking().SingleOrDefaultAsync(e =>
            e.OrganizationId == org && e.Id == header.EventId, ct);
        var yearRow = await db.FiscalYears.AsNoTracking().SingleOrDefaultAsync(y =>
            y.OrganizationId == org && y.Id == header.FiscalYearId, ct);
        var periodRow = await db.FiscalPeriods.AsNoTracking().SingleOrDefaultAsync(p =>
            p.OrganizationId == org && p.FiscalYearId == header.FiscalYearId && p.Month == header.Month, ct);
        if (economicRow is null || yearRow is null || periodRow is null)
            return new(JournalRegistrationError.NotFound);
        if (periodRow.LockedAt != null) return new(JournalRegistrationError.PeriodLocked);
        if (periodRow.Revision != request.ExpectedPeriodRevision ||
            economicRow.DocumentRevision != request.DocumentRevision)
            return new(JournalRegistrationError.StaleRevision);

        var doc = await db.AccountingDocuments.AsNoTracking().SingleOrDefaultAsync(d =>
            d.OrganizationId == org && d.Id == economicRow.DocumentId, ct);
        if (doc is null) return new(JournalRegistrationError.NotFound);
        if (doc.Revision != request.DocumentRevision) return new(JournalRegistrationError.StaleRevision);
        // Same lock as manual-payment correction and existing bank/document guard.
        var locked = await db.AccountingDocuments.Where(d => d.OrganizationId == org &&
            d.Id == doc.Id && d.Revision == request.DocumentRevision)
            .ExecuteUpdateAsync(set => set.SetProperty(d => d.Revision, d => d.Revision), ct);
        if (locked != 1) return new(JournalRegistrationError.Conflict);

        var hint = DocumentAssessment.ReadHint(doc);
        if (!request.Confirmed || !request.ConfirmedCashMethod ||
            !request.ConfirmedOrdinaryDomesticExpense || !request.ConfirmedNoPriorRecognition ||
            doc.Kind is not ("receipt" or "invoice") || doc.Status != "needs_review" ||
            doc.ExcludedAt != null || doc.ReviewedAt != null || doc.PostingJson != null ||
            doc.IncomeStatementJson != null || doc.Currency != "SEK" || doc.AnalysisState != "sorted" ||
            doc.PostingHintState != "done" || OwnerCategoryOverride.Describe(doc) is null ||
            hint?.ExpenseAccount is not string expenseAccount || doc.GrossAmount is not decimal gross ||
            doc.VatAmount is not decimal vat || doc.DocumentDate is not DateOnly documentDate ||
            DocumentAssessment.Evaluate(doc).Validation?.IsStructurallyValid != true)
            return new(JournalRegistrationError.UnsupportedEvidence);
        if (await db.JournalEntries.AnyAsync(j => j.OrganizationId == org && j.DocumentId == doc.Id, ct))
            return new(JournalRegistrationError.AlreadyRegistered);

        var allocation = await db.PaymentAllocations.AsNoTracking().SingleOrDefaultAsync(a =>
            a.OrganizationId == org && a.Id == economicRow.AllocationId, ct);
        var payment = await db.Payments.AsNoTracking().SingleOrDefaultAsync(p =>
            p.OrganizationId == org && p.Id == economicRow.PaymentId, ct);
        var snapshots = await db.SettlementDocuments.AsNoTracking().Where(d =>
            d.OrganizationId == org && d.DocumentId == doc.Id).Take(2).ToArrayAsync(ct);
        if (allocation is null || payment is null || snapshots.Length != 1 ||
            allocation.ReleasedAt != null || allocation.PaymentId != payment.Id ||
            allocation.DocumentId != doc.Id || allocation.DocumentRevision != doc.Revision ||
            allocation.Direction != (int)PaymentDirection.Outgoing || payment.Direction != allocation.Direction ||
            snapshots[0].Direction != allocation.Direction || snapshots[0].Revision != doc.Revision ||
            allocation.Amount != gross || payment.Amount != gross || snapshots[0].GrossAmount != gross ||
            payment.EvidenceId != economicRow.PaymentEvidenceId || payment.EvidenceId != payment.Id ||
            payment.PaymentDate != economicRow.OccurredOn || payment.PaymentDate < documentDate ||
            payment.PaymentDate > DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeBySystemTimeZoneId(now, "Europe/Stockholm").DateTime) ||
            allocation.ConfirmedBy != economicRow.EvidenceConfirmedBy ||
            allocation.ConfirmedAt != economicRow.EvidenceConfirmedAt || now < economicRow.RegisteredAt ||
            !await db.ManualPaymentSources.AnyAsync(s => s.OrganizationId == org &&
                s.PaymentId == payment.Id && s.DocumentId == doc.Id && s.DocumentRevision == doc.Revision &&
                s.Direction == allocation.Direction, ct) ||
            await db.PaymentAllocations.AnyAsync(a => a.OrganizationId == org && a.ReleasedAt == null &&
                a.Id != allocation.Id && (a.DocumentId == doc.Id || a.PaymentId == payment.Id), ct) ||
            await db.BankSettlementSources.AnyAsync(s => s.OrganizationId == org && s.PaymentId == payment.Id, ct) ||
            await db.BankDocumentLinks.AnyAsync(l => l.DocumentId == doc.Id && l.ReleasedAt == null, ct))
            return new(JournalRegistrationError.UnsupportedEvidence);

        var year = AccountingWorkspaceMapper.ToDomain(yearRow);
        var period = AccountingWorkspaceMapper.ToDomain(periodRow, year);
        var economic = AccountingEventPersistenceMapper.ToDomain(economicRow);
        var storedLines = await db.PostingProposalLines.AsNoTracking().Where(l =>
            l.OrganizationId == org && l.PostingId == header.Id).OrderBy(l => l.LineNumber).ToArrayAsync(ct);
        var confirmed = AccountingWorkspaceMapper.ToDomain(header, storedLines, economic, periodRow, year);
        // Recompute from current authoritative facts and explicit owner choices.
        // Matching an arbitrary balanced proposal is not sufficient.
        var facts = new CashExpenseFacts(org, doc.Id, doc.Revision, gross, vat, request.DeductibleVat,
            expenseAccount, request.PaymentAccount, true, true);
        var recognition = CashRecognitionPolicy.ProposeExpense(header.Id, economic, facts, period,
            request.ExpectedPeriodRevision);
        if (recognition.Error != CashRecognitionError.None || recognition.Proposal is not { } expected ||
            expected.AccountingDate != confirmed.Proposal.AccountingDate ||
            !expected.Lines.Select(l => (l.Account, l.Side, l.Amount.Value)).SequenceEqual(
                confirmed.Proposal.Lines.Select(l => (l.Account, l.Side, l.Amount.Value))))
            return new(JournalRegistrationError.UnsupportedEvidence);

        // The database assigns the number while inserting the header. It also
        // serializes admission against the current period and other registrations.
        var registeredAt = AccountingWorkspaceMapper.UtcMicroseconds(now);
        var row = new JournalEntryRecord
        {
            Id = request.JournalEntryId, OrganizationId = org, FiscalYearId = year.Id,
            FiscalYear = year.Year, Month = period.Month, PeriodRevision = period.Revision,
            PostingId = header.Id, EventId = economic.Id, DocumentId = doc.Id,
            DocumentRevision = doc.Revision, PaymentId = economic.PaymentId,
            PaymentEvidenceId = economic.PaymentEvidenceId, AllocationId = economic.AllocationId,
            AccountingDate = expected.AccountingDate, EconomicDate = economic.OccurredOn,
            Description = request.Description, RuleVersion = expected.RuleVersion,
            ConfirmedBy = confirmed.ConfirmedBy, ConfirmedAt = confirmed.ConfirmedAt,
            RegisteredBy = request.ActorId, RegisteredAt = registeredAt,
            TotalDebit = expected.TotalDebit, TotalCredit = expected.TotalCredit
        };
        db.JournalEntries.Add(row);
        await db.SaveChangesAsync(ct);
        // Prepare the immutable domain snapshot only after obtaining the real number.
        var entry = JournalEntry.PrepareRegistration(row.Id, confirmed, period,
            request.ExpectedPeriodRevision, row.RegistrationNumber, row.Description, request.ActorId, registeredAt);
        db.JournalEntryLines.AddRange(entry.Lines.Select((line, i) => new JournalEntryLineRecord
        {
            OrganizationId = org, JournalEntryId = entry.Id, LineNumber = i + 1,
            Account = line.Account, Side = (int)line.Side, Amount = line.Amount.Value
        }));
        await db.SaveChangesAsync(ct);
        return new(JournalRegistrationError.None, entry.Id, entry.RegistrationNumber);
    }
}
