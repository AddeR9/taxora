namespace Taxora.Api.Accounting;

// Deliberately narrow: a reconciled SEK loan payment notice, not an asset purchase,
// lease, mixed-use invoice, or a new loan. The caller must confirm the existing liability,
// business use, payment account, fee treatment and absence of deductible VAT.
public sealed record LoanBreakdown(decimal Principal, decimal Interest, decimal Fees, decimal Rounding, decimal Total)
{
    public decimal CostAmount => Interest + Fees + Rounding;
}
public sealed record LoanConfirmation(Guid UserId, DateTimeOffset ConfirmedAt, Guid? LoanId = null);

public static class LoanPostingPreview
{
    public const string RuleVersion = "loan-preview-v1";
    // Generic lender-independent split, not a payment, ledger entry, or tax deduction.
    public static LoanBreakdown? Breakdown(InvoiceLineAssessment? assessment, decimal gross)
    {
        if (assessment is not { Reconciled: true } || gross <= 0m ||
            InvoiceLineValidation.Assess(assessment.Lines.ToArray(),gross) is not { Reconciled: true } valid ||
            !valid.Lines.Any(l=>l.Nature=="loan_principal" && l.Amount>0m) ||
            valid.Lines.Any(l=>l.Nature is not ("loan_principal" or "interest" or "fee" or "rounding") ||
                (l.Nature=="rounding" ? Math.Abs(l.Amount!.Value)>1m : l.Amount<=0m))) return null;
        decimal Sum(string nature)=>valid.Lines.Where(l=>l.Nature==nature).Sum(l=>l.Amount!.Value);
        var split=new LoanBreakdown(Sum("loan_principal"),Sum("interest"),Sum("fee"),Sum("rounding"),gross);
        return split.CostAmount>=0m && split.Principal+split.CostAmount==gross ? split : null;
    }
    public static ExpenseDraftResult Build(ExpenseValidationResult source,
        InvoiceLineAssessment? assessment, decimal gross, decimal? statedVat,
        string? loanAccount, string? paymentAccount, bool loanConfirmed,
        bool paymentConfirmed, bool noVatConfirmed, bool feeTreatmentConfirmed)
    {
        var issues = new HashSet<string>(source.Issues);
        if (!source.IsStructurallyValid || source.NetAmount != gross)
            issues.Add("invalid_source");
        if (statedVat is not (null or 0m) || !noVatConfirmed)
            issues.Add("no_vat_confirmation_required");
        if (!loanConfirmed || loanAccount is not ("2350" or "2410"))
            issues.Add("loan_account_confirmation_required");
        if (!paymentConfirmed || paymentAccount is not ("1930" or "2440" or "2018"))
            issues.Add("payment_account_confirmation_required");
        if (!feeTreatmentConfirmed) issues.Add("fee_treatment_confirmation_required");
        var checkedLines = InvoiceLineValidation.Assess(assessment?.Lines.ToArray(), gross);
        if (assessment is not { Reconciled: true } || checkedLines is not { Reconciled: true } ||
            gross <= 0m || checkedLines.Sum != gross)
            issues.Add("invoice_lines_not_reconciled");
        var lines = checkedLines?.Lines ?? Array.Empty<InvoiceLineReading>();
        if (!lines.Any(l => l.Nature == "loan_principal" && l.Amount > 0m))
            issues.Add("loan_principal_required");
        foreach (var l in lines)
        {
            if (l.Nature is not ("loan_principal" or "interest" or "fee" or "rounding"))
                issues.Add("unsupported_loan_line");
            if (l.Nature != "rounding" && l.Amount is <= 0m)
                issues.Add("unsupported_loan_amount");
            if (l.Nature == "rounding" && l.Amount is decimal rounding && Math.Abs(rounding) > 1m)
                issues.Add("invalid_rounding");
        }
        if (issues.Count > 0) return new(Array.Empty<ExpenseDraftLine>(), issues.OrderBy(x => x).ToArray());
        var result = new List<ExpenseDraftLine>();
        foreach (var l in lines)
        {
            // Fixed example accounts; confirmation is required, not inferred from AI.
            var account = l.Nature switch
            {
                "loan_principal" => loanAccount!,
                "interest" => "8410",
                "fee" => "6991",
                _ => "3740"
            };
            var amount = l.Amount!.Value;
            if (amount != 0m) result.Add(new(account, Math.Max(amount, 0m), Math.Max(-amount, 0m)));
        }
        result.Add(new(paymentAccount!, 0m, gross));
        var grouped = result.GroupBy(l => l.Account)
            .Select(g => new ExpenseDraftLine(g.Key, g.Sum(l => l.Debit), g.Sum(l => l.Credit))).ToArray();
        var preview = new ExpenseDraftResult(grouped, Array.Empty<string>());
        return preview.HasBalancedPreview ? preview : new(Array.Empty<ExpenseDraftLine>(), new[] { "unbalanced_preview" });
    }
}
