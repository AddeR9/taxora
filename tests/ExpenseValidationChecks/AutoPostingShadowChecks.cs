using Microsoft.EntityFrameworkCore;
using Taxora.Api.Accounting;

// Pure checks. The decision must follow the existing assessment and never grant posting by itself.
internal static class AutoPostingShadowChecks
{
    internal static void Run()
    {
        static void Check(bool value, string name)
        {
            if (!value) throw new Exception("Auto-posting shadow: " + name);
        }
        var today = new DateOnly(2026, 12, 20);
        var date = new DateOnly(2026, 12, 1);
        InvoiceLineAssessment Lines(decimal amount) =>
            InvoiceLineValidation.Assess(new[] { new InvoiceLineReading("Synthetic line", amount, "expense") }, amount);
        var hint = new DocumentHintFacts("fuel", "5611", "receipt", false, Lines(100m), false);
        var input = new DocumentAssessmentInput("receipt", "needs_review", "sorted", "done",
            false, false, true, date, "Example AB", "SEK", 100m, 20m, hint);
        AutoPostingShadowDecision Decide(DocumentAssessmentInput i, string? payment = "card", string? discovery = null) =>
            AutoPostingShadowPolicy.Evaluate(DocumentAssessmentPolicy.Evaluate(i, today), i.Kind, i.Currency, i.Gross, payment, discovery);

        var tenant = Guid.NewGuid();
        var consent = Guid.NewGuid();
        var rule = new AccountingRule(Guid.NewGuid(),tenant,"builtin:vehicle_wash","5619",date,today,"Test","https://example.org");
        var shared = rule with { Org=null, Id=Guid.NewGuid() };
        AccountResolution Resolve(Guid? optIn, params AccountingRule[] rules) =>
            AccountRuleResolver.Resolve(tenant,rule.TypeKey,date,optIn,rules);
        Check(Resolve(null,shared).Rule == null && Resolve(consent,shared).ConsentId == consent,"explicit adoption");
        Check(Resolve(null,rule with { Org=Guid.NewGuid() }).Rule == null,"company boundary");
        Check(Resolve(consent,rule,shared).Reason=="rule_conflict","don't guess between rules");
        Check(Resolve(null,rule).Rule==rule && Resolve(null,rule with { End=date }).Rule==null,"exclusive end");
        var clean = Decide(input);
        Check(clean.WouldPost && clean.Reasons.Count == 0 && clean.RiskClass == "receipt/fuel/card", "clean ordinary receipt");
        Check(clean.Version == AutoPostingShadowPolicy.Version, "version recorded");

        var cases = new (string Name, DocumentAssessmentInput Input, string? Payment, string? Discovery, string Reason)[]
        {
            ("missing VAT", input with { Vat = null }, "card", null, "vat_missing"),
            ("foreign currency", input with { Currency = "EUR" }, "card", null, "unsupported_or_missing_currency"),
            ("unpaid invoice", input, "unpaid_invoice", null, "payment_not_established"),
            ("unknown payment", input, null, null, "payment_not_established"),
            ("no account rule", input with { Hint = hint with { Account = null } }, "card", null, "no_account_rule"),
            ("display-only category", input with { Hint = hint with { Category = "vehicle_wash", Account = null } }, "card", null, "no_account_rule"),
            ("unknown category", input with { Hint = hint with { Category = "unknown", Account = null } }, "card", null, "classification_unknown"),
            ("lease", input with { Hint = hint with { Category = "vehicle_lease", Account = "5615" } }, "card", null, "classification_special_review"),
            ("test document", input with { Hint = hint with { IsTest = true } }, "card", null, "classification_test_document"),
            ("missing period", input with { HasPeriod = false }, "card", null, "missing_period"),
            ("other kind", input with { Kind = "other" }, "card", null, "unsupported_document_kind"),
            ("new expense type", input, "card", "new_category", "expense_type_new_category"),
            ("ambiguous expense type", input, "card", "ambiguous", "expense_type_ambiguous"),
        };
        foreach (var c in cases)
        {
            var result = Decide(c.Input, c.Payment, c.Discovery);
            Check(!result.WouldPost && result.Reasons.Contains(c.Reason), c.Name + " => " + c.Reason);
        }
        Check(Decide(input, "cash", "matched").WouldPost, "a matched local type does not block");
        Check(Decide(input with { Vat = 0m }).WouldPost, "explicit zero VAT is a stated amount");

        Check(AutoPostingShadow.WilsonUpper(0, 0) is null, "no interval without data");
        Check(AutoPostingShadow.WilsonUpper(0, 10) is > 0.25 and < 0.35, "zero errors in 10 still leaves a wide bound");
        Check(AutoPostingShadow.WilsonUpper(0, 1000) is < 0.005, "bound tightens with evidence");
        Console.WriteLine("Auto-posting shadow checks passed.");
    }

