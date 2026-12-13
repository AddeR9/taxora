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

// Internal pilot only. Same open month and explicit current correction date;
// no period or VAT return status is inferred. Do not expose before tax-period
// policy and source lifecycle/read models have been completed.
public sealed class EfJournalCorrectionStore(DbContextOptions<TaxoraDb> options) : IJournalCorrectionStore
{
    public async Task<JournalCorrectionResult> RegisterAsync(RegisterJournalReversalRequest request,
        ReplaceJournalEntryRequest? replacement, DateTimeOffset now, CancellationToken ct)
    {
        await using var db = new TaxoraDb(options);
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var org = request.OrganizationId;
        try
        {
            if (!await db.OrganizationMembers.AnyAsync(m => m.OrganizationId == org &&
                m.UserId == request.ActorId && m.Role == "owner", ct))
                return new(JournalCorrectionError.NotAuthorized);
            var row = await db.JournalEntries.AsNoTracking().SingleOrDefaultAsync(j =>
                j.OrganizationId == org && j.Id == request.OriginalEntryId, ct);
            if (row is null) return new(JournalCorrectionError.NotFound);
            if (await db.JournalReversals.AnyAsync(r => r.OrganizationId == org &&
                r.OriginalEntryId == row.Id, ct))
                return new(JournalCorrectionError.AlreadyReversed);
            var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeBySystemTimeZoneId(now, "Europe/Stockholm").DateTime);
            if (row.RuleVersion != CashRecognitionPolicy.RuleVersion ||
                request.AccountingDate != today || row.FiscalYear != today.Year || row.Month != today.Month ||
                now < row.RegisteredAt || !request.Confirmed)
                return new(JournalCorrectionError.UnsupportedCorrection);

            var yearRow = await db.FiscalYears.AsNoTracking().SingleOrDefaultAsync(y =>
                y.OrganizationId == org && y.Id == row.FiscalYearId, ct);
            var periodRow = await db.FiscalPeriods.AsNoTracking().SingleOrDefaultAsync(p =>
                p.OrganizationId == org && p.FiscalYearId == row.FiscalYearId && p.Month == row.Month, ct);
            var eventRow = await db.AccountingEvents.AsNoTracking().SingleOrDefaultAsync(e =>
                e.OrganizationId == org && e.Id == row.EventId, ct);
            if (yearRow is null || periodRow is null || eventRow is null)
                return new(JournalCorrectionError.NotFound);
            if (periodRow.LockedAt != null) return new(JournalCorrectionError.PeriodLocked);
            if (periodRow.Revision != request.ExpectedPeriodRevision || row.PeriodRevision != periodRow.OpenRevision)
                return new(JournalCorrectionError.StaleRevision);

            var year = AccountingWorkspaceMapper.ToDomain(yearRow);
            var period = AccountingWorkspaceMapper.ToDomain(periodRow, year);
            var economic = AccountingEventPersistenceMapper.ToDomain(eventRow);
            // Rehydrate from immutable journal lines, never from a current or
            // possibly amended proposal. Check the original source snapshot.
            if (year.Year != row.FiscalYear || economic.DocumentId != row.DocumentId ||
                economic.DocumentRevision != row.DocumentRevision || economic.PaymentId != row.PaymentId ||
                economic.PaymentEvidenceId != row.PaymentEvidenceId || economic.AllocationId != row.AllocationId ||
                economic.OccurredOn != row.EconomicDate || economic.Amount.Value != row.TotalDebit ||
                row.TotalDebit != row.TotalCredit || economic.Direction != PaymentDirection.Outgoing ||
                row.AccountingDate != economic.OccurredOn)
                return new(JournalCorrectionError.UnsupportedCorrection);
            var lines = await db.JournalEntryLines.AsNoTracking().Where(l => l.OrganizationId == org &&
                l.JournalEntryId == row.Id).OrderBy(l => l.LineNumber).ToArrayAsync(ct);
            if (lines.Length is < 2 or > 1000 || lines.Where((l,i) => l.LineNumber != i+1).Any())
                return new(JournalCorrectionError.UnsupportedCorrection);
            var proposal = new Posting(row.PostingId, economic, row.AccountingDate, row.RuleVersion,
                lines.Select(l => new PostingLine(l.Account, (PostingSide)l.Side, new SekAmount(l.Amount))).ToArray());
            var original = JournalEntry.PrepareRegistration(row.Id, proposal.Confirm(row.ConfirmedBy,row.ConfirmedAt),
                period, row.PeriodRevision, row.RegistrationNumber, row.Description, row.RegisteredBy,row.RegisteredAt);

            if (replacement is not null)
            {
                if (replacement.Correction != request || !replacement.ConfirmedUnchangedPaymentAndVat)
                    return new(JournalCorrectionError.UnsupportedCorrection);
                // Reclassification is of the same original, full payment only.
                // Keep source locks consistent with the normal registration path.
                var doc = await db.AccountingDocuments.AsNoTracking().SingleOrDefaultAsync(d =>
                    d.OrganizationId == org && d.Id == original.DocumentId, ct);
                if (doc is null) return new(JournalCorrectionError.NotFound);
                if (doc.Revision != original.DocumentRevision) return new(JournalCorrectionError.StaleRevision);
                var locked = await db.AccountingDocuments.Where(d => d.OrganizationId == org &&
                    d.Id == doc.Id && d.Revision == original.DocumentRevision)
                    .ExecuteUpdateAsync(set => set.SetProperty(d => d.Revision, d => d.Revision), ct);
                if (locked != 1) return new(JournalCorrectionError.Conflict);

                var allocation = await db.PaymentAllocations.AsNoTracking().SingleOrDefaultAsync(a =>
                    a.OrganizationId == org && a.Id == original.AllocationId, ct);
                var payment = await db.Payments.AsNoTracking().SingleOrDefaultAsync(p =>
                    p.OrganizationId == org && p.Id == original.PaymentId, ct);
                var deductible = original.Lines.Where(l=>l.Account=="2641").Sum(l=>l.Debit);
                if (doc.Kind is not ("receipt" or "invoice") || doc.Status != "needs_review" ||
                    doc.ExcludedAt != null || doc.ReviewedAt != null || doc.PostingJson != null ||
                    doc.IncomeStatementJson != null || doc.Currency != "SEK" || doc.AnalysisState != "sorted" ||
                    doc.PostingHintState != "done" || OwnerCategoryOverride.Describe(doc) is null ||
                    DocumentAssessment.Evaluate(doc).Validation?.IsStructurallyValid != true ||
                    doc.GrossAmount != original.TotalDebit || doc.VatAmount is not decimal statedVat || statedVat < deductible ||
                    allocation is null || payment is null || allocation.ReleasedAt != null ||
                    allocation.PaymentId != payment.Id || allocation.DocumentId != doc.Id ||
                    allocation.DocumentRevision != doc.Revision || allocation.Amount != original.TotalDebit ||
                    payment.Amount != original.TotalDebit || payment.PaymentDate != original.EconomicDate ||
                    allocation.Direction != (int)PaymentDirection.Outgoing || payment.Direction != allocation.Direction ||
                    payment.EvidenceId != original.PaymentEvidenceId || payment.EvidenceId != payment.Id ||
                    !await db.ManualPaymentSources.AnyAsync(s => s.OrganizationId == org && s.PaymentId == payment.Id &&
                        s.DocumentId == doc.Id && s.DocumentRevision == doc.Revision && s.Direction == allocation.Direction, ct) ||
                    await db.PaymentAllocations.AnyAsync(a => a.OrganizationId == org && a.ReleasedAt == null &&
                        a.Id != allocation.Id && (a.DocumentId == doc.Id || a.PaymentId == payment.Id),ct) ||
                    await db.BankSettlementSources.AnyAsync(s => s.OrganizationId == org && s.PaymentId == payment.Id,ct) ||
                    await db.BankDocumentLinks.AnyAsync(l => l.DocumentId == doc.Id && l.ReleasedAt == null,ct))
                    return new(JournalCorrectionError.UnsupportedCorrection);
                _ = JournalReplacement.BuildLines(original, replacement.ExpenseAccount);
            }

            var registeredAt = AccountingWorkspaceMapper.UtcMicroseconds(now);
            var reversal = new JournalReversalRecord
            {
                Id = request.ReversalId, OrganizationId = org, OriginalEntryId = original.Id,
                OriginalFiscalYearId = original.FiscalYearId, OriginalRegistrationNumber = original.RegistrationNumber,
                FiscalYearId = year.Id, FiscalYear = year.Year, Month = period.Month, PeriodRevision = period.Revision,
                AccountingDate = request.AccountingDate, Reason = request.Reason, RegisteredBy = request.ActorId,
                RegisteredAt = registeredAt, TotalDebit = original.TotalCredit, TotalCredit = original.TotalDebit,
                ReplacementRequired = replacement is not null
            };
            db.JournalReversals.Add(reversal);
            await db.SaveChangesAsync(ct);
            var prepared = JournalReversal.PrepareRegistration(reversal.Id,original,period,request.ExpectedPeriodRevision,
                reversal.RegistrationNumber,request.AccountingDate,request.Reason,request.ActorId,registeredAt);
            db.JournalReversalLines.AddRange(prepared.Lines.Select((l,i)=>new JournalReversalLineRecord
            {
                OrganizationId=org,JournalReversalId=prepared.Id,LineNumber=i+1,
                Account=l.Account,Side=(int)l.Side,Amount=l.Amount.Value
            }));
            await db.SaveChangesAsync(ct);
            JournalReplacementRecord? replacementRow = null;
            if (replacement is not null)
            {
                replacementRow = new JournalReplacementRecord
                {
                    Id=replacement.ReplacementId,OrganizationId=org,FiscalYearId=year.Id,
                    ReversalId=reversal.Id,ExpenseAccount=replacement.ExpenseAccount
                };
                db.JournalReplacements.Add(replacementRow);
                await db.SaveChangesAsync(ct);
            }
            await tx.CommitAsync(ct);
            return new(JournalCorrectionError.None,reversal.Id,reversal.RegistrationNumber,
                replacementRow?.Id,replacementRow?.RegistrationNumber);
        }
        catch (Exception ex) when (PostgresWriteConflict.IsConflict(ex))
        { return new(JournalCorrectionError.Conflict); }
        catch (Exception ex) when (ex is PostgresException { SqlState: "23514" } ||
            ex is DbUpdateException { InnerException: PostgresException { SqlState: "23514" } } ||
            ex is ArgumentException or InvalidOperationException or OverflowException)
        { return new(JournalCorrectionError.UnsupportedCorrection); }
    }
}
