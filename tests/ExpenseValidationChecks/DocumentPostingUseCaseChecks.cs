using System.Text.Json;
using Taxora.Api.Accounting;
using Taxora.Api.Agencies;
using Taxora.Application.Documents;
using Taxora.Infrastructure.Persistence.Documents;

internal static class DocumentPostingUseCaseChecks
{
    private static void Check(bool condition, string name)
    {
        if (!condition) throw new Exception("Failed: " + name);
    }

    public static async Task RunAsync()
    {
        var org = Guid.NewGuid();
        var user = Guid.NewGuid();
        var id = Guid.NewGuid();
        var revision = Guid.NewGuid();
        var agency = Guid.NewGuid();
        using var cts = new CancellationTokenSource();
        var ct = cts.Token;
        var clock = new FixedClock(new DateTimeOffset(2026, 10, 15, 12, 0, 0, TimeSpan.Zero));
        var source = new PreviewSource();
        var expense = new PreviewExpensePosting(source);
        var loan = new PreviewLoanPosting(source, clock);
        var expenseCommand = new ExpensePreviewCommand("5611", "1930", 250m, true, true);
        Task<DocumentPreviewResult> Expense() => expense.ExecuteAsync(org, id, expenseCommand, ct);
        Check((await Expense()).Error == DocumentPreviewError.NotFound, "missing expense");
        source.Expense = new(revision, true, null, 1250m, 250m);
        Check((await Expense()).Error == DocumentPreviewError.SpecialReviewRequired, "special review precedes validation");
        source.Expense = source.Expense with { SpecialReviewRequired = false };
        Check((await Expense()).Error == DocumentPreviewError.ExpenseValidationUnavailable, "missing validation");
        source.Expense = source.Expense with { Validation = new(1000m, Array.Empty<string>()) };
        var e = await Expense();
        Check(e.Error == DocumentPreviewError.None && e.Value!.Revision == revision &&
            e.Value.RuleVersion == ExpensePostingPreview.RuleVersion && e.Value.Preview.HasBalancedPreview,
            "expense preview result");
        Check(source.Organization == org && source.Document == id && source.Token == ct, "preview scope");

        var loanCommand = new LoanPreviewCommand(revision, "2350", "1930", true, true, true, true);
        Task<DocumentPreviewResult> Loan() => loan.ExecuteAsync(org, id, loanCommand, ct);
        Check((await Loan()).Error == DocumentPreviewError.NotFound, "missing loan");
        var lines = InvoiceLineValidation.Assess(new InvoiceLineReading[]
            { new("Principal", 900m, "loan_principal"), new("Interest", 100m, "interest") }, 1000m)!;
        source.Loan = new(Guid.NewGuid(), "invoice", "sorted", false, new DateOnly(2026,10,1),
            "Lender", "SEK", 1000m, null, "invoice", false, lines);
        Check((await Loan()).Error == DocumentPreviewError.StaleRevision, "stale loan revision");
        source.Loan = source.Loan with { Revision = revision, HasIncomeStatement = true };
        Check((await Loan()).Error == DocumentPreviewError.LoanValidationUnavailable, "income not a loan preview");
        source.Loan = source.Loan with { HasIncomeStatement = false };
        var l = await Loan();
        Check(l.Error == DocumentPreviewError.None && l.Value!.Preview.HasBalancedPreview &&
            l.Value.RuleVersion == LoanPostingPreview.RuleVersion, "confirmed missing VAT loan preview");
        var unconfirmed = await loan.ExecuteAsync(org,id,loanCommand with { NoVatConfirmed = false },ct);
        Check(unconfirmed.Error == DocumentPreviewError.None && !unconfirmed.Value!.Preview.HasBalancedPreview,
            "missing VAT is not inferred without confirmation");

        var store = new ApprovalStore();
        var approve = new ApproveExpensePosting(store, clock);
        var command = new ApproveExpenseCommand(revision, "5611", "1930", 250m, true);
        Task<ApproveExpenseError> Approve(ApproveExpenseCommand c) => approve.ExecuteAsync(user,org,id,c,ct);
        Check(await Approve(command with { Confirmed = false }) == ApproveExpenseError.InvalidRequest &&
            store.AgencyCalls == 0, "confirmation before agency read");
        Check(await Approve(command) == ApproveExpenseError.Forbidden, "agency permission");
        store.Agency = agency;
        Check(await Approve(command with { PaymentAccount = "2018" }) == ApproveExpenseError.InvalidAccounts &&
            store.Reads == 0, "agency account restriction");
        Check(await Approve(command) == ApproveExpenseError.SourceChanged, "missing or stale source");
        store.Facts = new(1250m, 100m, true, false, null, false);
        Check(await Approve(command) == ApproveExpenseError.InvalidAmounts, "amount error precedence");
        store.Facts = store.Facts with { Vat = 250m };
        Check(await Approve(command) == ApproveExpenseError.InvalidClassification, "invalid hint");
        store.Facts = store.Facts with { InvalidClassification = false, IsLease = true };
        Check(await Approve(command) == ApproveExpenseError.LeaseReviewRequired && store.Writes == 0, "lease guard");
        store.Facts = store.Facts with { IsLease = false };
        Check(await Approve(command) == ApproveExpenseError.WriteConflict, "conditional write conflict");
        store.Save = ApproveExpenseError.PeriodLocked;
        Check(await Approve(command) == ApproveExpenseError.PeriodLocked, "locked period is reported, not a success");
        store.Save = ApproveExpenseError.None;
        Check(await Approve(command) == ApproveExpenseError.None && store.Writes == 3 &&
            store.Organization == org && store.User == user && store.Document == id &&
            store.Revision == revision && store.Token == ct, "approval scope and revision");
        var approval = store.Approval!;
        var legacy = new ApprovedPosting("5611","1930",250m,
            new PostingLine[] { new("5611",1000m,0m), new("2641",250m,0m), new("1930",0m,1250m) },
            user, agency, clock.GetUtcNow());
        var json = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        Check(JsonSerializer.Serialize(approval,json) == JsonSerializer.Serialize(legacy,json),
            "approved proposal JSON unchanged");
        Check(typeof(PreviewExpensePosting).Assembly.GetName().Name == "Taxora.Application" &&
            typeof(ApproveExpensePosting).Assembly == typeof(PreviewExpensePosting).Assembly &&
            typeof(DocumentReadModel).Assembly.GetName().Name == "Taxora.Infrastructure" &&
            typeof(EfMonthlyCostSource).Assembly == typeof(DocumentReadModel).Assembly &&
            typeof(EfExpenseApprovalStore).Assembly == typeof(DocumentReadModel).Assembly, "document boundaries");
        Console.WriteLine("Document posting use case checks passed.");
    }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class PreviewSource : IDocumentPostingPreviewSource
    {
        public ExpensePreviewFacts? Expense { get; set; }
        public LoanPreviewFacts? Loan { get; set; }
        public Guid Organization { get; private set; }
        public Guid Document { get; private set; }
        public CancellationToken Token { get; private set; }

        public Task<ExpensePreviewFacts?> ReadExpenseAsync(Guid organizationId, Guid documentId, CancellationToken ct)
        {
            Organization = organizationId; Document = documentId; Token = ct;
            return Task.FromResult(Expense);
        }
        public Task<LoanPreviewFacts?> ReadLoanAsync(Guid organizationId, Guid documentId, CancellationToken ct)
        {
            Organization = organizationId; Document = documentId; Token = ct;
            return Task.FromResult(Loan);
        }
    }

