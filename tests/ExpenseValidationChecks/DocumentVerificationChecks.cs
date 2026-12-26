using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Taxora.Api.Accounting;
using Taxora.Api.Data;
using Taxora.Application.Accounting;
using Taxora.Domain.Accounting;
using Taxora.Infrastructure.Persistence.Accounting;

internal static class DocumentVerificationChecks
{
    private static void Check(bool ok, string name)
    {
        if (!ok) throw new Exception("Document verification: " + name);
    }

    internal static void Run()
    {
        var today = new DateOnly(2026, 12, 27);
        var receipt = new DateOnly(2026, 12, 20);
        Check(DocumentVerificationPolicy.AccountingDate("receipt", receipt, "1930", null, today) == receipt, "paid receipt booked on its date");
        Check(DocumentVerificationPolicy.AccountingDate("invoice", receipt, "1930", null, today) is null, "invoice waits for payment date");
        Check(DocumentVerificationPolicy.AccountingDate("invoice", receipt, "1930", today, today) == today, "invoice booked on payment date");
        Check(DocumentVerificationPolicy.AccountingDate("receipt", receipt, "2440", receipt, today) is null, "unpaid invoice account never books");
        Check(DocumentVerificationPolicy.AccountingDate("receipt", today.AddDays(1), "1930", null, today) is null, "future date rejected");

        var lines = DocumentVerificationPolicy.Lines([new("5611", 100m, 0m), new("2641", 25m, 0m), new("1930", 0m, 125m)])!;
        Check(lines.Count == 3 && lines[2] == new VerificationLine("1930", 1, 125m) && DocumentVerificationPolicy.Total(lines) == 125m, "draft lines converted");
        Check(DocumentVerificationPolicy.Lines([new("5611", 100m, 0m), new("1930", 0m, 99m)]) is null, "unbalanced rejected");
        Check(DocumentVerificationPolicy.Lines([new("0611", 100m, 0m), new("1930", 0m, 100m)]) is null, "invalid account rejected");
        Check(DocumentVerificationPolicy.Lines([new("5611", 100m, 100m), new("1930", 0m, 100m)]) is null, "line must be debit or credit");
        var reversed = DocumentVerificationPolicy.Reverse(lines);
        Check(reversed[0].Side == 1 && reversed[2].Side == 0 && reversed[1].Amount == 25m, "reversal mirrors sides");

        Check(DocumentVerificationPolicy.Plan(null, null, lines, receipt) == VerificationPlan.Register, "first verification");
        Check(DocumentVerificationPolicy.Plan(null, null, lines, null) == VerificationPlan.None, "waiting for payment");
        Check(DocumentVerificationPolicy.Plan(lines, receipt, lines.ToArray(), receipt) == VerificationPlan.Unchanged, "same posting keeps verification");
        Check(DocumentVerificationPolicy.Plan(lines, receipt, lines, today) == VerificationPlan.Correct, "changed date is corrected");
        Check(DocumentVerificationPolicy.Plan(lines, receipt, reversed, receipt) == VerificationPlan.Correct, "changed lines are corrected");
        Check(DocumentVerificationPolicy.Plan(lines, receipt, lines, null) == VerificationPlan.ReverseOnly, "now unpaid reverses only");

        Check(DocumentVerificationPolicy.ReversalDate(receipt, today) == today, "reversal dated today in same year");
        Check(DocumentVerificationPolicy.ReversalDate(new DateOnly(2025, 6, 1), today) == new DateOnly(2025, 12, 31), "reversal stays in original year");
        Console.WriteLine("Document verification policy checks passed.");
    }

