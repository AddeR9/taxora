namespace Taxora.Api.Accounting;

public sealed record AccountingRule(Guid Id, Guid? Org, string TypeKey, string Account,
    DateOnly Start, DateOnly End, string Source, string Url);

public sealed record AccountResolution(string Reason, AccountingRule? Rule = null, Guid? ConsentId = null);

// Input is restricted to approved, unrevoked revisions. This result is for measurement only.
public static class AccountRuleResolver
{
    public static AccountResolution Resolve(Guid org, string key, DateOnly date, Guid? consent,
        IEnumerable<AccountingRule> active)
    {
        if (org == Guid.Empty || date == default || string.IsNullOrWhiteSpace(key))
            return new("invalid_context");
        var rules = active.Where(r => r.TypeKey == key && (r.Org == org ||
            (r.Org == null && consent.HasValue && consent != Guid.Empty && key.StartsWith("builtin:",StringComparison.Ordinal)))
            && r.Start <= date && date < r.End).ToArray();
        if (rules.Length == 0) return new("no_account_rule");
        if (rules.Length != 1) return new("rule_conflict");
        var rule = rules[0];
        if (!ExpensePostingPolicy.IsExpenseAccount(rule.Account) || rule.Account == "5615")
            return new("unsupported_treatment");
        return new("resolved",rule,rule.Org == null ? consent : null);
    }
}
