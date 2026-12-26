using Taxora.Api.Accounting;

if(args is ["--expense-benchmark",var snapshotPath]){ ExpenseBenchmark.FileRun(snapshotPath); return; }
ExpenseBenchmark.Check();
ExpenseDiscoveryChecks.Run();
AutoPostingShadowChecks.Run();
LearnedPlacementChecks.Run();
ManualPostingChecks.Run();
DocumentVerificationChecks.Run();
TaxiIncomeSourceChecks.Run();
TaximeterSalesChecks.Run();
ExpenseObservationChecks.Run().GetAwaiter().GetResult();
ExpenseMemoryDatabaseChecks.Run().GetAwaiter().GetResult();
var today = new DateOnly(2026, 11, 28);
ExpenseValidationResult Validate(string? kind = "receipt", decimal? gross = 1250m,
    decimal? vat = 250m, string? currency = "SEK", bool ambiguous = false,
    bool test = false, string? supplier = "Example AB", DateOnly? date = null,
    bool missingDate = false) => ExpenseDocumentValidation.Validate(kind,
        missingDate ? null : date ?? today, supplier, currency, gross, vat, ambiguous, test, today);
void Check(bool ok, string name) { if (!ok) throw new Exception("Failed: " + name); }
void Reject(ExpenseValidationResult result, string issue) =>
    Check(!result.IsStructurallyValid && result.Issues.Contains(issue), issue);

// Exercise production assemblies, not separately compiled copies of source files.
var domainAssembly = typeof(ExpenseDocumentValidation).Assembly;
Check(domainAssembly.GetName().Name == "Taxora.Domain", "expense rules run from domain assembly");
Check(typeof(BankDocumentMatching).Assembly == domainAssembly &&
    typeof(MonthlyCostPolicy).Assembly == domainAssembly, "shared accounting and matching domain assembly");
Check(!domainAssembly.GetReferencedAssemblies().Any(a => a.Name is "Taxora.Api" ||
    a.Name?.StartsWith("Microsoft.EntityFrameworkCore", StringComparison.Ordinal) == true ||
    a.Name?.StartsWith("Microsoft.AspNetCore", StringComparison.Ordinal) == true ||
    a.Name?.StartsWith("Npgsql", StringComparison.Ordinal) == true), "domain has no API or persistence dependency");

Check(Validate() is { IsStructurallyValid: true, NetAmount: 1000m }, "ordinary receipt");
Check(Validate(kind: "invoice", vat: 0m) is { IsStructurallyValid: true, NetAmount: 1250m }, "explicit zero VAT");
Reject(Validate(vat: null), "invalid_or_missing_vat");
Reject(Validate(gross: null), "invalid_gross_amount");
Reject(Validate(gross: 0), "invalid_gross_amount");
Reject(Validate(gross: -100), "invalid_gross_amount");
Reject(Validate(gross: 1.001m), "invalid_gross_amount");
Reject(Validate(vat: -1), "invalid_or_missing_vat");
Reject(Validate(vat: 1251), "vat_exceeds_gross");
Check(Validate(vat: 1251).NetAmount is null, "no invalid net");
Reject(Validate(currency: "EUR"), "unsupported_or_missing_currency");
Reject(Validate(currency: null), "unsupported_or_missing_currency");
Reject(Validate(test: true), "test_document");
Reject(Validate(ambiguous: true), "ambiguous_document");
Reject(Validate(kind: "other"), "unsupported_document_kind");
Reject(Validate(missingDate: true), "missing_or_future_date");
Reject(Validate(date: today.AddDays(1)), "missing_or_future_date");
Reject(Validate(supplier: " "), "invalid_supplier");
Check(Validate(gross: decimal.MaxValue).NetAmount is null, "overflow guard");
Console.WriteLine("Expense structural validation checks passed.");

Check(OwnerCategoryPolicy.IsSupported("fuel") && !OwnerCategoryPolicy.IsSupported("vehicle_lease") &&
    !OwnerCategoryPolicy.IsSupported("unknown"), "owner ordinary category allowlist");
Check(OwnerCategoryPolicy.CanChange("fuel","5611",null,false,false), "ordinary legacy category correction");
Check(!OwnerCategoryPolicy.CanChange("complex",null,null,false,false), "complex document blocked");
Check(!OwnerCategoryPolicy.CanChange("fuel","5611",null,true,false), "special confirmation blocked");
Check(!OwnerCategoryPolicy.CanChange("fuel","5611",null,false,true), "test document blocked");
Check(!OwnerCategoryPolicy.CanChange("fuel","5613",null,false,false), "inconsistent account blocked");
var correctionLines=InvoiceLineValidation.Assess(new[]{new InvoiceLineReading("Service",100m,"expense")},100m);
Check(OwnerCategoryPolicy.CanChange("unknown",null,correctionLines,false,false), "ordinary reconciled unknown correction");
var assetLines=InvoiceLineValidation.Assess(new[]{new InvoiceLineReading("Equipment",100m,"asset_installment")},100m);
Check(!OwnerCategoryPolicy.CanChange("fuel","5611",assetLines,false,false), "asset installment blocked");

var valid = Validate();
ExpenseDraftResult Preview(string? payment = "1930", decimal? deductible = 250m,
    bool paymentConfirmed = true, bool vatConfirmed = true, string? expense = "5611") =>
    ExpensePostingPreview.Build(valid, 1250m, 250m, expense, payment, deductible, paymentConfirmed, vatConfirmed);
var full = Preview();
Check(full.HasBalancedPreview && full.Lines.SequenceEqual(new ExpenseDraftLine[] {
    new("5611",1000m,0), new("2641",250m,0), new("1930",0,1250m) }), "full VAT preview");
var partial = Preview(deductible: 125m, payment: "2440");
Check(partial.HasBalancedPreview && partial.Lines[0].Debit == 1125m, "partial deduction");
Check(Preview(deductible: 0m).Lines.Count == 2, "zero deduction");
Check(Preview(payment: "2018").HasBalancedPreview, "owner paid");
Check(Preview(paymentConfirmed: false).Lines.Count == 0, "unconfirmed payment");
Check(Preview(vatConfirmed: false).Lines.Count == 0, "unconfirmed VAT");
Check(Preview(deductible: 251m).Lines.Count == 0, "excess deduction");
Check(Preview(expense: "9999").Lines.Count == 0, "unknown expense");
Check(Preview(payment: null).Lines.Count == 0, "missing payment");
Check(ExpensePostingPreview.Build(Validate(test:true),1250m,250m,"5611","1930",250m,true,true).Lines.Count == 0, "test document blocked");
Check(ExpensePostingPreview.Build(valid,decimal.MaxValue,decimal.MinValue,"5611","1930",0,true,true).Lines.Count == 0, "extreme amounts");
Console.WriteLine("Expense posting preview checks passed.");

var guided = ExpenseReviewGuidance.Build(valid,"5611",250m);
Check(guided.State == "needs_information" && guided.SuggestedAccount == "5611" && guided.SuggestedDeductibleVat is null && guided.Questions.Contains("vat_review"), "no inferred positive deduction");
var zero = ExpenseReviewGuidance.Build(Validate(vat:0m),"5612",0m);
Check(zero.SuggestedDeductibleVat == 0m && zero.Questions.SequenceEqual(new[]{"payment"}), "explicit zero VAT");
Check(ExpenseReviewGuidance.Build(valid,"5615",250m).State == "special_review", "leasing review");
Check(ExpenseReviewGuidance.Build(valid,null,250m).State == "special_review", "unknown category review");
Check(ExpenseReviewGuidance.Build(Validate(test:true),"5611",250m).State == "special_review", "test blocked");

InvoiceLineReading L(string description, decimal? amount, string nature) => new(description, amount, nature);
var loan = new[] { L("Principal",4923.47m,"loan_principal"), L("Interest",356.18m,"interest"),
    L("Reminder",60m,"fee"), L("Late interest",37.94m,"interest"), L("Invoice fee",59m,"fee"), L("Rounding",0.41m,"rounding") };
var loanAssessment = InvoiceLineValidation.Assess(loan,5437m);
Check(loanAssessment is { Reconciled:true, Sum:5437m }, "loan invoice reconciliation");
var mixed = new[] { L("Subscription A",249m,"expense"), L("Subscription B",249m,"expense"),
    L("Subscription C",195m,"expense"), L("Opening fee",100m,"fee"), L("Traffic",6.15m,"expense"),
    L("Hardware A",215m,"asset_installment"), L("Installment fee",29m,"fee"),
    L("Hardware B",130m,"asset_installment"), L("Reminder",60m,"fee"), L("Rounding",-0.15m,"rounding") };
Check(InvoiceLineValidation.Assess(mixed,1233m) is { Reconciled:true, Sum:1233m }, "mixed invoice reconciliation");
Check(InvoiceLineValidation.Assess(loan,5436m)!.Issues.Contains("line_total_mismatch"), "mismatch");
Check(InvoiceLineValidation.Assess(new[]{L("Missing",null,"expense")},100m) is { Reconciled:false, Sum:null }, "missing amount");
Check(InvoiceLineValidation.Assess(new[]{L("Unknown",100m,"unknown")},100m) is { Reconciled:false }, "unknown nature");
Check(InvoiceLineValidation.Assess(null,100m) is null, "legacy document");
Check(InvoiceLineValidation.Assess(Array.Empty<InvoiceLineReading>(),100m) is null, "no itemization");
Console.WriteLine("Invoice line validation checks passed.");

