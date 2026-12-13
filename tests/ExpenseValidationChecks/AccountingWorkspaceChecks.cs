using Microsoft.EntityFrameworkCore;
using Taxora.Api.Data;
using Taxora.Application.Accounting;
using Taxora.Application.Payments;
using Taxora.Domain.Accounting;
using Taxora.Infrastructure.Persistence.Accounting;
using Taxora.Infrastructure.Persistence.Payments;

internal static class AccountingWorkspaceChecks
{
    private static void Check(bool condition, string name)
    {
        if (!condition) throw new Exception("Failed: " + name);
    }

    public static async Task RunAsync(DbContextOptions<TaxoraDb> options, Guid org,
        Guid owner, Guid viewer, Guid outsider, AccountingEvent priorEvent)
    {
        var ct = CancellationToken.None;
        var clock = TimeProvider.System;
        var account = new BankImportAccount { OrganizationId = org, CreatedByUserId = owner,
            Label = "Workspace CI", NormalizedLabel = "workspace-ci", Kind = "business" };
        var batch = new BankImportBatch { AccountId = account.Id, CreatedByUserId = owner,
            Fingerprint = "workspace-ci-fixture", PeriodStart = new DateOnly(2026, 10, 1),
            PeriodEnd = new DateOnly(2026, 10, 31), RowCount = 2 };
        var bank = new BankImportTransaction { BatchId = batch.Id, RowNumber = 1,
            BookingDate = new DateOnly(2026, 10, 5), Amount = -123.45m, Description = "CI invoice" };
        var doc = new AccountingDocument
        {
            OrganizationId = org, UploadedByUserId = owner, FileName = "ci-invoice.pdf",
            ContentType = "application/pdf", ObjectKey = Guid.NewGuid().ToString(),
            Sha256 = Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N"),
            Kind = "invoice", AnalysisState = "manual", Revision = Guid.NewGuid(), Currency = "SEK",
            GrossAmount = 123.45m, VatAmount = 0m, Supplier = "CI supplier",
            DocumentDate = new DateOnly(2026, 9, 25), Period = new DateOnly(2026, 9, 1)
        };
        var review = new BankTransactionReview { TransactionId = bank.Id, Version = 1,
            Decision = "business", BusinessAmount = 123.45m, ReviewedByUserId = owner };
        var link = new BankDocumentLink { TransactionId = bank.Id, DocumentId = doc.Id,
            ReviewVersion = review.Version, DocumentRevision = doc.Revision, ConfirmedByUserId = owner };
        await using (var seed = new TaxoraDb(options))
        {
            seed.BankImportAccounts.Add(account);
            seed.BankImportBatches.Add(batch);
            seed.BankImportTransactions.Add(bank);
            seed.AccountingDocuments.Add(doc);
            seed.BankTransactionReviews.Add(review);
            seed.BankDocumentLinks.Add(link);
            await seed.SaveChangesAsync(ct);
        }

        var bridge = new ImportVerifiedBankSettlement(new EfVerifiedBankSettlementStore(options), clock);
        var request = new ImportVerifiedBankSettlementRequest(org, owner, link.Id, bank.Id,
            doc.Id, doc.Revision, 1, new DateOnly(2026, 10, 3), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), true);
        Task<BankSettlementImportResult> Import(ImportVerifiedBankSettlementRequest r) => bridge.ExecuteAsync(r, ct);
        Check((await Import(request with { Confirmed = false })).Error == BankSettlementImportError.InvalidRequest,
            "bank bridge explicit verification");
        Check((await Import(request with { ActorId = viewer })).Error == BankSettlementImportError.NotAuthorized,
            "bank bridge viewer denied");
        Check((await Import(request with { ActorId = outsider })).Error == BankSettlementImportError.NotAuthorized,
            "bank bridge foreign actor denied");
        Check((await Import(request with { ReviewVersion = 2 })).Error == BankSettlementImportError.SourceChanged,
            "bank bridge stale review rejected");
        Check((await Import(request with { DocumentRevision = Guid.NewGuid() })).Error == BankSettlementImportError.SourceChanged,
            "bank bridge stale document rejected");
        Check((await Import(request)).Error == BankSettlementImportError.None, "verified bank match imported atomically");
        Check((await Import(request with { PaymentId = Guid.NewGuid(), AllocationId = Guid.NewGuid(),
            EventId = Guid.NewGuid() })).Error == BankSettlementImportError.AlreadyImported, "bank evidence unique");
        await using var read = new TaxoraDb(options);
        var economicRow = await read.AccountingEvents.AsNoTracking().SingleAsync(e => e.Id == request.EventId, ct);
        var economic = AccountingEventPersistenceMapper.ToDomain(economicRow);
        var evidence = await read.BankSettlementSources.AsNoTracking().SingleAsync(s => s.PaymentId == request.PaymentId, ct);
        Check(economic.Amount.Value == 123.45m && economic.OccurredOn == request.VerifiedPaymentDate &&
            economic.OccurredOn != bank.BookingDate && economic.OccurredOn != doc.DocumentDate &&
            economic.DocumentRevision == doc.Revision && evidence.LinkId == link.Id &&
            evidence.TransactionId == bank.Id && evidence.ReviewVersion == 1, "verified date and exact source retained");

