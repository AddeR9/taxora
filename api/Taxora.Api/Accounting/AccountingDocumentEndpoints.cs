using System.Security.Claims;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Taxora.Api.Data;
using Taxora.Api.Connections;

namespace Taxora.Api.Accounting;

public sealed record AccountingDocumentUpdate(string? Month, string? Kind);
public sealed record ExpensePreviewInput(string? ExpenseAccount, string? PaymentAccount,
    decimal? DeductibleVat, bool PaymentConfirmed, bool VatConfirmed);

public sealed record LoanPreviewInput(Guid Revision, string? LoanAccount, string? PaymentAccount,
    bool LoanConfirmed, bool PaymentConfirmed, bool NoVatConfirmed, bool FeeTreatmentConfirmed);

public sealed record LoanConfirmationInput(Guid Revision, bool Confirmed, bool RegisterLoan = false, bool RegisterVehicle = false, Guid? ExistingLoanId = null, Guid? ExistingLoanRevision = null);

public sealed record LeaseConfirmationInput(Guid Revision,bool Confirmed);

public sealed record AllocationInput(Guid Revision, LineAllocation[]? Choices);

public static class AccountingDocumentEndpoints
{
    private const int MaxBytes = 25 * 1024 * 1024;

    private static async Task<(Guid User, Guid Organization)?> Owner(HttpContext http, TaxoraDb db, CancellationToken ct)
    {
        if (!Guid.TryParse(http.User.FindFirstValue(ClaimTypes.NameIdentifier), out var user)) return null;
        var memberships = await db.OrganizationMembers.AsNoTracking().Where(x => x.UserId == user).Take(2).ToListAsync(ct);
        if (memberships.Count != 1 || memberships[0].Role is not ("owner" or "admin")) return null;
        return (user, memberships[0].OrganizationId);
    }

    private static PostingHint? ReadHint(AccountingDocument d) => DocumentAssessment.ReadHint(d);

    private static ExpenseValidationResult? ExpenseValidation(AccountingDocument d) =>
        DocumentAssessment.Evaluate(d).Validation;

    private sealed record AllocationDetails(IReadOnlyList<LineAllocation> Choices, decimal BusinessAmount, decimal PrivateAmount);
    private sealed record AllocationReadModel(IReadOnlyList<InvoiceLineReading> Lines, AllocationDetails? Allocation);
    private sealed record FinancingReadModel(LoanBreakdown Breakdown, bool Confirmed, Guid? LoanId, LoanRegistrationProposal? Proposal);
    private sealed record LeaseReadModel(string State, LeaseBreakdown? Breakdown, bool Confirmed, IReadOnlyList<InvoiceLineReading>? Lines);

    private static AllocationReadModel? AllocationView(AccountingDocument d)
    {
        var hint = ReadHint(d);
        if (d.Kind is not ("receipt" or "invoice") || d.AnalysisState != "sorted" || d.Status != "needs_review" ||
            d.PostingJson != null || d.IncomeStatementJson != null || hint is null || hint.IsTestDocument ||
            hint.DocumentKind != d.Kind || d.Currency != "SEK" || d.GrossAmount is not decimal gross ||
            LeaseRules.IsLease(hint.Category,hint.InvoiceLines) || !InvoiceAllocationRules.NeedsAllocation(hint.InvoiceLines, hint.Category) ||
            InvoiceLineValidation.Assess(hint.InvoiceLines!.Lines.ToArray(), gross) is not { Reconciled: true }) return null;
        return new(hint.InvoiceLines.Lines, hint.Allocation is null ? null :
            new(hint.Allocation.Choices, hint.Allocation.BusinessAmount, hint.Allocation.PrivateAmount));
    }