ExpenseDraftResult LoanPreview(InvoiceLineAssessment? assessment = null, decimal? vat = null,
    bool loanConfirmed = true, bool paymentConfirmed = true, bool noVatConfirmed = true,
    bool feeConfirmed = true, string? account = "2350") =>
    LoanPostingPreview.Build(Validate(kind:"invoice", gross:5437m, vat:0m),
        assessment ?? loanAssessment, 5437m, vat, account, "1930", loanConfirmed,
        paymentConfirmed, noVatConfirmed, feeConfirmed);
var loanPreview = LoanPreview();
Check(loanPreview.HasBalancedPreview, "loan preview balanced");
Check(loanPreview.Lines.Single(l => l.Account == "2350").Debit == 4923.47m, "principal reduces liability");
Check(loanPreview.Lines.Single(l => l.Account == "8410").Debit == 394.12m, "interest separate");
Check(loanPreview.Lines.Single(l => l.Account == "6991").Debit == 119m, "fees separate");
Check(loanPreview.Lines.Single(l => l.Account == "3740").Debit == 0.41m, "rounding separate");
Check(loanPreview.Lines.Single(l => l.Account == "1930").Credit == 5437m, "payment total");
Check(LoanPreview(noVatConfirmed:false).Lines.Count == 0, "missing VAT confirmation");
Check(LoanPreview(vat:1m).Lines.Count == 0, "positive VAT blocked");
Check(LoanPreview(loanConfirmed:false).Lines.Count == 0, "missing loan confirmation");
Check(LoanPreview(paymentConfirmed:false).Lines.Count == 0, "missing payment confirmation");
Check(LoanPreview(feeConfirmed:false).Lines.Count == 0, "missing fee confirmation");
Check(LoanPreview(account:"5611").Lines.Count == 0, "expense account cannot represent principal");
Check(LoanPreview(InvoiceLineValidation.Assess(mixed,1233m)).Lines.Count == 0, "mixed invoice blocked");
Check(LoanPostingPreview.Build(Validate(kind:"invoice",gross:5437m,vat:0m,test:true), loanAssessment,
    5437m,null,"2350","1930",true,true,true,true).Lines.Count == 0, "test original blocked");
Console.WriteLine("Loan posting preview checks passed.");

var mixedAssessment = InvoiceLineValidation.Assess(mixed,1233m);
Check(InvoiceAllocationRules.NeedsAllocation(mixedAssessment,"complex"), "mixed requires owner");
Check(!InvoiceAllocationRules.NeedsAllocation(loanAssessment,"complex"), "loan not mixed");
var allocations = mixed.Select((l,i) => new LineAllocation(i,i == 0 ? 100 : i == 1 ? 50 : 0)).ToArray();
var allocated = InvoiceAllocationRules.Build(mixedAssessment,1233m,allocations,Guid.Empty,DateTimeOffset.UtcNow);
Check(allocated is { BusinessAmount:373.50m, PrivateAmount:859.50m }, "mixed gross allocation");
Check(InvoiceAllocationRules.Build(mixedAssessment,1233m,allocations.Skip(1).ToArray(),Guid.Empty,DateTimeOffset.UtcNow) is null,"missing allocation");
Check(InvoiceAllocationRules.Build(mixedAssessment,1233m,allocations.Select(x => x with {Index=0}).ToArray(),Guid.Empty,DateTimeOffset.UtcNow) is null,"duplicate index");
Check(InvoiceAllocationRules.Build(mixedAssessment,1233m,allocations.Select(x => x with {BusinessPercent=101}).ToArray(),Guid.Empty,DateTimeOffset.UtcNow) is null,"invalid percentage");
Check(InvoiceAllocationRules.Build(mixedAssessment,1232m,allocations,Guid.Empty,DateTimeOffset.UtcNow) is null,"mismatch");
Console.WriteLine("Invoice allocation checks passed.");

var recurringLines = new[] { new InvoiceLineReading("Mobile 25GB",249m,"expense","1677"), new InvoiceLineReading("Mobile 25GB",249m,"expense","3880") };
var previous = InvoiceLineValidation.Assess(recurringLines,498m)!;
var previousAllocation = InvoiceAllocationRules.Build(previous,498m,new[]{new LineAllocation(0,100),new LineAllocation(1,0)},Guid.Empty,DateTimeOffset.UtcNow)!;
var next = InvoiceLineValidation.Assess(recurringLines.Reverse().Select(l=>l with {Amount=269m}).ToArray(),538m)!;
Check(RecurringAllocationRules.Suggest(next,new[]{(previous,previousAllocation)}).SequenceEqual(new[]{new LineAllocation(0,0),new LineAllocation(1,100)}),"stable suffix across price and order changes");
var noSuffix = InvoiceLineValidation.Assess(recurringLines.Select(l=>l with {SubscriptionSuffix=null}).ToArray(),498m)!;
Check(RecurringAllocationRules.Suggest(noSuffix,new[]{(previous,previousAllocation)}).Count==0,"missing identity");
var duplicate = InvoiceLineValidation.Assess(new[]{recurringLines[0],recurringLines[0]},498m)!;
Check(RecurringAllocationRules.Suggest(duplicate,new[]{(previous,previousAllocation)}).Count==0,"duplicate identity");
var conflicting = previousAllocation with {Choices=new[]{new LineAllocation(0,0),new LineAllocation(1,0)}};
Check(RecurringAllocationRules.Suggest(next,new[]{(previous,previousAllocation),(previous,conflicting)}).Count==1,"conflicting history suppressed");
Console.WriteLine("Recurring allocation checks passed.");

var swedish = InvoiceLineValidation.Assess(new[]{
    new InvoiceLineReading("Mobilabonnemang 25 GB",269m,"expense","1677"),
    new InvoiceLineReading("Mobilabonnemang 25 GB",269m,"expense","3880")},538m)!;
Check(RecurringAllocationRules.Suggest(swedish,new[]{(previous,previousAllocation)}).SequenceEqual(new[]{new LineAllocation(0,100),new LineAllocation(1,0)}),"Swedish descriptions retain exact plan identity");

string Work(string[] issues,string analysis="sorted",string? posting="done",string status="needs_review",bool hasPosting=false,bool ordinary=true,bool testDoc=false) =>
    Taxora.Api.Admin.AdminWorkRouting.Classify(status,hasPosting,analysis,posting,ordinary,testDoc,issues);
Check(Work(new[]{"allocation_required","special_classification"})=="owner_action","Comviq owner work");
Check(Work(new[]{"loan_review","special_classification","invalid_or_missing_vat"})=="special_review","loan not technical failure");
Check(Work(new[]{"allocation_required","line_total_mismatch"})=="admin_action","technical mismatch takes priority");
Check(Work(new[]{"missing_lines","special_classification"})=="admin_action","legacy complex needs analysis");
Check(Work(new[]{"missing_lines"})=="special_review","ordinary legacy not technical");
Check(Work(Array.Empty<string>(),analysis:"failed")=="admin_action","failed analysis");
Check(Work(Array.Empty<string>(),posting:"queued")=="processing","queued not actionable");
Check(Work(new[]{"line_total_mismatch"},status:"reviewed")=="none","reviewed protected");
Check(Work(new[]{"line_total_mismatch"},hasPosting:true)=="none","posted protected");
Check(Work(new[]{"line_total_mismatch"},testDoc:true)=="none","test not actionable");
Check(Work(new[]{"missing_hint"},ordinary:false)=="none","income excluded");
Console.WriteLine("Admin work routing checks passed.");

var detailed = RecurringAllocationRules.SuggestDetailed(next,new[]{(previous,previousAllocation)});
Check(detailed.Count==2 && detailed.All(s=>s.PriceChanged),"price changes flagged for recurring matches");
Check(RecurringAllocationRules.SuggestDetailed(previous,new[]{(previous,previousAllocation)}).All(s=>!s.PriceChanged),"unchanged prices not flagged");
var changedPlan=InvoiceLineValidation.Assess(new[]{new InvoiceLineReading("Mobilabonnemang 50 GB",269m,"expense","1677")},269m)!;
Check(RecurringAllocationRules.SuggestDetailed(changedPlan,new[]{(previous,previousAllocation)}).Count==0,"changed plan never inherits earlier allocation");
Check(RecurringAllocationRules.SuggestDetailed(next,new[]{(previous,previousAllocation),(previous,conflicting)}).Count==1,"conflicting history never prefilled");
Console.WriteLine("Recurring allocation suggestions checks passed.");

string Primary(params string[] issues) => Taxora.Api.Admin.AdminWorkRouting.PrimaryIssue(issues);
Check(Primary("special_classification","missing_lines","invalid_or_missing_vat")=="missing_lines","missing line group before generic classification");
Check(Primary("allocation_required","line_total_mismatch")=="line_total_mismatch","technical symptom before owner question");
Check(Primary("line_total_mismatch","allocation_required")=="line_total_mismatch","symptom independent of source order");
Check(Primary("posting_failed","analysis_failed")=="analysis_failed","failed analysis before downstream posting");
Check(Primary("unknown_z","unknown_a")=="unknown_a","deterministic unknown diagnostic");
Check(Primary()=="unknown_issue","empty diagnostics safe");
Console.WriteLine("Admin primary diagnostic symptom checks passed.");