        var workspace = new AccountingWorkspace(new EfAccountingWorkspaceStore(options), clock);
        var yearId = Guid.NewGuid();
        var open = new OpenFiscalYearRequest(org, owner, yearId, 2026, true);
        Check((await workspace.OpenYearAsync(open with { ActorId = viewer }, ct)).Error ==
            AccountingWorkspaceError.NotAuthorized, "viewer cannot open year");
        Check((await workspace.OpenYearAsync(open, ct)).Error == AccountingWorkspaceError.None, "open calendar year");
        Check((await workspace.OpenYearAsync(open with { FiscalYearId = Guid.NewGuid() }, ct)).Error ==
            AccountingWorkspaceError.AlreadyExists, "one calendar year per organization");
        var yearRow = await read.FiscalYears.AsNoTracking().SingleAsync(y => y.Id == yearId, ct);
        var year = AccountingWorkspaceMapper.ToDomain(yearRow);
        var periods = await read.FiscalPeriods.AsNoTracking().Where(p => p.FiscalYearId == yearId).ToListAsync(ct);
        Check(periods.Count == 12 && periods.Select(p => p.Month).Order().SequenceEqual(Enumerable.Range(1, 12)),
            "all twelve months created atomically");
        var october = periods.Single(p => p.Month == 10);
        var november = periods.Single(p => p.Month == 11);
        PostingLine[] Lines(decimal amount) => [new("5010", PostingSide.Debit, new(amount)),
            new("1930", PostingSide.Credit, new(amount))];
        var proposal = new SavePostingProposalRequest(org, owner, economic.Id, Guid.NewGuid(), yearId, 10,
            october.Revision, new DateOnly(2026, 10, 3), "ci-explicit-v1", Lines(economic.Amount.Value), true);
        Task<AccountingWorkspaceResult> Save(SavePostingProposalRequest r) => workspace.SaveProposalAsync(r, ct);
        Check((await Save(proposal with { ActorId = viewer })).Error == AccountingWorkspaceError.NotAuthorized,
            "viewer cannot save proposal");
        Check((await Save(proposal with { AccountingDate = new DateOnly(2026, 9, 30) })).Error ==
            AccountingWorkspaceError.InvalidProposal, "explicit date outside period blocked");
        Check((await Save(proposal with { ExpectedRevision = Guid.NewGuid() })).Error ==
            AccountingWorkspaceError.StaleRevision, "stale period blocked");
        Check((await Save(proposal with { Lines = [new("5010", PostingSide.Debit, new(123.45m)),
            new("1930", PostingSide.Credit, new(1m))] })).Error == AccountingWorkspaceError.InvalidProposal,
            "unbalanced proposal rejected");
        Check((await Save(proposal with { Lines = Lines(1m) })).Error == AccountingWorkspaceError.InvalidProposal,
            "balanced but wrong gross rejected");
        Check((await Save(proposal)).Error == AccountingWorkspaceError.None, "confirmed proposal saved");
        Check((await Save(proposal with { PostingId = Guid.NewGuid() })).Error ==
            AccountingWorkspaceError.AlreadyExists, "one confirmed proposal per event");
        await JournalPersistenceChecks.RunAsync(options, org, proposal.PostingId, owner, viewer);
        var locking = new LockFiscalPeriodRequest(org, owner, yearId, 10, october.Revision, Guid.NewGuid(), true);
        Check((await workspace.LockPeriodAsync(locking with { ExpectedRevision = Guid.NewGuid() }, ct)).Error ==
            AccountingWorkspaceError.StaleRevision, "stale lock revision rejected");
        Check((await workspace.LockPeriodAsync(locking, ct)).Error == AccountingWorkspaceError.None, "internal period lock saved");
        var lockedRow = await read.FiscalPeriods.AsNoTracking().SingleAsync(p => p.FiscalYearId == yearId && p.Month == 10, ct);
        Check(lockedRow.OpenRevision == october.Revision && lockedRow.Revision == locking.NewRevision &&
            lockedRow.LockedBy == owner && lockedRow.LockedAt.HasValue, "original revision and lock audit retained");
        // A locked original remains immutable; correction goes to a later open month.
        var originalJournal = await read.JournalEntries.AsNoTracking().SingleAsync(j =>
            j.OrganizationId == org && j.PostingId == proposal.PostingId, ct);
        await JournalReversalPersistenceChecks.RunAsync(options, originalJournal, november, owner, viewer, 2);
        // A correction in a later open month retains the original reference even
        // when the original is outside the requested month.
        var journalQuery = new GetAccountingJournal(new EfAccountingJournalReader(options));
        var octJournal = await journalQuery.ExecuteAsync(new(org,owner,2026,10),ct);
        var novJournal = await journalQuery.ExecuteAsync(new(org,owner,2026,11),ct);
        Check(octJournal.Error == AccountingJournalError.None && novJournal.Error == AccountingJournalError.None &&
            octJournal.Page!.Entries.Count == 1 && novJournal.Page!.Entries.Count == 1,
            "journal month filters use each entry accounting date");
        var oldEntry = octJournal.Page!.Entries.Single();
        var laterReversal = novJournal.Page!.Entries.Single();
        Check(oldEntry.Id == originalJournal.Id && laterReversal.Kind == JournalEntryKind.Reversal &&
            laterReversal.OriginalEntryId == oldEntry.Id && oldEntry.ReversalId == laterReversal.Id,
            "correction links survive filtering across months");
        Check((await journalQuery.ExecuteAsync(new(org,outsider,2026),ct)).Error == AccountingJournalError.NotAuthorized,
            "existing outsider user cannot read journal");

