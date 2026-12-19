namespace Taxora.Api.Accounting;

// A category override changes a proposal, never a payment, VAT entitlement or ledger entry.
public static class OwnerCategoryPolicy
{
    public static IReadOnlyList<string> Categories => ExpenseCategoryPolicy.OwnerIds;
    public static bool IsSupported(string? category) => category is not null && Categories.Contains(category);

    public static bool CanChange(string? currentCategory, string? account, InvoiceLineAssessment? lines,
        bool hasSpecialConfirmation, bool isTest)
    {
        if (isTest || hasSpecialConfirmation ||
            !(IsSupported(currentCategory) || ExpenseCategoryPolicy.IsDisplayOnly(currentCategory) || currentCategory == "unknown") ||
            (account is not null && account != ExpenseCategoryPolicy.SuggestedAccount(currentCategory)))
            return false;
        // Never collapse mixed subscriptions, loans, assets or uncertain line evidence
        // into one ordinary expense. Missing legacy lines are accepted only for an
        // already supported ordinary category.
        if (lines is null) return IsSupported(currentCategory);
        return lines.Reconciled && lines.Lines.Count > 0 &&
            lines.Lines.All(l => l.Nature is "expense" or "fee" or "rounding" && l.SubscriptionSuffix is null);
    }
}
