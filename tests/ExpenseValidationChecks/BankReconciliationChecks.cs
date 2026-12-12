using Taxora.Api.Accounting;
using Taxora.Application.Banking;
using Taxora.Infrastructure.Persistence.Banking;

internal static class BankReconciliationChecks
{
    private static void Check(bool condition, string name)
    {
        if (!condition) throw new Exception("Failed: " + name);
    }

    public static async Task RunAsync()
    {
        var organization = Guid.NewGuid();
        var user = Guid.NewGuid();
        var month = new DateOnly(2026, 10, 1);
        var first = new BankLinkInput(Guid.NewGuid(), 2, Guid.NewGuid(), Guid.NewGuid());
        var second = new BankLinkInput(Guid.NewGuid(), 3, Guid.NewGuid(), Guid.NewGuid());
        BankLinkInput[] links = [first, second];
        using var cts = new CancellationTokenSource();
        var ct = cts.Token;
        var reviews = links.ToDictionary(l => l.TransactionId, l => new BankLinkReview(l.ReviewVersion, "business"));
        var matches = links.ToDictionary(l => l.TransactionId, l => new BankMatchHint("suggested", l.DocumentId));
        var revisions = links.ToDictionary(l => l.DocumentId, l => l.DocumentRevision);
        var store = new Store { Evidence = new(reviews, new(matches, revisions, true)) };
        var confirm = new ConfirmBankDocumentLinks(store);
        var release = new ReleaseBankDocumentLink(store);

        Task<BankLinkResult> Run(BankLinkInput[]? rows, bool confirmed = true) =>
            confirm.ExecuteAsync(organization, user, month, confirmed, rows, ct);

        Check((await Run(links, false)).Error == BankLinkError.InvalidRequest &&
            (await Run(null)).Error == BankLinkError.InvalidRequest &&
            (await Run([null!])).Error == BankLinkError.InvalidRequest &&
            (await Run([first, first])).Error == BankLinkError.InvalidRequest &&
            (await Run([first, second with { DocumentId = first.DocumentId }])).Error == BankLinkError.InvalidRequest &&
            store.ConfirmCalls == 0, "invalid and duplicate links rejected before store");
        Check((await Run([first, second with { ReviewVersion = 2 }])).Error == BankLinkError.LinkChanged &&
            (await Run([first, second with { DocumentRevision = Guid.NewGuid() }])).Error == BankLinkError.LinkChanged &&
            store.Writes == 0, "stale second link prevents any append");
        reviews[second.TransactionId] = new(second.ReviewVersion, "private");
        Check((await Run(links)).Error == BankLinkError.LinkChanged && store.Writes == 0, "private transaction rejected");
        reviews[second.TransactionId] = new(second.ReviewVersion, "mixed");
        matches[second.TransactionId] = new("ambiguous");
        Check((await Run(links)).Error == BankLinkError.LinkChanged && store.Writes == 0, "ambiguous candidate rejected");
        matches[second.TransactionId] = new("suggested", second.DocumentId, "due_date");
        Check((await Run(links)).Error == BankLinkError.IndividualReviewRequired && store.Writes == 0,
            "invoice date candidate requires individual confirmation");
        Check(await Run([second]) == new BankLinkResult(BankLinkError.None, 1), "individual invoice candidate allowed");
        store.Evidence = new(reviews, new(matches, revisions, false));
        Check((await Run([second])).Error == BankLinkError.LinkChanged && store.Writes == 1, "incomplete candidate set rejected");
        store.Evidence = new(reviews, new(matches, revisions, true));
        matches[second.TransactionId] = new("suggested", second.DocumentId);
        Check(await Run(links) == new BankLinkResult(BankLinkError.None, 2) && store.Writes == 2 &&
            store.Links!.SequenceEqual(links), "valid links appended together");
        Check(store.Organization == organization && store.User == user && store.Month == month &&
            store.Token == ct, "organization, actor, scope and cancellation forwarded");
        store.ForcedError = BankLinkError.NotFound;
        Check((await Run(links)).Error == BankLinkError.NotFound && store.Writes == 2, "foreign or missing scope");
        store.ForcedError = BankLinkError.LinkChanged;
        Check((await Run(links)).Error == BankLinkError.LinkChanged && store.Writes == 2, "reserved or conflicting link");

        var linkId = Guid.NewGuid();
        Check((await release.ExecuteAsync(organization, user, linkId, false, ct)).Error == BankLinkError.InvalidRequest &&
            store.ReleaseCalls == 0, "release requires confirmation");
        Check((await release.ExecuteAsync(organization, user, linkId, true, ct)).Error == BankLinkError.NotFound,
            "foreign, missing or released link");
        store.ReleaseFound = true;
        Check(await release.ExecuteAsync(organization, user, linkId, true, ct) == new BankLinkResult(BankLinkError.None, 1) &&
            store.Organization == organization && store.User == user && store.LinkId == linkId && store.Token == ct,
            "release retains actor and organization scope");
        Check(typeof(ConfirmBankDocumentLinks).Assembly.GetName().Name == "Taxora.Application" &&
            typeof(EfBankReconciliationStore).Assembly.GetName().Name == "Taxora.Infrastructure" &&
            typeof(DocumentAssessment).Assembly == typeof(EfBankMatchSource).Assembly, "reconciliation boundaries");
        var invoiceId=Guid.NewGuid();
        var debit1=new BankMatchPayment(Guid.NewGuid(),month,"Fixture Installment AB",-40m);
        var debit2=new BankMatchPayment(Guid.NewGuid(),month.AddDays(10),"Fixture Installment AB",-60m);
        var invoice=new InstallmentInvoice(invoiceId,"Fixture Installment AB",month,100m);
        Check(BankInstallmentMatching.Find([debit1,debit2],[invoice]).Single().TransactionIds.Count==2,
            "unique exact total installment group");
        Check(BankInstallmentMatching.Find([debit1,debit2],[invoice,invoice with {DocumentId=Guid.NewGuid()}]).Count==0,
            "competing invoice suppresses group");
        Check(BankInstallmentMatching.Find([debit1,debit2,debit1 with {Id=Guid.NewGuid()}],[invoice]).Count==0,
            "no arbitrary subset or duplicate debit accepted");
        var recorded=new RecordedPaymentCandidate(Guid.NewGuid(),invoiceId,"Fixture Installment AB",month,40m);
        var late=debit1 with {Id=Guid.NewGuid(),BookingDate=month.AddDays(30)};
        Check(RecordedPaymentMatching.Find([late],[recorded])[late.Id]?.PaymentId==recorded.PaymentId,
            "bounded 30 day candidate");
        Check(RecordedPaymentMatching.Find([late with {BookingDate=month.AddDays(31)}],[recorded]).Count==0,
            "outside bounded date review not suggested");
        Check(RecordedPaymentMatching.Find([debit1,late],[recorded])[debit1.Id] is null,
            "competing bank rows do not resolve by nearest date");
        Check(RecordedPaymentMatching.Find([debit1,debit1],[recorded]).Count==0,"duplicate bank identity fails closed");
        Console.WriteLine("Bank reconciliation application checks passed.");
    }

