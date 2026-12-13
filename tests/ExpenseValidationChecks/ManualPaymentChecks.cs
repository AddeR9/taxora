using Taxora.Domain.Accounting;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Taxora.Api.Accounting;
using Taxora.Api.Data;
using Taxora.Application.Payments;
using Taxora.Domain.Payments;
using Taxora.Application.Accounting;
using Taxora.Infrastructure.Persistence.Accounting;
using Taxora.Infrastructure.Persistence.Payments;
using Taxora.Infrastructure.Persistence.Banking;
using Taxora.Application.Banking;

internal static class ManualPaymentChecks
{
    private static void Check(bool value, string name)
    { if (!value) throw new Exception("Failed: " + name); }

    public sealed class ReplacementLineFixture
    {
        public string Account { get; set; } = "";
        public int Side { get; set; }
        public decimal Amount { get; set; }
    }

    private sealed class Spy : IManualPaymentStore, IManualPaymentUndoStore
    {
        public int Calls;
        public Task<ManualPaymentResult> RegisterAsync(RegisterManualPaymentRequest request, DateTimeOffset now, CancellationToken ct)
        { Calls++; return Task.FromResult(new ManualPaymentResult(ManualPaymentError.None, request.PaymentId, request.AllocationId)); }
        public Task<ManualPaymentResult> UndoAsync(UndoManualPaymentRequest request, DateTimeOffset now, CancellationToken ct)
        { Calls++; return Task.FromResult(new ManualPaymentResult(ManualPaymentError.None)); }
    }

