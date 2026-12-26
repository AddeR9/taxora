using System.Data;
using System.Security.Claims;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Taxora.Api.Data;
using Taxora.Api.Connections;
using Taxora.Api.Admin;
using Taxora.Application.Documents;
using Taxora.Application.Payments;
using Taxora.Infrastructure.Persistence.Payments;
using static Taxora.Api.Accounting.DocumentReadModel;

namespace Taxora.Api.Accounting;

public sealed record AccountingDocumentUpdate(string? Month, string? Kind);
public sealed record RestoreDocumentInput(Guid Revision);
public sealed record VehicleTaxRepairInput(Guid Revision);
public sealed record OwnerCategoryInput(Guid Revision, string? Category, string? LocalName = null, bool LocalOnly = false);
public sealed record DocumentPaymentInput(Guid Revision, DateOnly PaymentDate, decimal Amount,
    Guid? ReplaceAllocationId, bool Confirmed, Guid? ExpectedBankLinkId = null, Guid[]? ExpectedActiveAllocationIds = null, Guid? ExpectedEventId = null, Guid? ExpectedProposalId = null);
public sealed record WithdrawLockedCorrectionInput(Guid Revision,Guid EventId,Guid RequestId,bool Confirmed);
public sealed record LockedCorrectionInput(Guid Revision,Guid AllocationId,Guid EventId,
    DateOnly? ReplacementPaymentDate,decimal? ReplacementAmount,bool Confirmed);
public sealed record DocumentPaymentUndoInput(Guid Revision, Guid AllocationId, bool Confirmed, Guid? ExpectedEventId = null, Guid? ExpectedProposalId = null);
public sealed record MonthlyPaymentSelection(Guid DocumentId, Guid Revision, DateOnly PaymentDate, decimal Amount);
public sealed record MonthlyPaymentConfirmationInput(DateOnly Month, MonthlyPaymentSelection[]? Items, bool Confirmed);
public sealed record ExpensePreviewInput(string? ExpenseAccount, string? PaymentAccount,
    decimal? DeductibleVat, bool PaymentConfirmed, bool VatConfirmed);

public sealed record LoanPreviewInput(Guid Revision, string? LoanAccount, string? PaymentAccount,
    bool LoanConfirmed, bool PaymentConfirmed, bool NoVatConfirmed, bool FeeTreatmentConfirmed);

public sealed record LoanConfirmationInput(Guid Revision, bool Confirmed, bool RegisterLoan = false, bool RegisterVehicle = false, Guid? ExistingLoanId = null, Guid? ExistingLoanRevision = null);

public sealed record LeaseConfirmationInput(Guid Revision,bool Confirmed);

public sealed record AllocationInput(Guid Revision, LineAllocation[]? Choices);

public static class AccountingDocumentEndpoints
{
    private static void ApplyVehicleTaxNotice(AccountingDocument doc,DocumentReading reading,DateOnly today)
    {
        doc.Kind="invoice";doc.DocumentDate=DocumentDatePolicy.ResolveDocumentDate(reading.Kind,reading.Ambiguous,reading.Date,today);
        doc.Period=DocumentDatePolicy.DocumentMonth(doc.DocumentDate);doc.Supplier=reading.Supplier;
        doc.Currency=reading.Currency;doc.GrossAmount=reading.Gross;doc.VatAmount=reading.Vat;
        doc.AnalysisState="sorted";doc.PostingHintState="done";doc.PostingHintsJson=PostingSuggestion.Build(reading);
        doc.AnalysisModel=VehicleTaxNoticeReader.Model;
    }

    private const int MaxBytes = 25 * 1024 * 1024;

    internal static async Task<(Guid User, Guid Organization)?> Owner(HttpContext http, TaxoraDb db, CancellationToken ct)
    {
        if (!Guid.TryParse(http.User.FindFirstValue(ClaimTypes.NameIdentifier), out var user)) return null;
        var memberships = await db.OrganizationMembers.AsNoTracking().Where(x => x.UserId == user).Take(2).ToListAsync(ct);
        if (memberships.Count != 1 || memberships[0].Role is not ("owner" or "admin")) return null;
        return (user, memberships[0].OrganizationId);
    }