    private sealed class ApprovalStore : IExpenseApprovalStore
    {
        public Guid? Agency { get; set; }
        public ApprovalDocumentFacts? Facts { get; set; }
        public ApproveExpenseError Save { get; set; } = ApproveExpenseError.WriteConflict;
        public int AgencyCalls { get; private set; }
        public int Reads { get; private set; }
        public int Writes { get; private set; }
        public Guid Organization { get; private set; }
        public Guid User { get; private set; }
        public Guid Document { get; private set; }
        public Guid Revision { get; private set; }
        public CancellationToken Token { get; private set; }
        public ExpenseApproval? Approval { get; private set; }

        public Task<Guid?> FindWriterAgencyAsync(Guid userId, Guid organizationId, CancellationToken ct)
        {
            AgencyCalls++;
            User = userId; Organization = organizationId; Token = ct;
            return Task.FromResult(Agency);
        }
        public Task<ApprovalDocumentFacts?> ReadAsync(Guid userId, Guid organizationId, Guid agencyId,
            Guid documentId, Guid revision, CancellationToken ct)
        {
            Reads++;
            User = userId; Organization = organizationId; Document = documentId; Revision = revision; Token = ct;
            return Task.FromResult(agencyId == Agency ? Facts : null);
        }
        public Task<ApproveExpenseError> SaveAsync(Guid organizationId, Guid documentId, Guid revision, ExpenseApproval approval, CancellationToken ct)
        {
            Writes++;
            Organization = organizationId; Document = documentId; Revision = revision; Approval = approval; Token = ct;
            return Task.FromResult(Save);
        }
    }
}