    private sealed class BankSpy : IVerifiedBankSettlementStore
    {
        public int Calls;
        public Task<BankSettlementImportResult> ImportAsync(ImportVerifiedBankSettlementRequest request,
            DateTimeOffset now, CancellationToken ct)
        {
            Calls++;
            return Task.FromResult(new BankSettlementImportResult(BankSettlementImportError.None, request.EventId));
        }
    }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private static DateOnly Today => DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeBySystemTimeZoneId(DateTimeOffset.UtcNow, "Europe/Stockholm").DateTime);

    public static async Task RunAsync()
    {
        var spy = new Spy();
        var useCase = new RegisterManualPayment(spy, TimeProvider.System);
        var request = new RegisterManualPaymentRequest(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(),
            Guid.NewGuid(), Guid.NewGuid(), Today, 100m, true);
        foreach (var invalid in new[] { request with { Confirmed = false }, request with { PaymentDate = default },
            request with { PaymentDate = Today.AddDays(1) }, request with { Amount = 0m }, request with { Amount = 1.001m },
            request with { DocumentRevision = Guid.Empty }, request with { ReplaceAllocationId = Guid.Empty },
            request with { ReplaceAllocationId = request.AllocationId } })
            Check((await useCase.ExecuteAsync(invalid, CancellationToken.None)).Error == ManualPaymentError.InvalidRequest,
                "invalid owner evidence rejected");
        Check(spy.Calls == 0, "invalid commands never reach store");
        Check((await useCase.ExecuteAsync(request, CancellationToken.None)).Error == ManualPaymentError.None && spy.Calls == 1,
            "explicit evidence passed to store");
        var undo = new UndoManualPayment(spy, TimeProvider.System);
        var undoRequest = new UndoManualPaymentRequest(request.OrganizationId, request.ActorId, request.DocumentId,
            request.DocumentRevision, request.AllocationId, true);
        Check((await undo.ExecuteAsync(undoRequest with { Confirmed = false }, CancellationToken.None)).Error ==
            ManualPaymentError.InvalidRequest && spy.Calls == 1, "undo requires explicit intent");
        Check((await undo.ExecuteAsync(undoRequest, CancellationToken.None)).Error == ManualPaymentError.None &&
            spy.Calls == 2, "undo forwarded");

        // At 23:30 UTC it is already the next calendar day in Sweden.
        var clock = new FixedClock(new DateTimeOffset(2026, 12, 12, 23, 30, 0, TimeSpan.Zero));
        var localDay = new DateOnly(2026, 12, 13);
        var manualSpy = new Spy();
        var manual = new RegisterManualPayment(manualSpy, clock);
        var bankSpy = new BankSpy();
        var bank = new ImportVerifiedBankSettlement(bankSpy, clock);
        var bankRequest = new ImportVerifiedBankSettlementRequest(request.OrganizationId, request.ActorId,
            Guid.NewGuid(), Guid.NewGuid(), request.DocumentId, request.DocumentRevision, 1, localDay,
            Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), true);
        foreach (var invalidDate in new[] { default(DateOnly), localDay.AddDays(1) })
        {
            Check((await manual.ExecuteAsync(request with { PaymentDate = invalidDate }, CancellationToken.None)).Error ==
                ManualPaymentError.InvalidRequest, "manual invalid date rejected");
            Check((await bank.ExecuteAsync(bankRequest with { VerifiedPaymentDate = invalidDate }, CancellationToken.None)).Error ==
                BankSettlementImportError.InvalidRequest, "bank invalid date rejected");
        }
        Check(manualSpy.Calls == 0 && bankSpy.Calls == 0, "invalid dates never reach either store");
        foreach (var validDate in new[] { localDay.AddDays(-1), localDay })
        {
            Check((await manual.ExecuteAsync(request with { PaymentDate = validDate }, CancellationToken.None)).Error ==
                ManualPaymentError.None, "manual accepts Swedish calendar date");
            Check((await bank.ExecuteAsync(bankRequest with { VerifiedPaymentDate = validDate }, CancellationToken.None)).Error ==
                BankSettlementImportError.None, "bank accepts Swedish calendar date");
        }
        Check(manualSpy.Calls == 2 && bankSpy.Calls == 2, "both valid dates forwarded");

    }

    public static async Task RunPostgresAsync(string connection)
    {
        var options = new DbContextOptionsBuilder<TaxoraDb>().UseNpgsql(connection).Options;
        var org = Guid.NewGuid();
        var owner = Guid.NewGuid();
        var viewer = Guid.NewGuid();
        var doc = Guid.NewGuid();
        var revision = Guid.NewGuid();
        var date = Today.AddDays(-2);
        await using (var seed = new TaxoraDb(options))
        {
            seed.Organizations.Add(new Organization { Id = org, DisplayName = "Manual payment CI" });
            TaxoraUser User(Guid id) => new() { Id = id, Email = id + "@example.invalid", NormalizedEmail = (id + "@example.invalid").ToUpperInvariant() };
            seed.Users.AddRange(User(owner), User(viewer));
            seed.OrganizationMembers.AddRange(new OrganizationMember { OrganizationId = org, UserId = owner, Role = "owner" },
                new OrganizationMember { OrganizationId = org, UserId = viewer, Role = "viewer" });
            seed.AccountingDocuments.Add(new AccountingDocument
            {
                Id = doc, OrganizationId = org, UploadedByUserId = owner, FileName = "invoice.pdf", ContentType = "application/pdf",
                ObjectKey = "fixture/" + doc, Sha256 = doc.ToString("N").PadRight(64,'0'), ByteLength = 100,
                Kind = "invoice", AnalysisState = "sorted", PostingHintState = "done", Revision = revision,
                DocumentDate = date, Period = new DateOnly(date.Year,date.Month,1), Supplier = "Workshop AB", Currency = "SEK",
                GrossAmount = 100m, VatAmount = 20m, PostingHintsJson = JsonSerializer.Serialize(
                    new PostingHint("vehicle_repair", "5613", null, "unknown", "test", "invoice", false),
                    new JsonSerializerOptions(JsonSerializerDefaults.Web))
            });
            await seed.SaveChangesAsync();
        }
        async Task<DocumentPaymentDetails?> ReadDetails(Guid? organization = null, bool allowWrites = false)
        {
            await using var queryDb = new TaxoraDb(options);
            return await DocumentPaymentDetailsQuery.ReadAsync(queryDb,organization ?? org,doc,Today,CancellationToken.None,allowWrites);
        }
        Check(await ReadDetails(Guid.NewGuid()) is null, "foreign organization cannot read payment details");
        Check((await ReadDetails())?.Kind == "none", "absence of evidence is neutral");
        Check((await ReadDetails())?.CanRegister == false, "writes disabled by default");
        Check((await ReadDetails(allowWrites:true))?.CanRegister == true, "eligible pilot source can register");
        var useCase = new RegisterManualPayment(new EfManualPaymentStore(options), TimeProvider.System);
        var req = new RegisterManualPaymentRequest(org, owner, doc, revision, Guid.NewGuid(), Guid.NewGuid(), Today, 100m, true);
        Task<ManualPaymentResult> Register(RegisterManualPaymentRequest r) => useCase.ExecuteAsync(r,CancellationToken.None);
        Check((await Register(req with { ActorId = viewer })).Error == ManualPaymentError.NotAuthorized, "viewer rejected");
        Check((await Register(req with { DocumentRevision = Guid.NewGuid() })).Error == ManualPaymentError.SourceChanged, "stale document");
        Check((await Register(req with { Amount = 50m })).Error == ManualPaymentError.UnsupportedEvidence, "partial not yet supported");
        Check((await Register(req with { PaymentDate = date.AddDays(-1) })).Error == ManualPaymentError.UnsupportedEvidence, "prepayment not yet supported");
        var result = await Register(req);
        Check(result.Error == ManualPaymentError.None, "manual payment without bank rows");
        Check((await Register(req with { PaymentId = Guid.NewGuid(), AllocationId = Guid.NewGuid() })).Error == ManualPaymentError.AlreadyRegistered,
            "duplicate document blocked");
        await using var read = new TaxoraDb(options);
        var saved = await read.Payments.SingleAsync(p => p.Id == req.PaymentId && p.OrganizationId == org);
        var source = await read.ManualPaymentSources.SingleAsync(s => s.PaymentId == req.PaymentId && s.OrganizationId == org);
        var allocation = await read.PaymentAllocations.SingleAsync(a => a.Id == req.AllocationId && a.OrganizationId == org);
        Check(saved.PaymentDate == req.PaymentDate && saved.Amount == 100m && source.DocumentRevision == revision &&
            allocation.ConfirmedBy == owner && allocation.Amount == 100m, "payment evidence retained");
        Check(!await read.AccountingEvents.AnyAsync(e => e.OrganizationId == org), "no accounting event or posting created");
        async Task<PaymentStatus?> ReadStatus()
        {
            await using var statusDb = new TaxoraDb(options);
            var snapshot = PaymentPersistenceMapper.ToDomain(await statusDb.SettlementDocuments.AsNoTracking()
                .SingleAsync(d => d.OrganizationId == org && d.DocumentId == doc));
            var rows = await statusDb.PaymentAllocations.AsNoTracking().Where(a => a.OrganizationId == org &&
                a.DocumentId == doc).ToListAsync();
            var payments = (await statusDb.Payments.AsNoTracking().Where(p => p.OrganizationId == org).ToListAsync())
                .ToDictionary(p => p.Id, PaymentPersistenceMapper.ToDomain);
            var history = rows.Select(a => PaymentPersistenceMapper.ToDomain(a, payments[a.PaymentId], snapshot)).ToArray();
            var assessment = PaymentStatusPolicy.Assess(snapshot, history);
            Check(assessment.Error == PaymentStatusError.None, "persisted status snapshot valid");
            return assessment.Assessment?.Status;
        }
        Check(await ReadStatus() == PaymentStatus.Paid, "registered payment is paid");
        Check(await ReadDetails() == new DocumentPaymentDetails(revision,"recorded",req.PaymentDate,100m),
            "read model reflects registered payment");
        Check((await ReadDetails(allowWrites:true))?.EditableAllocationId == req.AllocationId,
            "pilot exposes exact active allocation");
        // A later bank row supplements the already confirmed payment; the
        // original payment and allocation IDs must remain unchanged.
        var bankAccount = new BankImportAccount { OrganizationId = org, CreatedByUserId = owner,
            Label = "Bank fixture", NormalizedLabel = "BANK FIXTURE", Kind = "business" };
        var bankBatch = new BankImportBatch { AccountId = bankAccount.Id, CreatedByUserId = owner,
            PeriodStart = Today, PeriodEnd = Today, Fingerprint = Guid.NewGuid().ToString("N"), RowCount = 1 };
        var bankRow = new BankImportTransaction { BatchId = bankBatch.Id, RowNumber = 1,
            BookingDate = Today, Description = "Workshop AB", Amount = -100m };
        await using (var seed = new TaxoraDb(options))
        {
            seed.BankImportAccounts.Add(bankAccount);
            seed.BankImportBatches.Add(bankBatch);
            seed.BankImportTransactions.Add(bankRow);
            await seed.SaveChangesAsync();
            seed.BankTransactionReviews.Add(new BankTransactionReview { TransactionId = bankRow.Id, Version = 1,
                Decision = "business", Category = "service", BusinessAmount = 100m, ReviewedByUserId = owner });
            await seed.SaveChangesAsync();
        }
        var attach = new AttachBankPaymentEvidence(new EfBankPaymentEvidenceStore(options),TimeProvider.System);
        var attachRequest = new AttachBankEvidenceRequest(org,owner,bankRow.Id,1,doc,revision,req.PaymentId,Guid.NewGuid(),true);
        Task<AttachBankEvidenceError> Attach(AttachBankEvidenceRequest r) => attach.ExecuteAsync(r,CancellationToken.None);
        Check(await Attach(attachRequest with { Confirmed = false }) == AttachBankEvidenceError.InvalidRequest,
            "explicit evidence attachment required");
        Check(await Attach(attachRequest with { ActorId = viewer }) == AttachBankEvidenceError.NotAuthorized,
            "viewer cannot attach evidence");
        Check(await Attach(attachRequest with { PaymentId = Guid.NewGuid() }) == AttachBankEvidenceError.SourceChanged,
            "stale payment identity rejected");
        Check(await Attach(attachRequest with { ReviewVersion = 2 }) == AttachBankEvidenceError.SourceChanged,
            "stale bank review rejected");
        Check(await Attach(attachRequest) == AttachBankEvidenceError.None, "bank evidence attached");
        Check(await Attach(attachRequest with { LinkId = Guid.NewGuid() }) == AttachBankEvidenceError.SourceChanged,
            "second attachment blocked");
        Check(await read.Payments.CountAsync(p=>p.OrganizationId==org)==1 &&
            await read.PaymentAllocations.CountAsync(a=>a.OrganizationId==org)==1 &&
            !await read.AccountingEvents.AnyAsync(e=>e.OrganizationId==org), "attachment never creates financial records");
        var link = await read.BankDocumentLinks.AsNoTracking().SingleAsync(l=>l.Id==attachRequest.LinkId);
        Check(link.SupplementalPaymentId==req.PaymentId && link.ReleasedAt==null, "canonical payment ID retained");
        var totals = await new BankCostOverview(new EfBankCostSource(read)).ExecuteAsync(org,CancellationToken.None);
        Check(totals.Single().LinkedAmount==100m, "supplemental evidence counted as linked, not an extra cost");
        Check((await ReadDetails(allowWrites:true))?.EditableAllocationId == req.AllocationId,
            "attached evidence does not disable correction");
        await using (var bankDb = new TaxoraDb(options))
        {
            Check(!await new EfBankReviewStore(bankDb).AppendAsync(owner,
                [new BankReviewDecision(bankRow.Id,2,"private",null,0m)],CancellationToken.None),
                "review cannot invalidate an active attachment");
            var release = new EfBankReconciliationStore(bankDb,new EfBankMatchSource(bankDb));
            Check(await release.ReleaseAsync(org,owner,attachRequest.LinkId,CancellationToken.None),
                "bank attachment can be undone independently");
        }
        Check(await ReadStatus() == PaymentStatus.Paid, "unlink does not undo payment");
        var contenders = new[] { attachRequest with { LinkId = Guid.NewGuid() }, attachRequest with { LinkId = Guid.NewGuid() } };
        var attachmentResults = await Task.WhenAll(contenders.Select(Attach));
        Check(attachmentResults.Count(r=>r==AttachBankEvidenceError.None)==1 &&
            attachmentResults.All(r=>r is AttachBankEvidenceError.None or AttachBankEvidenceError.SourceChanged or AttachBankEvidenceError.Conflict),
            "competing reattachments cannot both succeed");
        var secondAttachment = contenders[Array.IndexOf(attachmentResults,AttachBankEvidenceError.None)];

        var protectedRevision = false;
        try
        {
            await using var mutationDb = new TaxoraDb(options);
            await mutationDb.AccountingDocuments.Where(d => d.Id == doc)
                .ExecuteUpdateAsync(s => s.SetProperty(d => d.Revision,Guid.NewGuid()));
        }
        catch(PostgresException ex) when(ex.SqlState == "23514" && ex.ConstraintName == "CK_AccountingDocuments_ManualPaymentGuard")
        { protectedRevision = true; }
        Check(protectedRevision,"active manual payment prevents legacy document revision change");
        var undo = new UndoManualPayment(new EfManualPaymentStore(options), TimeProvider.System);
        var undoRequest = new UndoManualPaymentRequest(org, owner, doc, revision, req.AllocationId, true);
        Task<ManualPaymentResult> Undo(UndoManualPaymentRequest r) => undo.ExecuteAsync(r, CancellationToken.None);
        Check((await Undo(undoRequest with { ActorId = viewer })).Error == ManualPaymentError.NotAuthorized,
            "viewer cannot undo");
        var correction = req with { PaymentId = Guid.NewGuid(), AllocationId = Guid.NewGuid(),
            PaymentDate = Today.AddDays(-1), ReplaceAllocationId = req.AllocationId };
        Check((await Register(correction with { PaymentId = req.PaymentId })).Error == ManualPaymentError.AlreadyRegistered,
            "failed replacement does not release original");
        var general = new ReleasePaymentAllocation(new EfPaymentSettlementStore(options), TimeProvider.System);
        Check((await general.ExecuteAsync(new(org, owner, req.AllocationId, true), CancellationToken.None)).Error ==
            SettlementWriteError.Rejected, "generic release cannot bypass manual lifecycle");
        var competing = correction with { PaymentId = Guid.NewGuid(), AllocationId = Guid.NewGuid() };
        var results = await Task.WhenAll(Register(correction), Register(competing));
        Check(results.Count(r => r.Error == ManualPaymentError.None) == 1 &&
            results.All(r => r.Error is ManualPaymentError.None or ManualPaymentError.SourceChanged or ManualPaymentError.Conflict),
            "concurrent replacements cannot both succeed");
        var winner = results.Single(r => r.Error == ManualPaymentError.None);
        Check((await Undo(undoRequest)).Error == ManualPaymentError.SourceChanged, "old menu state cannot undo replacement");
        var releasedLink = await read.BankDocumentLinks.AsNoTracking().SingleAsync(l => l.Id == secondAttachment.LinkId);
        Check(releasedLink.ReleasedAt != null && releasedLink.ReleasedByUserId == owner &&
            releasedLink.SupplementalPaymentId == req.PaymentId, "correction atomically releases and preserves old bank evidence");
        Check(await Attach(attachRequest with { LinkId = Guid.NewGuid(), PaymentId = winner.PaymentId!.Value }) ==
            AttachBankEvidenceError.SourceChanged, "different recorded payment date requires explicit confirmation");
        Check(await Attach(attachRequest with { LinkId=Guid.NewGuid(), PaymentId=winner.PaymentId!.Value,
            ConfirmedPaymentDate=correction.PaymentDate })==AttachBankEvidenceError.None,
            "explicit bounded date difference supplements corrected payment");
        var original = await read.PaymentAllocations.AsNoTracking().SingleAsync(a => a.Id == req.AllocationId);
        Check(original.ReleasedBy == owner && original.ReleasedAt != null && original.ConfirmedBy == owner &&
            original.Amount == 100m, "original allocation retained with release audit");
        Check((await read.Payments.AsNoTracking().SingleAsync(p => p.Id == req.PaymentId)).PaymentDate == req.PaymentDate,
            "original payment date unchanged");
        Check((await read.Payments.AsNoTracking().SingleAsync(p => p.Id == winner.PaymentId)).PaymentDate == correction.PaymentDate,
            "replacement date persisted");
        Check(await ReadStatus() == PaymentStatus.Paid, "corrected payment stays paid");
        Check(await ReadDetails() == new DocumentPaymentDetails(revision,"recorded",correction.PaymentDate,100m),
            "read model shows corrected date only");
        var current = undoRequest with { AllocationId = winner.AllocationId!.Value };
        Check((await Undo(current)).Error == ManualPaymentError.None, "undo releases replacement");
        Check((await Undo(current)).Error == ManualPaymentError.SourceChanged, "repeat undo blocked");
        Check(!await read.PaymentAllocations.AnyAsync(a => a.OrganizationId == org && a.ReleasedAt == null),
            "no active payment after undo");
        Check(await ReadStatus() == PaymentStatus.Unknown, "undo returns to unknown, not unpaid");
        Check((await ReadDetails())?.Kind == "none", "undo never shows prior date as confirmed");
        Check((await ReadDetails(allowWrites:true))?.CanRegister == true, "undo permits new explicit registration on same revision");
        var again = req with { PaymentId = Guid.NewGuid(), AllocationId = Guid.NewGuid() };
        Check((await Register(again)).Error == ManualPaymentError.None, "register again after undo");
        Check(await ReadStatus() == PaymentStatus.Paid, "new payment after undo is paid");
        var registerEvent = new RegisterSettlementEvent(new EfAccountingEventStore(options), TimeProvider.System);
        var eventId = Guid.NewGuid();
        Check((await registerEvent.ExecuteAsync(new(org, owner, again.AllocationId, revision, eventId, true),
            CancellationToken.None)).Error == AccountingEventRegistrationError.None, "register economic event");
        Check((await Undo(undoRequest with { AllocationId = again.AllocationId })).Error == ManualPaymentError.EventRegistered,
            "event protects original evidence");
        Check((await ReadDetails(allowWrites:true))?.EditableAllocationId is null, "registered event disables pilot correction");
        Check((await Register(again with { PaymentId = Guid.NewGuid(), AllocationId = Guid.NewGuid(),
            ReplaceAllocationId = again.AllocationId })).Error == ManualPaymentError.EventRegistered,
            "event blocks replacement until explicit correction workflow");
        Check(await read.PaymentAllocations.CountAsync(a => a.OrganizationId == org) == 3 &&
            await read.PaymentAllocations.CountAsync(a => a.OrganizationId == org && a.ReleasedAt == null) == 1,
            "history preserved with exactly one active allocation");
        var workspaceStore = new EfAccountingWorkspaceStore(options);
        var workspace = new AccountingWorkspace(workspaceStore,TimeProvider.System);
        var fiscalYearId = Guid.NewGuid();
        Check((await workspace.OpenYearAsync(new(org,owner,fiscalYearId,again.PaymentDate.Year,true),
            CancellationToken.None)).Error == AccountingWorkspaceError.None, "open cash fiscal year");
        var cashPeriod = await read.FiscalPeriods.AsNoTracking().SingleAsync(p => p.FiscalYearId == fiscalYearId &&
            p.Month == again.PaymentDate.Month);
        var cashUseCase = new SaveCashExpenseProposal(workspaceStore,TimeProvider.System);
        var cashReq = new SaveCashExpenseProposalRequest(org,owner,eventId,revision,Guid.NewGuid(),fiscalYearId,
            cashPeriod.Month,cashPeriod.Revision,"1930",20m,true,true,true,true);
        Task<AccountingWorkspaceResult> SaveCash(SaveCashExpenseProposalRequest r) =>
            cashUseCase.ExecuteAsync(r,CancellationToken.None);
        Check((await SaveCash(cashReq with { ActorId = viewer })).Error == AccountingWorkspaceError.NotAuthorized,
            "viewer cannot save cash proposal");
        Check((await SaveCash(cashReq with { DocumentRevision = Guid.NewGuid() })).Error == AccountingWorkspaceError.StaleRevision,
            "cash proposal uses current source revision");
        Check((await SaveCash(cashReq with { DeductibleVat = 21m })).Error == AccountingWorkspaceError.InvalidProposal,
            "cash proposal cannot invent VAT");
        Check((await SaveCash(cashReq)).Error == AccountingWorkspaceError.None, "cash expense proposal saved");
        Check((await Undo(undoRequest with {AllocationId=again.AllocationId,ExpectedEventId=eventId})).Error==ManualPaymentError.EventRegistered,
            "confirmed proposal cannot be cancelled by payment correction");
        Check((await SaveCash(cashReq with { PostingId = Guid.NewGuid() })).Error == AccountingWorkspaceError.AlreadyExists,
            "cash document cannot be recognized twice");
        var cashPosting = await read.PostingProposals.AsNoTracking().SingleAsync(p => p.Id == cashReq.PostingId);
        Check(cashPosting.AccountingDate == again.PaymentDate && cashPosting.RuleVersion ==
            Taxora.Domain.Accounting.CashRecognitionPolicy.RuleVersion, "saved cash posting date comes from payment");
        Check((await Undo(undoRequest with {AllocationId=again.AllocationId,ExpectedEventId=eventId,
            ExpectedProposalId=Guid.NewGuid()})).Error==ManualPaymentError.EventRegistered,"stale proposal identity rejected");
        Check((await Undo(undoRequest with {AllocationId=again.AllocationId,ExpectedEventId=eventId,
            ExpectedProposalId=cashReq.PostingId})).Error==ManualPaymentError.None,"explicit correction cancels open-period proposal");
        var cancelledCash = await read.PostingProposals.AsNoTracking().SingleAsync(p=>p.Id==cashReq.PostingId);
        Check(cancelledCash.CancelledBy==owner && cancelledCash.CancelledAt!=null &&
            await read.PostingProposalLines.AnyAsync(l=>l.PostingId==cashReq.PostingId),
            "cancelled proposal and original lines remain auditable");
        var batchA = Guid.NewGuid();
        var batchB = Guid.NewGuid();
        var batchRevA = Guid.NewGuid();
        var batchRevB = Guid.NewGuid();
        AccountingDocument BatchDoc(Guid id, Guid rev) => new()
        {
            Id = id, OrganizationId = org, UploadedByUserId = owner, FileName = "batch.pdf",
            ContentType = "application/pdf", ObjectKey = "fixture/" + id, Sha256 = id.ToString("N").PadRight(64,'0'),
            ByteLength = 100, Kind = "invoice", AnalysisState = "sorted", PostingHintState = "done", Revision = rev,
            DocumentDate = date, Period = new DateOnly(date.Year,date.Month,1), Supplier = "Workshop AB",
            Currency = "SEK", GrossAmount = 100m, VatAmount = 20m, PostingHintsJson = JsonSerializer.Serialize(
                new PostingHint("vehicle_repair","5613",null,"unknown","test","invoice",false),
                new JsonSerializerOptions(JsonSerializerDefaults.Web))
        };
        await using (var seed = new TaxoraDb(options))
        {
            seed.AccountingDocuments.AddRange(BatchDoc(batchA,batchRevA),BatchDoc(batchB,batchRevB));
            await seed.SaveChangesAsync();
        }
        var batch = new ConfirmMonthlyPayments(new EfManualPaymentStore(options),TimeProvider.System);
        var batchItemA = new MonthlyPaymentItem(batchA,batchRevA,Guid.NewGuid(),Guid.NewGuid(),Today,100m);
        var batchItemB = new MonthlyPaymentItem(batchB,batchRevB,Guid.NewGuid(),Guid.NewGuid(),Today,100m);
        var month = new DateOnly(Today.Year,Today.Month,1);
        var batchReq = new ConfirmMonthlyPaymentsRequest(org,owner,month,[batchItemA,batchItemB],true);
        var failed = await batch.ExecuteAsync(batchReq with
            { Items = [batchItemA,batchItemB with { DocumentRevision = Guid.NewGuid() }] }, CancellationToken.None);
        Check(failed.Error == ManualPaymentError.SourceChanged && failed.FailedDocumentId == batchB,
            "stale second item fails batch");
        Check(!await read.Payments.AnyAsync(p => p.Id == batchItemA.PaymentId || p.Id == batchItemB.PaymentId),
            "first item rolled back");
        var batchResult = await batch.ExecuteAsync(batchReq,CancellationToken.None);
        Check(batchResult.Error == ManualPaymentError.None && batchResult.Count == 2 &&
            await read.Payments.CountAsync(p => p.Id == batchItemA.PaymentId || p.Id == batchItemB.PaymentId) == 2,
            "monthly confirmation saves both atomically");
        // Definitive journal registration is intentionally separate from payment confirmation.
        var journal = new RegisterJournalEntry(new EfJournalRegistrationStore(options), TimeProvider.System);
        var journalYearId = fiscalYearId;
        if (again.PaymentDate.Year != Today.Year)
        {
            journalYearId = Guid.NewGuid();
            Check((await workspace.OpenYearAsync(new(org,owner,journalYearId,Today.Year,true),
                CancellationToken.None)).Error == AccountingWorkspaceError.None, "open journal test year");
        }
        var journalPeriod = await read.FiscalPeriods.AsNoTracking().SingleAsync(p =>
            p.FiscalYearId == journalYearId && p.Month == Today.Month);
        // Reuse a single owner-attested yearly profile throughout the journal fixture.
        var profile = await OrganizationAccountingProfileChecks.RunAsync(options,org,owner,viewer,journalYearId,Today.Year);
        async Task<RegisterJournalEntryRequest> PrepareJournal(MonthlyPaymentItem item)
        {
            var id = Guid.NewGuid();
            Check((await registerEvent.ExecuteAsync(new(org,owner,item.AllocationId,item.DocumentRevision,id,true),
                CancellationToken.None)).Error == AccountingEventRegistrationError.None, "journal source event");
            var postingId = Guid.NewGuid();
            Check((await SaveCash(new SaveCashExpenseProposalRequest(org,owner,id,item.DocumentRevision,
                postingId,journalYearId,journalPeriod.Month,journalPeriod.Revision,"1930",20m,true,true,true,true)))
                .Error == AccountingWorkspaceError.None, "journal source proposal");
            return new(org,owner,postingId,id,item.DocumentRevision,journalPeriod.Revision,
                Guid.NewGuid(),"Workshop invoice","1930",20m,true,true,true,true);
        }
        var journalA = await PrepareJournal(batchItemA);
        var journalB = await PrepareJournal(batchItemB);
        Task<JournalRegistrationResult> Book(RegisterJournalEntryRequest r) => journal.ExecuteAsync(r,CancellationToken.None);
        Check((await Book(journalA with {Confirmed=false})).Error==JournalRegistrationError.InvalidRequest,
            "explicit definitive confirmation required");
        Check((await Book(journalA with {ActorId=viewer})).Error==JournalRegistrationError.NotAuthorized,
            "viewer cannot book");
        Check((await Book(journalA with {PostingId=Guid.NewGuid()})).Error==JournalRegistrationError.NotFound,
            "unknown proposal rejected");
        Check((await Book(journalA with {DocumentRevision=Guid.NewGuid()})).Error==JournalRegistrationError.StaleRevision,
            "stale document revision rejected");
        Check((await Book(journalA with {ExpectedPeriodRevision=Guid.NewGuid()})).Error==JournalRegistrationError.StaleRevision,
            "stale period rejected");
        Check((await Book(journalA with {DeductibleVat=19m})).Error==JournalRegistrationError.UnsupportedEvidence,
            "changed VAT cannot book a different proposal");
        Check((await Book(journalA with {PaymentAccount="2018"})).Error==JournalRegistrationError.UnsupportedEvidence,
            "changed payment account rejected");
        Check(!await read.JournalEntries.AnyAsync(j=>j.OrganizationId==org),"invalid requests leave no journal");
        var concurrentJournal = await Task.WhenAll(Book(journalA),Book(journalB));
        for (var i=0;i<concurrentJournal.Length;i++)
        {
            var attempt = concurrentJournal[i];
            if (attempt.Error==JournalRegistrationError.Conflict)
                attempt = await Book(i==0?journalA:journalB);
            Check(attempt.Error==JournalRegistrationError.None && attempt.RegistrationNumber.HasValue,
                "distinct concurrent events register or succeed on retry");
        }
        var journalRows = await read.JournalEntries.AsNoTracking().Where(j=>j.OrganizationId==org)
            .OrderBy(j=>j.RegistrationNumber).ToArrayAsync();
        Check(journalRows.Select(j=>j.RegistrationNumber).SequenceEqual(new long[]{1,2}) &&
            journalRows.All(j=>j.AccountingDate==Today && j.TotalDebit==100m && j.TotalCredit==100m),
            "consecutive journal registration numbers and payment date");
        Check((await Book(journalA with {JournalEntryId=Guid.NewGuid()})).Error==JournalRegistrationError.AlreadyRegistered,
            "duplicate journal event blocked");
        Check((await Undo(new UndoManualPaymentRequest(org,owner,batchA,batchRevA,batchItemA.AllocationId,true)
            with {ExpectedEventId=journalA.EventId,ExpectedProposalId=journalA.PostingId})).Error==ManualPaymentError.EventRegistered,
            "booked payment cannot be undone as a draft");
        Check(await read.PaymentAllocations.AnyAsync(a=>a.Id==batchItemA.AllocationId && a.ReleasedAt==null) &&
            await read.PostingProposals.AnyAsync(p=>p.Id==journalA.PostingId && p.CancelledAt==null),
            "booked allocation and proposal retained");
        // Normal registrations 1 and 2, reversal 3, then normal registration 4.
        await JournalReversalPersistenceChecks.RunAsync(options, journalRows[0], journalPeriod, owner, viewer, 3);
        var thirdDoc = Guid.NewGuid();
        var thirdRevision = Guid.NewGuid();
        await using (var seed = new TaxoraDb(options))
        {
            seed.AccountingDocuments.Add(BatchDoc(thirdDoc, thirdRevision));
            await seed.SaveChangesAsync();
        }
        var thirdItem = new MonthlyPaymentItem(thirdDoc,thirdRevision,Guid.NewGuid(),Guid.NewGuid(),Today,100m);
        Check((await Register(req with { DocumentId=thirdDoc, DocumentRevision=thirdRevision,
            PaymentId=thirdItem.PaymentId, AllocationId=thirdItem.AllocationId, PaymentDate=Today }))
            .Error==ManualPaymentError.None, "new expense after reversal");
        var thirdJournal = await PrepareJournal(thirdItem);
        var thirdBooked = await Book(thirdJournal);
        Check(thirdBooked.Error==JournalRegistrationError.None && thirdBooked.RegistrationNumber==4,
            "normal journal continues shared sequence after reversal");
        // Paired replacement keeps gross, VAT and payment account unchanged.
        var correctionStore = new EfJournalCorrectionStore(options);
        var reverseUseCase = new RegisterJournalReversal(correctionStore,TimeProvider.System);
        var replaceUseCase = new ReplaceJournalEntry(correctionStore,TimeProvider.System);
        var journalCorrection = new RegisterJournalReversalRequest(org,owner,thirdJournal.JournalEntryId,
            Guid.NewGuid(),journalPeriod.Revision,Today,"Wrong expense category",true);
        var replacement = new ReplaceJournalEntryRequest(journalCorrection,Guid.NewGuid(),"5611",true);
        Task<JournalCorrectionResult> Replace(ReplaceJournalEntryRequest r) =>
            replaceUseCase.ExecuteAsync(r,CancellationToken.None);
        Check((await Replace(replacement with {ConfirmedUnchangedPaymentAndVat=false})).Error==
            JournalCorrectionError.InvalidRequest,"replacement explicit unchanged payment and VAT");
        Check((await Replace(replacement with {Correction=journalCorrection with {ActorId=viewer}})).Error==
            JournalCorrectionError.NotAuthorized,"viewer cannot correct");
        Check((await Replace(replacement with {Correction=journalCorrection with {ExpectedPeriodRevision=Guid.NewGuid()}})).Error==
            JournalCorrectionError.StaleRevision,"stale journalCorrection period blocked");
        Check((await Replace(replacement with {ExpenseAccount="5613"})).Error==
            JournalCorrectionError.UnsupportedCorrection,"same expense account rejected");
        // Force a cross-kind duplicate identity after the reversal header and lines
        // have been saved. The outer transaction must undo the entire pair.
        var failedPair=await Replace(replacement with {ReplacementId=journalRows[0].Id});
        Check(failedPair.Error!=JournalCorrectionError.None &&
            !await read.JournalReversals.AnyAsync(r=>r.Id==journalCorrection.ReversalId),
            "failed replacement rolls back reversal and numbering");
        var pair=await Replace(replacement);
        Check(pair.Error==JournalCorrectionError.None && pair.ReversalNumber==5 && pair.ReplacementNumber==6,
            "paired journalCorrection commits consecutive numbers after rollback");
        var storedReplacement=await read.JournalReplacements.AsNoTracking().SingleAsync(p=>p.Id==replacement.ReplacementId);
        Check(storedReplacement.ReversalId==journalCorrection.ReversalId && storedReplacement.ExpenseAccount=="5611" &&
            storedReplacement.RegistrationNumber==6,"replacement links to immutable reversal");
        var projected = await read.Database.SqlQuery<ReplacementLineFixture>($"""
            SELECT "Account", "Side", "Amount" FROM "JournalReplacementLines"
            WHERE "OrganizationId" = {org} AND "JournalReplacementId" = {replacement.ReplacementId}
            ORDER BY "LineNumber"
            """).ToListAsync();
        Check(projected.Count==3 && projected[0].Account=="5611" && projected[0].Side==0 &&
            projected[0].Amount==80m && projected[1].Account=="2641" && projected[1].Side==0 &&
            projected[1].Amount==20m && projected[2].Account=="1930" && projected[2].Side==1 &&
            projected[2].Amount==100m,"replacement changes only expense account");
        Check((await Replace(replacement)).Error==JournalCorrectionError.AlreadyReversed,"duplicate journalCorrection blocked");
        var singleCorrection=new RegisterJournalReversalRequest(org,owner,journalRows[1].Id,Guid.NewGuid(),
            journalPeriod.Revision,Today,"Incorrect recognition",true);
        var single=await reverseUseCase.ExecuteAsync(singleCorrection,CancellationToken.None);
        Check(single.Error==JournalCorrectionError.None && single.ReversalNumber==7 && single.ReplacementId==null,
            "standalone reversal uses shared sequence");
        await AccountingJournalReadChecks.RunAsync(options,org,owner,viewer,journalYearId,Today,
            thirdJournal.JournalEntryId,journalCorrection.ReversalId,replacement.ReplacementId);
        // Atomic bridge from confirmed payment to event, proposal and journal.
        var bridgeDoc=Guid.NewGuid();
        var bridgeRevision=Guid.NewGuid();
        await using(var seed=new TaxoraDb(options))
        {
            seed.AccountingDocuments.Add(BatchDoc(bridgeDoc,bridgeRevision));
            await seed.SaveChangesAsync();
        }
        var readiness=new GetCashExpenseReadiness(new EfCashExpenseReadinessReader(options),TimeProvider.System);
        Task<CashExpenseReadinessResult> Readiness(params Guid[] ids) =>
            readiness.ExecuteAsync(new(org,owner,ids),CancellationToken.None);
        async Task<CashExpenseReadinessItem> ReadinessItem(Guid id) =>
            (await Readiness(id)).Items!.Single();
        Check((await readiness.ExecuteAsync(new(org,owner,[bridgeDoc,bridgeDoc]),CancellationToken.None)).Error==
            CashExpenseReadinessError.InvalidRequest,"duplicate readiness input rejected");
        Check((await readiness.ExecuteAsync(new(org,Guid.NewGuid(),[bridgeDoc]),CancellationToken.None)).Error==
            CashExpenseReadinessError.NotAuthorized,"readiness nonmember denied");
        Check((await readiness.ExecuteAsync(new(Guid.NewGuid(),owner,[bridgeDoc]),CancellationToken.None)).Error==
            CashExpenseReadinessError.NotAuthorized,"readiness foreign scope denied");
        Check((await ReadinessItem(Guid.NewGuid())).State==CashExpenseReadinessState.NotFound,
            "unknown document does not disclose another tenant");
        Check((await ReadinessItem(bridgeDoc)).State==CashExpenseReadinessState.AwaitingPayment,
            "unconfirmed payment is not inferred");
        var missingFacts=BatchDoc(Guid.NewGuid(),Guid.NewGuid());missingFacts.VatAmount=null;
        var pendingAnalysis=BatchDoc(Guid.NewGuid(),Guid.NewGuid());pendingAnalysis.AnalysisState="processing";
        var excludedDoc=BatchDoc(Guid.NewGuid(),Guid.NewGuid());excludedDoc.ExcludedAt=DateTimeOffset.UtcNow;excludedDoc.ExcludedByUserId=owner;excludedDoc.Status="excluded";
        var legacyDoc=BatchDoc(Guid.NewGuid(),Guid.NewGuid());legacyDoc.Status="reviewed";legacyDoc.ReviewedAt=DateTimeOffset.UtcNow;legacyDoc.ReviewedByUserId=owner;
        var incomeDoc=BatchDoc(Guid.NewGuid(),Guid.NewGuid());incomeDoc.Kind="other";
        await using(var seed=new TaxoraDb(options))
        {
            seed.AccountingDocuments.AddRange(missingFacts,pendingAnalysis,excludedDoc,legacyDoc,incomeDoc);
            await seed.SaveChangesAsync();
        }
        var mixedIds=new[]{missingFacts.Id,pendingAnalysis.Id,excludedDoc.Id,legacyDoc.Id,incomeDoc.Id,
            thirdDoc,journalRows[1].DocumentId};
        var mixedRead=await Readiness(mixedIds);
        Check(mixedRead.Error==CashExpenseReadinessError.None && mixedRead.Items!.Select(i=>i.DocumentId).SequenceEqual(mixedIds) &&
            mixedRead.Items.Select(i=>i.State).SequenceEqual(new[]{
                CashExpenseReadinessState.NeedsEvidence,CashExpenseReadinessState.Processing,
                CashExpenseReadinessState.Excluded,CashExpenseReadinessState.SystemReview,
                CashExpenseReadinessState.OutsidePilot,CashExpenseReadinessState.Booked,
                CashExpenseReadinessState.Reversed}),"readiness separates missing evidence, processing, legacy, and definitive history");
        Check(mixedRead.Items[5].ReplacementId==replacement.ReplacementId &&
            mixedRead.Items[6].ReversalId==singleCorrection.ReversalId,
            "corrected and reversed documents preserve links without becoming candidates");
        var decisions=new GetExpenseDecisionOverview(readiness);
        var overview=await decisions.ExecuteAsync(new(org,owner,mixedIds),CancellationToken.None);
        Check(overview.Error==CashExpenseReadinessError.None && overview.Overview!.Items.Select(i=>i.State)
            .SequenceEqual(new[]{ExpenseDecisionState.DocumentReview,ExpenseDecisionState.Processing,
                ExpenseDecisionState.Excluded,ExpenseDecisionState.SystemReview,ExpenseDecisionState.OutsidePilot,
                ExpenseDecisionState.Booked,ExpenseDecisionState.Reversed}) &&
            overview.Overview.SharedSetup.Count==0,"decision overview projects actual tenant-scoped readiness");
        Check((await decisions.ExecuteAsync(new(Guid.NewGuid(),owner,mixedIds),CancellationToken.None)).Error==
            CashExpenseReadinessError.NotAuthorized,"decision overview preserves tenant authorization");
        var bridgePayment=req with {DocumentId=bridgeDoc,DocumentRevision=bridgeRevision,
            PaymentId=Guid.NewGuid(),AllocationId=Guid.NewGuid(),PaymentDate=Today};
        Check((await Register(bridgePayment)).Error==ManualPaymentError.None,"bridge payment confirmed independently");
        var complete=await ReadinessItem(bridgeDoc);
        Check(complete.State==CashExpenseReadinessState.EvidenceComplete &&
            complete.Reason==CashExpenseReadinessReason.AccountingTreatmentNotEstablished &&
            complete.AllocationId==bridgePayment.AllocationId && complete.PaymentId==bridgePayment.PaymentId &&
            complete.PaymentDate==Today && complete.Gross==100m && complete.StatedVat==20m &&
            complete.ExpenseAccountHint=="5613" && complete.FiscalYearId==journalYearId &&
            complete.PeriodRevision==journalPeriod.Revision,
            "complete evidence exposes exact source but does not infer posting permission");
        Check(complete.Treatment?.State==CashExpenseTreatmentState.Unresolved &&
            complete.Treatment.Issues.Count==4 &&
            !complete.Treatment.Issues.Contains(CashExpenseTreatmentIssue.AccountingMethod) &&
            complete.Treatment.EvidenceIds!.SequenceEqual(new[]{profile.Id}) &&
            complete.Treatment.PaymentAccount==null &&
            complete.Treatment.DeductibleVat==null && complete.Treatment.PreviewLines==null,
            "year profile resolves method but never defaults VAT or payment account");
        Check(complete.VatAssessment?.State==TaxiVatState.NeedsEvidence &&
            complete.VatAssessment.Issues.Contains(TaxiVatIssue.SourceDocument) &&
            complete.VatAssessment.DeductibleVat==null,
            "VAT-registered profile and extracted workshop VAT do not prove deduction");
        var bridgeDecision=await decisions.ExecuteAsync(new(org,owner,[bridgeDoc]),CancellationToken.None);
        Check(bridgeDecision.Overview!.Items.Single().State==ExpenseDecisionState.SystemReview &&
            bridgeDecision.Overview.Items.Single().Issues.Contains(ExpenseDecisionIssue.VatEvidenceUnresolved) &&
            bridgeDecision.Overview.SharedSetup.Count==0,
            "existing profile reused; missing tax facts remain system review without new setup");
        Check(complete.PaymentAccount?.State==PaymentAccountSuggestionState.Unknown &&
            complete.PaymentAccount.SuggestedAccount==null,
            "manual full payment alone never implies bank or cash account");
        Check((await readiness.ExecuteAsync(new(org,viewer,[bridgeDoc]),CancellationToken.None)).Items!.Single().State==
            CashExpenseReadinessState.EvidenceComplete,"viewer may read evidence readiness");
        Check(!await read.AccountingEvents.AnyAsync(e=>e.AllocationId==bridgePayment.AllocationId) &&
            !await read.JournalEntries.AnyAsync(j=>j.DocumentId==bridgeDoc),
            "readiness evaluation creates no accounting history");

        var profileUseCase = new OrganizationAccountingProfiles(new EfOrganizationAccountingProfileStore(options),TimeProvider.System);
        Check((await profileUseCase.SaveAsync(new(org,owner,journalYearId,Guid.NewGuid(),profile.Id,
            profile.Settings with {Method=AccountingMethod.Invoice},true),CancellationToken.None)).Error==
            AccountingProfileError.PeriodUnavailable,"existing definitive history blocks historical profile change");
        var bridge=new BookCashExpense(new EfCashExpenseBookingStore(options),TimeProvider.System);
        var bridgeRegistration=new RegisterJournalEntryRequest(org,owner,Guid.NewGuid(),Guid.NewGuid(),
            bridgeRevision,journalPeriod.Revision,Guid.NewGuid(),"Atomic workshop expense","1930",20m,true,true,true,true);
        var bridgeRequest=new BookCashExpenseRequest(bridgeRegistration,bridgeDoc,bridgePayment.AllocationId,
            bridgePayment.PaymentId,journalYearId,Today,100m,"5613");
        Task<JournalRegistrationResult> BookBridge(BookCashExpenseRequest r) =>
            bridge.ExecuteAsync(r,CancellationToken.None);
        Check((await BookBridge(bridgeRequest with {Registration=bridgeRegistration with {Confirmed=false}})).Error==
            JournalRegistrationError.InvalidRequest,"bridge requires explicit booking confirmation");
        Check((await BookBridge(bridgeRequest with {Registration=bridgeRegistration with {ActorId=viewer}})).Error==
            JournalRegistrationError.NotAuthorized,"viewer cannot book confirmed payment");
        Check((await BookBridge(bridgeRequest with {ExpectedGross=101m})).Error==
            JournalRegistrationError.StaleRevision,"bridge gross must match confirmed evidence");
        Check((await BookBridge(bridgeRequest with {ExpectedExpenseAccount="5611"})).Error==
            JournalRegistrationError.StaleRevision,"bridge category must match current evidence");
        Check((await BookBridge(bridgeRequest with {ExpectedPaymentDate=Today.AddDays(-1)})).Error==
            JournalRegistrationError.StaleRevision,"bridge payment date must match confirmed evidence");
        Check((await BookBridge(bridgeRequest with {Registration=bridgeRegistration with {ExpectedPeriodRevision=Guid.NewGuid()}})).Error==
            JournalRegistrationError.StaleRevision,"bridge requires current period");
        Check((await BookBridge(bridgeRequest with {Registration=bridgeRegistration with {DeductibleVat=21m}})).Error==
            JournalRegistrationError.UnsupportedEvidence,"bridge rejects excess deductible VAT");
        // Existing journal identity is rejected after provisional event/proposal
        // writes. Neither intermediate record may survive the transaction.
        Check((await BookBridge(bridgeRequest with {Registration=bridgeRegistration with {JournalEntryId=journalRows[0].Id}})).Error==
            JournalRegistrationError.AlreadyRegistered,"late admission failure rolls back bridge");
        Check(!await read.AccountingEvents.AnyAsync(e=>e.AllocationId==bridgePayment.AllocationId) &&
            !await read.PostingProposals.AnyAsync(p=>p.Id==bridgeRegistration.PostingId) &&
            !await read.JournalEntries.AnyAsync(j=>j.DocumentId==bridgeDoc) &&
            await read.PaymentAllocations.AnyAsync(a=>a.Id==bridgePayment.AllocationId && a.ReleasedAt==null),
            "failed bridge leaves original payment but no recognition");
        var competitor=bridgeRequest with {Registration=bridgeRegistration with {
            EventId=Guid.NewGuid(),PostingId=Guid.NewGuid(),JournalEntryId=Guid.NewGuid()}};
        var bridgeAttempts=await Task.WhenAll(BookBridge(bridgeRequest),BookBridge(competitor));
        Check(bridgeAttempts.Count(r=>r.Error==JournalRegistrationError.None)==1 &&
            bridgeAttempts.Where(r=>r.Error!=JournalRegistrationError.None).All(r=>
                r.Error is JournalRegistrationError.Conflict or JournalRegistrationError.AlreadyRegistered),
            "concurrent bridge creates exactly one journal entry");
        var bridgeBooked=bridgeAttempts.Single(r=>r.Error==JournalRegistrationError.None);
        Check(bridgeBooked.RegistrationNumber==8 &&
            await read.AccountingEvents.CountAsync(e=>e.AllocationId==bridgePayment.AllocationId)==1 &&
            await read.PostingProposals.CountAsync(p=>p.Id==bridgeRegistration.PostingId ||
                p.Id==competitor.Registration.PostingId)==1 &&
            await read.JournalEntries.CountAsync(j=>j.DocumentId==bridgeDoc)==1 &&
            await read.Payments.CountAsync(p=>p.Id==bridgePayment.PaymentId)==1,
            "atomic bridge preserves evidence and consumes one registration number");
        Check((await BookBridge(bridgeRequest)).Error==JournalRegistrationError.AlreadyRegistered,
            "retry cannot create duplicate recognition");
        var bridgeRead=await new GetAccountingJournal(new EfAccountingJournalReader(options))
            .ExecuteAsync(new(org,owner,Today.Year,Today.Month,AfterRegistrationNumber:7),CancellationToken.None);
        Check(bridgeRead.Error==AccountingJournalError.None && bridgeRead.Page!.Entries.Count==1 &&
            bridgeRead.Page.Entries[0].Id==bridgeBooked.Id && bridgeRead.Page.Entries[0].DocumentId==bridgeDoc &&
            bridgeRead.Page.Entries[0].TotalDebit==100m &&
            bridgeRead.Page.Entries[0].Lines[0].Account=="5613","atomic bridge is immediately visible in definitive journal");
        var bookedReadiness=await ReadinessItem(bridgeDoc);
        Check(bookedReadiness.State==CashExpenseReadinessState.Booked &&
            bookedReadiness.JournalEntryId==bridgeBooked.Id && bookedReadiness.RegistrationNumber==8,
            "readiness reflects actual committed journal, not document status");
        var proposalId=Guid.NewGuid();
        var proposalRev=Guid.NewGuid();
        var missingId=Guid.NewGuid();
        var missingRev=Guid.NewGuid();
        await using(var seed=new TaxoraDb(options))
        {
            var proposed=BatchDoc(proposalId,proposalRev);
            var priorMonth=month.AddMonths(-1);
            proposed.DocumentDate=priorMonth;
            proposed.Period=priorMonth;
            var hint=DocumentAssessment.ReadHint(proposed)!;
            proposed.PostingHintsJson=JsonSerializer.Serialize(hint with {
                PaymentProposal=new DocumentPaymentProposal("invoice",priorMonth,100m,Today,100m,"invoice_paid_confirmation")
            },new JsonSerializerOptions(JsonSerializerDefaults.Web));
            seed.AccountingDocuments.AddRange(proposed,BatchDoc(missingId,missingRev));
            await seed.SaveChangesAsync();
        }
        async Task<MonthlyPaymentProposals> Proposals(Guid scope)
        {
            await using var q=new TaxoraDb(options);
            return await MonthlyPaymentProposalQuery.ReadAsync(q,scope,month,Today,CancellationToken.None);
        }
        var proposals=await Proposals(org);
        Check(proposals.Available && proposals.Items.Count==1 && proposals.Items[0].DocumentId==proposalId,
            "monthly proposals follow payment date and omit absent/registered evidence");
        Check((await Proposals(Guid.NewGuid())).Items.Count==0,"monthly proposals tenant scoped");
        var selected=new MonthlyPaymentItem(proposalId,proposalRev,Guid.NewGuid(),Guid.NewGuid(),Today,100m);
        var strict=batchReq with {Items=[selected],RequireCurrentProposal=true};
        var invalidStrict=await batch.ExecuteAsync(strict with {Items=[selected,new MonthlyPaymentItem(missingId,
            missingRev,Guid.NewGuid(),Guid.NewGuid(),Today,100m)]},CancellationToken.None);
        Check(invalidStrict.Error==ManualPaymentError.SourceChanged && invalidStrict.FailedDocumentId==missingId &&
            !await read.Payments.AnyAsync(p=>p.Id==selected.PaymentId),"missing proposal rolls back whole batch");
        Check((await batch.ExecuteAsync(strict,CancellationToken.None)).Count==1 &&
            (await Proposals(org)).Items.Count==0,"confirmed proposal removed");
        Check((await Undo(new UndoManualPaymentRequest(org,owner,proposalId,proposalRev,selected.AllocationId,true))).Error==
            ManualPaymentError.None,"undo selected proposal");
        Check((await Proposals(org)).Items.Count==0,"undo never revives bulk AI proposal");
        Check((await batch.ExecuteAsync(strict with {Items=[selected with {PaymentId=Guid.NewGuid(),
            AllocationId=Guid.NewGuid()}]},CancellationToken.None)).Error==ManualPaymentError.SourceChanged,
            "old proposal cannot be confirmed after undo");
        // Reverse order: existing bank link, then explicit payment registration.
        var reverseDoc=Guid.NewGuid();var reverseRev=Guid.NewGuid();
        var reverseBank=new BankImportTransaction {BatchId=bankBatch.Id,RowNumber=2,BookingDate=Today,Description="Workshop AB",Amount=-100m};
        var legacy=new BankDocumentLink {TransactionId=reverseBank.Id,DocumentId=reverseDoc,DocumentRevision=reverseRev,
            ReviewVersion=1,ConfirmedByUserId=owner};
        await using(var seed=new TaxoraDb(options))
        {
            seed.AccountingDocuments.Add(BatchDoc(reverseDoc,reverseRev));
            seed.BankImportTransactions.Add(reverseBank);
            await seed.SaveChangesAsync();
            seed.BankTransactionReviews.Add(new BankTransactionReview {TransactionId=reverseBank.Id,Version=1,Decision="business",
                Category="service",BusinessAmount=100m,ReviewedByUserId=owner});
            seed.BankDocumentLinks.Add(legacy);
            await seed.SaveChangesAsync();
        }
        var reverse=req with {DocumentId=reverseDoc,DocumentRevision=reverseRev,PaymentId=Guid.NewGuid(),AllocationId=Guid.NewGuid()};
        await using(var q=new TaxoraDb(options))
        {
            var details=await DocumentPaymentDetailsQuery.ReadAsync(q,org,reverseDoc,Today,CancellationToken.None,true);
            Check(details?.ExpectedBankLinkId==legacy.Id && details.CanRegister,"bank-first confirmation offered");
        }
        Check((await Register(reverse)).Error==ManualPaymentError.AlreadyRegistered,"bank-first requires explicit source identity");
        Check((await Register(reverse with {ExpectedBankLinkId=Guid.NewGuid()})).Error==ManualPaymentError.SourceChanged,"stale bank link rejected");
        Check((await Register(reverse with {ExpectedBankLinkId=legacy.Id,PaymentDate=Today.AddDays(-1)})).Error==ManualPaymentError.None,"bank-first payment registered with explicit differing date");
        Check((await read.Payments.AsNoTracking().SingleAsync(p=>p.Id==reverse.PaymentId)).PaymentDate==Today.AddDays(-1),
            "actual payment date is not overwritten by booking date");
        var reverseLinks=await read.BankDocumentLinks.AsNoTracking().Where(l=>l.DocumentId==reverseDoc).ToListAsync();
        Check(reverseLinks.Count==2 && reverseLinks.Single(l=>l.Id==legacy.Id).ReleasedAt!=null &&
            reverseLinks.Single(l=>l.ReleasedAt==null).SupplementalPaymentId==reverse.PaymentId &&
            await read.PaymentAllocations.CountAsync(a=>a.DocumentId==reverseDoc && a.ReleasedAt==null)==1,
            "bank-first conversion preserves original link and creates one active payment");
        var bankHint = await ReadinessItem(reverseDoc);
        Check(bankHint.State==CashExpenseReadinessState.OutsidePilot &&
            bankHint.PaymentAccount?.State==PaymentAccountSuggestionState.NeedsMapping &&
            bankHint.PaymentAccount.SuggestedAccount==null &&
            bankHint.PaymentAccount.BankAccountId==bankAccount.Id &&
            bankHint.PaymentAccount.BankTransactionId==reverseBank.Id &&
            bankHint.PaymentAccount.BankLinkId==reverseLinks.Single(l=>l.ReleasedAt==null).Id &&
            bankHint.Treatment==null,"exact bank source identifies account without inventing ledger mapping");
        var additionalAccount = new BankImportAccount {OrganizationId=org,CreatedByUserId=owner,
            Label="Second bank fixture",NormalizedLabel="SECOND BANK FIXTURE",Kind="business"};
        await using(var extra=new TaxoraDb(options))
        {
            extra.BankImportAccounts.Add(additionalAccount);
            await extra.SaveChangesAsync();
        }
        var multipleAccounts = await ReadinessItem(reverseDoc);
        Check(multipleAccounts.PaymentAccount?.State==PaymentAccountSuggestionState.NeedsMapping &&
            multipleAccounts.PaymentAccount.SuggestedAccount==null &&
            multipleAccounts.PaymentAccount.BankAccountId==bankAccount.Id,
            "multiple business accounts never collapse silently onto 1930");
        Check((await readiness.ExecuteAsync(new(org,viewer,[reverseDoc]),CancellationToken.None))
            .Items!.Single().PaymentAccount?.State==PaymentAccountSuggestionState.NeedsMapping,
            "authorized viewer can read source suggestion");
        var mapping=await BankLedgerMappingChecks.RunAsync(options,org,owner,viewer,bankAccount.Id,additionalAccount.Id);
        var mappedHint=await ReadinessItem(reverseDoc);
        Check(mappedHint.State==CashExpenseReadinessState.OutsidePilot &&
            mappedHint.PaymentAccount?.State==PaymentAccountSuggestionState.Mapped &&
            mappedHint.PaymentAccount.SuggestedAccount=="1932" &&
            mappedHint.PaymentAccount.MappingId==mapping.Id &&
            mappedHint.PaymentAccount.BankAccountId==bankAccount.Id &&
            mappedHint.Treatment==null,"configured account reused without enabling bank posting");
        Check(mappedHint.VatAssessment?.State==TaxiVatState.NeedsEvidence &&
            mappedHint.VatAssessment.DeductibleVat==null,
            "exact bank mapping still does not establish tax entitlement");
        Check((await Undo(new(org,owner,reverseDoc,reverseRev,reverse.AllocationId,true))).Error==ManualPaymentError.None,
            "bank-first payment can be undone");
        Check(!await read.BankDocumentLinks.AnyAsync(l=>l.DocumentId==reverseDoc && l.ReleasedAt==null),"bank-first undo releases supplemental link");
        Check((await ReadinessItem(reverseDoc)).PaymentAccount?.SuggestedAccount==null,
            "released payment evidence never supplies an account hint");
        var partialDoc=Guid.NewGuid();var partialRev=Guid.NewGuid();
        await using(var seed=new TaxoraDb(options))
        {
            seed.AccountingDocuments.Add(BatchDoc(partialDoc,partialRev));
            await seed.SaveChangesAsync();
        }
        var part=req with {DocumentId=partialDoc,DocumentRevision=partialRev,PaymentId=Guid.NewGuid(),
            AllocationId=Guid.NewGuid(),Amount=40m,ExpectedActiveAllocationIds=[]};
        Check((await Register(part)).Error==ManualPaymentError.None,"explicit partial payment");
        var remainder=part with {PaymentId=Guid.NewGuid(),AllocationId=Guid.NewGuid(),Amount=60m,
            ExpectedActiveAllocationIds=[part.AllocationId]};
        Check((await Register(remainder with {ExpectedActiveAllocationIds=[]})).Error==ManualPaymentError.SourceChanged,
            "stale partial snapshot rejected");
        Check((await Register(remainder with {Amount=61m})).Error==ManualPaymentError.UnsupportedEvidence,"overpayment rejected");
        Check((await Register(remainder)).Error==ManualPaymentError.None,"remaining partial payment");
        await using(var q=new TaxoraDb(options))
        {
            var details=await DocumentPaymentDetailsQuery.ReadAsync(q,org,partialDoc,Today,CancellationToken.None,true);
            Check(details?.Amount==100m && details.Payments?.Count==2 && details.RemainingAmount==0m,"partial payments projected individually");
        }
        Check((await ReadinessItem(partialDoc)).Reason==CashExpenseReadinessReason.MultipleAllocations,
            "partial payments are not treated as ordinary full settlement");
        var debitA=new BankImportTransaction {BatchId=bankBatch.Id,RowNumber=3,BookingDate=Today,Description="Workshop AB",Amount=-40m};
        var debitB=new BankImportTransaction {BatchId=bankBatch.Id,RowNumber=4,BookingDate=Today,Description="Workshop AB",Amount=-60m};
        await using(var seed=new TaxoraDb(options))
        {
            seed.BankImportTransactions.AddRange(debitA,debitB);
            await seed.SaveChangesAsync();
            seed.BankTransactionReviews.AddRange(
                new BankTransactionReview {TransactionId=debitA.Id,Version=1,Decision="business",Category="service",BusinessAmount=40m,ReviewedByUserId=owner},
                new BankTransactionReview {TransactionId=debitB.Id,Version=1,Decision="business",Category="service",BusinessAmount=60m,ReviewedByUserId=owner});
            await seed.SaveChangesAsync();
        }
        Check(await Attach(new(org,owner,debitA.Id,1,partialDoc,partialRev,part.PaymentId,Guid.NewGuid(),true))==AttachBankEvidenceError.None,
            "first partial bank evidence attaches");
        Check(await Attach(new(org,owner,debitB.Id,1,partialDoc,partialRev,remainder.PaymentId,Guid.NewGuid(),true,
            Today,ExplicitSelection:true))==AttachBankEvidenceError.None,
            "second partial bank evidence attaches to same document");
        Check((await ReadinessItem(partialDoc)).Reason==CashExpenseReadinessReason.BankLinkedPayment,
            "bank-linked costs are a system capability gap, not a new confirmation");
        Check(await read.BankDocumentLinks.CountAsync(l=>l.DocumentId==partialDoc && l.ReleasedAt==null)==2 &&
            await read.PaymentAllocations.CountAsync(a=>a.DocumentId==partialDoc && a.ReleasedAt==null)==2,
            "multiple evidence links do not create extra payments");
        var partialEventId=Guid.NewGuid();
        Check((await registerEvent.ExecuteAsync(new(org,owner,part.AllocationId,partialRev,partialEventId,true),
            CancellationToken.None)).Error==AccountingEventRegistrationError.None,"unposted partial event registered");
        Check((await Undo(new(org,owner,partialDoc,partialRev,part.AllocationId,true,partialEventId))).Error==ManualPaymentError.None,
            "explicit correction cancels unposted event via allocation release");
        Check(await read.AccountingEvents.AnyAsync(e=>e.Id==partialEventId) &&
            await read.PaymentAllocations.AnyAsync(a=>a.Id==part.AllocationId && a.ReleasedAt!=null),
            "event and correction history preserved");
        Check((await Undo(new(org,owner,partialDoc,partialRev,part.AllocationId,true,partialEventId))).Error!=ManualPaymentError.None,
            "event cannot be corrected twice");
        var replacementPart=part with {PaymentId=Guid.NewGuid(),AllocationId=Guid.NewGuid(),
            ExpectedActiveAllocationIds=[remainder.AllocationId]};
        Check((await Register(replacementPart)).Error==ManualPaymentError.None,"cancelled event does not block replacement payment");
        var cancelledProposal = new SavePostingProposalRequest(org,owner,partialEventId,Guid.NewGuid(),fiscalYearId,
            cashPeriod.Month,cashPeriod.Revision,Today,"test-cancelled-event",[
                new Taxora.Domain.Accounting.PostingLine("5613",Taxora.Domain.Accounting.PostingSide.Debit,new SekAmount(40m)),
                new Taxora.Domain.Accounting.PostingLine("1930",Taxora.Domain.Accounting.PostingSide.Credit,new SekAmount(40m))],true);
        Check((await workspace.SaveProposalAsync(cancelledProposal,CancellationToken.None)).Error==AccountingWorkspaceError.InvalidProposal,
            "cancelled event cannot create a posting proposal");
        var lockedEvent=Guid.NewGuid();
        Check((await registerEvent.ExecuteAsync(new(org,owner,remainder.AllocationId,partialRev,lockedEvent,true),
            CancellationToken.None)).Error==AccountingEventRegistrationError.None,"event registered before period lock");
        Check((await workspace.LockPeriodAsync(new(org,owner,fiscalYearId,cashPeriod.Month,cashPeriod.Revision,Guid.NewGuid(),true),
            CancellationToken.None)).Error==AccountingWorkspaceError.None,"lock period");
        Check((await Undo(new(org,owner,partialDoc,partialRev,remainder.AllocationId,true,lockedEvent))).Error==
            ManualPaymentError.EventRegistered,"locked event not changed");
        var correctionUseCase=new RequestLockedPaymentCorrection(new EfLockedPaymentCorrectionStore(options),TimeProvider.System);
        var lockedRequest=new LockedPaymentCorrectionRequest(org,owner,partialDoc,partialRev,remainder.AllocationId,
            lockedEvent,Guid.NewGuid(),null,null,true);
        Check(await correctionUseCase.ExecuteAsync(lockedRequest with {ActorId=viewer},CancellationToken.None)==
            LockedPaymentCorrectionError.NotAuthorized,"viewer cannot request correction");
        Check(await correctionUseCase.ExecuteAsync(lockedRequest,CancellationToken.None)==LockedPaymentCorrectionError.None,
            "locked correction intention saved");
        Check(await correctionUseCase.ExecuteAsync(lockedRequest with {RequestId=Guid.NewGuid()},CancellationToken.None)==
            LockedPaymentCorrectionError.AlreadyRequested,"duplicate locked correction rejected");
        Check(await read.LockedPaymentCorrections.AnyAsync(c=>c.Id==lockedRequest.RequestId) &&
            await read.PaymentAllocations.AnyAsync(a=>a.Id==remainder.AllocationId && a.ReleasedAt==null),
            "request preserves original payment and locked period");
        var withdrawUseCase=new WithdrawLockedPaymentCorrection(new EfLockedPaymentCorrectionStore(options),TimeProvider.System);
        var withdrawRequest=new WithdrawLockedPaymentCorrectionRequest(org,owner,partialDoc,partialRev,
            lockedEvent,lockedRequest.RequestId,true);
        Check(await withdrawUseCase.ExecuteAsync(withdrawRequest with {ActorId=viewer},CancellationToken.None)==
            LockedPaymentCorrectionError.NotAuthorized,"viewer cannot withdraw");
        Check(await withdrawUseCase.ExecuteAsync(withdrawRequest,CancellationToken.None)==LockedPaymentCorrectionError.None,
            "owner withdraws pending request");
        Check(await withdrawUseCase.ExecuteAsync(withdrawRequest,CancellationToken.None)==LockedPaymentCorrectionError.SourceChanged,
            "withdrawal cannot repeat");
        Check(await correctionUseCase.ExecuteAsync(lockedRequest with {RequestId=Guid.NewGuid(),ReplacementAmount=55m,
            ReplacementPaymentDate=Today},CancellationToken.None)==LockedPaymentCorrectionError.None,"replacement request allowed");
        Check(await read.LockedPaymentCorrections.CountAsync(c=>c.EventId==lockedEvent)==2 &&
            await read.LockedPaymentCorrections.CountAsync(c=>c.EventId==lockedEvent && c.WithdrawnAt==null)==1 &&
            await read.PaymentAllocations.AnyAsync(a=>a.Id==remainder.AllocationId && a.ReleasedAt==null),
            "withdrawal and replacement history retained; original untouched");
        var groupDoc=Guid.NewGuid();var groupRev=Guid.NewGuid();
        var groupA=new BankImportTransaction {BatchId=bankBatch.Id,RowNumber=5,BookingDate=Today,Description="INSTALLMENT FIXTURE AB",Amount=-110m};
        var groupB=new BankImportTransaction {BatchId=bankBatch.Id,RowNumber=6,BookingDate=Today,Description="INSTALLMENT FIXTURE AB",Amount=-190m};
        await using(var seed=new TaxoraDb(options))
        {
            var invoice=BatchDoc(groupDoc,groupRev);invoice.Supplier="INSTALLMENT FIXTURE AB";invoice.GrossAmount=300m;invoice.VatAmount=60m;invoice.DocumentDate=Today.AddDays(-20);
            seed.AccountingDocuments.Add(invoice);seed.BankImportTransactions.AddRange(groupA,groupB);
            await seed.SaveChangesAsync();
            seed.BankTransactionReviews.AddRange(
                new BankTransactionReview {TransactionId=groupA.Id,Version=1,Decision="business",Category="service",BusinessAmount=110m,ReviewedByUserId=owner},
                new BankTransactionReview {TransactionId=groupB.Id,Version=1,Decision="business",Category="service",BusinessAmount=190m,ReviewedByUserId=owner});
            await seed.SaveChangesAsync();
        }
        var installmentUseCase=new ConfirmBankInstallments(new EfBankInstallmentStore(options),TimeProvider.System);
        var groupRequest=new BankInstallmentRequest(org,owner,groupDoc,groupRev,
            [new(groupA.Id,1,Today),new(groupB.Id,1,Today)],true);
        Check(await installmentUseCase.ExecuteAsync(groupRequest with {Items=[new(groupA.Id,1,Today),new(groupB.Id,2,Today)]},CancellationToken.None)==
            ManualPaymentError.SourceChanged,"stale installment review rejected");
        Check(!await read.PaymentAllocations.AnyAsync(p=>p.DocumentId==groupDoc),"failed group creates no allocations");
        Check(await installmentUseCase.ExecuteAsync(groupRequest with {Items=[new(groupA.Id,1,Today),new(groupB.Id,1,Today.AddDays(-21))]},CancellationToken.None)==
            ManualPaymentError.UnsupportedEvidence,"second installment invalid before invoice");
        Check(!await read.PaymentAllocations.AnyAsync(p=>p.DocumentId==groupDoc) &&
            !await read.BankDocumentLinks.AnyAsync(p=>p.DocumentId==groupDoc),"late group failure rolls back first installment");
        groupRequest=groupRequest with {Items=[new(groupA.Id,1,Today.AddDays(-10)),new(groupB.Id,1,Today)]};
        Check(await installmentUseCase.ExecuteAsync(groupRequest,CancellationToken.None)==ManualPaymentError.None,"bank-first group confirmed");
        Check(await read.Payments.AnyAsync(p=>p.OrganizationId==org && p.Amount==110m && p.PaymentDate==Today.AddDays(-10)),
            "bank-first group keeps explicitly confirmed date beyond old three-day window");
        Check(await read.PaymentAllocations.CountAsync(p=>p.DocumentId==groupDoc && p.ReleasedAt==null)==2 &&
            await read.BankDocumentLinks.CountAsync(l=>l.DocumentId==groupDoc && l.ReleasedAt==null)==2,
            "bank-first group creates exactly two linked payment identities");
        Check(await installmentUseCase.ExecuteAsync(groupRequest,CancellationToken.None)==ManualPaymentError.SourceChanged,"bank-first group cannot be repeated");
        var manualDoc=Guid.NewGuid();var manualRev=Guid.NewGuid();
        var manualA=new BankImportTransaction {BatchId=bankBatch.Id,RowNumber=7,BookingDate=Today,Description="MANUAL GROUP AB",Amount=-70m};
        var manualB=new BankImportTransaction {BatchId=bankBatch.Id,RowNumber=8,BookingDate=Today,Description="MANUAL GROUP AB",Amount=-130m};
        await using(var seed=new TaxoraDb(options))
        {
            foreach(var docId in new[]{manualDoc,Guid.NewGuid()})
            {
                var invoice=BatchDoc(docId,docId==manualDoc?manualRev:Guid.NewGuid());
                invoice.Supplier="MANUAL GROUP AB";invoice.GrossAmount=200m;invoice.VatAmount=40m;invoice.DocumentDate=Today.AddDays(-60);
                seed.AccountingDocuments.Add(invoice);
            }
            seed.BankImportTransactions.AddRange(manualA,manualB);
            await seed.SaveChangesAsync();
            seed.BankTransactionReviews.AddRange(
                new BankTransactionReview {TransactionId=manualA.Id,Version=1,Decision="business",Category="service",BusinessAmount=70m,ReviewedByUserId=owner},
                new BankTransactionReview {TransactionId=manualB.Id,Version=1,Decision="business",Category="service",BusinessAmount=130m,ReviewedByUserId=owner});
            await seed.SaveChangesAsync();
        }
        var explicitGroup=new BankInstallmentRequest(org,owner,manualDoc,manualRev,
            [new(manualA.Id,1,Today.AddDays(-40)),new(manualB.Id,1,Today)],true);
        Check(await installmentUseCase.ExecuteAsync(explicitGroup,CancellationToken.None)==ManualPaymentError.SourceChanged,
            "ambiguous group never automatically chosen");
        Check(await installmentUseCase.ExecuteAsync(explicitGroup with {ExplicitSelection=true},CancellationToken.None)==ManualPaymentError.None,
            "owner selects competing invoice and explicitly confirms older payment date");
        Check(await read.BankDocumentLinks.CountAsync(l=>l.DocumentId==manualDoc && l.ExplicitSelection && l.ReleasedAt==null)==2,
            "manual group selection auditable");
        Console.WriteLine("Manual owner payment persistence, correction and batch checks passed.");
    }
}
