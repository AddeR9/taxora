using Taxora.Api.Accounting;
using Taxora.Domain.Accounting;
using Taxora.Domain.Payments;

internal static class CashAccountingPolicyChecks
{
    private static void Check(bool condition, string name)
    { if (!condition) throw new Exception("Failed: " + name); }

    public static void Run()
    {
        var org = Guid.NewGuid();
        var actor = Guid.NewGuid();
        var docId = Guid.NewGuid();
        var revision = Guid.NewGuid();
        var november = new DateOnly(2026,11,15);
        var december = new DateOnly(2026,12,5);
        var now = new DateTimeOffset(2027,1,7,10,0,0,TimeSpan.Zero);
        var year = new FiscalYear(Guid.NewGuid(),org,2026);
        var dec = year.OpenMonth(12,Guid.NewGuid());
        var nov = year.OpenMonth(11,Guid.NewGuid());
        AccountingEvent Event(DateOnly date, PaymentDirection direction = PaymentDirection.Outgoing,
            decimal amount = 1000m) =>
            AccountingEvent.Restore(Guid.NewGuid(),org,Guid.NewGuid(),Guid.NewGuid(),Guid.NewGuid(),
                docId,revision,direction,new SekAmount(amount),date,actor,now);
        var e = Event(december);
        var facts = new CashExpenseFacts(org,docId,revision,1000m,200m,200m,"5613","1930",true,true);
        var proposal = CashRecognitionPolicy.ProposeExpense(Guid.NewGuid(),e,facts,dec,dec.Revision);
        Check(proposal.Error == CashRecognitionError.None && proposal.Proposal is { } p &&
            p.AccountingDate == december && p.TotalDebit == 1000m && p.TotalCredit == 1000m &&
            p.Lines.Any(x => x.Account == "2641" && x.Debit == 200m) &&
            p.Lines.Any(x => x.Account == "5613" && x.Debit == 800m), "cash cost and input VAT in payment month");
        Check(CashRecognitionPolicy.ProposeExpense(Guid.NewGuid(),e,facts,nov,nov.Revision).Error ==
            CashRecognitionError.PeriodUnavailable, "invoice month cannot replace payment month");
        Check(CashRecognitionPolicy.ProposeExpense(Guid.NewGuid(),e,facts with { PaymentAccount = "2440" },
            dec,dec.Revision).Error == CashRecognitionError.UnsupportedTreatment, "ordinary cash posting is not unpaid debt");
        Check(CashRecognitionPolicy.ProposeExpense(Guid.NewGuid(),e,facts with { ConfirmedNoPriorRecognition = false },
            dec,dec.Revision).Error == CashRecognitionError.PriorRecognition, "prior recognition blocks duplicate expense");
        Check(CashRecognitionPolicy.ProposeExpense(Guid.NewGuid(),Event(december, amount: 500m),facts,
            dec,dec.Revision).Error == CashRecognitionError.InvalidEvidence, "partial settlement requires separate policy");
        Check(CashRecognitionPolicy.ProposeExpense(Guid.NewGuid(),e,facts with { DeductibleVat = 201m },
            dec,dec.Revision).Error == CashRecognitionError.UnsupportedTreatment, "no invented VAT deduction");

        var closeFacts = new YearEndInvoiceFacts(org,docId,revision,november,PaymentDirection.Outgoing,
            1000m,200m,"5613",true,true,true);
        var close = CashYearEndPolicy.Propose(dec,dec.Revision,new DateOnly(2027,1,1),closeFacts);
        Check(close.Error == YearEndError.None && close.Proposal is { } accrued &&
            accrued.AccountingDate == new DateOnly(2026,12,31) &&
            accrued.Lines.Any(x => x.Account == "2440" && x.Credit == 1000m) &&
            accrued.Lines.Any(x => x.Account == "2641" && x.Debit == 200m), "unpaid invoice recognized at year end");
        Check(CashYearEndPolicy.Propose(dec,dec.Revision,december,closeFacts).Error ==
            YearEndError.PeriodUnavailable, "no early year-end recognition");
        Check(CashYearEndPolicy.Propose(dec,dec.Revision,DateOnly.FromDateTime(now.DateTime),closeFacts with
            { ConfirmedUnpaidAtYearEnd = false }).Error == YearEndError.UnsupportedTreatment, "unknown is not unpaid");
        Check(CashYearEndPolicy.Propose(dec,dec.Revision,new DateOnly(2027,1,1),closeFacts with
            { ConfirmedNoPriorRecognition = false }).Error == YearEndError.AlreadyRecognized, "prior accrual cannot repeat");
        var settle = CashYearEndPolicy.Settle(close.Proposal!,Event(new DateOnly(2027,1,5)),"1930",true);
        Check(settle.Error == YearEndError.None && settle.Lines is { Count: 2 } &&
            settle.Lines.Any(x => x.Account == "2440" && x.Debit == 1000m) &&
            settle.Lines.All(x => x.Account != "2641" && x.Account != "5613"), "January clears debt without repeating VAT or expense");
        Check(CashYearEndPolicy.Settle(close.Proposal!,e,"1930",true).Error == YearEndError.InvalidEvidence,
            "payment before closing date is not a later settlement");
        var sale = closeFacts with { Direction = PaymentDirection.Incoming, Gross = 1060m, Vat = 60m, NetAccount = "3043" };
        var saleClose = CashYearEndPolicy.Propose(dec,dec.Revision,new DateOnly(2027,1,1),sale);
        Check(saleClose.Proposal?.Lines.Any(x => x.Account == "1510" && x.Debit == 1060m) == true &&
            saleClose.Proposal.Lines.Any(x => x.Account == "2631" && x.Credit == 60m), "year-end taxi receivable");

        var coverage = new TaxiCoverage(org,Guid.NewGuid(),"bolt",december,december);
        var taxi = new TaxiPaymentFacts(coverage,december,1060m,200m,860m,160m,700m,60m,true,true,true);
        var fare = TaxiSettlementPolicy.Assess(taxi,[]);
        Check(fare.Error == TaxiSettlementError.None && fare.Breakdown is { GrossRevenue: 1060m,
            NetRevenue: 1000m, OutputVat: 60m, FeeWithheld: 160m, Payout: 700m },
            "gross taxi revenue not net payout");
        Check(TaxiSettlementPolicy.Assess(taxi,[coverage with { Source = "akarnet", SourceId = Guid.NewGuid() }]).Error ==
            TaxiSettlementError.OverlappingCoverage, "overlapping Åkarnet and platform reports cannot double count");
        Check(TaxiSettlementPolicy.Assess(taxi with { Payout = 699m },[]).Error ==
            TaxiSettlementError.Unreconciled, "fee and payout do not reconcile");
        Check(TaxiSettlementPolicy.Assess(taxi with { ConfirmedSingleCollectionDate = false },[]).Error ==
            TaxiSettlementError.UnsupportedTreatment, "monthly report does not prove receipt date");
        Check(TaxiSettlementPolicy.Assess(taxi with { ConfirmedNoOtherAdjustments = false },[]).Error ==
            TaxiSettlementError.UnsupportedTreatment, "other adjustments need their own treatment");
        Check(TaxiSettlementPolicy.Assess(taxi with { ReportedOutputVat = 50m },[]).Error ==
            TaxiSettlementError.UnsupportedTreatment, "do not replace stated VAT with guessed tax");

        var vat1 = new CashVatComponent(org,Guid.NewGuid(),docId,revision,december,200m,0m,true,false);
        var vat2 = new CashVatComponent(org,Guid.NewGuid(),Guid.NewGuid(),Guid.NewGuid(),dec.End,0m,60m,true,false);
        var vat = CashVatSummaryPolicy.Calculate(org,dec.Start,dec.End,true,[vat1,vat2]);
        Check(vat.Summary is { InputVat: 200m, OutputVat: 60m, NetVat: -140m }, "VAT includes December recognition");
        Check(CashVatSummaryPolicy.Calculate(org,dec.Start,dec.End,true,[vat1,vat1]).Error ==
            CashVatSummaryError.DuplicateRecognition, "duplicate VAT recognition blocked");
        Check(CashVatSummaryPolicy.Calculate(org,dec.Start,dec.End,true,[vat1 with { AlreadyIncludedInEarlierReturn = true }]).Error ==
            CashVatSummaryError.DuplicateRecognition, "previously reported VAT cannot be included");
        Check(CashVatSummaryPolicy.Calculate(org,dec.Start,dec.End,false,[vat1]).Error ==
            CashVatSummaryError.UnsupportedTreatment, "must confirm actual VAT method");
        Check(CashVatSummaryPolicy.Calculate(org,dec.Start,dec.End,true,[vat1 with { ConfirmedOrdinaryDomestic = false }]).Error ==
            CashVatSummaryError.UnsupportedTreatment, "cross-border VAT not assumed");

        var bank = new BankMatchPayment(Guid.NewGuid(),december,"Circle K",-1000m);
        var invoice = new BankMatchDocument(docId,november,"Circle K",1000m,ProposedPaymentDate:december);
        Check(BankDocumentMatching.Find([bank],[invoice])[bank.Id] == new BankMatchHint("suggested",docId,"payment_date"),
            "explicit payment proposal extends matching");
        Check(BankDocumentMatching.Find([bank],[invoice with { ProposedPaymentDate = null }]).Count == 0,
            "invoice date alone not a late match");
        Check(BankDocumentMatching.Find([bank],[invoice,invoice with { Id = Guid.NewGuid() }])[bank.Id].State == "ambiguous",
            "competing documents still prevent unique match");
        Console.WriteLine("Cash accounting, taxi, bank matching, VAT and year-end policy checks passed.");
    }
}
