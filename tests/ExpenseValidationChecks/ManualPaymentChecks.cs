using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Taxora.Api.Accounting;
using Taxora.Api.Data;
using Taxora.Application.Payments;
using Taxora.Infrastructure.Persistence.Payments;

internal static class ManualPaymentChecks
{
    private static void Check(bool value, string name)
    { if (!value) throw new Exception("Failed: " + name); }

    private sealed class Spy : IManualPaymentStore
    {
        public int Calls;
        public Task<ManualPaymentResult> RegisterAsync(RegisterManualPaymentRequest request, DateTimeOffset now, CancellationToken ct)
        { Calls++; return Task.FromResult(new ManualPaymentResult(ManualPaymentError.None, request.PaymentId, request.AllocationId)); }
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
            request with { DocumentRevision = Guid.Empty } })
            Check((await useCase.ExecuteAsync(invalid, CancellationToken.None)).Error == ManualPaymentError.InvalidRequest,
                "invalid owner evidence rejected");
        Check(spy.Calls == 0, "invalid commands never reach store");
        Check((await useCase.ExecuteAsync(request, CancellationToken.None)).Error == ManualPaymentError.None && spy.Calls == 1,
            "explicit evidence passed to store");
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
        Console.WriteLine("Manual owner payment persistence checks passed.");
    }
}