    // Real PostgreSQL: snapshot at analysis, comparison with the later human outcome, and no side effects.
    internal static async Task Database(Taxora.Api.Data.TaxoraDb db, Guid user, Guid org)
    {
        static void Check(bool value, string name)
        {
            if (!value) throw new Exception("Auto-posting shadow database: " + name);
        }
        var json = new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web);
        var lines = InvoiceLineValidation.Assess(new[] { new InvoiceLineReading("Diesel", 100m, "expense") }, 100m);
        async Task<Taxora.Api.Data.AccountingDocument> Upload(decimal? vat, string category = "fuel", string? account = "5611")
        {
            var id = Guid.NewGuid();
            var doc = new Taxora.Api.Data.AccountingDocument {
                Id = id, Revision = Guid.NewGuid(), OrganizationId = org, UploadedByUserId = user, Kind = "receipt",
                FileName = "synthetic.pdf", ContentType = "application/pdf", ByteLength = 10, ObjectKey = "shadow/" + id,
                Sha256 = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(id.ToByteArray())),
                AnalysisState = "sorted", PostingHintState = "done", Status = "needs_review",
                Supplier = "Example AB", Currency = "SEK", GrossAmount = 100m, VatAmount = vat,
                DocumentDate = new DateOnly(2026, 12, 1), Period = new DateOnly(2026, 12, 1),
                PostingHintsJson = System.Text.Json.JsonSerializer.Serialize(new PostingHint(category, account,
                    "Diesel", "card", "bas-example-v2", "receipt", false, lines), json)
            };
            db.AccountingDocuments.Add(doc);
            await db.SaveChangesAsync();
            return doc;
        }
        var kept = await Upload(20m);
        var changed = await Upload(20m);
        var needsReview = await Upload(null);
        var unknown = await Upload(20m, "unknown", null);
        foreach (var d in new[] { kept, changed, needsReview, unknown })
        {
            await AutoPostingShadow.Record(db, d.Id, "fixture", default);
            await AutoPostingShadow.Record(db, d.Id, "fixture", default); // idempotent
        }
        async Task<System.Text.Json.JsonElement> Report() =>
            System.Text.Json.JsonSerializer.SerializeToElement(await AutoPostingShadow.Report(db, default), json);
        var first = await Report();
        Check(first.GetProperty("evaluated").GetInt64() == 4 && first.GetProperty("wouldPost").GetInt64() == 2,
            "one snapshot per document and two automatic candidates");

        // A reviewer approves each document. One approved value differs from the first AI result.
        async Task Approve(Guid id, decimal? gross = null) => await db.AccountingDocuments.Where(d => d.Id == id)
            .ExecuteUpdateAsync(s => s.SetProperty(d => d.Status, "reviewed")
                .SetProperty(d => d.ReviewedAt, (DateTimeOffset?)DateTimeOffset.UtcNow)
                .SetProperty(d => d.PostingJson, "{\"expenseAccount\":\"5611\"}")
                .SetProperty(d => d.GrossAmount, d => gross ?? d.GrossAmount));
        await Approve(kept.Id);
        await Approve(changed.Id, 101m);
        await Approve(needsReview.Id);
        var after = await Report();
        var row = after.GetProperty("classes").EnumerateArray().Single(x =>
            x.GetProperty("riskClass").GetString() == "receipt/fuel/card" && x.GetProperty("wouldPost").GetBoolean());
        Check(row.GetProperty("total").GetInt64() == 2 && row.GetProperty("approved").GetInt64() == 2 &&
            row.GetProperty("changed").GetInt64() == 1, "changed amount counted against automatic candidate");
        Check(row.GetProperty("changedUpper95").GetDouble() > row.GetProperty("changedRate").GetDouble(), "interval above estimate");
        var reason = after.GetProperty("reviewReasons").EnumerateArray().Single(x => x.GetProperty("reason").GetString() == "vat_missing");
        Check(reason.GetProperty("approved").GetInt64() == 1 && reason.GetProperty("unchanged").GetInt64() == 1,
            "review reason reports approvals without change");

        // The snapshot is the first analysis. Later edits and re-recording must not rewrite it.
        await AutoPostingShadow.Record(db, changed.Id, "fixture", default);
        Check((await Report()).GetProperty("classes").ToString() == after.GetProperty("classes").ToString(), "snapshot is stable");
        Check(await db.AccountingDocuments.AsNoTracking().CountAsync(d => d.Id == unknown.Id && d.Status == "needs_review" &&
            d.PostingJson == null) == 1, "measurement changes no document");

        for (var i=0;i<3;i++)
        {
            var sample=await Upload(20m,"vehicle_wash",null);
            var hints=System.Text.Json.JsonSerializer.Serialize(new PostingHint("vehicle_wash",null,
                "Biltvätt","card","fixture","receipt",false,lines,
                OwnerCategoryCorrection:new OwnerCategoryCorrection("unknown",null,user,DateTimeOffset.UtcNow)),json);
            var posting=System.Text.Json.JsonSerializer.Serialize(new {expenseAccount="5619",approvedBy=user,approvedAt=DateTimeOffset.UtcNow},json);
            await db.AccountingDocuments.Where(d=>d.Id==sample.Id).ExecuteUpdateAsync(s=>s
                .SetProperty(d=>d.Status,"reviewed").SetProperty(d=>d.ReviewedAt,(DateTimeOffset?)DateTimeOffset.UtcNow)
                .SetProperty(d=>d.PostingHintsJson,hints).SetProperty(d=>d.PostingJson,posting));
        }
        var refresh = new AccountRuleStore.ActionInput(Guid.Empty,"refresh","",null,null,null);
        for (var i=0;i<2;i++) Check(await AccountRuleStore.Change(db,user,refresh,default),"generate drafts");
        var draft=(await AccountRuleStore.Rows(db,default)).Single(x=>x.Org==org && x.TypeKey=="builtin:vehicle_wash");
        var day=new DateOnly(2026,12,1);
        Check((await AccountRuleStore.Resolve(db,org,draft.TypeKey,day,default)).Rule==null,"draft is inert");
        var approval=new AccountRuleStore.ActionInput(draft.Id,"approve","Fixture","https://example.org",day,day.AddDays(1));
        Check(await AccountRuleStore.Change(db,user,approval,default),"approve revision");
        var probe=await Upload(null,"vehicle_wash",null);
        await AutoPostingShadow.Record(db,probe.Id,"fixture",default,true);
        Check(await db.Database.SqlQuery<Guid>($"""
            SELECT "AccountRuleRevisionId" AS "Value" FROM "AutoPostingShadow"
            WHERE "DocumentId"={probe.Id} AND "ExpenseAccount"='5619' AND "AccountSource"='rule'
            AND NOT "WouldPost" AND 'vat_missing'=ANY("Reasons") AND NOT ('no_account_rule'=ANY("Reasons"))
            """).SingleAsync()==draft.Id,"exact revision and independent VAT check");
        Check(await AccountRuleStore.Change(db,user,approval with {Action="revoke"},default),"revoke");
        Check((await AccountRuleStore.Resolve(db,org,draft.TypeKey,day,default)).Rule==null,"revoked is inert");
    }
}
