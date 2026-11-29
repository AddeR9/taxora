namespace Taxora.Api.Accounting;

public sealed record LineAllocation(int Index, int BusinessPercent);
public sealed record InvoiceAllocation(Guid UserId, DateTimeOffset SavedAt,
    IReadOnlyList<LineAllocation> Choices, decimal BusinessAmount, decimal PrivateAmount);

// Gross allocation only. Does not determine cost, VAT entitlement or ledger treatment.
public static class InvoiceAllocationRules
{
    public static bool NeedsAllocation(InvoiceLineAssessment? assessment, string? category) =>
        category == "complex" && assessment is { Reconciled: true } &&
        assessment.Lines.Count > 1 && assessment.Lines.Any(l => l.Nature is "expense" or "asset_installment") &&
        !assessment.Lines.Any(l => l.Nature == "loan_principal" || LeaseRules.IsLeaseLine(l.Nature));

    public static InvoiceAllocation? Build(InvoiceLineAssessment? assessment, decimal gross,
        LineAllocation[]? choices, Guid userId, DateTimeOffset now)
    {
        if (assessment is not { Reconciled: true } ||
            InvoiceLineValidation.Assess(assessment.Lines.ToArray(), gross) is not { Reconciled: true } ||
            gross <= 0m || choices is null || choices.Length != assessment.Lines.Count ||
            choices.Any(c => c is null || c.Index < 0 || c.Index >= choices.Length ||
                c.BusinessPercent < 0 || c.BusinessPercent > 100) ||
            choices.Select(c => c.Index).Distinct().Count() != choices.Length) return null;
        var ordered = choices.OrderBy(c => c.Index).ToArray();
        decimal business = 0m;
        foreach (var choice in ordered)
            business += decimal.Round(assessment.Lines[choice.Index].Amount!.Value * choice.BusinessPercent / 100m, 2, MidpointRounding.AwayFromZero);
        if (business < 0m || business > gross) return null;
        return new(userId, now, ordered, business, gross - business);
    }
}