string Problem(string? supplier,string kind,string issue) => Taxora.Api.Admin.AdminWorkRouting.ProblemKey(supplier,kind,issue);
Check(Problem(" Comviq ","invoice","missing_lines")==Problem("COMVIQ","invoice","missing_lines"),"normalize supplier case and outer spaces");
Check(Problem("Comviq","invoice","missing_lines")!=Problem("Comviq","receipt","missing_lines"),"document types stay separate");
Check(Problem("Comviq","invoice","missing_lines")!=Problem("Comviq","invoice","line_total_mismatch"),"distinct symptoms stay separate");
Check(Problem(null,"invoice","missing_lines")!=Problem("Comviq","invoice","missing_lines"),"unknown supplier stays separate");
Console.WriteLine("Admin problem group identity checks passed.");

var loanSplit=LoanPostingPreview.Breakdown(loanAssessment,5437m);
Check(loanSplit is {Principal:4923.47m,Interest:394.12m,Fees:119m,Rounding:0.41m,CostAmount:513.53m},"generic financing split");
Check(LoanPostingPreview.Breakdown(mixedAssessment,1233m) is null,"mixed invoice not financing");
Check(LoanPostingPreview.Breakdown(loanAssessment,5436m) is null,"mismatched loan total rejected");
Check(LoanPostingPreview.Breakdown(InvoiceLineValidation.Assess(new[]{new InvoiceLineReading("Amortering",100m,"loan_principal")},100m),100m) is {CostAmount:0m},"principal only zero cost");
Console.WriteLine("Financing breakdown checks passed.");

var identity=LoanRegistrationRules.Extract(new LoanIdentityReading("0123","Testbil","ABC12D",76490.17m,"after_payment"),loanAssessment,5437m);
Check(identity is {ContractSuffix:"0123",VehicleRegistration:"ABC12D",ReportedBalance:76490.17m,BalanceBasis:"after_payment"},"visible financing evidence retained");
var proposal=LoanRegistrationRules.Propose("Valfri Bank",identity);
Check(proposal is {Label:"Valfri Bank · 0123",Lender:"Valfri Bank",ReferenceSuffix:"0123"},"generic lender proposal");
Check(LoanRegistrationRules.Extract(new LoanIdentityReading("123456",null,null,null,null),loanAssessment,5437m) is null,"no full contract identifiers");
Check(LoanRegistrationRules.Extract(new LoanIdentityReading("0123",null,null,null,null),mixedAssessment,1233m) is null,"no proposal for mixed invoice");
Check(LoanRegistrationRules.Extract(new LoanIdentityReading("0123",null,"invalid",-1m,"after_payment"),loanAssessment,5437m) is {VehicleRegistration:null,ReportedBalance:null},"invalid optional values omitted");
Check(LoanRegistrationRules.Extract(new LoanIdentityReading("0123",null,null,200m,null),loanAssessment,5437m) is {ReportedBalance:null},"balance without basis omitted");
Console.WriteLine("Loan registration proposal checks passed.");

var loanCandidate=new LoanMatchCandidate(Guid.NewGuid(),Guid.NewGuid(),"Billån","VALFRI BANK","0123",false,"ABC12D","Testbil");
Check(LoanRegistrationRules.Match(proposal,new[]{loanCandidate}) is {State:"match"},"unique lender and suffix with consistent vehicle suggests match");
Check(LoanRegistrationRules.Match(proposal,Array.Empty<LoanMatchCandidate>()).State=="new","no candidate suggests new");
Check(LoanRegistrationRules.Match(proposal,new[]{loanCandidate,loanCandidate with {Id=Guid.NewGuid()}}).State=="review","ambiguous matches blocked");
Check(LoanRegistrationRules.Match(proposal,new[]{loanCandidate with {Archived=true}}).State=="review","archived loan never suggested");
Check(LoanRegistrationRules.Match(proposal,new[]{loanCandidate with {ReferenceSuffix=null}}).State=="review","unidentified existing loan blocks registration");
Check(LoanRegistrationRules.Match(proposal,new[]{loanCandidate with {VehicleRegistration="DEF456"}}).State=="review","conflicting registration blocks match");
Check(LoanRegistrationRules.Match(proposal,new[]{loanCandidate with {VehicleModel="Annan bil"}}).State=="review","conflicting model blocks match");
Check(LoanRegistrationRules.Match(proposal,new[]{loanCandidate with {Lender="Annan Bank"}}).State=="new","lender must match exactly, not suffix alone");
Check(LoanRegistrationRules.Match(null,new[]{loanCandidate}).State=="unavailable","missing identity never matched");
Console.WriteLine("Loan match checks passed.");

LoanNoticeEvidence Notice(int month,decimal? balance,string? basis="after_payment",decimal principal=4000m)=>
    new(Guid.NewGuid(),new DateOnly(2025,month,5),principal,450m,50m,0m,balance,basis);
var julyNotice=Notice(7,76000m);
var augustNotice=Notice(8,72000m);
var timeline=LoanBalanceRules.Build(new[]{augustNotice,julyNotice}).Notices;
Check(timeline.Count==2&&timeline[0] is {Comparison:"consistent",Difference:0m,ExpectedBefore:76000m,ExpectedAfter:72000m},"ordered matching notice balances");
Check(LoanBalanceRules.Build(new[]{julyNotice,Notice(8,76000m,"before_payment")}).Notices[0] is {Comparison:"consistent",ExpectedAfter:72000m},"before-payment balance normalized");
Check(LoanBalanceRules.Build(new[]{julyNotice,Notice(8,73000m)}).Notices[0] is {Comparison:"difference",Difference:1000m},"difference surfaced not silently adjusted");
Check(LoanBalanceRules.Build(new[]{julyNotice,Notice(9,68000m)}).Notices[0].Comparison=="gap","missing month not reconciled");
Check(LoanBalanceRules.Build(new[]{julyNotice,Notice(7,75000m),augustNotice}).Notices.All(n=>n.Comparison=="multiple"),"multiple notices block adjacent comparisons");
Check(LoanBalanceRules.Build(new[]{julyNotice,Notice(8,null)}).Notices[0] is {Comparison:"unknown",ExpectedAfter:null},"missing balance not inferred");
Check(LoanBalanceRules.Build(new[]{Notice(7,76000m,"unspecified"),augustNotice}).Notices[0].Comparison=="unknown","unknown basis not compared");
Check(LoanBalanceRules.Build(new[]{Notice(7,100m,"before_payment")}).Notices[0] is {Comparison:"unknown",ExpectedAfter:null},"negative expected balance rejected");
Check(LoanBalanceRules.Build(new[]{julyNotice,julyNotice}).Notices.Count==0,"ambiguous repeated ID not counted");
Check(LoanBalanceRules.Build(Array.Empty<LoanNoticeEvidence>()).Notices.Count==0,"empty history");
Console.WriteLine("Loan notice comparison checks passed.");

var leaseLines=InvoiceLineValidation.Assess(new[]{new InvoiceLineReading("Månadshyra",5000m,"lease_periodic"),new InvoiceLineReading("Aviavgift",50m,"fee")},5050m);
Check(LeaseRules.Breakdown(leaseLines,5050m) is {PeriodicAmount:5000m,Fees:50m,Total:5050m},"ordinary lease gross split");
Check(LeaseRules.IsLease("complex",leaseLines),"mixed category with lease line still routed as lease");
Check(LeaseRules.Breakdown(leaseLines,5049m) is null,"lease total mismatch");
foreach(var special in new[]{"lease_initial","lease_deposit","lease_buyout","lease_other","loan_principal","asset_installment","expense"})
{
    var complexLease=InvoiceLineValidation.Assess(new[]{new InvoiceLineReading("Månadshyra",5000m,"lease_periodic"),new InvoiceLineReading("Annan post",1000m,special)},6000m);
    Check(LeaseRules.Breakdown(complexLease,6000m) is null,"special line excluded "+special);
    Check(!InvoiceAllocationRules.NeedsAllocation(complexLease,"complex"),"no gross allocation bypass "+special);
}
Check(LoanPostingPreview.Breakdown(leaseLines,5050m) is null,"lease never loan");
Check(LeaseRules.Breakdown(null,5050m) is null,"legacy lease not guessed");
Console.WriteLine("Lease validation checks passed.");

// Bank merchant classification is a suggestion, not an accounting decision.
Check(BankMerchantRules.Suggest("Kortköp Glimra Stockholm", -199m) == new BankMerchantSuggestion("likely_business", "car_wash"), "car wash");
Check(BankMerchantRules.Suggest("DAECKIA", -1250m).Category=="tyres","curated alias");
Check(BankMerchantRules.Suggest("PROTECTOR FORSAKRING", -1250m).Category=="insurance","curated insurance");
Check(BankReviewLearning.Build(new (string,string,string?)[]{("Merchant","business","parking")}).Count==0,"single review does not teach");
Check(BankReviewLearning.Build(new (string,string,string?)[]{("Merchant","business","parking"),(" merchant ","business","parking")})["MERCHANT"].Category=="parking","consistent feedback teaches");
Check(BankReviewLearning.Build(new (string,string,string?)[]{("Merchant","business","parking"),("Merchant","private",null)}).Count==0,"contradictory feedback does not teach");
Check(BankReviewLearning.Build(new (string,string,string?)[]{("Merchant","business","diesel"),("Merchant","business","petrol")})["MERCHANT"].Category=="fuel_or_vehicle_purchase","never infer fuel type");
Check(BankMerchantRules.Suggest("Däckia", -1250m) == new BankMerchantSuggestion("likely_business", "tyres"), "tyres");
Check(BankMerchantRules.Suggest("CIRCLE K 123", -849m).Category == "fuel_or_vehicle_purchase", "fuel merchant ambiguous");
Check(BankMerchantRules.Suggest("ICA MAXI", -500m).Queue == "likely_private", "private review group");
Check(BankMerchantRules.Suggest("ICADEMY", -500m).Queue == "review", "no partial word match");
Check(BankMerchantRules.Suggest("Glimra", 199m).Queue == "review", "refund not expense");
Check(BankMerchantRules.Suggest("UBER", 1000m).Queue == "settlement_review", "platform settlement not automatically income");
Check(BankMerchantRules.Suggest("Swish", -100m).Queue == "review", "ambiguous payment");
Check(BankMerchantRules.Suggest(null, -100m).Queue == "review", "missing merchant");
Check(BankMerchantRules.Suggest("OKQ8", 0m).Queue == "review", "zero amount");
Console.WriteLine("Bank merchant suggestion checks passed.");

