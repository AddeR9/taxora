using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Taxora.Api.Accounting;
using Taxora.Api.Data;
using Taxora.Application.Accounting;
using Taxora.Application.Documents;
using Taxora.Domain.Accounting;
using Taxora.Infrastructure.Persistence.Accounting;
using Taxora.Infrastructure.Persistence.Documents;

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
        Check(DocumentVerificationPolicy.SalesDate(new DateOnly(2026, 11, 1), today) == new DateOnly(2026, 11, 30), "sales booked on month end");
        Check(DocumentVerificationPolicy.SalesDate(new DateOnly(2026, 12, 1), today) is null, "current month waits until it ends");
        Check(DocumentVerificationPolicy.SalesDate(new DateOnly(2024, 2, 1), today) == new DateOnly(2024, 2, 29), "leap year month end");

        Check(DocumentVerificationPolicy.PaidFromAccount("business") == "1930" && DocumentVerificationPolicy.PaidFromAccount("private") == "2018" &&
            DocumentVerificationPolicy.PaidFromAccount("cash") == "1910" && DocumentVerificationPolicy.PaidFromAccount("2440") is null, "paid-from choices");
        ExpenseDraftLine[] unpaid = [new("5616", 357m, 0m), new("2440", 0m, 357m)];
        Check(DocumentVerificationPolicy.WithPayment(unpaid, "2440", "1930") is [{ Account: "5616", Debit: 357m }, { Account: "1930", Credit: 357m }],
            "unpaid invoice settled from business account");
        ExpenseDraftLine[] loan = [new("2350", 3000m, 0m), new("8410", 450m, 0m), new("2440", 0m, 3450m)];
        Check(DocumentVerificationPolicy.WithPayment(loan, "2440", "2018")?[2] == new ExpenseDraftLine("2018", 0m, 3450m), "loan paid privately keeps the split");
        Check(DocumentVerificationPolicy.WithPayment(unpaid, "1930", "1930") is null, "approved payment account must match a credit line");
        Check(DocumentVerificationPolicy.WithPayment(unpaid, "2440", "2440") is null, "still unpaid is not a payment");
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

        var invoice = Guid.NewGuid();
        var invoiceRevision = Guid.NewGuid();
        await using (var seed = new TaxoraDb(options))
        {
            seed.AccountingDocuments.Add(new AccountingDocument
            {
                Id = invoice, OrganizationId = org, UploadedByUserId = owner, FileName = "trangselskatt.pdf", ContentType = "application/pdf",
                ObjectKey = "fixture/" + invoice, Sha256 = invoice.ToString("N").PadRight(64, '0'), ByteLength = 100,
                Kind = "invoice", AnalysisState = "sorted", PostingHintState = "done", Revision = invoiceRevision,
                DocumentDate = date, Period = new DateOnly(date.Year, date.Month, 1), Supplier = "Transportstyrelsen", Currency = "SEK",
                GrossAmount = 357m, VatAmount = 0m, Status = "reviewed", ReviewedAt = now, ReviewedByUserId = admin,
                PostingJson = """{"source":"admin_manual","paymentAccount":"2440","lines":[{"account":"5616","debit":357,"credit":0},{"account":"2440","debit":0,"credit":357}]}""",
                PostingHintsJson = JsonSerializer.Serialize(new PostingHint("congestion_tax", "5616", null, "unpaid_invoice", "test", "invoice", false), json)
            });
            await seed.SaveChangesAsync();
        }
        async Task<(PaymentConfirmation.Result Result, long? Number)> Confirm(Guid revision, string from = "business")
        {
            await using var db = new TaxoraDb(options);
            return await PaymentConfirmation.ConfirmAsync(db, db.AccountingDocuments.Where(d => d.OrganizationId == org), invoice,
                new(revision, date, from, true), owner, null, now, CancellationToken.None);
        }
        Check((await Confirm(invoiceRevision, "2440")).Result == PaymentConfirmation.Result.Invalid, "unpaid is not a payment source");
        Check(await Confirm(invoiceRevision) is { Result: PaymentConfirmation.Result.Booked, Number: 6 }, "customer confirmation books the invoice");
        await using (var db = new TaxoraDb(options))
        {
            var current = await db.AccountingDocuments.AsNoTracking().SingleAsync(d => d.Id == invoice);
            Check(current.PostingJson!.Contains("\"paymentAccount\":\"1930\""), "posting records the confirmed payment");
            Check((await Confirm(current.Revision)).Result == PaymentConfirmation.Result.AlreadyBooked, "confirmation is not booked twice");
        }
        var paidPage = await reader.ReadAsync(new GetAccountingJournalRequest(org, owner, date.Year, null, 5), CancellationToken.None);
        Check(paidPage.Page!.Entries is [{ RegistrationNumber: 6, AccountingDate: var booked } paidEntry] && booked == date &&
            paidEntry.Lines.Single(l => l.Account == "1930").Credit == 357m, "invoice booked on the payment date against the bank");

        var report = Guid.NewGuid();
        var lastMonth = new DateOnly(DocumentVerificationWriter.Today(now).Year, DocumentVerificationWriter.Today(now).Month, 1).AddMonths(-1);
        await using (var seed = new TaxoraDb(options))
        {
            seed.MonthlyReports.Add(new MonthlyReport { Id = report, UserId = owner, OrganizationId = org, Period = lastMonth,
                Source = "akarnet", Status = "verified", SalesPostingJson = "{}", SalesPostingRevision = Guid.NewGuid() });
            await seed.SaveChangesAsync();
        }
        ExpenseDraftLine[] sales = [new("1580", 1060m, 0m), new("3003", 0m, 1000m), new("2631", 0m, 60m)];
        async Task<DocumentVerificationWriter.Outcome> Sell(ExpenseDraftLine[] lines)
        {
            await using var db = new TaxoraDb(options);
            await using var tx = await db.Database.BeginTransactionAsync();
            var outcome = await DocumentVerificationWriter.ApplySalesAsync(db, new(org, report, lastMonth, "Taxiintäkter via Åkarnet",
                lines, owner, null), now, CancellationToken.None);
            await tx.CommitAsync();
            return outcome;
        }
        var sold = await Sell(sales);
        Check(sold.Result == DocumentVerificationWriter.Result.Registered && sold.Number is not null, "approved month sales are booked");
        Check((await Sell(sales)).Result == DocumentVerificationWriter.Result.Unchanged, "same sales are not booked twice");
        var salesPage = await reader.ReadAsync(new GetAccountingJournalRequest(org, owner, lastMonth.Year, lastMonth.Month), CancellationToken.None);
        Check(salesPage.Page!.Entries.Any(e => e.DocumentId == report && e.AccountingDate == lastMonth.AddMonths(1).AddDays(-1) &&
            e.Lines.Single(l => l.Account == "2631").Credit == 60m), "sales verification on the last day of the month");
        await AtomicCorrectionsAsync(options, admin, owner);
        Console.WriteLine("Document verification PostgreSQL checks passed.");
    }

    // A correction is all or nothing: a locked replacement period keeps the original active and the approval unchanged.
    private static async Task AtomicCorrectionsAsync(DbContextOptions<TaxoraDb> options, Guid admin, Guid owner)
    {
        var org = Guid.NewGuid();
        var agencyUser = Guid.NewGuid();
        var doc = Guid.NewGuid();
        var june = new DateTimeOffset(2026, 6, 15, 10, 0, 0, TimeSpan.Zero);
        var march = new DateOnly(2026, 3, 10);
        var agency = new AccountingAgency { Name = "Atomic Redovisning", OrganizationNumber = "000000-0001" };
        var json = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        await using (var seed = new TaxoraDb(options))
        {
            seed.Organizations.Add(new Organization { Id = org, DisplayName = "Atomic correction CI" });
            seed.Users.Add(new TaxoraUser { Id = agencyUser, Email = agencyUser + "@example.invalid",
                NormalizedEmail = (agencyUser + "@example.invalid").ToUpperInvariant() });
            seed.OrganizationMembers.Add(new OrganizationMember { OrganizationId = org, UserId = owner, Role = "owner" });
            seed.AccountingAgencies.Add(agency);
            seed.AgencyMembers.Add(new AgencyMember { AgencyId = agency.Id, UserId = agencyUser, Role = "owner" });
            seed.AgencyClientLinks.Add(new AgencyClientLink { OrganizationId = org, CustomerUserId = owner, AgencyId = agency.Id,
                Status = "active", ActivatedAt = june });
            seed.AccountingDocuments.Add(new AccountingDocument
            {
                Id = doc, OrganizationId = org, UploadedByUserId = owner, FileName = "receipt.pdf", ContentType = "application/pdf",
                ObjectKey = "fixture/" + doc, Sha256 = doc.ToString("N").PadRight(64, '0'), ByteLength = 100,
                Kind = "receipt", AnalysisState = "sorted", PostingHintState = "done", Revision = Guid.NewGuid(),
                DocumentDate = march, Period = new DateOnly(2026, 3, 1), Supplier = "Fuel AB", Currency = "SEK",
                GrossAmount = 125m, VatAmount = 25m, Status = "reviewed", ReviewedAt = june, ReviewedByUserId = admin,
                PostingJson = "{}", PostingHintsJson = JsonSerializer.Serialize(
                    new PostingHint("fuel", "5611", null, "card", "test", "receipt", false), json)
            });
            await seed.SaveChangesAsync();
        }
        async Task<int[]> Kinds(Guid? document, Guid? report)
        {
            await using var db = new TaxoraDb(options);
            return (await db.Database.SqlQuery<int>($"""
                SELECT "Kind"::int AS "Value" FROM "DocumentVerifications"
                WHERE "OrganizationId"={org} AND ("DocumentId"={document} OR "ReportId"={report}) ORDER BY "RegistrationNumber"
                """).ToListAsync()).ToArray();
        }
        async Task Lock(DateOnly date)
        {
            await using var db = new TaxoraDb(options);
            Check(await db.Database.ExecuteSqlInterpolatedAsync($"""
                UPDATE "FiscalPeriods" p SET "Revision"={Guid.NewGuid()},"LockedBy"={admin},"LockedAt"={june}
                FROM "FiscalYears" y WHERE y."Id"=p."FiscalYearId" AND y."OrganizationId"={org} AND y."Year"={date.Year}
                  AND p."OrganizationId"={org} AND p."Month"={date.Month} AND p."LockedAt" IS NULL
                """) == 1, "fixture period locked");
        }
        // Commits whatever the outcome, so only the writer itself can keep a half correction out.
        async Task<DocumentVerificationWriter.Outcome> Apply(DateOnly date, ExpenseDraftLine[] lines, string payment = "1930")
        {
            await using var db = new TaxoraDb(options);
            await using var tx = await db.Database.BeginTransactionAsync();
            var outcome = await DocumentVerificationWriter.ApplyAsync(db, new(org, doc, "receipt", date, "Fuel AB", "Drivmedel",
                lines, payment, null, admin, null, "admin_manual"), june, CancellationToken.None);
            await tx.CommitAsync();
            return outcome;
        }
        ExpenseDraftLine[] fuel = [new("5611", 100m, 0m), new("2641", 25m, 0m), new("1930", 0m, 125m)];
        ExpenseDraftLine[] noVat = [new("5611", 125m, 0m), new("1930", 0m, 125m)];

        Check((await Apply(march, fuel)).Result == DocumentVerificationWriter.Result.Registered, "March original registered");
        await Lock(new DateOnly(2026, 2, 1));
        Check((await Apply(new DateOnly(2026, 2, 10), noVat)).Result == DocumentVerificationWriter.Result.PeriodLocked &&
            await Kinds(doc, null) is [0], "open reversal period but locked replacement period writes no lone reversal");

        // The agency re-approves a reopened document after March was locked: reversal in June is open, replacement in March is not.
        await using (var db = new TaxoraDb(options))
            await db.AccountingDocuments.Where(d => d.Id == doc).ExecuteUpdateAsync(s => s.SetProperty(d => d.PostingJson, (string?)null));
        await Lock(march);
        var before = await ReadDocument();
        async Task<AccountingDocument> ReadDocument()
        {
            await using var db = new TaxoraDb(options);
            return await db.AccountingDocuments.AsNoTracking().SingleAsync(d => d.Id == doc);
        }
        ApproveExpenseError approved;
        await using (var db = new TaxoraDb(options))
            approved = await new EfExpenseApprovalStore(db).SaveAsync(org, doc, before.Revision,
                new ExpenseApproval("5611", "1930", 0m, noVat, agencyUser, agency.Id, june), CancellationToken.None);
        var after = await ReadDocument();
        Check(approved == ApproveExpenseError.PeriodLocked && after.Revision == before.Revision && after.PostingJson is null &&
            await Kinds(doc, null) is [0], "a failed cost correction keeps the original verification and the document unapproved");
        Check((await Apply(march, noVat, "2440")).Result == DocumentVerificationWriter.Result.Reversed &&
            await Kinds(doc, null) is [0, 1], "an intended reversal without replacement still works");

        var now = DateTimeOffset.UtcNow;
        var today = DocumentVerificationWriter.Today(now);
        var lastMonth = new DateOnly(today.Year, today.Month, 1).AddMonths(-1);
        var report = Guid.NewGuid();
        var run = Guid.NewGuid();
        var source = Guid.NewGuid();
        await using (var seed = new TaxoraDb(options))
        {
            seed.MonthlyReports.Add(new MonthlyReport { Id = report, UserId = owner, OrganizationId = org, Period = lastMonth,
                Source = "akarnet", Status = "verified", SalesPostingJson = "{}", SalesPostingRevision = Guid.NewGuid() });
            seed.SyncRuns.Add(new SyncRun { Id = run, OrganizationId = org, Period = lastMonth, State = "completed", FinishedAt = now });
            seed.SourceDocuments.Add(new SourceDocument { Id = source, OrganizationId = org, SyncRunId = run, MonthlyReportId = report,
                FileName = "Shifts.xls", LocalStorageKey = "fixture/" + source, Sha256 = source.ToString("N").PadRight(64, '0'), ByteLength = 100 });
            await seed.SaveChangesAsync();
        }
        await using (var db = new TaxoraDb(options))
        {
            await using var tx = await db.Database.BeginTransactionAsync();
            var sold = await DocumentVerificationWriter.ApplySalesAsync(db, new(org, report, lastMonth, "Taxiintäkter via Åkarnet",
                [new("1580", 1060m, 0m), new("3003", 0m, 1000m), new("2631", 0m, 60m)], owner, null), now, CancellationToken.None);
            await tx.CommitAsync();
            Check(sold.Result == DocumentVerificationWriter.Result.Registered, "original sales verification");
        }
        var reopened = Guid.NewGuid();
        await using (var db = new TaxoraDb(options))
            await db.MonthlyReports.Where(r => r.Id == report).ExecuteUpdateAsync(s => s.SetProperty(r => r.SalesPostingJson, (string?)null)
                .SetProperty(r => r.SalesPostingRevision, (Guid?)reopened));
        await Lock(lastMonth);
        SalesPostingLine[] corrected = [new("1580", 2120m, 0m), new("3003", 0m, 2000m), new("2631", 0m, 120m)];
        DocumentVerificationWriter.Outcome? outcome;
        await using (var db = new TaxoraDb(options))
        {
            var current = await db.MonthlyReports.AsNoTracking().SingleAsync(r => r.Id == report);
            outcome = await SalesPosting.ApproveAsync(db, db.MonthlyReports.Where(r => r.Id == report && r.OrganizationId == org &&
                    r.SalesPostingRevision == reopened && r.SalesPostingJson == null), org, current,
                new(source, Guid.Empty, owner, now, "1580", 2120m, 2000m, 120m, corrected, "akarnet-app-v1"), owner, null, CancellationToken.None);
        }
        await using (var db = new TaxoraDb(options))
        {
            var current = await db.MonthlyReports.AsNoTracking().SingleAsync(r => r.Id == report);
            Check(outcome?.Result == DocumentVerificationWriter.Result.PeriodLocked && current.SalesPostingJson is null &&
                current.SalesPostingRevision == reopened && await Kinds(null, report) is [0],
                "a failed sales correction keeps the original verification and leaves the report unapproved");
        }
        Console.WriteLine("Atomic correction PostgreSQL checks passed.");
    }
}
