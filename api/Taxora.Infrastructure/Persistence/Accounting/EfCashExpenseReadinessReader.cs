using System.Data;
using Microsoft.EntityFrameworkCore;
using Taxora.Api.Accounting;
using Taxora.Api.Data;
using Taxora.Application.Accounting;
using Taxora.Domain.Accounting;

namespace Taxora.Infrastructure.Persistence.Accounting;

// One consistent, tenant-scoped snapshot. No implicit settlement, fiscal year
// creation, proposal or posting. Missing and foreign IDs are indistinguishable.
public sealed class EfCashExpenseReadinessReader(DbContextOptions<TaxoraDb> options) : ICashExpenseReadinessReader
{
    public async Task<CashExpenseReadinessResult> ReadAsync(GetCashExpenseReadinessRequest request,
        DateTimeOffset now, CancellationToken ct)
    {
        await using var db = new TaxoraDb(options);
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        var org = request.OrganizationId;
        if (!await db.OrganizationMembers.AsNoTracking().AnyAsync(m => m.OrganizationId == org &&
            m.UserId == request.ActorId && (m.Role == "owner" || m.Role == "admin" || m.Role == "viewer"), ct))
            return new(CashExpenseReadinessError.NotAuthorized);

        var requested = request.DocumentIds.ToArray();
        var documents = await db.AccountingDocuments.AsNoTracking().Where(d =>
            d.OrganizationId == org && requested.Contains(d.Id)).ToDictionaryAsync(d => d.Id, ct);
        var ids = documents.Keys.ToArray();
        var journal = await db.JournalEntries.AsNoTracking().Where(j =>
            j.OrganizationId == org && ids.Contains(j.DocumentId)).ToListAsync(ct);
        var entryIds = journal.Select(j => j.Id).ToArray();
        var reversals = await db.JournalReversals.AsNoTracking().Where(r =>
            r.OrganizationId == org && entryIds.Contains(r.OriginalEntryId)).ToListAsync(ct);
        var reversalIds = reversals.Select(r => r.Id).ToArray();
        var replacements = await db.JournalReplacements.AsNoTracking().Where(p =>
            p.OrganizationId == org && reversalIds.Contains(p.ReversalId)).ToListAsync(ct);

        var allocations = await db.PaymentAllocations.AsNoTracking().Where(a =>
            a.OrganizationId == org && a.ReleasedAt == null && ids.Contains(a.DocumentId)).ToListAsync(ct);
        var paymentIds = allocations.Select(a => a.PaymentId).Distinct().ToArray();
        var payments = await db.Payments.AsNoTracking().Where(p =>
            p.OrganizationId == org && paymentIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, ct);
        var allPaymentAllocations = await db.PaymentAllocations.AsNoTracking().Where(a =>
            a.OrganizationId == org && a.ReleasedAt == null && paymentIds.Contains(a.PaymentId)).ToListAsync(ct);
        var manualSources = await db.ManualPaymentSources.AsNoTracking().Where(s =>
            s.OrganizationId == org && paymentIds.Contains(s.PaymentId)).ToListAsync(ct);
        var bankSources = await db.BankSettlementSources.AsNoTracking().Where(s =>
            s.OrganizationId == org && paymentIds.Contains(s.PaymentId)).Select(s => s.PaymentId).ToListAsync(ct);
        var bankLinked = await db.BankDocumentLinks.AsNoTracking().Where(l =>
            ids.Contains(l.DocumentId) && l.ReleasedAt == null).Select(l => l.DocumentId).Distinct().ToListAsync(ct);
        var snapshots = await db.SettlementDocuments.AsNoTracking().Where(s =>
            s.OrganizationId == org && ids.Contains(s.DocumentId)).ToListAsync(ct);
        var allocationIds = allocations.Select(a => a.Id).ToArray();
        var events = await db.AccountingEvents.AsNoTracking().Where(e =>
            e.OrganizationId == org && allocationIds.Contains(e.AllocationId)).Select(e => e.AllocationId).ToListAsync(ct);
        var years = payments.Values.Select(p => p.PaymentDate.Year).Distinct().ToArray();
        var fiscalYears = await db.FiscalYears.AsNoTracking().Where(y =>
            y.OrganizationId == org && years.Contains(y.Year)).ToListAsync(ct);
        var fiscalYearIds = fiscalYears.Select(y => y.Id).ToArray();
        var periods = await db.FiscalPeriods.AsNoTracking().Where(p =>
            p.OrganizationId == org && fiscalYearIds.Contains(p.FiscalYearId)).ToListAsync(ct);

        var profileRows = await db.OrganizationAccountingProfiles.AsNoTracking().Where(p =>
            p.OrganizationId == org && fiscalYearIds.Contains(p.FiscalYearId)).ToListAsync(ct);
        var latestProfiles = profileRows.GroupBy(p => p.FiscalYearId)
            .ToDictionary(g => g.Key,g => g.OrderByDescending(p => p.Version).First());

        var sourceKnowledge = await BankPaymentSourceKnowledgeQuery.ReadAsync(db,org,documents.Values,now,ct);

        var journalByDoc = journal.ToLookup(j => j.DocumentId);
        var reversalByEntry = reversals.ToLookup(r => r.OriginalEntryId);
        var replacementByReversal = replacements.ToLookup(p => p.ReversalId);
        var allocationsByDoc = allocations.ToLookup(a => a.DocumentId);
        var allocationsByPayment = allPaymentAllocations.ToLookup(a => a.PaymentId);
        var manualByPayment = manualSources.ToLookup(s => s.PaymentId);
        var snapshotByDoc = snapshots.ToLookup(s => s.DocumentId);
        var bankPayments = bankSources.ToHashSet();
        var bankDocs = bankLinked.ToHashSet();
        var existingEvents = events.ToHashSet();
        var yearByNumber = fiscalYears.ToLookup(y => y.Year);
        var periodsByMonth = periods.ToLookup(p => (p.FiscalYearId,p.Month));
        var today = CashExpenseAdmissionEvidence.Today(now);
        var items = new List<CashExpenseReadinessItem>(requested.Length);

        foreach (var id in requested)
        {
            if (!documents.TryGetValue(id,out var doc))
            {
                items.Add(new(id,null,CashExpenseReadinessState.NotFound,
                    CashExpenseReadinessReason.MissingOrInaccessibleDocument));
                continue;
            }

            var hint = DocumentAssessment.ReadHint(doc)?.ExpenseAccount;
            CashExpenseReadinessItem Item(CashExpenseReadinessState state, CashExpenseReadinessReason reason,
                PaymentAllocationRecord? allocation = null, PaymentRecord? payment = null,
                FiscalYearRecord? year = null, FiscalPeriodRecord? period = null) =>
                new(id,doc.Revision,state,reason,payment?.PaymentDate,doc.GrossAmount,doc.VatAmount,
                    hint,allocation?.Id,payment?.Id,year?.Id,period?.Revision);

            // Immutable history takes precedence over current mutable draft flags.
            // More than one original is not resolved by guessing.
            var entries = journalByDoc[id].ToArray();
            if (entries.Length > 1)
            {
                items.Add(Item(CashExpenseReadinessState.SystemReview,CashExpenseReadinessReason.LegacyRecognition));
                continue;
            }
            if (entries.Length == 1)
            {
                var j = entries[0];
                var reversal = reversalByEntry[j.Id].SingleOrDefault();
                var replacement = reversal is null ? null : replacementByReversal[reversal.Id].SingleOrDefault();
                var reversed = reversal is not null && replacement is null;
                items.Add(new(id,j.DocumentRevision,reversed ? CashExpenseReadinessState.Reversed :
                    CashExpenseReadinessState.Booked,reversed ? CashExpenseReadinessReason.DefinitiveReversal :
                    CashExpenseReadinessReason.DefinitiveEntry,j.EconomicDate,j.TotalDebit,
                    JournalEntryId:j.Id,RegistrationNumber:j.RegistrationNumber,
                    ReversalId:reversal?.Id,ReplacementId:replacement?.Id));
                continue;
            }
            if (doc.ExcludedAt != null || doc.Status == "excluded")
            { items.Add(Item(CashExpenseReadinessState.Excluded,CashExpenseReadinessReason.ExcludedDocument)); continue; }
            if (doc.PostingJson != null || doc.ReviewedAt != null || doc.Status == "reviewed")
            { items.Add(Item(CashExpenseReadinessState.SystemReview,CashExpenseReadinessReason.LegacyRecognition)); continue; }
            if (doc.AnalysisState is "queued" or "processing" || doc.PostingHintState is "queued" or "processing")
            { items.Add(Item(CashExpenseReadinessState.Processing,CashExpenseReadinessReason.AnalysisPending)); continue; }
            if (doc.Kind is not ("receipt" or "invoice") || doc.IncomeStatementJson != null ||
                doc.AnalysisState is "manual_akarnet" or "income_review")
            { items.Add(Item(CashExpenseReadinessState.OutsidePilot,CashExpenseReadinessReason.NonOrdinaryDocument)); continue; }
            if (doc.DocumentDate is null || string.IsNullOrWhiteSpace(doc.Supplier) || doc.Currency is null ||
                doc.GrossAmount is null || doc.VatAmount is null)
            { items.Add(Item(CashExpenseReadinessState.NeedsEvidence,CashExpenseReadinessReason.MissingDocumentFacts)); continue; }
            if (doc.AnalysisState != "sorted" || doc.PostingHintState != "done" || hint is null)
            { items.Add(Item(CashExpenseReadinessState.SystemReview,CashExpenseReadinessReason.AnalysisOrClassificationUnresolved)); continue; }
            if (!CashExpenseAdmissionEvidence.IsOrdinaryDocument(doc))
            { items.Add(Item(CashExpenseReadinessState.OutsidePilot,CashExpenseReadinessReason.UnsupportedDocumentTreatment)); continue; }

            var active = allocationsByDoc[id].ToArray();
            if (bankDocs.Contains(id) || active.Any(activeAllocation => bankPayments.Contains(activeAllocation.PaymentId)))
            { items.Add(Item(CashExpenseReadinessState.OutsidePilot,CashExpenseReadinessReason.BankLinkedPayment)); continue; }
            if (active.Length == 0)
            { items.Add(Item(CashExpenseReadinessState.AwaitingPayment,CashExpenseReadinessReason.NoConfirmedPayment)); continue; }
            if (active.Length != 1 || allocationsByPayment[active[0].PaymentId].Count() != 1)
            { items.Add(Item(CashExpenseReadinessState.OutsidePilot,CashExpenseReadinessReason.MultipleAllocations)); continue; }
            var a = active[0];
            payments.TryGetValue(a.PaymentId,out var p);
            var sourceSnapshots = snapshotByDoc[id].ToArray();
            if (p is null || sourceSnapshots.Length != 1 ||
                !CashExpenseAdmissionEvidence.IsFullManualSettlement(doc,a,p,sourceSnapshots[0],today) ||
                a.ConfirmedAt > now)
            { items.Add(Item(CashExpenseReadinessState.SystemReview,CashExpenseReadinessReason.SettlementMismatch,a,p)); continue; }
            if (!manualByPayment[p.Id].Any(s => s.DocumentId == id &&
                s.DocumentRevision == doc.Revision && s.Direction == a.Direction))
            { items.Add(Item(CashExpenseReadinessState.OutsidePilot,CashExpenseReadinessReason.UnsupportedPaymentSource,a,p)); continue; }
            if (existingEvents.Contains(a.Id))
            { items.Add(Item(CashExpenseReadinessState.SystemReview,CashExpenseReadinessReason.ExistingAccountingEvent,a,p)); continue; }

            var year = yearByNumber[p.PaymentDate.Year].SingleOrDefault();
            var period = year is null ? null : periodsByMonth[(year.Id,p.PaymentDate.Month)].SingleOrDefault();
            if (year is null || period is null)
            { items.Add(Item(CashExpenseReadinessState.SystemReview,CashExpenseReadinessReason.MissingFiscalPeriod,a,p,year)); continue; }
            if (period.LockedAt != null)
            { items.Add(Item(CashExpenseReadinessState.SystemReview,CashExpenseReadinessReason.LockedFiscalPeriod,a,p,year,period)); continue; }

            // Verified payment evidence alone cannot establish accounting method,
            // deductibility, payment account or previous external recognition.
            // There is no authoritative treatment decision source in this pilot yet.
            var context = new CashExpenseTreatmentContext(org,doc.Id,doc.Revision,p.Id,a.Id,
                year.Id,period.Revision,p.PaymentDate,doc.GrossAmount!.Value,doc.VatAmount!.Value,hint!);
            // Reuse only the applicable owner-attested yearly method. VAT
            // registration and period are not proof of receipt deductibility.
            var method = latestProfiles.TryGetValue(year.Id,out var profile) && profile.AttestedAt <= now
                ? EfOrganizationAccountingProfileStore.ToDomain(profile,year.Year).MethodEvidence(context) : null;
            var treatment = CashExpenseTreatmentPolicy.Assess(context,
                method is null ? Array.Empty<VerifiedCashExpenseTreatmentFacts>() : new[] { method });
            items.Add(Item(CashExpenseReadinessState.EvidenceComplete,
                CashExpenseReadinessReason.AccountingTreatmentNotEstablished,a,p,year,period)
                with { Treatment = treatment });
        }
        await tx.CommitAsync(ct);
        // Source observations are explanatory only. The bank-linked pilot
        // exclusion remains in force; never feed a suggestion to the writer.
        var projected = items.Select(item => item.State is CashExpenseReadinessState.Booked or
            CashExpenseReadinessState.Reversed or CashExpenseReadinessState.Excluded ? item :
            sourceKnowledge.TryGetValue(item.DocumentId,out var source) ? item with {PaymentSource=source} : item).ToArray();
        return new(CashExpenseReadinessError.None,Array.AsReadOnly(projected));
    }
}
