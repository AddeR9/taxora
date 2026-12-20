using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Taxora.Api.Data;

namespace Taxora.Api.Accounting;

internal static class AccountRuleLearning
{
    internal sealed record Example(Guid Org, Guid Document, Guid Revision, string Hash, string Key,
        string Name, string Account, Guid Reviewer, DateTimeOffset ApprovedAt);
    internal sealed record Candidate(Guid? Org, string Key, string Name, string Fingerprint, string Support);
    private sealed record Approval(string? ExpenseAccount, Guid ApprovedBy, DateTimeOffset ApprovedAt);
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    // A name match or model suggestion alone cannot establish the training label.
    private static Example? ExampleFor(AccountingDocument d, string? corrected)
    {
        if (DocumentAssessment.ReadHint(d) is not { IsTestDocument:false, Allocation:null, LoanIdentity:null,
                LoanConfirmation:null, LeaseConfirmation:null } hint || hint.DocumentKind != d.Kind ||
            hint.Category is "complex" or "vehicle_lease" ||
            hint.InvoiceLines?.Lines.Any(l => l.Nature is not ("expense" or "rounding")) == true)
            return null;
        Approval? posting;
        try { posting = JsonSerializer.Deserialize<Approval>(d.PostingJson!,Web); }
        catch (JsonException) { return null; }
        if (posting?.ExpenseAccount is not string account || posting.ApprovedBy == Guid.Empty ||
            posting.ApprovedAt == default || !ExpensePostingPolicy.IsExpenseAccount(account) || account == "5615")
            return null;

        Example Make(string key,string name) => new(d.OrganizationId,d.Id,d.Revision,d.Sha256,key,name,
            account,posting.ApprovedBy,posting.ApprovedAt);
        if (ExpenseMemory.Read(d.PostingHintsJson)?.Current is { } local)
            return Make("local:"+local.Id,local.Name);
        if (hint.Category == "unknown" || !ExpenseCategoryPolicy.ManualLabels.TryGetValue(hint.Category,out var label))
            return null;
        if (hint.OwnerCategoryCorrection == null && (corrected == null || corrected != d.PostingHintsJson))
            return null;
        return Make("builtin:"+hint.Category,label);
    }

    internal static async Task<List<Candidate>> Collect(TaxoraDb db, CancellationToken ct)
    {
        var examples = new List<Example>();
        var docs = db.AccountingDocuments.AsNoTracking().Where(d => d.Status=="reviewed" &&
            d.ReviewedAt!=null && d.PostingJson!=null && d.ExcludedAt==null && d.IncomeStatementJson==null &&
            d.Currency=="SEK" && d.DocumentDate!=null && (d.Kind=="invoice" || d.Kind=="receipt"));
        var corrections = await db.Database.SqlQueryRaw<Correction>("""
            SELECT DISTINCT ON ("DocumentId") "DocumentId",
                "AfterJson"::jsonb->>'postingHintsJson' AS "Hint"
            FROM "AdminDocumentCorrections" ORDER BY "DocumentId","CreatedAt" DESC,"Id"
            """).ToDictionaryAsync(x=>x.DocumentId,ct);
        await foreach (var doc in docs.AsAsyncEnumerable().WithCancellation(ct))
            if (ExampleFor(doc,corrections.GetValueOrDefault(doc.Id)?.Hint) is {} e) examples.Add(e);
        return Candidates(examples);
    }

    private sealed record Correction(Guid DocumentId,string? Hint);

    internal static List<Candidate> Candidates(IEnumerable<Example> input)
    {
        var result = new List<Candidate>();
        // Conflicting copies of the same original are excluded, never decided by row order.
        var unique = input.GroupBy(e=>(e.Org,e.Hash))
            .Where(g=>g.Select(e=>(e.Key,e.Account)).Distinct().Count()==1)
            .Select(g=>g.OrderBy(e=>e.Document).First()).ToArray();
        void Add(Guid? org, IEnumerable<Example> source)
        {
            var rows = source.OrderBy(e=>e.Document).ToArray();
            if (rows.Length < 3) return;
            var companies = rows.Select(e=>e.Org).Distinct().Count();
            if (org == null && (companies < 2 || rows.Select(e=>e.Reviewer).Distinct().Count()<2)) return;
            var counts = rows.GroupBy(e=>e.Account).OrderBy(g=>g.Key).ToDictionary(g=>g.Key,g=>g.Count());
            var fingerprint = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
                JsonSerializer.Serialize(rows.Select(e=>new {e.Org,e.Document,e.Revision,e.Account,e.Reviewer,e.ApprovedAt})))));
            var support = JsonSerializer.Serialize(new { companies, total=rows.Length,counts,
                examples=org==null ? null : rows.Select(e=>new {e.Document,e.Revision,e.Account,e.Reviewer,e.ApprovedAt}) },Web);
            result.Add(new(org,rows[0].Key,rows[0].Name,fingerprint,support));
        }
        foreach (var g in unique.GroupBy(e=>(e.Org,e.Key))) Add(g.Key.Org,g);
        foreach (var g in unique.Where(e=>e.Key.StartsWith("builtin:",StringComparison.Ordinal)).GroupBy(e=>e.Key))
            Add(null,g);
        return result;
    }
}
