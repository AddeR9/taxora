using Taxora.Application.Banking;
using Taxora.Infrastructure.Persistence.Banking;

internal static class SaveBankReviewsChecks
{
    private static void Check(bool condition, string name)
    {
        if (!condition) throw new Exception("Failed: " + name);
    }

    public static async Task RunAsync()
    {
        var organization = Guid.NewGuid();
        var user = Guid.NewGuid();
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();
        var month = new BankReviewScope.Month(new DateOnly(2026, 10, 1));
        var batch = new BankReviewScope.Batch(Guid.NewGuid());
        using var cts = new CancellationTokenSource();
        var ct = cts.Token;
        var store = new Store { Facts = [new(first, -400m, 0), new(second, -200m, 2)] };
        var service = new SaveBankReviews(store);
        BankReviewInput[] valid = [new(first, 0, "business", "car_wash", 400m), new(second, 2, "mixed", "petrol", 100m)];

        async Task<BankReviewResult> Run(BankReviewInput[]? rows, bool confirmed = true, BankReviewScope? scope = null) =>
            await service.ExecuteAsync(organization, user, scope ?? month, confirmed, rows, ct);

        Check((await Run(valid, false)).Error == BankReviewError.InvalidRequest &&
            (await Run(null)).Error == BankReviewError.InvalidRequest &&
            (await Run([valid[0], valid[0]])).Error == BankReviewError.InvalidRequest &&
            (await Run([null!])).Error == BankReviewError.InvalidRequest &&
            (await Run(Enumerable.Range(0, 501).Select(_ => valid[0] with { TransactionId = Guid.NewGuid() }).ToArray(), scope: batch)).Error == BankReviewError.InvalidRequest &&
            store.Reads == 0, "confirmation, nulls, duplicates and batch size rejected before reading");

        Check((await Run([valid[0], valid[1] with { Version = 1 }])).Error == BankReviewError.ReviewChanged &&
            store.Writes == 0, "stale second review does not append first review");
        Check((await Run([valid[0], valid[1] with { BusinessAmount = 250m }])).Error == BankReviewError.InvalidReview &&
            store.Writes == 0, "invalid second amount does not append first review");

        store.Facts = null;
        Check((await Run(valid)).Error == BankReviewError.NotFound && store.Writes == 0, "missing or foreign rows not written");
        store.Facts = [new(first, -400m, 0), new(second, -200m, 2)];
        var saved = await Run(valid);
        Check(saved == new BankReviewResult(BankReviewError.None, 2) && store.Writes == 1 &&
            store.Decisions!.SequenceEqual(new BankReviewDecision[]
            { new(first, 1, "business", "car_wash", 400m), new(second, 3, "mixed", "petrol", 100m) }),
            "valid reviews appended together with next versions");
        Check(store.Organization == organization && store.User == user && store.Scope == month &&
            store.Ids!.SequenceEqual(new[] { first, second }) && store.Token == ct, "actor, tenant, scope, IDs and cancellation passed");

        store.Saved = false;
        Check((await Run(valid, scope: batch)).Error == BankReviewError.ReviewChanged &&
            store.Scope == batch, "concurrent append returns existing conflict");
        store.Saved = true;
        store.Facts = [new(first, -400m, int.MaxValue)];
        Check((await Run([valid[0] with { Version = int.MaxValue }])).Error == BankReviewError.ReviewChanged,
            "version overflow rejected");
        Check(typeof(SaveBankReviews).Assembly.GetName().Name == "Taxora.Application" &&
            typeof(EfBankReviewStore).Assembly.GetName().Name == "Taxora.Infrastructure", "review boundaries");
        Console.WriteLine("Bank review application checks passed.");
    }

    private sealed class Store : IBankReviewStore
    {
        public IReadOnlyList<BankReviewFact>? Facts { get; set; }
        public bool Saved { get; set; } = true;
        public int Reads { get; private set; }
        public int Writes { get; private set; }
        public Guid Organization { get; private set; }
        public Guid User { get; private set; }
        public BankReviewScope? Scope { get; private set; }
        public IReadOnlyList<Guid>? Ids { get; private set; }
        public CancellationToken Token { get; private set; }
        public IReadOnlyList<BankReviewDecision>? Decisions { get; private set; }

        public Task<IReadOnlyList<BankReviewFact>?> ReadAsync(Guid organizationId, BankReviewScope scope,
            IReadOnlyList<Guid> transactionIds, CancellationToken ct)
        {
            Reads++;
            Organization = organizationId;
            Scope = scope;
            Ids = transactionIds;
            Token = ct;
            return Task.FromResult(Facts);
        }

        public Task<bool> AppendAsync(Guid userId, IReadOnlyList<BankReviewDecision> decisions, CancellationToken ct)
        {
            Writes++;
            User = userId;
            Decisions = decisions;
            Token = ct;
            return Task.FromResult(Saved);
        }
    }
}