    internal static LoanBreakdown? FinancingBreakdown(AccountingDocument d, PostingHint? hint)
    {
        if (d.Kind!="invoice" || d.AnalysisState!="sorted" || d.Status!="needs_review" ||
            d.PostingJson!=null || d.IncomeStatementJson!=null || d.PostingHintState!="done" ||
            hint is null || hint.IsTestDocument || hint.DocumentKind!=d.Kind || hint.Allocation!=null || LeaseRules.IsLease(hint.Category,hint.InvoiceLines) ||
            d.GrossAmount is not decimal gross || d.VatAmount is not (null or 0m)) return null;
        var today=DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeBySystemTimeZoneId(DateTimeOffset.UtcNow,"Europe/Stockholm").DateTime);
        // Missing VAT is permitted only to display a proposed split; the owner must explicitly confirm no VAT.
        var metadata=ExpenseDocumentValidation.Validate(d.Kind,d.DocumentDate,d.Supplier,d.Currency,gross,
            d.VatAmount??0m,false,hint.IsTestDocument,today);
        return metadata.IsStructurallyValid ? LoanPostingPreview.Breakdown(hint.InvoiceLines,gross) : null;
    }

    private static async Task<LoanMatchResult> MatchLoan(TaxoraDb db,Guid organization,LoanRegistrationProposal? proposal,CancellationToken ct)
    {
        if(proposal is null)return new("unavailable");
        // Scope both sides of the lookup to the current tenant. Keep archived loans in
        // collision detection; never silently reactivate or attach them.
        var candidates=await (from l in db.BusinessLoans.AsNoTracking()
            where l.OrganizationId==organization
            join v in db.BusinessVehicles.AsNoTracking().Where(v=>v.OrganizationId==organization)
                on l.VehicleId equals (Guid?)v.Id into vehicles
            from v in vehicles.DefaultIfEmpty()
            select new LoanMatchCandidate(l.Id,l.Revision,l.Label,l.Lender,l.ReferenceSuffix,l.ArchivedAt!=null,
                v==null?null:v.Registration,v==null?null:v.Model)).ToListAsync(ct);
        return LoanRegistrationRules.Match(proposal,candidates);
    }

    private static FinancingReadModel? FinancingView(AccountingDocument d)
    {
        var hint=ReadHint(d);
        var split=FinancingBreakdown(d,hint);
        return split is null ? null : new(split, hint!.LoanConfirmation!=null,
            hint.LoanConfirmation?.LoanId, LoanRegistrationRules.Propose(d.Supplier,hint.LoanIdentity));
    }

    private static LeaseReadModel? LeaseView(AccountingDocument d)
    {
        var hint=ReadHint(d);
        if(hint is null||hint.IsTestDocument||d.PostingJson!=null||d.IncomeStatementJson!=null||
            !LeaseRules.IsLease(hint.Category,hint.InvoiceLines)&&hint.ExpenseAccount!="5615")return null;
        var split=LeaseBreakdownFor(d,hint);
        return new(split is null?"special_review":"periodic",split,
            split!=null&&hint.LeaseConfirmation!=null,hint.InvoiceLines?.Lines);
    }

    private static LeaseBreakdown? LeaseBreakdownFor(AccountingDocument d,PostingHint hint)
    {
        if(d.Kind!="invoice"||d.Status!="needs_review"||d.AnalysisState!="sorted"||d.PostingHintState!="done"||
            d.PostingJson!=null||d.IncomeStatementJson!=null||hint.IsTestDocument||hint.DocumentKind!="invoice"||
            hint.Allocation!=null||hint.LoanConfirmation!=null||d.GrossAmount is not decimal gross||
            !LeaseRules.IsLease(hint.Category,hint.InvoiceLines)||ExpenseValidation(d)?.IsStructurallyValid!=true)return null;
        return LeaseRules.Breakdown(hint.InvoiceLines,gross);
    }

    private static DocumentCostResult CostAssessment(AccountingDocument d, DocumentAssessmentResult assessment,
        AllocationReadModel? allocation, FinancingReadModel? financing, LeaseReadModel? lease) =>
        DocumentCostPolicy.Evaluate(new(d.Revision,d.Kind,d.Status,d.AnalysisState,d.Currency,d.GrossAmount,
            !string.IsNullOrEmpty(d.IncomeStatementJson),assessment.LegacyExpenseCandidate,allocation is not null,
            allocation?.Allocation is { } a ? new(a.BusinessAmount,a.PrivateAmount) : null,
            financing?.Breakdown,financing?.Confirmed == true,lease is not null,lease?.Breakdown,lease?.Confirmed == true));

    private static DocumentCostResult CostAssessment(AccountingDocument d) =>
        CostAssessment(d,DocumentAssessment.Evaluate(d),AllocationView(d),FinancingView(d),LeaseView(d));

    private static object Dto(AccountingDocument d)
    {
        var assessment = DocumentAssessment.Evaluate(d);
        var allocation = AllocationView(d);
        var financing = FinancingView(d);
        var lease = LeaseView(d);
        return new
        {
            d.Id, d.FileName, d.ContentType, d.ByteLength, d.Kind, d.Period, d.Status, d.CreatedAt,
            d.AnalysisState, d.DocumentDate, d.Supplier, d.Currency, d.GrossAmount, d.VatAmount, d.ReviewedAt,
            d.IncomeStatementJson, isExpenseCandidate = assessment.LegacyExpenseCandidate,
            expenseValidation = assessment.Validation, expenseAccountHint = assessment.AccountHint,
            expenseGuidance = assessment.Guidance, d.Revision, hasPosting = assessment.HasPosting,
            invoiceAllocation = allocation, financing, lease,
            costAssessment = CostAssessment(d,assessment,allocation,financing,lease),
            assessment, dates = DocumentAssessment.DescribeDates(d), supplierIdentity = DocumentAssessment.SupplierIdentity(d)
        };
    }

    private static string? Detect(byte[] b)
    {
        var s = b.AsSpan();
        if (s.StartsWith("%PDF-"u8)) return "application/pdf";
        if (s.StartsWith(new byte[] { 0xff, 0xd8, 0xff })) return "image/jpeg";
        if (s.StartsWith(new byte[] { 0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a })) return "image/png";
        if (s.Length >= 12 && s[..4].SequenceEqual("RIFF"u8) && s.Slice(8, 4).SequenceEqual("WEBP"u8)) return "image/webp";
        return null;
    }

    public static void MapAccountingDocumentEndpoints(this WebApplication app)
    {
        var api = app.MapGroup("/api/accounting-documents").RequireAuthorization();

        api.MapGet("", async (int? page, HttpContext http, TaxoraDb db, CancellationToken ct) =>
        {
            if (page is < 0 or > 10000) return Results.BadRequest();
            var owner = await Owner(http, db, ct);
            if (owner is null) return Results.Forbid();
            http.Response.Headers.CacheControl = "no-store";
            var docs = await db.AccountingDocuments.AsNoTracking()
                .Where(d => d.OrganizationId == owner.Value.Organization && d.ExcludedAt == null)
                .OrderByDescending(d => d.CreatedAt).ThenBy(d => d.Id).Skip((page ?? 0) * 200).Take(200).ToListAsync(ct);
            return Results.Ok(docs.Select(Dto));
        });

        // One tenant-scoped snapshot supplies both the collapsed and expanded month.
        // Never return a partial total from a truncated document set.
        api.MapGet("/cost-months", async (int year, HttpContext http, TaxoraDb db, CancellationToken ct) =>
        {
            var owner = await Owner(http, db, ct);
            if (owner is null) return Results.Forbid();
            http.Response.Headers.CacheControl = "no-store";
            if (year < 2000 || year > DateTime.UtcNow.Year + 1) return Results.BadRequest();
            var start = new DateOnly(year,1,1);
            var end = start.AddYears(1);
            var docs = await db.AccountingDocuments.AsNoTracking()
                .Where(d => d.OrganizationId == owner.Value.Organization && d.ExcludedAt == null &&
                    d.Period >= start && d.Period < end)
                .OrderByDescending(d => d.CreatedAt).ThenBy(d => d.Id).Take(10001).ToListAsync(ct);
            if (docs.Count > 10000) return Results.BadRequest(new {code="document_summary_limit"});
            var byMonth = docs.ToLookup(d => d.Period!.Value.Month);
            var months = Enumerable.Range(1,12).Select(month =>
            {
                var rows = byMonth[month].ToArray();
                var summary = MonthlyCostPolicy.Calculate(rows.Select(d => new MonthlyCostDocument(
                    d.Id,d.Revision,d.AnalysisState,d.Status,d.Supplier,d.DocumentDate,d.GrossAmount,d.Currency,
                    !string.IsNullOrEmpty(d.IncomeStatementJson),CostAssessment(d))));
                return new {
                    month = $"{year:D4}-{month:D2}", summary,
                    documents = rows.Select(d => new { d.Id,d.Revision,d.AnalysisState,d.Status }).ToArray()
                };
            }).ToArray();
            return Results.Ok(months);
        });

        api.MapPost("", async (HttpContext http, IAntiforgery antiforgery, TaxoraDb db,
            IAccountingObjectStore store, AccountingAnalyzer analyzer, CancellationToken ct) =>
        {
            var owner = await Owner(http, db, ct);
            if (owner is null) return Results.Forbid();
            if (!store.IsConfigured) return Results.StatusCode(503);
            if (!http.Request.HasFormContentType) return Results.BadRequest(new { message = "Välj en fil och försök igen." });
            if (!await antiforgery.IsRequestValidAsync(http)) return Results.BadRequest(new { message = "Uppdatera sidan och försök igen." });
            var form = await http.Request.ReadFormAsync(ct);
            if (form.Files.Count != 1) return Results.BadRequest(new { message = "Det gick inte att ladda upp filen. Försök igen." });
            var file = form.Files[0];
            if (file.Length <= 0 || file.Length > MaxBytes) return Results.BadRequest(new { message = "Max 25 MB per fil." });
            var name = Path.GetFileName(file.FileName.Replace('\\', '/'));
            if (string.IsNullOrWhiteSpace(name) || name.Length > 300 || name.Any(char.IsControl)) return Results.BadRequest(new { message = "Ogiltigt filnamn." });
            using var buffer = new MemoryStream();
            await file.CopyToAsync(buffer, ct);
            var bytes = buffer.ToArray();
            if (bytes.Length == 0 || bytes.Length > MaxBytes) return Results.BadRequest();
            var type = Detect(bytes);
            var extension = Path.GetExtension(name).ToLowerInvariant();
            var hash = Convert.ToHexString(SHA256.HashData(bytes));
            if (extension is ".xls" or ".xlsx")
            {
                var bank=BankWorkbookImport.Read(bytes,DateOnly.FromDateTime(DateTime.UtcNow));
                if(bank.Candidate)
                    return Results.BadRequest(new {code="bank_statement",message="Kontoutdrag upptäckt. Importera det under kontoutdrag."});
                return await ManualAkarnetImport.ImportAsync(db, store, owner.Value.User, owner.Value.Organization, bytes, extension, hash, ct);
            }
            if (type is null) return Results.BadRequest(new { message = "PDF, JPEG, PNG, WebP och Åkarnet Excel (XLS/XLSX) stöds." });
            if (await db.AccountingDocuments.AnyAsync(d => d.OrganizationId == owner.Value.Organization && d.Sha256 == hash, ct))
                return Results.Conflict(new { code = "duplicate_document", message = "Underlaget finns redan. Ingen dubblett skapades." });
            var id = Guid.NewGuid();
            var doc = new AccountingDocument
            {
                Id = id, OrganizationId = owner.Value.Organization, UploadedByUserId = owner.Value.User,
                FileName = name, ContentType = type, Sha256 = hash, ByteLength = bytes.Length,
                ObjectKey = $"accounting/{owner.Value.Organization:N}/{id:N}",
                AnalysisState = analyzer.Enabled ? "queued" : "manual", Revision = Guid.NewGuid()
            };
            if (type == "application/pdf")
            {
                var income = IncomePdfReader.Read(bytes);
                if (income.Recognized)
                {
                    doc.AnalysisState = "income_review";
                    doc.Kind = "other";
                    if (income.Statement is { } statement)
                    {
                        doc.Supplier = statement.Source == "uber" ? "Uber" : "Bolt";
                        doc.Currency = statement.Currency;
                        var now = TimeZoneInfo.ConvertTimeBySystemTimeZoneId(DateTimeOffset.UtcNow, "Europe/Stockholm");
                        if (statement.PeriodStart.Year >= now.Year - 2 && statement.PeriodEnd <= DateOnly.FromDateTime(now.DateTime))
                            doc.Period = statement.PeriodStart;
                        doc.IncomeStatementJson = System.Text.Json.JsonSerializer.Serialize(statement, new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));
                    }
                }
            }
            await store.PutAsync(doc.ObjectKey, bytes, type, ct);
            // On DB failure the immutable object may be orphaned. Reconcile objects out of band;
            // never delete automatically when the DB commit outcome could be ambiguous.
            db.AccountingDocuments.Add(doc);
            try { await db.SaveChangesAsync(ct); }
            catch (DbUpdateException e) when (e.InnerException is PostgresException p && p.SqlState == PostgresErrorCodes.UniqueViolation)
            {
                return Results.Conflict(new { code = "duplicate_document", message = "Underlaget finns redan. Ingen dubblett skapades." });
            }
            http.Response.Headers.CacheControl = "no-store";
            return Results.Created($"/api/accounting-documents/{id}/original", Dto(doc));
        }).WithMetadata(new RequestSizeLimitAttribute(MaxBytes + 1024 * 1024)).RequireRateLimiting("profile-update");

        // Owner-only calculation: no changes to the document, review, or ledger.
        api.MapPost("/{id:guid}/expense-preview", async (Guid id, ExpensePreviewInput input,
            HttpContext http, IAntiforgery antiforgery, TaxoraDb db, CancellationToken ct) =>
        {
            var owner = await Owner(http, db, ct);
            if (owner is null) return Results.Forbid();
            if (!await antiforgery.IsRequestValidAsync(http)) return Results.BadRequest();
            http.Response.Headers.CacheControl = "no-store";
            var doc = await db.AccountingDocuments.AsNoTracking().FirstOrDefaultAsync(d =>
                d.Id == id && d.OrganizationId == owner.Value.Organization &&
                d.ExcludedAt == null && d.PostingJson == null, ct);
            if (doc is null) return Results.NotFound();
            if (LeaseView(doc) is not null || AllocationView(doc) is not null || ReadHint(doc)?.InvoiceLines?.Lines.Any(l => l.Nature is "loan_principal" or "asset_installment") == true)
                return Results.Conflict(new { code = "special_review_required" });
            var validation = ExpenseValidation(doc);
            if (validation is null || doc.GrossAmount is not decimal gross || doc.VatAmount is not decimal vat)
                return Results.Conflict(new { code = "expense_validation_unavailable" });
            return Results.Ok(new {
                revision = doc.Revision,
                ruleVersion = ExpensePostingPreview.RuleVersion,
                preview = ExpensePostingPreview.Build(validation, gross, vat, input.ExpenseAccount,
                    input.PaymentAccount, input.DeductibleVat, input.PaymentConfirmed, input.VatConfirmed)
            });
        }).RequireRateLimiting("profile-update");

        // Suggestions derive only from earlier owner-confirmed documents in the same organization.
        api.MapGet("/{id:guid}/allocation-suggestions", async (Guid id, HttpContext http, TaxoraDb db, CancellationToken ct) =>
        {
            var owner = await Owner(http, db, ct);
            if (owner is null) return Results.Forbid();
            http.Response.Headers.CacheControl = "no-store";
            var doc = await db.AccountingDocuments.AsNoTracking().FirstOrDefaultAsync(d =>
                d.Id == id && d.OrganizationId == owner.Value.Organization && d.ExcludedAt == null, ct);
            if (doc is null) return Results.NotFound();
            var hint = ReadHint(doc);
            if (AllocationView(doc) is null || hint?.InvoiceLines is null || hint.Allocation is not null ||
                string.IsNullOrWhiteSpace(doc.Supplier) || doc.DocumentDate is null)
                return Results.Ok(new { revision = doc.Revision, choices = Array.Empty<LineAllocation>(), priceChangedIndices = Array.Empty<int>() });
            var prior = await db.AccountingDocuments.AsNoTracking().Where(d =>
                d.OrganizationId == owner.Value.Organization && d.Id != id && d.ExcludedAt == null &&
                d.Supplier == doc.Supplier && d.Currency == "SEK" && d.Kind == doc.Kind &&
                d.AnalysisState == "sorted" && d.DocumentDate < doc.DocumentDate && d.PostingHintsJson != null)
                .OrderByDescending(d => d.DocumentDate).ThenByDescending(d => d.CreatedAt).Take(100).ToListAsync(ct);
            var history = prior.Select(ReadHint).Where(h => h is { IsTestDocument: false, InvoiceLines: not null, Allocation: not null })
                .Select(h => (h!.InvoiceLines!, h.Allocation!));
            var suggestions = RecurringAllocationRules.SuggestDetailed(hint.InvoiceLines,history);
            return Results.Ok(new { revision = doc.Revision,
                choices = suggestions.Select(s=>new LineAllocation(s.Index,s.BusinessPercent)),
                priceChangedIndices = suggestions.Where(s=>s.PriceChanged).Select(s=>s.Index) });
        }).RequireRateLimiting("profile-update");

        // Save owner-confirmed allocation only; no posting or cost summary changes.
        api.MapPut("/{id:guid}/invoice-allocation", async (Guid id, AllocationInput input,
            HttpContext http, IAntiforgery antiforgery, TaxoraDb db, CancellationToken ct) =>
        {
            var owner = await Owner(http, db, ct);
            if (owner is null) return Results.Forbid();
            if (!await antiforgery.IsRequestValidAsync(http)) return Results.BadRequest();
            http.Response.Headers.CacheControl = "no-store";
            var doc = await db.AccountingDocuments.AsNoTracking().FirstOrDefaultAsync(d =>
                d.Id == id && d.OrganizationId == owner.Value.Organization && d.ExcludedAt == null &&
                d.PostingJson == null && d.Status == "needs_review", ct);
            if (doc is null) return Results.NotFound();
            if (doc.Revision != input.Revision) return Results.Conflict(new { code = "stale_revision" });
            if (AllocationView(doc) is null || doc.GrossAmount is not decimal gross || ReadHint(doc) is not { } hint)
                return Results.Conflict(new { code = "allocation_unavailable" });
            var allocation = InvoiceAllocationRules.Build(hint.InvoiceLines, gross, input.Choices, owner.Value.User, DateTimeOffset.UtcNow);
            if (allocation is null) return Results.BadRequest(new { code = "invalid_allocation" });
            var json = System.Text.Json.JsonSerializer.Serialize(hint with { Allocation = allocation },
                new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));
            var revision = Guid.NewGuid();
            var count = await db.AccountingDocuments.Where(d => d.Id == id && d.OrganizationId == owner.Value.Organization &&
                d.Revision == input.Revision && d.ExcludedAt == null && d.PostingJson == null && d.Status == "needs_review" &&
                d.AnalysisState == "sorted" && d.PostingHintState != "processing" && d.PostingHintState != "queued")
                .ExecuteUpdateAsync(s => s.SetProperty(d => d.PostingHintsJson, json).SetProperty(d => d.Revision, revision), ct);
            if (count != 1) return Results.Conflict(new { code = "stale_revision" });
            doc.PostingHintsJson=json; doc.Revision=revision;
            return Results.Ok(new { revision, allocation = new { allocation.Choices, allocation.BusinessAmount, allocation.PrivateAmount }, costAssessment=CostAssessment(doc) });
        }).RequireRateLimiting("profile-update");

        // Confirm only a recurring rental invoice. This does not determine deductible VAT,
        // accounting treatment of the lease agreement, payment or a journal entry.
        api.MapPut("/{id:guid}/lease-confirmation",async(Guid id,LeaseConfirmationInput input,
            HttpContext http,IAntiforgery antiforgery,TaxoraDb db,CancellationToken ct)=>
        {
            var owner=await Owner(http,db,ct);
            if(owner is null)return Results.StatusCode(403);
            if(!await antiforgery.IsRequestValidAsync(http)||!input.Confirmed)return Results.BadRequest();
            http.Response.Headers.CacheControl="no-store";
            var target=db.AccountingDocuments.Where(d=>d.Id==id&&d.OrganizationId==owner.Value.Organization&&
                d.ExcludedAt==null&&d.Revision==input.Revision&&d.Status=="needs_review"&&d.PostingJson==null&&
                d.AnalysisState=="sorted"&&d.PostingHintState=="done");
            var doc=await target.AsNoTracking().SingleOrDefaultAsync(ct);
            if(doc is null)return Results.Conflict(new {code="stale_revision"});
            var hint=ReadHint(doc);
            if(hint is null||LeaseBreakdownFor(doc,hint) is not { } split)
                return Results.Conflict(new {code="lease_validation_unavailable"});
            var next=Guid.NewGuid();
            var json=System.Text.Json.JsonSerializer.Serialize(hint with {
                LeaseConfirmation=new LeaseConfirmation(owner.Value.User,DateTimeOffset.UtcNow)},
                new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));
            if(await target.ExecuteUpdateAsync(s=>s.SetProperty(d=>d.PostingHintsJson,json).SetProperty(d=>d.Revision,next),ct)!=1)
                return Results.Conflict(new {code="stale_revision"});
            doc.PostingHintsJson=json; doc.Revision=next;
            return Results.Ok(new {revision=next,lease=new {state="periodic",breakdown=split,confirmed=true,lines=hint.InvoiceLines?.Lines},costAssessment=CostAssessment(doc)});
        }).RequireRateLimiting("profile-update");

        // Read-only, on-demand matching; no extra AI call and no document changes.
        api.MapGet("/{id:guid}/loan-match",async(Guid id,HttpContext http,TaxoraDb db,CancellationToken ct)=>
        {
            var owner=await Owner(http,db,ct);
            if(owner is null)return Results.StatusCode(403);
            http.Response.Headers.CacheControl="no-store";
            var doc=await db.AccountingDocuments.AsNoTracking().SingleOrDefaultAsync(d=>d.Id==id&&d.OrganizationId==owner.Value.Organization&&d.ExcludedAt==null,ct);
            if(doc is null)return Results.NotFound();
            var hint=ReadHint(doc);
            if(FinancingBreakdown(doc,hint) is null||hint is null)return Results.Conflict(new {code="loan_validation_unavailable"});
            var match=hint.LoanConfirmation?.LoanId!=null?new LoanMatchResult("linked"):
                await MatchLoan(db,owner.Value.Organization,LoanRegistrationRules.Propose(doc.Supplier,hint.LoanIdentity),ct);
            return Results.Ok(new {revision=doc.Revision,match});
        });

        // Confirm only a fully business-related loan notice with no VAT to deduct.
        // Persist the owner's acknowledgement, never create a journal or adjust loan balances.
        api.MapPut("/{id:guid}/loan-confirmation", async (Guid id,LoanConfirmationInput input,
            HttpContext http,IAntiforgery antiforgery,TaxoraDb db,CancellationToken ct) =>
        {
            var owner=await Owner(http,db,ct);
            if(owner is null)return Results.Forbid();
            if(!await antiforgery.IsRequestValidAsync(http) || !input.Confirmed)return Results.BadRequest();
            http.Response.Headers.CacheControl="no-store";
            var target=db.AccountingDocuments.Where(d=>d.Id==id && d.OrganizationId==owner.Value.Organization &&
                d.ExcludedAt==null && d.Revision==input.Revision && d.Status=="needs_review" && d.PostingJson==null &&
                d.AnalysisState=="sorted" && d.PostingHintState=="done");
            var doc=await target.AsNoTracking().SingleOrDefaultAsync(ct);
            if(doc is null)return Results.Conflict(new { code="stale_revision" });
            var hint=ReadHint(doc);
            if(FinancingBreakdown(doc,hint) is not { } split || hint is null)
                return Results.Conflict(new { code="loan_validation_unavailable" });
            var proposal=LoanRegistrationRules.Propose(doc.Supplier,hint.LoanIdentity);
            var loanId=hint.LoanConfirmation?.LoanId;
            await using var tx=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable,ct);
            Guid? vehicleId=null;
            if(input.ExistingLoanId.HasValue!=input.ExistingLoanRevision.HasValue ||
                (input.ExistingLoanId!=null&&input.RegisterLoan))return Results.BadRequest();
            if(input.ExistingLoanId!=null)
            {
                if(loanId!=null)return Results.Conflict(new {message="Avin är redan kopplad till ett lån."});
                var match=await MatchLoan(db,owner.Value.Organization,proposal,ct);
                if(match.State!="match"||match.Candidate?.Id!=input.ExistingLoanId||
                    match.Candidate?.Revision!=input.ExistingLoanRevision)
                    return Results.Conflict(new {message="Låneförslaget har ändrats eller är osäkert. Uppdatera sidan."});
                loanId=match.Candidate!.Id;
            }
            if(input.RegisterVehicle && !input.RegisterLoan)return Results.BadRequest(new {message="Registrera fordonet tillsammans med lånet."});
            if(input.RegisterLoan)
            {
                if(proposal is null || loanId!=null)return Results.Conflict(new {message="Registreringsförslaget är inte tillgängligt."});
                // Use the identical matching rule for suggestions and writes.
                if((await MatchLoan(db,owner.Value.Organization,proposal,ct)).State!="new")
                    return Results.Conflict(new {message="Ett möjligt befintligt lån finns redan. Uppdatera låneförslaget."});
                if(input.RegisterVehicle)
                {
                    var registration=BusinessVehicleEndpoints.NormalizeRegistration(proposal.VehicleRegistration);
                    if(registration is null)return Results.BadRequest(new {message="Registreringsnummer saknas."});
                    var existing=await db.BusinessVehicles.SingleOrDefaultAsync(v=>v.OrganizationId==owner.Value.Organization&&v.Registration==registration,ct);
                    if(existing!=null)
                    {
                        if(existing.Model!=null&&proposal.VehicleModel!=null&&!string.Equals(existing.Model,proposal.VehicleModel,StringComparison.OrdinalIgnoreCase))
                            return Results.Conflict(new {message="Fordonets modell skiljer sig från registret. Kontrollera uppgifterna."});
                        vehicleId=existing.Id;
                    }
                    else
                    {
                        var vehicle=new BusinessVehicle {OrganizationId=owner.Value.Organization,CreatedByUserId=owner.Value.User,
                            Registration=registration,Model=proposal.VehicleModel};
                        db.BusinessVehicles.Add(vehicle);
                        vehicleId=vehicle.Id;
                    }
                }
                var created=new BusinessLoan {OrganizationId=owner.Value.Organization,CreatedByUserId=owner.Value.User,
                    Label=proposal.Label,NormalizedLabel=proposal.Label.ToUpperInvariant(),Lender=proposal.Lender,ReferenceSuffix=proposal.ReferenceSuffix,VehicleId=vehicleId};
                db.BusinessLoans.Add(created);
                try{await db.SaveChangesAsync(ct);}
                catch(DbUpdateException ex) when(ex.InnerException is PostgresException {SqlState:"23505" or "40001"})
                {return Results.Conflict(new {message="Lånet kan redan vara registrerat. Uppdatera sidan."});}
                loanId=created.Id;
            }
            var next=Guid.NewGuid();
            var json=System.Text.Json.JsonSerializer.Serialize(hint with {
                LoanConfirmation=new LoanConfirmation(owner.Value.User,DateTimeOffset.UtcNow,loanId) },
                new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));
            var count=await target.ExecuteUpdateAsync(s=>s.SetProperty(d=>d.PostingHintsJson,json).SetProperty(d=>d.Revision,next),ct);
            if(count!=1)return Results.Conflict(new { code="stale_revision" });
            try{await tx.CommitAsync(ct);}
            catch(PostgresException ex) when(ex.SqlState=="40001"){return Results.Conflict(new {message="Underlaget har ändrats. Uppdatera sidan."});}
            doc.PostingHintsJson=json; doc.Revision=next;
            return Results.Ok(new { revision=next, financing=new { breakdown=split,confirmed=true,loanId,proposal },costAssessment=CostAssessment(doc) });
        }).RequireRateLimiting("profile-update");

        // Separate read-only loan preview; never updates a balance or posts a journal.
        api.MapPost("/{id:guid}/loan-preview", async (Guid id, LoanPreviewInput input,
            HttpContext http, IAntiforgery antiforgery, TaxoraDb db, CancellationToken ct) =>
        {
            var owner = await Owner(http, db, ct);
            if (owner is null) return Results.Forbid();
            if (!await antiforgery.IsRequestValidAsync(http)) return Results.BadRequest();
            http.Response.Headers.CacheControl = "no-store";
            var doc = await db.AccountingDocuments.AsNoTracking().FirstOrDefaultAsync(d =>
                d.Id == id && d.OrganizationId == owner.Value.Organization && d.ExcludedAt == null &&
                d.PostingJson == null && d.Status == "needs_review", ct);
            if (doc is null) return Results.NotFound();
            if (doc.Revision != input.Revision) return Results.Conflict(new { code = "stale_revision" });
            var hint = ReadHint(doc);
            if (doc.Kind != "invoice" || doc.AnalysisState != "sorted" || doc.IncomeStatementJson != null ||
                hint is null || hint.DocumentKind != doc.Kind || doc.GrossAmount is not decimal gross ||
                hint.InvoiceLines is null)
                return Results.Conflict(new { code = "loan_validation_unavailable" });
            var now = TimeZoneInfo.ConvertTimeBySystemTimeZoneId(DateTimeOffset.UtcNow, "Europe/Stockholm");
            // Missing VAT remains unknown in storage. Zero is used only for this explicitly confirmed calculation.
            var validation = ExpenseDocumentValidation.Validate(doc.Kind, doc.DocumentDate, doc.Supplier,
                doc.Currency, gross, doc.VatAmount ?? (input.NoVatConfirmed ? 0m : null),
                false, hint.IsTestDocument, DateOnly.FromDateTime(now.DateTime));
            return Results.Ok(new { revision = doc.Revision, ruleVersion = LoanPostingPreview.RuleVersion,
                preview = LoanPostingPreview.Build(validation, hint.InvoiceLines, gross, doc.VatAmount,
                    input.LoanAccount, input.PaymentAccount, input.LoanConfirmed, input.PaymentConfirmed,
                    input.NoVatConfirmed, input.FeeTreatmentConfirmed) });
        }).RequireRateLimiting("profile-update");

        api.MapGet("/{id:guid}/original", async (Guid id, HttpContext http, TaxoraDb db, IAccountingObjectStore store, CancellationToken ct) =>
        {
            var owner = await Owner(http, db, ct);
            if (owner is null) return Results.Forbid();
            var doc = await db.AccountingDocuments.AsNoTracking().FirstOrDefaultAsync(d => d.Id == id && d.OrganizationId == owner.Value.Organization && d.ExcludedAt == null, ct);
            if (doc is null) return Results.NotFound();
            if (!store.IsConfigured) return Results.StatusCode(503);
            var bytes = await store.ReadAsync(doc.ObjectKey, ct);
            if (bytes.LongLength != doc.ByteLength || Convert.ToHexString(SHA256.HashData(bytes)) != doc.Sha256)
                return Results.Problem("Originalets integritet kunde inte verifieras.");
            http.Response.Headers.CacheControl = "no-store";
            http.Response.Headers["X-Content-Type-Options"] = "nosniff";
            return Results.File(bytes, "application/octet-stream", doc.FileName);
        });

        api.MapPost("/{id:guid}/retry-income", async (Guid id, HttpContext http, IAntiforgery antiforgery, TaxoraDb db, IAccountingObjectStore store, CancellationToken ct) =>
        {
            var owner = await Owner(http, db, ct);
            if (owner is null) return Results.Forbid();
            if (!await antiforgery.IsRequestValidAsync(http)) return Results.BadRequest();
            if (!store.IsConfigured) return Results.StatusCode(503);
            var doc = await db.AccountingDocuments.AsNoTracking().SingleOrDefaultAsync(d => d.Id == id && d.OrganizationId == owner.Value.Organization &&
                d.ExcludedAt == null && d.Status == "needs_review" && d.AnalysisState == "income_review" && d.IncomeStatementJson == null && d.ContentType == "application/pdf", ct);
            if (doc is null) return Results.NotFound();
            var bytes = await store.ReadAsync(doc.ObjectKey, ct);
            if (bytes.LongLength != doc.ByteLength || Convert.ToHexString(SHA256.HashData(bytes)) != doc.Sha256)
                return Results.Problem("Originalets integritet kunde inte verifieras.");
            var result = IncomePdfReader.Read(bytes);
            if (result.Statement is not { } statement)
                return Results.UnprocessableEntity(new { message = "Rapporten kunde fortfarande inte tolkas säkert. Originalet är sparat." });
            var now = TimeZoneInfo.ConvertTimeBySystemTimeZoneId(DateTimeOffset.UtcNow, "Europe/Stockholm");
            DateOnly? period = statement.PeriodStart.Year >= now.Year - 2 && statement.PeriodEnd <= DateOnly.FromDateTime(now.DateTime) ? statement.PeriodStart : null;
            var json = System.Text.Json.JsonSerializer.Serialize(statement, new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));
            var supplier = statement.Source == "uber" ? "Uber" : "Bolt";
            var count = await db.AccountingDocuments.Where(d => d.Id == id && d.OrganizationId == owner.Value.Organization &&
                d.Revision == doc.Revision && d.ExcludedAt == null && d.Status == "needs_review" && d.AnalysisState == "income_review" && d.IncomeStatementJson == null)
                .ExecuteUpdateAsync(s => s.SetProperty(d => d.Period, period).SetProperty(d => d.IncomeStatementJson, json)
                    .SetProperty(d => d.Supplier, supplier).SetProperty(d => d.Currency, statement.Currency).SetProperty(d => d.Revision, Guid.NewGuid()), ct);
            if (count != 1) return Results.Conflict(new { message = "Underlaget har ändrats. Uppdatera sidan." });
            http.Response.Headers.CacheControl = "no-store";
            return Results.Ok(Dto(await db.AccountingDocuments.AsNoTracking().SingleAsync(d => d.Id == id && d.OrganizationId == owner.Value.Organization, ct)));
        }).RequireRateLimiting("profile-update");

        api.MapPut("/{id:guid}", async (Guid id, AccountingDocumentUpdate input, HttpContext http, IAntiforgery antiforgery, TaxoraDb db, CancellationToken ct) =>
        {
            var owner = await Owner(http, db, ct);
            if (owner is null) return Results.Forbid();
            if (!await antiforgery.IsRequestValidAsync(http)) return Results.BadRequest(new { message = "Uppdatera sidan och försök igen." });
            if (input.Kind is not ("receipt" or "invoice" or "other")) return Results.BadRequest();
            DateOnly? period = null;
            if (!string.IsNullOrEmpty(input.Month))
            {
                if (!DateOnly.TryParseExact(input.Month + "-01", "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var parsed))
                    return Results.BadRequest(new { message = "Ogiltig månad." });
                var now = TimeZoneInfo.ConvertTimeBySystemTimeZoneId(DateTimeOffset.UtcNow, "Europe/Stockholm");
                if (parsed.Year < now.Year - 2 || parsed > new DateOnly(now.Year, now.Month, 1))
                    return Results.BadRequest(new { message = "Månaden är utanför tillgänglig period." });
                period = parsed;
            }
            var count = await db.AccountingDocuments.Where(d => d.Id == id && d.OrganizationId == owner.Value.Organization &&
                d.ExcludedAt == null && d.Status == "needs_review" && d.AnalysisState != "manual_akarnet" && d.IncomeStatementJson == null && d.AnalysisState != "income_review")
                .ExecuteUpdateAsync(s => s.SetProperty(d => d.Period, period).SetProperty(d => d.Kind, input.Kind!).SetProperty(d => d.AnalysisState, "manual").SetProperty(d => d.Revision, Guid.NewGuid()), ct);
            return count == 1 ? Results.NoContent() : Results.NotFound();
        });

        api.MapDelete("/{id:guid}", async (Guid id, HttpContext http, IAntiforgery antiforgery, TaxoraDb db, CancellationToken ct) =>
        {
            var owner = await Owner(http, db, ct);
            if (owner is null) return Results.Forbid();
            if (!await antiforgery.IsRequestValidAsync(http)) return Results.BadRequest();
            var now = DateTimeOffset.UtcNow;
            var count = await db.AccountingDocuments.Where(d => d.Id == id && d.OrganizationId == owner.Value.Organization &&
                d.ExcludedAt == null && d.Status == "needs_review")
                .ExecuteUpdateAsync(s => s.SetProperty(d => d.ExcludedAt, now)
                    .SetProperty(d => d.ExcludedByUserId, owner.Value.User).SetProperty(d => d.Status, "excluded").SetProperty(d => d.Revision, Guid.NewGuid()), ct);
            return count == 1 ? Results.NoContent() : Results.NotFound();
        });
    }
}