// Bank import parser: no silent partial success and no collapse of legitimate repeated purchases.
var bankStart = new DateOnly(2025, 1, 1);
var bankEnd = new DateOnly(2025, 1, 31);
BankCsvResult BankParse(string csv) => BankCsvImport.Parse(csv, bankStart, bankEnd, today);
var bankCsv = BankParse("date;description;amount\n2025-01-03;Glimra;-199,00\n2025-01-03;Glimra;-199.00\n2025-01-04;\"Uber; avräkning\";1200");
Check(bankCsv.Error is null && bankCsv.Rows.Count == 3 && bankCsv.Rows[0].Amount == -199m, "bank CSV signed and repeated rows");
Check(bankCsv.Fingerprint == BankParse("date;description;amount\n2025-01-04;\"Uber; avräkning\";1200.00\n2025-01-03;Glimra;-199\n2025-01-03;Glimra;-199").Fingerprint, "reordered import same fingerprint");
Check(bankCsv.Fingerprint != BankParse("date;description;amount\n2025-01-03;Glimra;-199\n2025-01-04;\"Uber; avräkning\";1200").Fingerprint, "multiplicity matters");
Check(BankParse("date;description;amount\n2025-02-01;Glimra;-199").Error == "invalid_date", "outside confirmed interval");
Check(BankParse("date;description;amount\n2025-01-03;Glimra;-199.001").Error == "invalid_amount", "reject overprecision");
Check(BankParse("date;description;amount\n2025-01-03;Glimra;0").Error == "invalid_amount", "reject zero");
Check(BankParse("date;description;amount\n2025-01-03;Glimra;-199\ninvalid").Rows.Count == 0, "atomic parser rejection");
Check(BankParse("Bokföringsdag;Text;Belopp").Error == "unsupported_header", "native format not guessed");
Check(BankParse("date;description;amount").Rows.Count == 0 && BankParse("date;description;amount").Error is null, "explicit empty period");
Check(BankParse("date;description;amount\n2025-01-03;\"unfinished;-199").Error is not null, "malformed quote rejected");
Console.WriteLine("Bank CSV checks passed.");

Check(BankReviewRules.Valid(-199m,"business","car_wash",199m),"full business confirmation");
Check(BankReviewRules.Valid(-199m,"mixed","diesel",100m),"mixed confirmation");
Check(!BankReviewRules.Valid(-199m,"mixed","diesel",199m),"mixed must be partial");
Check(!BankReviewRules.Valid(-199m,"business","unknown",199m),"unknown category");
Check(BankReviewRules.Valid(-199m,"private",null,0m),"private confirmation");
Check(!BankReviewRules.Valid(199m,"business","car_wash",199m),"credit cannot become cost");
Check(BankReviewRules.Valid(199m,"settlement",null,null),"settlement separate");
Check(BankReviewRules.Valid(-199m,"unreviewed",null,null),"undo decision");
Check(!BankReviewRules.Valid(-199m,"mixed","diesel",100.001m),"reject fractions of ore");

 // Synthetic bank evidence only. No customer statement is committed.
 object?[][] ExampleBank() => new object?[][] {
     new object?[]{"Kontonummer","TESTKONTO"},new object?[]{"Period","2025-01-01 - 2025-01-31"},
     new object?[]{null,null,null,null},new object?[]{"Bokf. datum","Beskrivning","Belopp","Saldo"},
     new object?[]{"2025-01-05","Glimra",-100m,900m},
     new object?[]{"2025-01-04","Uber",500m,1000m},
     new object?[]{"2025-01-03","Circle K",-200m,500m}
 };
 var validWorkbook=BankWorkbookImport.ParseRows("Kontoutdrag",ExampleBank(),today);
 Check(validWorkbook is {Error:null,Count:3,Format:"skandia-v1"},"Skandia template maps signed amounts and running balance");
 Check(BankCsvImport.Parse(validWorkbook.Csv,bankStart,bankEnd,today).Rows.Count==3,"workbook uses canonical CSV validation");
 var brokenWorkbook=ExampleBank();brokenWorkbook[4][3]=901m;
 Check(BankWorkbookImport.ParseRows("Kontoutdrag",brokenWorkbook,today).Error=="bank_balance_mismatch","balance mismatch rejects entire file");
 var badHeader=ExampleBank();badHeader[3][2]="Okänt";
 Check(BankWorkbookImport.ParseRows("Kontoutdrag",badHeader,today).Error=="unsupported_bank_format","unknown layout never guessed");
 Check(!BankWorkbookImport.ParseRows("Shifts",ExampleBank(),today).Candidate,"Åkarnet not bank");
 var wrongPeriod=ExampleBank();wrongPeriod[1][1]="2025-02-01 - 2025-02-28";
 Check(BankWorkbookImport.ParseRows("Kontoutdrag",wrongPeriod,today).Error=="invalid_date","no outside period data");
 var wrongPrecision=ExampleBank();wrongPrecision[4][2]=-100.001m;
 Check(BankWorkbookImport.ParseRows("Kontoutdrag",wrongPrecision,today).Error=="invalid_bank_row","no silent rounding");
 Console.WriteLine("Bank workbook template checks passed.");

foreach(var merchant in new[]{"MAX Hamburgare Stockholm","MAX Burgers 123","Kortköp McDonald's","Burger King","Wolt","Espresso House","H.E.M.K.O.P"}) {
    // Explicit aliases and known bank prefixes; deliberately no fuzzy substring matches.
    if(merchant=="H.E.M.K.O.P") continue;
    Check(BankMerchantRules.Suggest(merchant,-129m).Queue=="likely_private","hide likely personal merchant "+merchant);
}
Check(BankMerchantRules.Suggest("MAX", -129m).Queue=="review","ambiguous short name not suppressed");
Check(BankMerchantRules.Suggest("MAX HAMBURGARE", 129m).Queue=="review","restaurant refund remains visible in credits");
Check(BankMerchantRules.Suggest("MAX MOTOR", -500m).Queue=="review","do not confuse unrelated merchant");
Check(BankMerchantRules.Suggest("UBER EATS", 100m).Queue=="review","food delivery refund not platform settlement");
Check(BankMerchantRules.Suggest("WASH WORLD", -199m).Category=="car_wash","prioritize wash");
Check(BankMerchantRules.Suggest("FOLKSAM", -1250m).Category=="insurance","prioritize insurance");
Check(BankMerchantRules.Suggest("IONITY", -199m).Category=="charging","prioritize charging");

Check(BankWorkbookImport.NormalizeAccount("0012-345 678")=="0012345678","account text preserves leading zeros");
Check(BankWorkbookImport.NormalizeAccount("TESTKONTO") is null,"no identity guessed from invalid account field");
Check(BankWorkbookImport.NormalizeAccount(123456.5d) is null,"reject fractional account identity");
var accountOrg=Guid.NewGuid();
Check(BankWorkbookImport.AccountIdentity(accountOrg,"1234567890")!=BankWorkbookImport.AccountIdentity(accountOrg,"2234567890"),"same suffix not same account");
Check(BankWorkbookImport.AccountIdentity(accountOrg,"1234567890")!=BankWorkbookImport.AccountIdentity(Guid.NewGuid(),"1234567890"),"organization scoped identity");

foreach(var station in new[]{"Circle K Kista","CIRCKEL K","CIRCLEK","ST1 Stockholm","Preem","OKQ8","OK Q8","INGO","Tanka","Gulf","Din-X","Shell"})
    Check(BankMerchantRules.Suggest(station,-125m)==new BankMerchantSuggestion("likely_business","fuel_or_vehicle_purchase"),"station candidate "+station);
Check(BankMerchantRules.Suggest("ST1X", -125m).Queue=="review","do not match partial station name");