    internal static async Task RunPostgresAsync(string connection)
    {
        var options = new DbContextOptionsBuilder<TaxoraDb>().UseNpgsql(connection).Options;
        var org = Guid.NewGuid();
        var admin = Guid.NewGuid();
        var owner = Guid.NewGuid();
        var doc = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        var date = DocumentVerificationWriter.Today(now).AddDays(-1);
        var json = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        await using (var seed = new TaxoraDb(options))
        {
            seed.Organizations.Add(new Organization { Id = org, DisplayName = "Verification CI" });
            TaxoraUser User(Guid id) => new() { Id = id, Email = id + "@example.invalid", NormalizedEmail = (id + "@example.invalid").ToUpperInvariant() };
            seed.Users.AddRange(User(admin), User(owner));
            seed.OrganizationMembers.Add(new OrganizationMember { OrganizationId = org, UserId = owner, Role = "owner" });
            seed.AccountingDocuments.Add(new AccountingDocument
            {
                Id = doc, OrganizationId = org, UploadedByUserId = owner, FileName = "receipt.pdf", ContentType = "application/pdf",
                ObjectKey = "fixture/" + doc, Sha256 = doc.ToString("N").PadRight(64, '0'), ByteLength = 100,
                Kind = "receipt", AnalysisState = "sorted", PostingHintState = "done", Revision = Guid.NewGuid(),
                DocumentDate = date, Period = new DateOnly(date.Year, date.Month, 1), Supplier = "Fuel AB", Currency = "SEK",
                GrossAmount = 125m, VatAmount = 25m, Status = "reviewed", ReviewedAt = now, ReviewedByUserId = admin,
                PostingJson = "{}", PostingHintsJson = JsonSerializer.Serialize(
                    new PostingHint("fuel", "5611", null, "card", "test", "receipt", false), json)
            });
            await seed.SaveChangesAsync();
        }
        async Task<DocumentVerificationWriter.Outcome> Apply(ExpenseDraftLine[] lines, string payment = "1930")
        {
            await using var db = new TaxoraDb(options);
            await using var tx = await db.Database.BeginTransactionAsync();
            var outcome = await DocumentVerificationWriter.ApplyAsync(db, new(org, doc, "receipt", date, "Fuel AB", "Drivmedel",
                lines, payment, null, admin, null, "admin_manual"), now, CancellationToken.None);
            await tx.CommitAsync();
            return outcome;
        }
        ExpenseDraftLine[] fuel = [new("5611", 100m, 0m), new("2641", 25m, 0m), new("1930", 0m, 125m)];
        ExpenseDraftLine[] noVat = [new("5611", 125m, 0m), new("1930", 0m, 125m)];

        var first = await Apply(fuel);
        Check(first is { Result: DocumentVerificationWriter.Result.Registered, Number: 1 }, "registers number 1 and opens the year");
        Check((await Apply(fuel)) is { Result: DocumentVerificationWriter.Result.Unchanged, Number: 1 }, "same posting is not booked twice");
        var corrected = await Apply(noVat);
        Check(corrected is { Result: DocumentVerificationWriter.Result.Corrected, Number: 3 }, "correction is reversal 2 and replacement 3");
        Check((await Apply(noVat, "2440")).Result == DocumentVerificationWriter.Result.Reversed, "unpaid again reverses only");
        Check((await Apply(noVat)) is { Result: DocumentVerificationWriter.Result.Registered, Number: 5 }, "paid again registers a new verification");

        var reader = new EfAccountingJournalReader(options);
        var page = await reader.ReadAsync(new GetAccountingJournalRequest(org, owner, date.Year), CancellationToken.None);
        var entries = page.Page!.Entries;
        Check(page.Error == AccountingJournalError.None && entries.Count == 5, "journal shows all five verifications");
        Check(entries[0] is { Kind: JournalEntryKind.Original, RegistrationNumber: 1, TotalDebit: 125m } &&
            entries[0].ReversalId == entries[1].Id && entries[0].ReplacementId == entries[2].Id, "original links its correction");
        Check(entries[1] is { Kind: JournalEntryKind.Reversal, OriginalRegistrationNumber: 1 } &&
            entries[1].Lines.Single(l => l.Account == "1930").Debit == 125m, "reversal mirrors the original");
        Check(entries[2] is { Kind: JournalEntryKind.Replacement, OriginalRegistrationNumber: 1 } && entries[2].Lines.Count == 2, "replacement holds new lines");
        Check(entries[3] is { Kind: JournalEntryKind.Reversal, OriginalRegistrationNumber: 3 }, "replacement can itself be reversed");

        await using (var db = new TaxoraDb(options))
        {
            var rejected = false;
            try { await db.Database.ExecuteSqlInterpolatedAsync($"""UPDATE "DocumentVerifications" SET "Description"='x' WHERE "OrganizationId"={org}"""); }
            catch (Npgsql.PostgresException e) when (e.SqlState == "23514") { rejected = true; }
            Check(rejected, "verifications are append-only");
        }
        Console.WriteLine("Document verification PostgreSQL checks passed.");
    }
}