    // Only unposted ordinary documents without settlement history can be restored
    // directly. Financial reversals and linked documents need a separate workflow.
    private static IQueryable<AccountingDocument> RestorableDocuments(TaxoraDb db, Guid organization) =>
        db.AccountingDocuments.Where(d => d.OrganizationId == organization &&
            (d.Kind == "receipt" || d.Kind == "invoice") &&
            (d.AnalysisState == "sorted" || d.AnalysisState == "manual" || d.AnalysisState == "failed") &&
            d.IncomeStatementJson == null && d.PostingJson == null && d.ReviewedAt == null &&
            !db.BankDocumentLinks.Any(l => l.DocumentId == d.Id) &&
            !db.SettlementDocuments.Any(s => s.OrganizationId == organization && s.DocumentId == d.Id) &&
            !db.PaymentAllocations.Any(a => a.OrganizationId == organization && a.DocumentId == d.Id) &&
            !db.AccountingEvents.Any(e => e.OrganizationId == organization && e.DocumentId == d.Id));

    // Explicit isolated pilot only. Never expose the new write path merely
    // because the application is running in production or has a preview password.
    internal static bool PaymentPreviewEnabled(IConfiguration config, Guid organization) =>
        config.GetValue<bool>("CashAccounting:PaymentWritesEnabled") &&
        !string.IsNullOrWhiteSpace(config["Staging:PreviewPassword"]) &&
        Guid.TryParse(config["CashAccounting:PreviewOrganizationId"], out var pilot) && pilot == organization;

    private static IResult PaymentResult(ManualPaymentResult result) => result.Error switch
    {
        ManualPaymentError.None => Results.NoContent(),
        ManualPaymentError.NotAuthorized => Results.Forbid(),
        ManualPaymentError.NotFound => Results.NotFound(),
        ManualPaymentError.InvalidRequest => Results.BadRequest(new { message = "Kontrollera betalningsdatum och belopp." }),
        _ => Results.Conflict(new { code = "payment_changed", message = "Betalningsuppgifterna kan inte ändras just nu. Öppna dem igen." })
    };

    private static PostingHint? ReadHint(AccountingDocument d) => DocumentAssessment.ReadHint(d);

    private static IResult PreviewResult(DocumentPreviewResult result) => result.Error switch
    {
        DocumentPreviewError.None => Results.Ok(result.Value),
        DocumentPreviewError.NotFound => Results.NotFound(),
        DocumentPreviewError.SpecialReviewRequired => Results.Conflict(new { code = "special_review_required" }),
        DocumentPreviewError.ExpenseValidationUnavailable => Results.Conflict(new { code = "expense_validation_unavailable" }),
        DocumentPreviewError.StaleRevision => Results.Conflict(new { code = "stale_revision" }),
        DocumentPreviewError.LoanValidationUnavailable => Results.Conflict(new { code = "loan_validation_unavailable" }),
        _ => throw new ArgumentOutOfRangeException(nameof(result))
    };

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