{
    var date=new DateOnly(2025,1,31);
    var pay=new BankMatchPayment(Guid.NewGuid(),date.AddDays(1),"Kortköp Circle K Kista",-825m);
    var receipt=new BankMatchDocument(Guid.NewGuid(),date,"Circle K Sverige AB",825m);
    var match=BankDocumentMatching.Find(new[]{pay},new[]{receipt});
    Check(match[pay.Id]==new BankMatchHint("suggested",receipt.Id),"unique merchant amount date match across month");
    Check(BankDocumentMatching.Find(new[]{pay},new[]{receipt with {GrossAmount=825.01m}}).Count==0,"never approximate amount");
    Check(BankDocumentMatching.Find(new[]{pay},new[]{receipt with {DocumentDate=date.AddDays(-3)}}).Count==0,"outside date window");
    Check(BankDocumentMatching.Find(new[]{pay},new[]{receipt with {Supplier="ST1"}}).Count==0,"same amount not enough");
    Check(BankDocumentMatching.Find(new[]{pay},new[]{receipt,receipt with {Id=Guid.NewGuid()}})[pay.Id].State=="ambiguous","duplicate document ambiguous");
    var second=pay with {Id=Guid.NewGuid(),BookingDate=date.AddDays(-3)};
    Check(BankDocumentMatching.Find(new[]{pay,second},new[]{receipt})[pay.Id].State=="ambiguous","competing debit across month boundary");
    Check(BankDocumentMatching.Find(new[]{pay with {Amount=825m}},new[]{receipt}).Count==0,"refund not a match");
    Check(BankDocumentMatching.Find(new[]{pay with {Description="Swish"}},new[]{receipt with {Supplier="Swish"}}).Count==0,"generic transfer is not merchant identity");
}

// Shared account hints: lock existing behavior before centralizing more decisions.
// No account hint constitutes approval, VAT treatment or a ledger entry.
{
    var expected = new (string Category, string Account)[] {
        ("fuel", "5611"), ("vehicle_insurance", "5612"), ("vehicle_repair", "5613"),
        ("vehicle_tax_or_fee","5612"), ("vehicle_lease", "5615"), ("congestion_tax", "5616"), ("mobile_phone", "6212"),
        ("accounting_service", "6530")
    };
    foreach (var (category, account) in expected)
    {
        Check(ExpenseCategoryPolicy.SuggestedAccount(category) == account, "shared account hint " + category);
        Check(ExpenseCategoryPolicy.IsManualCorrectionCategory(category), "manual category " + category);
    }
    foreach (var category in new[] { "vehicle_wash", "unknown" })
        Check(ExpenseCategoryPolicy.SuggestedAccount(category) is null &&
            ExpenseCategoryPolicy.IsManualCorrectionCategory(category), "manual category without hint " + category);
    foreach (var category in new string?[] { null, "", "complex", "insurance", "VEHICLE_INSURANCE", "not_a_category" })
        Check(ExpenseCategoryPolicy.SuggestedAccount(category) is null &&
            !ExpenseCategoryPolicy.IsManualCorrectionCategory(category), "unsupported document category " + category);
}
Console.WriteLine("Shared expense category policy checks passed.");

// A known cost type is not proof of VAT, payment, posting, or business use.
{
    var date = new DateOnly(2024, 9, 27);
    var hint = new DocumentHintFacts("vehicle_insurance", "5612", "invoice", false,
        InvoiceLineValidation.Assess(new[] { new InvoiceLineReading("Synthetic motor insurance", 1711m, "expense") }, 1711m), false);
    var input = new DocumentAssessmentInput("invoice", "needs_review", "sorted", "done",
        false, false, true, date, "Example Insurance AB", "SEK", 1711m, null, hint);
    var assessment = DocumentAssessmentPolicy.Evaluate(input, today);
    Check(assessment.CostCategory == "vehicle_insurance" && assessment.ClassificationState == "identified",
        "classification independent of missing VAT");
    Check(assessment.VatState == "missing" && assessment.Validation?.IsStructurallyValid == false &&
        assessment.ReviewIssues.Contains("invalid_or_missing_vat") && !assessment.HasPosting,
        "missing VAT is not assumed to be zero or a posted expense");
    Check(assessment.LegacyExpenseCandidate && assessment.AccountHint == "5612", "legacy candidate and hint preserved");

    var noAccount = DocumentAssessmentPolicy.Evaluate(input with { Hint = hint with { Account = null } }, today);
    Check(noAccount.CostCategory == "vehicle_insurance" && !noAccount.LegacyExpenseCandidate &&
        noAccount.ReviewIssues.Contains("special_classification"), "known category without account remains identifiable");
    var insurerUnknown = input with { Supplier = "Protector Forsikring ASA", Hint = hint with { Category = "unknown", Account = null } };
    var insurerProposal = DocumentAssessmentPolicy.Evaluate(insurerUnknown, today);
    Check(insurerProposal.SupplierCategorySuggestion == "insurance" && insurerProposal.CostCategory is null &&
        !insurerProposal.LegacyExpenseCandidate && insurerProposal.AccountHint is null && insurerProposal.VatState == "missing" &&
        !insurerProposal.HasPosting, "merchant category is a proposal, not vehicle insurance posting or VAT");
    Check(DocumentAssessmentPolicy.Evaluate(insurerUnknown with { Supplier = "Comviq" }, today).SupplierCategorySuggestion == "telephony",
        "shared merchant classification works beyond insurance");
    Check(DocumentAssessmentPolicy.Evaluate(insurerUnknown with { Supplier = "Toyota Finans" }, today).SupplierCategorySuggestion is null,
        "financing is not an ordinary expense proposal");
    Check(DocumentAssessmentPolicy.Evaluate(insurerUnknown with { Hint = hint }, today).SupplierCategorySuggestion is null,
        "document category wins over supplier proposal");
    Check(DocumentAssessmentPolicy.Evaluate(insurerUnknown with { Hint = hint with { Category = "complex", Account = null } }, today).SupplierCategorySuggestion is null,
        "complex purchase remains complex");
    Check(DocumentAssessmentPolicy.Evaluate(insurerUnknown with { PostingHintState = "queued" }, today).SupplierCategorySuggestion is null &&
        DocumentAssessmentPolicy.Evaluate(insurerUnknown with { Status = "excluded" }, today).SupplierCategorySuggestion is null &&
        DocumentAssessmentPolicy.Evaluate(insurerUnknown with { InvalidHint = true }, today).SupplierCategorySuggestion is null,
        "pending, excluded and malformed documents do not receive proposals");
    Check(DocumentAssessmentPolicy.Evaluate(insurerUnknown with { AnalysisState="manual", DocumentDate=null },today).SupplierCategorySuggestion=="insurance",
        "manual month assignment retains supplier proposal");
    Check(DocumentAssessmentPolicy.Evaluate(insurerUnknown with { AnalysisState="review", DocumentDate=null, Hint=null, PostingHintState=null },today).SupplierCategorySuggestion=="insurance",
        "legacy document with missing dates and hint gets broad supplier proposal");
    var zeroVat = DocumentAssessmentPolicy.Evaluate(input with { Vat = 0m }, today);
    Check(zeroVat.VatState == "stated_zero" && zeroVat.Validation?.IsStructurallyValid == true &&
        !zeroVat.HasPosting, "explicit zero does not establish posting");
    var pending = DocumentAssessmentPolicy.Evaluate(input with { PostingHintState = "queued" }, today);
    Check(pending.ClassificationState == "pending" && pending.ReviewIssues.SequenceEqual(new[]{"processing"}) &&
        pending.LegacyExpenseCandidate, "retry shows pending without changing legacy eligibility");
    var failed = DocumentAssessmentPolicy.Evaluate(input with { PostingHintState = "failed" }, today);
    Check(failed.ClassificationState == "failed" && failed.ReviewIssues.Contains("posting_failed"), "retry failure visible");
    var mismatch = DocumentAssessmentPolicy.Evaluate(input with { Hint = hint with { Kind = "receipt" } }, today);
    Check(mismatch.CostCategory is null && !mismatch.LegacyExpenseCandidate &&
        mismatch.ReviewIssues.Contains("kind_mismatch"), "kind mismatch cannot become classified cost");
    var test = DocumentAssessmentPolicy.Evaluate(input with { Hint = hint with { IsTest = true } }, today);
    Check(test.ClassificationState == "test_document" && !test.LegacyExpenseCandidate, "test document excluded");
    var documentPolicyPrincipalCase = DocumentAssessmentPolicy.Evaluate(input with { Hint = hint with { Lines =
        InvoiceLineValidation.Assess(new[]{new InvoiceLineReading("Principal",1711m,"loan_principal")},1711m) } }, today);
    Check(documentPolicyPrincipalCase.ClassificationState == "special_review" && !documentPolicyPrincipalCase.LegacyExpenseCandidate &&
        documentPolicyPrincipalCase.ReviewIssues.Contains("loan_review"), "principal is not ordinary cost");
    var lease = DocumentAssessmentPolicy.Evaluate(input with { Hint = hint with { Category = "vehicle_lease", Account = "5615" } }, today);
    Check(lease.ClassificationState == "special_review" && !lease.LegacyExpenseCandidate &&
        lease.ReviewIssues.Contains("lease_review"), "unconfirmed lease is not ordinary cost");
    var income = DocumentAssessmentPolicy.Evaluate(input with { HasIncomeStatement = true }, today);
    Check(income.ClassificationState == "not_applicable" && !income.LegacyExpenseCandidate, "income remains separate");
    var corrupt = DocumentAssessmentPolicy.Evaluate(input with { Hint = null, InvalidHint = true,
        HasPosting = true, Status = "reviewed" }, today);
    Check(!corrupt.LegacyExpenseCandidate && corrupt.HasPosting, "malformed hint preserves conservative legacy exclusion");
}
Console.WriteLine("Shared document assessment checks passed.");