    private sealed class Store : IBankReconciliationStore
    {
        public required BankLinkEvidence Evidence { get; set; }
        public BankLinkError ForcedError { get; set; }
        public bool ReleaseFound { get; set; }
        public int ConfirmCalls { get; private set; }
        public int ReleaseCalls { get; private set; }
        public int Writes { get; private set; }
        public Guid Organization { get; private set; }
        public Guid User { get; private set; }
        public Guid LinkId { get; private set; }
        public DateOnly Month { get; private set; }
        public CancellationToken Token { get; private set; }
        public IReadOnlyList<BankLinkInput>? Links { get; private set; }

        public Task<BankLinkError> ConfirmAsync(Guid organizationId, Guid userId, DateOnly start,
            IReadOnlyList<BankLinkInput> links, Func<BankLinkEvidence, BankLinkError> validate, CancellationToken ct)
        {
            ConfirmCalls++;
            Organization = organizationId;
            User = userId;
            Month = start;
            Token = ct;
            var error = ForcedError != BankLinkError.None ? ForcedError : validate(Evidence);
            if (error == BankLinkError.None)
            {
                Writes++;
                Links = links.ToArray();
            }
            return Task.FromResult(error);
        }

        public Task<bool> ReleaseAsync(Guid organizationId, Guid userId, Guid linkId, CancellationToken ct)
        {
            ReleaseCalls++;
            Organization = organizationId;
            User = userId;
            LinkId = linkId;
            Token = ct;
            return Task.FromResult(ReleaseFound);
        }
    }
}