    private static object Dto(AccountingDocument d,bool reviewEnabled=false,LearnedPlacementStore.OpenProposal? placement=null,
        bool unplaced=false,bool agencyDecides=false,object? booking=null)
    {
        var assessment = DocumentAssessment.Evaluate(d);
        var allocation = AllocationView(d);
        var financing = FinancingView(d);
        var lease = LeaseView(d);
        var portalAssessment = Describe(d,assessment,CostAssessment(d,assessment,allocation,financing,lease));
        // Only a proposal made for the current revision is shown; a changed document is not silently approved.
        var current = placement is not null && placement.DocumentRevision == d.Revision ? placement : null;
        return new
        {
            d.Id, d.FileName, d.ContentType, d.ByteLength, d.Kind, d.Period, d.Status, d.CreatedAt,
            d.AnalysisState, d.DocumentDate, d.Supplier, d.Currency, d.GrossAmount, d.VatAmount, d.ReviewedAt,
            adminReviewPending=(reviewEnabled||unplaced)&&AdminDocumentDiagnostics.CanCorrect(d,DocumentAssessment.ReadHint(d),unplaced),
            placement = current is null ? null : new { id = current.Id, state = current.State, label = current.Label,
                category = current.Category, deductibleVat = current.DeductibleVat,
                paymentEvidence = DocumentAssessment.ReadHint(d)?.PaymentEvidence,
                checkedByTaxora = current.Source == "admin", canDecide = !agencyDecides },
            d.IncomeStatementJson, isExpenseCandidate = assessment.LegacyExpenseCandidate,
            expenseValidation = assessment.Validation, expenseAccountHint = assessment.AccountHint,
            expenseGuidance = assessment.Guidance, d.Revision, hasPosting = assessment.HasPosting,
            invoiceAllocation = allocation, financing, lease,
            costAssessment = portalAssessment.CostAssessment,
            assessment, dates = portalAssessment.Dates, supplierIdentity = portalAssessment.SupplierIdentity, portalAssessment,
            expenseDiscovery = ExpenseMemory.View(d),
            categoryCorrection = OwnerCategoryOverride.Describe(d),
            booking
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

        api.MapGet("", async (int? page, HttpContext http, TaxoraDb db, IConfiguration config, CancellationToken ct) =>
        {
            if (page is < 0 or > 10000) return Results.BadRequest();
            var owner = await Owner(http, db, ct);
            if (owner is null) return Results.Forbid();
            http.Response.Headers.CacheControl = "no-store";
            var docs = await db.AccountingDocuments.AsNoTracking()
                .Where(d => d.OrganizationId == owner.Value.Organization && d.ExcludedAt == null)
                .OrderByDescending(d => d.CreatedAt).ThenBy(d => d.Id).Skip((page ?? 0) * 200).Take(200).ToListAsync(ct);
            var placement = config.GetValue<bool>(LearnedPlacementStore.Flag);
            var open = placement ? await LearnedPlacementStore.Open(db, owner.Value.Organization, ct) : new();
            var unplaced = placement ? await LearnedPlacementStore.Unplaced(db, ct, owner.Value.Organization) : new();
            var agency = placement && await LearnedPlacementStore.HasAgency(db, owner.Value.Organization, ct);
            var booked = await PaymentConfirmation.Booked(db, owner.Value.Organization, ct);
            return Results.Ok(docs.Select(d=>Dto(d,BankIntakeEndpoints.Enabled(http),open.GetValueOrDefault(d.Id),
                unplaced.TryGetValue(d.Id,out var attempt)&&attempt.Revision==d.Revision,agency,PaymentConfirmation.View(d,booked))));
        });

        api.MapPost("/{id:guid}/confirm-payment", async (Guid id, PaymentConfirmation.Input input, HttpContext http,
            IAntiforgery antiforgery, TaxoraDb db, CancellationToken ct) =>
        {
            var owner = await Owner(http, db, ct);
            if (owner is null) return Results.Forbid();
            if (!await antiforgery.IsRequestValidAsync(http)) return Results.BadRequest();
            var scope = db.AccountingDocuments.Where(d => d.OrganizationId == owner.Value.Organization);
            return PaymentConfirmation.Response(await PaymentConfirmation.ConfirmAsync(db, scope, id, input,
                owner.Value.User, null, DateTimeOffset.UtcNow, ct));
        }).RequireRateLimiting("profile-update");

        api.MapGet("/{id:guid}/payment-details", async (Guid id, Guid revision, HttpContext http, TaxoraDb db, IConfiguration config, CancellationToken ct) =>
        {
            var owner = await Owner(http, db, ct);
            if (owner is null) return Results.Forbid();
            if (revision == Guid.Empty) return Results.BadRequest();
            http.Response.Headers.CacheControl = "no-store";
            var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeBySystemTimeZoneId(DateTimeOffset.UtcNow,"Europe/Stockholm").DateTime);
            var allowWrites = PaymentPreviewEnabled(config, owner.Value.Organization) &&
                await db.OrganizationMembers.AnyAsync(m => m.OrganizationId == owner.Value.Organization &&
                    m.UserId == owner.Value.User && m.Role == "owner", ct);
            var details = await DocumentPaymentDetailsQuery.ReadAsync(db, owner.Value.Organization, id, today, ct, allowWrites);
            if (details is null) return Results.NotFound();
            if (details.Revision != revision) return Results.Conflict(new { code = "stale_revision" });
            return Results.Ok(details);
        });

        api.MapPost("/{id:guid}/payment-details", async (Guid id, DocumentPaymentInput input, HttpContext http,
            TaxoraDb db, DbContextOptions<TaxoraDb> options, IConfiguration config, IAntiforgery antiforgery, CancellationToken ct) =>
        {
            var owner = await Owner(http, db, ct);
            if (owner is null) return Results.Forbid();
            if (!PaymentPreviewEnabled(config, owner.Value.Organization)) return Results.NotFound();
            if (!await antiforgery.IsRequestValidAsync(http)) return Results.BadRequest();
            http.Response.Headers.CacheControl = "no-store";
            var useCase = new RegisterManualPayment(new EfManualPaymentStore(options), TimeProvider.System);
            var result = await useCase.ExecuteAsync(new(owner.Value.Organization, owner.Value.User, id, input.Revision,
                Guid.NewGuid(), Guid.NewGuid(), input.PaymentDate, input.Amount, input.Confirmed, input.ReplaceAllocationId, ExpectedBankLinkId:input.ExpectedBankLinkId, ExpectedActiveAllocationIds:input.ExpectedActiveAllocationIds,
                ExpectedEventId:input.ExpectedEventId, ExpectedProposalId:input.ExpectedProposalId), ct);
            return PaymentResult(result);
        }).RequireRateLimiting("profile-update");

        api.MapPost("/{id:guid}/payment-details/undo", async (Guid id, DocumentPaymentUndoInput input, HttpContext http,
            TaxoraDb db, DbContextOptions<TaxoraDb> options, IConfiguration config, IAntiforgery antiforgery, CancellationToken ct) =>
        {
            var owner = await Owner(http, db, ct);
            if (owner is null) return Results.Forbid();
            if (!PaymentPreviewEnabled(config, owner.Value.Organization)) return Results.NotFound();
            if (!await antiforgery.IsRequestValidAsync(http)) return Results.BadRequest();
            http.Response.Headers.CacheControl = "no-store";
            var useCase = new UndoManualPayment(new EfManualPaymentStore(options), TimeProvider.System);
            return PaymentResult(await useCase.ExecuteAsync(new(owner.Value.Organization, owner.Value.User, id,
                input.Revision, input.AllocationId, input.Confirmed, input.ExpectedEventId, input.ExpectedProposalId), ct));
        }).RequireRateLimiting("profile-update");

        api.MapPost("/{id:guid}/payment-details/locked-correction", async (Guid id, LockedCorrectionInput input,
            HttpContext http, TaxoraDb db, DbContextOptions<TaxoraDb> options, IConfiguration config,
            IAntiforgery antiforgery, CancellationToken ct) =>
        {
            var owner=await Owner(http,db,ct);
            if(owner is null) return Results.Forbid();
            if(!PaymentPreviewEnabled(config,owner.Value.Organization)) return Results.NotFound();
            if(!await antiforgery.IsRequestValidAsync(http)) return Results.BadRequest();
            http.Response.Headers.CacheControl="no-store";
            var useCase=new RequestLockedPaymentCorrection(new EfLockedPaymentCorrectionStore(options),TimeProvider.System);
            var result=await useCase.ExecuteAsync(new(owner.Value.Organization,owner.Value.User,id,input.Revision,
                input.AllocationId,input.EventId,Guid.NewGuid(),input.ReplacementPaymentDate,input.ReplacementAmount,input.Confirmed),ct);
            return result switch
            {
                LockedPaymentCorrectionError.None => Results.NoContent(),
                LockedPaymentCorrectionError.NotAuthorized => Results.Forbid(),
                LockedPaymentCorrectionError.NotFound => Results.NotFound(),
                LockedPaymentCorrectionError.InvalidRequest => Results.BadRequest(),
                _ => Results.Conflict(new {code="payment_changed"})
            };
        }).RequireRateLimiting("profile-update");

        api.MapPost("/{id:guid}/payment-details/locked-correction/withdraw",async (Guid id,WithdrawLockedCorrectionInput input,
            HttpContext http,TaxoraDb db,DbContextOptions<TaxoraDb> options,IConfiguration config,
            IAntiforgery antiforgery,CancellationToken ct)=>
        {
            var owner=await Owner(http,db,ct);
            if(owner is null) return Results.Forbid();
            if(!PaymentPreviewEnabled(config,owner.Value.Organization)) return Results.NotFound();
            if(!await antiforgery.IsRequestValidAsync(http)) return Results.BadRequest();
            http.Response.Headers.CacheControl="no-store";
            var useCase=new WithdrawLockedPaymentCorrection(new EfLockedPaymentCorrectionStore(options),TimeProvider.System);
            var result=await useCase.ExecuteAsync(new(owner.Value.Organization,owner.Value.User,id,input.Revision,
                input.EventId,input.RequestId,input.Confirmed),ct);
            return result switch
            {
                LockedPaymentCorrectionError.None=>Results.NoContent(),
                LockedPaymentCorrectionError.NotAuthorized=>Results.Forbid(),
                LockedPaymentCorrectionError.NotFound=>Results.NotFound(),
                LockedPaymentCorrectionError.InvalidRequest=>Results.BadRequest(),
                _=>Results.Conflict(new {code="payment_changed"})
            };
        }).RequireRateLimiting("profile-update");

        api.MapGet("/payment-proposals", async (DateOnly month, HttpContext http, TaxoraDb db,
            IConfiguration config, CancellationToken ct) =>
        {
            var owner = await Owner(http,db,ct);
            if (owner is null) return Results.Forbid();
            http.Response.Headers.CacheControl = "no-store";
            if (!PaymentPreviewEnabled(config,owner.Value.Organization) ||
                !await db.OrganizationMembers.AnyAsync(m => m.OrganizationId == owner.Value.Organization &&
                    m.UserId == owner.Value.User && m.Role == "owner",ct))
                return Results.Ok(new MonthlyPaymentProposals(false,[]));
            var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeBySystemTimeZoneId(DateTimeOffset.UtcNow,"Europe/Stockholm").DateTime);
            return Results.Ok(await MonthlyPaymentProposalQuery.ReadAsync(db,owner.Value.Organization,month,today,ct));
        });