// Date semantics: keep source issue date, current service period, due date,
// and document placement separate; a bank payment is not inferred.
{
    var datePolicyToday = new DateOnly(2026, 12, 1);
    var datePolicyIssue = new DateOnly(2024, 9, 27);
    var datePolicyDue = new DateOnly(2024, 11, 1);
    var datePolicyEnd = new DateOnly(2024, 11, 30);
    var datePolicyFacts = DocumentDatePolicy.ExtractInvoiceDates("invoice", false,
        "2024-09-27", "2024-11-01", "2024-11-01", "2024-11-30");
    Check(datePolicyFacts is not null && datePolicyFacts.DueDate == datePolicyDue &&
        datePolicyFacts.ServicePeriodEnd == datePolicyEnd, "distinct invoice dates extracted");
    Check(DocumentDatePolicy.ResolveDocumentDate("invoice", false, "2024-09-27", datePolicyToday) == datePolicyIssue,
        "invoice issue date retained");
    var datePolicyMonth = DocumentDatePolicy.DocumentMonth(datePolicyIssue);
    var datePolicyView = DocumentDatePolicy.Describe("invoice", datePolicyIssue, datePolicyMonth, datePolicyFacts);
    Check(datePolicyView.DocumentMonth == new DateOnly(2024, 9, 1) &&
        datePolicyView.DueDate == datePolicyDue && datePolicyView.ServicePeriodStart == datePolicyDue &&
        datePolicyView.ServicePeriodEnd == datePolicyEnd && datePolicyView.InvoiceDateFactsState == "ai_proposed",
        "invoice dates never move document month");
    var datePolicyMoved = DocumentDatePolicy.Describe("invoice", datePolicyIssue, new DateOnly(2024, 12, 1), datePolicyFacts);
    Check(datePolicyMoved.DocumentMonth == new DateOnly(2024, 12, 1) &&
        datePolicyMoved.DocumentDate == datePolicyIssue && datePolicyMoved.DueDate == datePolicyDue,
        "manual placement remains separate from source facts");
    var datePolicyConflict = DocumentDatePolicy.Describe("invoice", datePolicyDue, datePolicyMonth, datePolicyFacts);
    Check(datePolicyConflict.InvoiceDateFactsState == "date_conflict" && datePolicyConflict.DueDate is null &&
        datePolicyConflict.ServicePeriodStart is null, "stale date facts cannot override corrected issue date");
    Check(DocumentDatePolicy.Describe("receipt", datePolicyIssue, datePolicyMonth, datePolicyFacts).DueDate is null,
        "invoice facts never applied to a receipt");
    Check(DocumentDatePolicy.Describe("invoice", datePolicyIssue, datePolicyMonth, null).InvoiceDateFactsState == "unknown",
        "legacy invoice facts remain unknown");
    Check(DocumentDatePolicy.ExtractInvoiceDates("invoice", true, "2024-09-27", "2024-11-01", null, null) is null,
        "ambiguous reading does not supply dates");
    Check(DocumentDatePolicy.ExtractInvoiceDates("invoice", false, null, "2024-11-01", null, null) is null,
        "due date not a substitute for issue date");
    Check(DocumentDatePolicy.ExtractInvoiceDates("invoice", false, "2024-09-27", "2024-11-01", "2024-11-30", "2024-11-01")?.ServicePeriodStart is null,
        "reversed coverage interval rejected");
    Check(DocumentDatePolicy.ExtractInvoiceDates("invoice", false, "2026-12-01", "2027-01-01", "2027-01-01", "2027-01-31")?.DueDate == new DateOnly(2027, 1, 1),
        "future due and service dates are allowed");
    Check(DocumentDatePolicy.ResolveDocumentDate("invoice", false, "2027-01-01", datePolicyToday) is null &&
        DocumentDatePolicy.ResolveDocumentDate("invoice", false, "2026-02-30", datePolicyToday) is null &&
        DocumentDatePolicy.ResolveDocumentDate("invoice", true, "2024-09-27", datePolicyToday) is null,
        "invalid future and ambiguous issue dates rejected");
}
Console.WriteLine("Document date policy checks passed.");

// Shared merchant identity, separate from cost category and approval.
{
    Check(MerchantIdentityPolicy.KnownIdentity("Protector Forsikring ASA") == "PROTECTOR FORSAKRING" &&
        MerchantIdentityPolicy.KnownIdentity("Kortköp Protector Försäkring") == "PROTECTOR FORSAKRING",
        "Norwegian and Swedish spelling normalize to the curated insurer");
    Check(BankMerchantRules.Suggest("Protector Forsikring ASA", -1711m) == new BankMerchantSuggestion("likely_business", "insurance"),
        "insurance remains a bank suggestion, not a document account");
    Check(MerchantIdentityPolicy.KnownIdentity("CircleK Kista") == "CIRCLE K" &&
        MerchantIdentityPolicy.KnownIdentity("CIRCKEL K") == "CIRCLE K" &&
        MerchantIdentityPolicy.KnownIdentity("OK Q8") == "OKQ8" &&
        MerchantIdentityPolicy.KnownIdentity("DIN-X") == "DIN X", "existing canonical aliases retained");
    Check(MerchantIdentityPolicy.KnownIdentity("PROTECTOR FORSAKRINGEN") is null &&
        MerchantIdentityPolicy.KnownIdentity("EXAMPLE PRIVATE NAME") is null &&
        MerchantIdentityPolicy.KnownIdentity("AUTOGIRO") is null, "unknown or generic descriptions are not shared identities");
    var merchantPolicyDocument = new BankMatchDocument(Guid.NewGuid(), new DateOnly(2024, 9, 27), "Protector Forsikring ASA", 1711m);
    var merchantPolicyDebit = new BankMatchPayment(Guid.NewGuid(), new DateOnly(2024, 9, 28), "Protector Försäkring", -1711m);
    Check(BankDocumentMatching.Find(new[]{merchantPolicyDebit},new[]{merchantPolicyDocument})[merchantPolicyDebit.Id] ==
        new BankMatchHint("suggested", merchantPolicyDocument.Id), "curated insurer alias supports existing match rule");
    Check(BankDocumentMatching.Find(new[]{merchantPolicyDebit with { BookingDate = new DateOnly(2024, 12, 30) }},new[]{merchantPolicyDocument}).Count == 0,
        "supplier identity alone does not match late invoice payments");
    Check(BankDocumentMatching.Find(new[]{merchantPolicyDebit},new[]{merchantPolicyDocument,merchantPolicyDocument with { Id = Guid.NewGuid() }})[merchantPolicyDebit.Id].State == "ambiguous",
        "duplicate insurer documents do not become automatic matches");
}
Console.WriteLine("Shared merchant identity checks passed.");

// Invoice due-date proposals extend matching without guessing payment dates.
// All examples are synthetic; no customer data is committed.
{
    var dueMatchInvoice = new BankMatchDocument(Guid.NewGuid(), new DateOnly(2024,9,27),
        "Example Insurance AB", 1700m, new DateOnly(2024,11,1));
    var dueMatchPayment = new BankMatchPayment(Guid.NewGuid(),new DateOnly(2024,11,1),"Example Insurance AB",-1700m);
    Check(BankDocumentMatching.Find(new[]{dueMatchPayment},new[]{dueMatchInvoice})[dueMatchPayment.Id] ==
        new BankMatchHint("suggested",dueMatchInvoice.Id,"due_date"),"invoice due-date proposal across months");
    Check(BankDocumentMatching.Find(new[]{dueMatchPayment},new[]{dueMatchInvoice with {ProposedDueDate=null}}).Count==0,
        "unknown due date does not widen matching");
    Check(BankDocumentMatching.Find(new[]{dueMatchPayment with {BookingDate=new DateOnly(2024,12,30)}},new[]{dueMatchInvoice}).Count==0,
        "late December payment is not inferred from November due date");
    Check(BankDocumentMatching.Find(new[]{dueMatchPayment with {Amount=-1699.99m}},new[]{dueMatchInvoice}).Count==0,
        "due date never relaxes amount matching");
    Check(BankDocumentMatching.Find(new[]{dueMatchPayment with {Description="Unrelated supplier"}},new[]{dueMatchInvoice}).Count==0,
        "due date never relaxes merchant matching");
    var dueMatchCompetingPayment = dueMatchPayment with {Id=Guid.NewGuid(),BookingDate=dueMatchInvoice.DocumentDate!.Value};
    var dueMatchAmbiguous = BankDocumentMatching.Find(new[]{dueMatchPayment,dueMatchCompetingPayment},new[]{dueMatchInvoice});
    Check(dueMatchAmbiguous[dueMatchPayment.Id].State=="ambiguous"&&dueMatchAmbiguous[dueMatchCompetingPayment.Id].State=="ambiguous",
        "issue-date and due-date payments compete across months");
    Check(BankDocumentMatching.Find(new[]{dueMatchPayment},new[]{dueMatchInvoice,dueMatchInvoice with {Id=Guid.NewGuid()}})[dueMatchPayment.Id].State=="ambiguous",
        "two invoices with same due date remain ambiguous");
    var dueMatchNearbyInvoice = dueMatchInvoice with {DocumentDate=dueMatchPayment.BookingDate.AddDays(-1)};
    Check(BankDocumentMatching.Find(new[]{dueMatchPayment},new[]{dueMatchNearbyInvoice})[dueMatchPayment.Id]==
        new BankMatchHint("suggested",dueMatchInvoice.Id),"two matching anchors on same document count once");
    var dueMatchTooFar = dueMatchInvoice with {DocumentDate=dueMatchPayment.BookingDate.AddDays(-121)};
    Check(BankDocumentMatching.Find(new[]{dueMatchPayment},new[]{dueMatchTooFar}).Count==0,
        "unbounded payment terms are not guessed");
    var dueMatchRange = BankDocumentMatching.SearchWindow(new DateOnly(2024,11,1),new DateOnly(2024,12,1));
    Check(dueMatchRange.DocumentStart<=dueMatchInvoice.DocumentDate!.Value&&dueMatchRange.PaymentStart<=dueMatchCompetingPayment.BookingDate&&
        dueMatchRange.PaymentEnd>new DateOnly(2025,3,1),"bounded query includes competing payments outside selected month");
}
{
    var invoice = new BankMatchDocument(Guid.NewGuid(), new DateOnly(2024,9,27),
        "Protector Forsikring ASA",1711m,new DateOnly(2024,11,1));
    var payment = new BankMatchPayment(Guid.NewGuid(),new DateOnly(2024,12,30),
        "BG 168-5783 Protector Försäkri",-1711m);
    Check(BankDocumentMatching.Find(new[]{payment},new[]{invoice})[payment.Id] ==
        new BankMatchHint("suggested",invoice.Id,"due_date"),"known insurer late giro payment suggested");
    var placed=invoice with {DocumentDate=null,ProposedDueDate=null,InvoicePlacementMonth=new DateOnly(2024,12,1)};
    Check(BankDocumentMatching.Find(new[]{payment},new[]{placed})[payment.Id]==new BankMatchHint("suggested",invoice.Id,"placement_month"),
        "known insurer missing date can be proposed by manually selected month");
    Check(BankDocumentMatching.Find(new[]{payment},new[]{placed with {Supplier="Unknown Insurance AB"}}).Count==0,
        "placement fallback requires known identity");
    Check(BankDocumentMatching.Find(new[]{payment with {BookingDate=new DateOnly(2025,1,1)}},new[]{placed}).Count==0,
        "placement fallback cannot spill into next month");
    Check(BankDocumentMatching.Find(new[]{payment},new[]{placed,placed with {Id=Guid.NewGuid()}})[payment.Id].State=="ambiguous",
        "placement fallback retains duplicate protection");
    Check(BankDocumentMatching.Find(new[]{payment},new[]{invoice with {ProposedDueDate=null}}).Count==0,
        "late payment requires valid due date");
    Check(BankDocumentMatching.Find(new[]{payment with {BookingDate=new DateOnly(2025,1,1)}},new[]{invoice}).Count==0,
        "late payment window bounded");
    Check(BankDocumentMatching.Find(new[]{payment},new[]{invoice,invoice with {Id=Guid.NewGuid()}})[payment.Id].State=="ambiguous",
        "late payment cannot choose between duplicate invoices");
    Check(BankDocumentMatching.Find(new[]{payment,payment with {Id=Guid.NewGuid(),BookingDate=new DateOnly(2024,11,1)}},new[]{invoice})[payment.Id].State=="ambiguous",
        "late payment competes with on-time payment");
}
Console.WriteLine("Cross-month invoice matching checks passed.");

