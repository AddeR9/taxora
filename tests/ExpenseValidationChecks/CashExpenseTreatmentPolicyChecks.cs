using Taxora.Domain.Accounting;

internal static class CashExpenseTreatmentPolicyChecks
{
    private static void Check(bool value,string label)
    { if (!value) throw new Exception("Failed: "+label); }

    public static void Run()
    {
        var ctx = new CashExpenseTreatmentContext(Guid.NewGuid(),Guid.NewGuid(),Guid.NewGuid(),
            Guid.NewGuid(),Guid.NewGuid(),Guid.NewGuid(),Guid.NewGuid(),new DateOnly(2026,12,1),
            100m,20m,"5613");
        var profile = new VerifiedCashExpenseTreatmentFacts(ctx,Guid.NewGuid(),CashMethod:true);
        var document = new VerifiedCashExpenseTreatmentFacts(ctx,Guid.NewGuid(),
            OrdinaryDomesticExpense:true,NoPriorRecognition:true,DeductibleVat:20m);
        var payment = new VerifiedCashExpenseTreatmentFacts(ctx,Guid.NewGuid(),PaymentAccount:"1930");
        CashExpenseTreatmentAssessment Assess(params VerifiedCashExpenseTreatmentFacts[] facts) =>
            CashExpenseTreatmentPolicy.Assess(ctx,facts);

        var missing = Assess();
        Check(missing.State==CashExpenseTreatmentState.Unresolved && missing.Issues.Count==5 &&
            missing.PaymentAccount==null && missing.DeductibleVat==null && missing.PreviewLines==null,
            "no inferred accounting method, payment account or tax decision");
        var partial = Assess(profile,payment);
        Check(partial.State==CashExpenseTreatmentState.Unresolved && partial.Issues.Count==3 &&
            partial.PaymentAccount=="1930" && partial.DeductibleVat==null &&
            partial.PreviewLines==null && partial.EvidenceIds!.Count==2,"partial evidence retained without posting preview");
        var resolved = Assess(profile,document,payment);
        Check(resolved.State==CashExpenseTreatmentState.Resolved && resolved.Issues.Count==0 &&
            resolved.PaymentAccount=="1930" && resolved.DeductibleVat==20m &&
            resolved.EvidenceIds!.Count==3 && resolved.PreviewLines!.Count==3 &&
            resolved.PreviewLines[0].Account=="5613" && resolved.PreviewLines[0].Debit==80m &&
            resolved.PreviewLines[1].Account=="2641" && resolved.PreviewLines[1].Debit==20m &&
            resolved.PreviewLines[2].Account=="1930" && resolved.PreviewLines[2].Credit==100m,
            "resolved facts use shared balanced expense calculation");
        Check(Assess(profile,document,payment,profile).EvidenceIds!.Count==3,"identical fact deduplication");
        Check(Assess(profile,document,payment with {PaymentAccount="2018"}).PreviewLines![2].Account=="2018",
            "verified private payment uses explicit account instead of guessed bank account");
        Check(Assess(profile,document with {DeductibleVat=0m},payment).PreviewLines!.Count==2 &&
            Assess(profile,document with {DeductibleVat=0m},payment).PreviewLines![0].Debit==100m,
            "explicit non-deductibility is not missing evidence");
        Check(Assess(profile,document with {DeductibleVat=21m},payment).State==CashExpenseTreatmentState.Unsupported,
            "excess deductible VAT rejected");
        Check(Assess(profile,document with {DeductibleVat=19.999m},payment).State==CashExpenseTreatmentState.Unsupported,
            "unsupported money precision");
        Check(Assess(profile,document,payment with {PaymentAccount="2440"}).State==CashExpenseTreatmentState.Unsupported,
            "invoice liability is not a settled cash payment account");
        Check(Assess(profile with {CashMethod=false},document,payment).State==CashExpenseTreatmentState.Unsupported,
            "other accounting method not silently interpreted as cash");
        Check(Assess(profile,document with {OrdinaryDomesticExpense=false},payment).State==CashExpenseTreatmentState.Unsupported,
            "special treatment requires a different policy");
        Check(Assess(profile,document with {NoPriorRecognition=false},payment).State==CashExpenseTreatmentState.Unsupported,
            "prior recognition blocks preview");
        Check(Assess(profile,document,payment,payment with {EvidenceId=Guid.NewGuid(),PaymentAccount="2018"}).State==
            CashExpenseTreatmentState.Conflict,"conflicting accounts require review");
        Check(Assess(profile,document,payment,document with {DeductibleVat=0m}).State==
            CashExpenseTreatmentState.Conflict,"inconsistent reuse of evidence identity rejected");
        foreach(var changed in new[]{
            ctx with {OrganizationId=Guid.NewGuid()},ctx with {DocumentRevision=Guid.NewGuid()},
            ctx with {AllocationId=Guid.NewGuid()},ctx with {PaymentId=Guid.NewGuid()},
            ctx with {FiscalYearId=Guid.NewGuid()},ctx with {PeriodRevision=Guid.NewGuid()},
            ctx with {PaymentDate=ctx.PaymentDate.AddDays(1)},ctx with {Gross=101m},
            ctx with {ExpenseAccount="5611"}})
            Check(Assess(profile with {Context=changed},document,payment).Issues.Single()==
                CashExpenseTreatmentIssue.EvidenceScope,"stale or foreign treatment evidence blocked");
        Check(CashExpenseTreatmentPolicy.Assess(ctx with {StatedVat=0m},[]).Issues.Contains(
            CashExpenseTreatmentIssue.DeductibleVat),"zero stated VAT is not itself a verified VAT decision");
        Check(CashExpenseTreatmentPolicy.Assess(ctx with {Gross=0m},[]).State==
            CashExpenseTreatmentState.InvalidContext,"invalid structural facts fail closed");
        Console.WriteLine("Cash expense treatment policy checks passed.");
    }
}