        api.MapPost("/payment-proposals/confirm", async (MonthlyPaymentConfirmationInput input, HttpContext http,
            TaxoraDb db, DbContextOptions<TaxoraDb> options, IConfiguration config, IAntiforgery antiforgery, CancellationToken ct) =>
        {
            var owner = await Owner(http,db,ct);
            if (owner is null) return Results.Forbid();
            if (!PaymentPreviewEnabled(config,owner.Value.Organization)) return Results.NotFound();
            if (!await antiforgery.IsRequestValidAsync(http) || input.Items is null ||
                input.Items.Length is < 1 or > 200 || input.Items.Any(i => i is null))
                return Results.BadRequest();
            http.Response.Headers.CacheControl = "no-store";
            var items = input.Items.Select(i => new MonthlyPaymentItem(i.DocumentId,i.Revision,Guid.NewGuid(),
                Guid.NewGuid(),i.PaymentDate,i.Amount)).ToArray();
            var useCase = new ConfirmMonthlyPayments(new EfManualPaymentStore(options),TimeProvider.System);
            var result = await useCase.ExecuteAsync(new(owner.Value.Organization,owner.Value.User,input.Month,
                items,input.Confirmed,RequireCurrentProposal:true),ct);
            return result.Error == ManualPaymentError.None ? Results.Ok(new { result.Count })
                : PaymentResult(new ManualPaymentResult(result.Error));
        }).RequireRateLimiting("profile-update");