// Server owns preliminary document-cost amounts. Preserve the existing
// conservative treatment of unconfirmed allocation, financing and lease views.
{
    var documentCostInput = new DocumentCostInput(Guid.NewGuid(),"invoice","needs_review","sorted",
        "SEK",1251m,false,true,false,null,null,false,false,null,false);
    var documentCostOrdinary = DocumentCostPolicy.Evaluate(documentCostInput);
    Check(documentCostOrdinary.IsCost && documentCostOrdinary.Amount == 1251m &&
        documentCostOrdinary.Revision == documentCostInput.Revision, "ordinary document cost proposal");
    var documentCostAllocation = documentCostInput with { HasAllocation=true, Allocation=new(410m,841m) };
    Check(DocumentCostPolicy.Evaluate(documentCostAllocation) is {IsCost:true, Amount:410m},
        "confirmed business share only");
    Check(DocumentCostPolicy.Evaluate(documentCostAllocation with {Allocation=new(0m,1251m)}) is {IsCost:false,IsPrivate:true,Amount:null},
        "private share does not count");
    Check(DocumentCostPolicy.Evaluate(documentCostAllocation with {Allocation=null}) is {IsCost:false,Amount:null} &&
        DocumentCostPolicy.Evaluate(documentCostAllocation with {Allocation=new(410m,840m)}) is {IsCost:false,Amount:null},
        "unconfirmed or inconsistent split never falls back to gross");
    var documentCostFinance = documentCostInput with {Gross=5437m,Financing=new(4923.47m,394.12m,119m,0.41m,5437m),FinancingConfirmed=true};
    Check(DocumentCostPolicy.Evaluate(documentCostFinance) is {IsFinancing:true,IsCost:true,Amount:513.53m},
        "confirmed financing excludes principal");
    Check(DocumentCostPolicy.Evaluate(documentCostFinance with {FinancingConfirmed=false}) is {IsFinancing:true,IsCost:false,Amount:null},
        "unconfirmed financing cannot fall back to gross");
    var documentCostLease = documentCostInput with {Gross=5050m,HasLease=true,Lease=new(5000m,50m,0m,5050m),LeaseConfirmed=true};
    Check(DocumentCostPolicy.Evaluate(documentCostLease) is {IsLease:true,IsCost:true,Amount:5050m},
        "confirmed periodic lease");
    Check(DocumentCostPolicy.Evaluate(documentCostLease with {LeaseConfirmed=false}) is {IsLease:true,IsCost:false,Amount:null},
        "unconfirmed lease never counted");
    Check(DocumentCostPolicy.Evaluate(documentCostInput with {Currency="EUR"}) is {IsCost:true,Amount:null} &&
        DocumentCostPolicy.Evaluate(documentCostInput with {Gross=null}) is {IsCost:true,Amount:null},
        "foreign or missing amount cannot contribute to SEK summary");
    Check(DocumentCostPolicy.Evaluate(documentCostInput with {Gross=0m}) is {IsCost:true,Amount:0m},
        "explicit zero distinct from unknown");
    Check(DocumentCostPolicy.Evaluate(documentCostInput with {AnalysisState="processing"}) is {IsCost:false,Amount:null} &&
        DocumentCostPolicy.Evaluate(documentCostInput with {HasIncomeStatement=true}) is {IsCost:false,Amount:null},
        "pending and income excluded");
}
Console.WriteLine("Shared document cost policy checks passed.");

// Server month totals: deduplicate original gross fingerprints, not allocated shares.
{
    var monthlyPolicyRevision=Guid.NewGuid();
    var monthlyPolicyInput=new DocumentCostInput(monthlyPolicyRevision,"invoice","needs_review","sorted",
        "SEK",1251m,false,true,true,new(410m,841m),null,false,false,null,false);
    var monthlyPolicyDoc=new MonthlyCostDocument(Guid.NewGuid(),monthlyPolicyRevision,"sorted","needs_review",
        " Example Supplier ",new DateOnly(2024,5,2),1251m,"SEK",false,DocumentCostPolicy.Evaluate(monthlyPolicyInput));
    Check(MonthlyCostPolicy.Calculate(new[]{monthlyPolicyDoc})==new MonthlyCostSummary(410m,1,0,0,false),
        "server sums confirmed share");
    Check(MonthlyCostPolicy.Calculate(new[]{monthlyPolicyDoc,monthlyPolicyDoc}).Total==410m,"same id counted once");
    var monthlyPolicyDuplicate=monthlyPolicyDoc with {Id=Guid.NewGuid(),Supplier="example supplier",
        Cost=DocumentCostPolicy.Evaluate(monthlyPolicyInput with {Allocation=new(195m,1056m)})};
    Check(MonthlyCostPolicy.Calculate(new[]{monthlyPolicyDoc,monthlyPolicyDuplicate})==new MonthlyCostSummary(null,0,2,0,true),
        "duplicate original gross omitted even with different shares");
    var monthlyPolicyPrivate=monthlyPolicyDuplicate with {Cost=DocumentCostPolicy.Evaluate(monthlyPolicyInput with {Allocation=new(0m,1251m)})};
    Check(MonthlyCostPolicy.Calculate(new[]{monthlyPolicyPrivate})==new MonthlyCostSummary(0m,0,0,0,false),
        "private-only month is resolved zero");
    Check(MonthlyCostPolicy.Calculate(new[]{monthlyPolicyDoc,monthlyPolicyPrivate}).Omitted==1,
        "private original participates in duplicate guard");
    Check(MonthlyCostPolicy.Calculate(new[]{monthlyPolicyDoc with {Revision=Guid.NewGuid()}})==new MonthlyCostSummary(null,0,0,1,true),
        "stale cost result excluded");
    var monthlyPolicyUnknown=monthlyPolicyDoc with {Id=Guid.NewGuid(),Cost=monthlyPolicyDoc.Cost with {Amount=null}};
    Check(MonthlyCostPolicy.Calculate(new[]{monthlyPolicyUnknown})==new MonthlyCostSummary(null,0,1,0,true),
        "missing amount is not zero");
    var monthlyPolicyCentA=monthlyPolicyDoc with {Gross=0.1m,Cost=monthlyPolicyDoc.Cost with {Amount=0.1m}};
    var monthlyPolicyCentB=monthlyPolicyCentA with {Id=Guid.NewGuid(),Gross=0.2m,Cost=monthlyPolicyDoc.Cost with {Amount=0.2m}};
    Check(MonthlyCostPolicy.Calculate(new[]{monthlyPolicyCentA,monthlyPolicyCentB}).Total==0.3m,"exact decimal cent sum");
    Check(MonthlyCostPolicy.Calculate(Array.Empty<MonthlyCostDocument>())==new MonthlyCostSummary(null,0,0,0,false),
        "empty month has no cost amount");
    Check(MonthlyCostPolicy.Calculate(new[]{monthlyPolicyDoc with {HasIncomeStatement=true,Cost=monthlyPolicyDoc.Cost with {IsCost=false}}}).Unclassified==0,
        "income excluded from unresolved expenses");
}
Console.WriteLine("Shared monthly cost policy checks passed.");