        var header = await read.PostingProposals.AsNoTracking().SingleAsync(p => p.Id == proposal.PostingId, ct);
        var lines = await read.PostingProposalLines.AsNoTracking().Where(l => l.PostingId == header.Id).ToArrayAsync(ct);
        var restored = AccountingWorkspaceMapper.ToDomain(header, lines, economic, lockedRow, year);
        Check(restored.Proposal.TotalDebit == 123.45m && restored.Proposal.TotalCredit == 123.45m &&
            restored.Proposal.Lines[0].Account == "5010" && restored.ConfirmedBy == owner,
            "historical proposal remains readable after lock");
        var second = proposal with { EventId = priorEvent.Id, PostingId = Guid.NewGuid(),
            ExpectedRevision = locking.NewRevision, Lines = Lines(priorEvent.Amount.Value) };
        Check((await Save(second)).Error == AccountingWorkspaceError.PeriodLocked, "locked period rejects new proposal");

        // A save and lock may both succeed only if the save serializes before the lock.
        var raceProposal = second with { Month = 11, ExpectedRevision = november.Revision,
            AccountingDate = new DateOnly(2026, 11, 1) };
        var raceLock = new LockFiscalPeriodRequest(org, owner, yearId, 11, november.Revision, Guid.NewGuid(), true);
        var saveTask = Save(raceProposal);
        var lockTask = workspace.LockPeriodAsync(raceLock, ct);
        await Task.WhenAll(saveTask, lockTask);
        var saved = await saveTask;
        var locked = await lockTask;
        Check(saved.Error is AccountingWorkspaceError.None or AccountingWorkspaceError.Conflict or
            AccountingWorkspaceError.StaleRevision or AccountingWorkspaceError.PeriodLocked,
            "competing save returns bounded outcome, actual: " + saved.Error);
        Check(locked.Error is AccountingWorkspaceError.None or AccountingWorkspaceError.Conflict,
            "competing lock returns bounded outcome, actual: " + locked.Error);
        if (locked.Error == AccountingWorkspaceError.Conflict)
            Check((await workspace.LockPeriodAsync(raceLock, ct)).Error == AccountingWorkspaceError.None,
                "retry lock after conflicting proposal");
        var racePeriod = await read.FiscalPeriods.AsNoTracking().SingleAsync(p =>
            p.FiscalYearId == yearId && p.Month == 11, ct);
        Check(racePeriod.Revision == raceLock.NewRevision && racePeriod.OpenRevision == november.Revision &&
            racePeriod.LockedBy == owner && racePeriod.LockedAt.HasValue,
            "race leaves the expected persisted lock and original revision");
        Check((await workspace.LockPeriodAsync(raceLock, ct)).Error == AccountingWorkspaceError.StaleRevision,
            "original revision cannot lock the period again");
        var storedRaceLines = await read.PostingProposalLines.AsNoTracking()
            .Where(l => l.PostingId == raceProposal.PostingId).CountAsync(ct);
        Check(storedRaceLines == (saved.Error == AccountingWorkspaceError.None ? 2 : 0),
            "proposal header and lines commit atomically");
        Console.WriteLine("PostgreSQL bank bridge, posting proposal and fiscal workspace checks passed.");
    }
}