        api.MapGet("/cost-months", async (int year, HttpContext http, TaxoraDb db,
            MonthlyCostOverview overview, CancellationToken ct) =>
        {
            var owner = await Owner(http, db, ct);
            if (owner is null) return Results.Forbid();
            http.Response.Headers.CacheControl = "no-store";
            var result = await overview.ExecuteAsync(owner.Value.Organization, year, ct);
            return result.Error switch
            {
                MonthlyCostOverviewError.InvalidYear => Results.BadRequest(),
                MonthlyCostOverviewError.DocumentSummaryLimit => Results.BadRequest(new { code = "document_summary_limit" }),
                _ => Results.Ok(result.Months)
            };
        });

        api.MapPost("", async (HttpContext http, IAntiforgery antiforgery, TaxoraDb db,
            IAccountingObjectStore store, IAccountingAnalyzer analyzer, CancellationToken ct) =>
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
            if (type=="application/pdf" && doc.AnalysisState!="income_review")
            {
                var today=DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeBySystemTimeZoneId(DateTimeOffset.UtcNow,"Europe/Stockholm").DateTime);
                var tax=await VehicleTaxNoticeReader.ReadAsync(bytes,today,ct);
                if(tax is not null) ApplyVehicleTaxNotice(doc,tax,today);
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
            return Results.Created($"/api/accounting-documents/{id}/original", Dto(doc,BankIntakeEndpoints.Enabled(http)));
        }).WithMetadata(new RequestSizeLimitAttribute(MaxBytes + 1024 * 1024)).RequireRateLimiting("profile-update");

        // Explicit repair of an already stored misclassified notice. No new original,
        // AI call, payment or posting; no changes to manually edited or linked records.
        api.MapPost("/{id:guid}/repair-vehicle-tax",async(Guid id,VehicleTaxRepairInput input,HttpContext http,
            IAntiforgery antiforgery,TaxoraDb db,IAccountingObjectStore store,CancellationToken ct)=>
        {
            var owner=await Owner(http,db,ct);
            if(owner is null)return Results.Forbid();
            if(!await antiforgery.IsRequestValidAsync(http))return Results.BadRequest();
            if(!store.IsConfigured)return Results.StatusCode(503);
            var doc=await db.AccountingDocuments.AsNoTracking().SingleOrDefaultAsync(d=>d.Id==id&&
                d.OrganizationId==owner.Value.Organization&&d.Revision==input.Revision,ct);
            if(doc is null)return Results.NotFound();
            var old=DocumentAssessment.ReadHint(doc);
            if(doc.Kind!="other"||doc.ContentType!="application/pdf"||doc.Status!="needs_review"||
                doc.AnalysisState!="sorted"||doc.PostingHintState!="done"||doc.ExcludedAt!=null||
                doc.PostingJson!=null||doc.ReviewedAt!=null||doc.IncomeStatementJson!=null||old is null||
                old.IsTestDocument||old.OwnerCategoryCorrection!=null||old.Allocation!=null||
                old.LoanConfirmation!=null||old.LoanIdentity!=null||old.LeaseConfirmation!=null)
                return Results.Conflict(new {message="Underlaget kan inte rättas automatiskt. Kontrollera originalet."});
            var bytes=await store.ReadAsync(doc.ObjectKey,ct);
            if(bytes.LongLength!=doc.ByteLength||Convert.ToHexString(SHA256.HashData(bytes))!=doc.Sha256)
                return Results.Conflict(new {message="Originalets integritet kunde inte verifieras."});
            var today=DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeBySystemTimeZoneId(DateTimeOffset.UtcNow,"Europe/Stockholm").DateTime);
            var tax=await VehicleTaxNoticeReader.ReadAsync(bytes,today,ct);
            if(tax is null||doc.GrossAmount!=tax.Gross||doc.Currency!="SEK"||
                MerchantIdentityPolicy.MatchingKey(doc.Supplier)!=MerchantIdentityPolicy.MatchingKey(tax.Supplier)||
                doc.DocumentDate?.ToString("yyyy-MM-dd",System.Globalization.CultureInfo.InvariantCulture)!=tax.Date||
                doc.Period!=DocumentDatePolicy.DocumentMonth(doc.DocumentDate)||doc.VatAmount is not (null or 0m))
                return Results.Conflict(new {message="Originalet stämmer inte med den sparade tolkningen. Kontakta support."});
            await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.Serializable,ct);
            try
            {
                var revision=Guid.NewGuid();
                var hint=PostingSuggestion.Build(tax);
                var changed=await db.AccountingDocuments.Where(d=>d.Id==id&&d.OrganizationId==owner.Value.Organization&&
                    d.Revision==input.Revision&&d.Kind=="other"&&d.Status=="needs_review"&&d.AnalysisState=="sorted"&&
                    d.ExcludedAt==null&&d.ReviewedAt==null&&d.PostingJson==null&&d.IncomeStatementJson==null&&
                    !db.BankDocumentLinks.Any(l=>l.DocumentId==id)&&
                    !db.SettlementDocuments.Any(s=>s.OrganizationId==owner.Value.Organization&&s.DocumentId==id)&&
                    !db.PaymentAllocations.Any(a=>a.OrganizationId==owner.Value.Organization&&a.DocumentId==id)&&
                    !db.AccountingEvents.Any(e=>e.OrganizationId==owner.Value.Organization&&e.DocumentId==id))
                    .ExecuteUpdateAsync(s=>s.SetProperty(d=>d.Kind,"invoice")
                        .SetProperty(d=>d.Supplier,tax.Supplier).SetProperty(d=>d.PostingHintsJson,hint)
                        .SetProperty(d=>d.PostingHintState,"done").SetProperty(d=>d.AnalysisModel,VehicleTaxNoticeReader.Model)
                        .SetProperty(d=>d.Revision,revision),ct);
                if(changed!=1)return Results.Conflict(new {message="Underlaget har ändrats eller är kopplat till betalningar."});
                await tx.CommitAsync(ct);
                http.Response.Headers.CacheControl="no-store";
                return Results.Ok(Dto(await db.AccountingDocuments.AsNoTracking().SingleAsync(d=>d.Id==id&&d.OrganizationId==owner.Value.Organization,ct)));
            }
            catch(PostgresException e) when(e.SqlState is "40001" or "40P01" or "23514")
            {return Results.Conflict(new {message="Underlaget ändrades samtidigt. Uppdatera sidan."});}
        }).RequireRateLimiting("profile-update");

        // Save the owner's classification separately from payment and posting decisions.
        api.MapPut("/{id:guid}/category", async (Guid id, OwnerCategoryInput input, HttpContext http,
            IAntiforgery antiforgery, TaxoraDb db, CancellationToken ct) =>
        {
            var owner = await Owner(http, db, ct);
            if (owner is null) return Results.Forbid();
            if (!await antiforgery.IsRequestValidAsync(http) || input.Revision == Guid.Empty ||
                (!input.LocalOnly && !OwnerCategoryPolicy.IsSupported(input.Category))) return Results.BadRequest();
            if (input.LocalOnly)
            {
                if (!http.RequestServices.GetRequiredService<IConfiguration>().GetValue<bool>("AccountingAI:ExpenseDiscovery"))
                    return Results.NotFound();
                var local = await ExpenseMemory.Save(db,ExpenseMemory.Editable(db).Where(d => d.Id == id &&
                    d.OrganizationId == owner.Value.Organization && d.Revision == input.Revision),
                    owner.Value.User,"owner",input.LocalName,ct);
                http.Response.Headers.CacheControl = "no-store";
                return local == null ? Results.Conflict(new { message = "Kontrollera namnet eller uppdatera underlaget." })
                    : Results.Ok(Dto(local));
            }

            var target = db.AccountingDocuments.Where(d => d.Id == id && d.OrganizationId == owner.Value.Organization &&
                d.Revision == input.Revision && d.ExcludedAt == null && d.Status == "needs_review" &&
                d.AnalysisState == "sorted" && d.PostingHintState == "done" && d.PostingJson == null &&
                d.ReviewedAt == null && d.IncomeStatementJson == null &&
                !db.BankDocumentLinks.Any(l => l.DocumentId == d.Id) &&
                !db.SettlementDocuments.Any(s => s.OrganizationId == d.OrganizationId && s.DocumentId == d.Id) &&
                !db.PaymentAllocations.Any(a => a.OrganizationId == d.OrganizationId && a.DocumentId == d.Id) &&
                !db.AccountingEvents.Any(e => e.OrganizationId == d.OrganizationId && e.DocumentId == d.Id));
            var doc = await target.AsNoTracking().SingleOrDefaultAsync(ct);
            if (doc is null) return Results.Conflict(new { message = "Underlaget har ändrats eller är kopplat till en betalning." });
            var hint = OwnerCategoryOverride.Apply(doc, input.Category, owner.Value.User, DateTimeOffset.UtcNow);
            if (hint is null) return Results.Conflict(new { message = "Kostnadstypen behöver granskas separat." });

            if (DocumentAssessment.ReadHint(doc)?.Category == input.Category) return Results.Ok(Dto(doc));
            var json = System.Text.Json.JsonSerializer.Serialize(hint, new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));
            var next = Guid.NewGuid();
            var changed = await target.ExecuteUpdateAsync(s => s.SetProperty(d => d.PostingHintsJson, json)
                .SetProperty(d => d.Revision, next), ct);
            if (changed != 1) return Results.Conflict(new { message = "Underlaget har ändrats. Uppdatera listan." });
            doc.PostingHintsJson = json;
            doc.Revision = next;
            http.Response.Headers.CacheControl = "no-store";
            return Results.Ok(Dto(doc));
        }).RequireRateLimiting("profile-update");

        // Owner-only calculation: no changes to the document, review, or ledger.
        api.MapPost("/{id:guid}/expense-preview", async (Guid id, ExpensePreviewInput input,
            HttpContext http, IAntiforgery antiforgery, TaxoraDb db, PreviewExpensePosting preview, CancellationToken ct) =>
        {
            var owner = await Owner(http, db, ct);
            if (owner is null) return Results.Forbid();
            if (!await antiforgery.IsRequestValidAsync(http)) return Results.BadRequest();
            http.Response.Headers.CacheControl = "no-store";
            return PreviewResult(await preview.ExecuteAsync(owner.Value.Organization, id,
                new(input.ExpenseAccount, input.PaymentAccount, input.DeductibleVat,
                    input.PaymentConfirmed, input.VatConfirmed), ct));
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
            return Results.Ok(new { revision, allocation = new { allocation.Choices, allocation.BusinessAmount, allocation.PrivateAmount }, costAssessment=CostAssessment(doc), portalAssessment=Describe(doc) });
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
            return Results.Ok(new {revision=next,lease=new {state="periodic",breakdown=split,confirmed=true,lines=hint.InvoiceLines?.Lines},costAssessment=CostAssessment(doc), portalAssessment=Describe(doc)});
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
            return Results.Ok(new { revision=next, financing=new { breakdown=split,confirmed=true,loanId,proposal },costAssessment=CostAssessment(doc), portalAssessment=Describe(doc) });
        }).RequireRateLimiting("profile-update");

        // Separate read-only loan preview; never updates a balance or posts a journal.
        api.MapPost("/{id:guid}/loan-preview", async (Guid id, LoanPreviewInput input,
            HttpContext http, IAntiforgery antiforgery, TaxoraDb db, PreviewLoanPosting preview, CancellationToken ct) =>
        {
            var owner = await Owner(http, db, ct);
            if (owner is null) return Results.Forbid();
            if (!await antiforgery.IsRequestValidAsync(http)) return Results.BadRequest();
            http.Response.Headers.CacheControl = "no-store";
            return PreviewResult(await preview.ExecuteAsync(owner.Value.Organization, id,
                new(input.Revision, input.LoanAccount, input.PaymentAccount, input.LoanConfirmed,
                    input.PaymentConfirmed, input.NoVatConfirmed, input.FeeTreatmentConfirmed), ct));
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
            var excludedRevision = Guid.NewGuid();
            // A booked document stays; it is corrected through a new posting, never removed.
            if (await db.Database.SqlQuery<bool>($"""
                SELECT EXISTS (SELECT 1 FROM "DocumentVerifications" v WHERE v."OrganizationId"={owner.Value.Organization}
                    AND v."DocumentId"={id} AND v."Kind" IN (0,2)
                    AND NOT EXISTS (SELECT 1 FROM "DocumentVerifications" r WHERE r."OriginalId"=v."Id" AND r."Kind"=1)) AS "Value"
                """).SingleAsync(ct))
                return Results.Conflict(new { message = "Underlaget är bokfört och kan inte tas bort." });
            var count = await db.AccountingDocuments.Where(d => d.Id == id && d.OrganizationId == owner.Value.Organization &&
                d.ExcludedAt == null && d.Status == "needs_review" && d.PostingJson == null)
                .ExecuteUpdateAsync(s => s.SetProperty(d => d.ExcludedAt, now)
                    .SetProperty(d => d.ExcludedByUserId, owner.Value.User).SetProperty(d => d.Status, "excluded").SetProperty(d => d.Revision, excludedRevision), ct);
            if (count != 1) return Results.NotFound();
            if (await RestorableDocuments(db, owner.Value.Organization).AnyAsync(d => d.Id == id &&
                d.Status == "excluded" && d.Revision == excludedRevision && d.ExcludedByUserId == owner.Value.User, ct))
                http.Response.Headers["X-Taxora-Excluded-Revision"] = excludedRevision.ToString();
            return Results.NoContent();
        });

        api.MapPost("/{id:guid}/restore", async (Guid id, RestoreDocumentInput input, HttpContext http,
            IAntiforgery antiforgery, TaxoraDb db, CancellationToken ct) =>
        {
            var owner = await Owner(http, db, ct);
            if (owner is null) return Results.Forbid();
            if (!await antiforgery.IsRequestValidAsync(http) || input.Revision == Guid.Empty) return Results.BadRequest();

            // The exclusion revision is a single-use optimistic concurrency token.
            // Never reopen reviewed/posted documents or silently revive old links.
            var count = await RestorableDocuments(db, owner.Value.Organization).Where(d => d.Id == id &&
                d.Revision == input.Revision && d.ExcludedAt != null && d.Status == "excluded" &&
                d.ExcludedByUserId == owner.Value.User)
                .ExecuteUpdateAsync(s => s.SetProperty(d => d.ExcludedAt, (DateTimeOffset?)null)
                    .SetProperty(d => d.ExcludedByUserId, (Guid?)null)
                    .SetProperty(d => d.Status, "needs_review").SetProperty(d => d.Revision, Guid.NewGuid()), ct);
            return count == 1 ? Results.NoContent() : Results.Conflict(new { message = "Underlaget kan inte återställas. Uppdatera listan." });
        }).RequireRateLimiting("profile-update");
    }
}