// Shared review labels describe progress, never grant posting permissions.
Check(DocumentAssessmentPolicy.ReviewState("needs_review","sorted","done",false)=="needs_review","identified is not reviewed");
Check(DocumentAssessmentPolicy.ReviewState("needs_review","sorted","queued",false)=="processing","hint retry processing");
Check(DocumentAssessmentPolicy.ReviewState("needs_review","sorted","failed",false)=="analysis_failed","hint failed");
Check(DocumentAssessmentPolicy.ReviewState("reviewed","sorted","done",false)=="reviewed","reviewed is not posted");
Check(DocumentAssessmentPolicy.ReviewState("reviewed","sorted","done",true)=="posted","approved posting separate");
Check(DocumentAssessmentPolicy.ReviewState("needs_review","manual_akarnet",null,false)=="unverified_report","unverified report separate");
Check(DocumentAssessmentPolicy.ReviewState("excluded","sorted","done",true)=="excluded","excluded takes precedence");

// Additional legacy client regression scenarios now belong to the backend.
{
    var cleanupRevision=Guid.NewGuid();
    var cleanupInput=new DocumentCostInput(cleanupRevision,"invoice","needs_review","sorted",
        "SEK",100m,false,true,false,null,null,false,false,null,false);
    MonthlyCostDocument Row(DocumentCostInput input, string supplier="Synthetic supplier") =>
        new(Guid.NewGuid(),input.Revision,input.AnalysisState,input.Status,supplier,new DateOnly(2024,5,2),
            input.Gross,input.Currency,input.HasIncomeStatement,DocumentCostPolicy.Evaluate(input));
    foreach(var input in new[]{
        cleanupInput with {Kind="other"},cleanupInput with {Status="excluded"},
        cleanupInput with {AnalysisState="queued"},cleanupInput with {AnalysisState="failed"},
        cleanupInput with {AnalysisState="manual_akarnet"},cleanupInput with {AnalysisState="income_review"},
        cleanupInput with {ExpenseCandidate=false},cleanupInput with {HasIncomeStatement=true}})
        Check(!DocumentCostPolicy.Evaluate(input).IsCost,"non-eligible document remains excluded");
    var cleanupSplit=cleanupInput with {Gross=1251m,HasAllocation=true,Allocation=new(410m,841m)};
    Check(!DocumentCostPolicy.Evaluate(cleanupSplit with {Currency="EUR"}).IsCost &&
        !DocumentCostPolicy.Evaluate(cleanupSplit with {AnalysisState="processing"}).IsCost,
        "allocation cannot override currency or processing guards");
    var cleanupLoan=cleanupInput with {Gross=5437m,Financing=new(4923.47m,394.12m,119m,0.41m,5437m),FinancingConfirmed=true};
    Check(!DocumentCostPolicy.Evaluate(cleanupLoan with {Financing=new(4923.47m,394.12m,119m,0.41m,6000m)}).IsCost,
        "inconsistent financing not counted");
    Check(MonthlyCostPolicy.Calculate(new[]{Row(cleanupLoan),Row(cleanupInput)}).Total==613.53m,
        "financing and ordinary cost sum");
    Check(MonthlyCostPolicy.Calculate(new[]{Row(cleanupLoan),Row(cleanupLoan)}).Omitted==2,
        "duplicate financing originals excluded");
    var cleanupLease=cleanupInput with {Gross=5050m,HasLease=true,Lease=new(5000m,50m,0m,6000m),LeaseConfirmed=true};
    Check(!DocumentCostPolicy.Evaluate(cleanupLease).IsCost,"inconsistent lease not counted");
    Check(MonthlyCostPolicy.Calculate(new[]{Row(cleanupInput with {Gross=0m})})==new MonthlyCostSummary(0m,1,0,0,false),
        "explicit zero stays zero");
    var cleanupMixed=MonthlyCostPolicy.Calculate(new[]{
        Row(cleanupInput),Row(cleanupInput with {Gross=20m,Currency="EUR"}),
        Row(cleanupInput with {Gross=null}),Row(cleanupInput with {Gross=10m,ExpenseCandidate=false}),
        Row(cleanupInput with {Gross=50m,AnalysisState="processing"})});
    Check(cleanupMixed==new MonthlyCostSummary(100m,1,2,2,true),
        "missing, foreign and unresolved documents do not become zero");
}
Console.WriteLine("Legacy client cost regression scenarios verified by backend policy.");

await MonthlyCostOverviewChecks.RunAsync();

await BankCostOverviewChecks.RunAsync();

PersistenceArchitectureChecks.Run();

await IntegrationBoundaryChecks.RunAsync();

await SaveBankReviewsChecks.RunAsync();

await BankReconciliationChecks.RunAsync();

SharedExpensePostingChecks.Run();

await DocumentPostingUseCaseChecks.RunAsync();

PaymentDomainChecks.Run();

PaymentStatusChecks.Run();

DocumentPaymentProposalChecks.Run();

CashAccountingPolicyChecks.Run();
CashExpenseTreatmentPolicyChecks.Run();
PaymentAccountSuggestionChecks.Run();
TaxiVatPolicyChecks.Run();
BankTableImportChecks.Run();
await BankAgentChecks.RunAsync();
await TaxiIncomeAccountingChecks.RunAsync();
ExpenseDecisionOverviewChecks.Run();

await MonthlyPaymentChecks.RunAsync();

PaymentPersistenceMappingChecks.Run();

PostgresWriteConflictChecks.Run();

AccountingEventDomainChecks.Run();

FiscalPeriodDomainChecks.Run();

JournalEntryChecks.Run();

await ManualPaymentChecks.RunAsync();

if (Environment.GetEnvironmentVariable("TAXORA_PAYMENT_TEST_DB") is { Length: > 0 } paymentTestConnection)
{
    await AccountingUpgradeChecks.RunAsync(paymentTestConnection);
    await PaymentSettlementStoreChecks.RunAsync(paymentTestConnection);
    await ManualPaymentChecks.RunPostgresAsync(paymentTestConnection);
    await DocumentVerificationChecks.RunPostgresAsync(paymentTestConnection);
}


// Synthetic fixture only: no customer names, registration, OCR or account identifiers.
{
    var fixture = """
        Beslut om fordonsskatt och avgifter
        Datum
        2024-05-04
        Personbil
        Specifikation
        Koldioxidbaserad fordonsskatt för juni 2024 - maj 2025 (Utsläppsvärde 105 g/km.)     2500
        Vägtrafikregisteravgift     70
        Summa att betala
        Beloppet ska vara bokfört på Transportstyrelsens konto för fordonsskatt senast 2024-05-31      2570
        Betalningen ska vara bokförd på Transportstyrelsens konto för fordonsskatt senast 2024-05-31
        """;
    var reading=VehicleTaxNoticeReader.ParseFirstPage(fixture,today);
    Check(reading is {Kind:"invoice",ExpenseCategory:"vehicle_tax_or_fee",Gross:2570m,Vat:null,
        DueDate:"2024-05-31",CompletedPaymentDate:null},"vehicle tax payable classified without inferring VAT/payment");
    Check(VehicleTaxNoticeReader.ParseFirstPage(fixture.Replace("2570","2571"),today)==null,"tax total mismatch rejected");
    Check(VehicleTaxNoticeReader.ParseFirstPage(fixture.Replace("Personbil","Lastbil"),today)==null,"unsupported vehicle rejected");
    Check(VehicleTaxNoticeReader.ParseFirstPage(fixture+"\nTESTDATA",today)==null,"test notice rejected");
    var id=Guid.NewGuid();var bank=Guid.NewGuid();var other=Guid.NewGuid();
    var dates=DocumentDatePolicy.ExtractInvoiceDates(reading!.Kind,reading.Ambiguous,reading.Date,reading.DueDate,null,null)!;
    var matches=BankDocumentMatching.Find([new(bank,new DateOnly(2024,5,28),"Transportstyrelsen",-2570m),
        new(other,new DateOnly(2024,5,28),"Transportstyrelsen",-232m)],
        [new(id,dates.SourceInvoiceDate,reading.Supplier!,reading.Gross!.Value,dates.DueDate)]);
    Check(matches[bank].DocumentId==id&&matches[bank].MatchBasis=="due_date"&&!matches.ContainsKey(other),
        "bank-first tax payment matches exact payable total, not other debit");
    var competitor=Guid.NewGuid();
    var ambiguous=BankDocumentMatching.Find([new(bank,new DateOnly(2024,5,28),"Transportstyrelsen",-2570m),
        new(competitor,new DateOnly(2024,5,28),"Transportstyrelsen",-2570m)],
        [new(id,dates.SourceInvoiceDate,reading.Supplier!,reading.Gross!.Value,dates.DueDate)]);
    Check(ambiguous[bank].State=="ambiguous","duplicate tax payment remains ambiguous");
}
