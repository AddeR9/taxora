using Taxora.Api.Accounting;

namespace Taxora.Domain.Accounting;

// All inputs describe an already structurally eligible ordinary cash expense.
// The context binds every treatment fact to the same immutable source revision,
// settlement and open accounting period. It does NOT certify the source.
public sealed record CashExpenseTreatmentContext(Guid OrganizationId, Guid DocumentId,
    Guid DocumentRevision, Guid PaymentId, Guid AllocationId, Guid FiscalYearId,
    Guid PeriodRevision, DateOnly PaymentDate, decimal Gross, decimal StatedVat, string ExpenseAccount);

// Internal trusted-source contract, not an HTTP/AI input or an authorization
// token. A future adapter must validate provenance and revocation before
// constructing these facts. Null means not established, never false or zero.
public sealed record VerifiedCashExpenseTreatmentFacts(CashExpenseTreatmentContext Context,
    Guid EvidenceId, bool? CashMethod = null, bool? OrdinaryDomesticExpense = null,
    bool? NoPriorRecognition = null, string? PaymentAccount = null, decimal? DeductibleVat = null);

public enum CashExpenseTreatmentState { Unresolved, Resolved, Unsupported, Conflict, InvalidContext }
public enum CashExpenseTreatmentIssue
{
    AccountingMethod, OrdinaryExpense, PriorRecognition, PaymentAccount, DeductibleVat,
    EvidenceScope, EvidenceConflict, InvalidSource, InvalidTreatment
}

public sealed record CashExpenseTreatmentAssessment(CashExpenseTreatmentState State,
    IReadOnlyList<CashExpenseTreatmentIssue> Issues, string? PaymentAccount = null,
    decimal? DeductibleVat = null, IReadOnlyList<Guid>? EvidenceIds = null,
    IReadOnlyList<ExpenseDraftLine>? PreviewLines = null);

// Resolve facts, not permission to register a journal entry. The actual
// writer must still re-read current evidence and enforce its admission policy.
public static class CashExpenseTreatmentPolicy
{
    public const string RuleVersion = "cash-expense-treatment-v1";

    public static CashExpenseTreatmentAssessment Assess(CashExpenseTreatmentContext context,
        IReadOnlyList<VerifiedCashExpenseTreatmentFacts> evidence)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(evidence);
        if (context.OrganizationId == Guid.Empty || context.DocumentId == Guid.Empty ||
            context.DocumentRevision == Guid.Empty || context.PaymentId == Guid.Empty ||
            context.AllocationId == Guid.Empty || context.FiscalYearId == Guid.Empty ||
            context.PeriodRevision == Guid.Empty || context.PaymentDate == default ||
            !ExpensePostingPolicy.IsValidMoney(context.Gross) ||
            !ExpensePostingPolicy.IsValidMoney(context.StatedVat) ||
            !ExpensePostingPolicy.HasValidSourceBounds(context.Gross, context.StatedVat) ||
            !ExpensePostingPolicy.IsExpenseAccount(context.ExpenseAccount))
            return Failure(CashExpenseTreatmentState.InvalidContext, CashExpenseTreatmentIssue.InvalidSource);

        // A stale or foreign decision is not quietly reused. The caller must
        // discard it through a provenance-aware adapter and fetch fresh facts.
        var facts = evidence.ToArray();
        if (facts.Any(f => f is null || f.EvidenceId == Guid.Empty || f.Context != context))
            return Failure(CashExpenseTreatmentState.Conflict, CashExpenseTreatmentIssue.EvidenceScope);
        if (facts.GroupBy(f => f.EvidenceId).Any(g => g.Distinct().Count() > 1))
            return Failure(CashExpenseTreatmentState.Conflict, CashExpenseTreatmentIssue.EvidenceConflict);

        var method = facts.Select(f => f.CashMethod).OfType<bool>().Distinct().ToArray();
        var ordinary = facts.Select(f => f.OrdinaryDomesticExpense).OfType<bool>().Distinct().ToArray();
        var prior = facts.Select(f => f.NoPriorRecognition).OfType<bool>().Distinct().ToArray();
        var payment = facts.Select(f => f.PaymentAccount).OfType<string>().Distinct(StringComparer.Ordinal).ToArray();
        var vat = facts.Select(f => f.DeductibleVat).OfType<decimal>().Distinct().ToArray();
        if (method.Length > 1 || ordinary.Length > 1 || prior.Length > 1 ||
            payment.Length > 1 || vat.Length > 1)
            return Failure(CashExpenseTreatmentState.Conflict, CashExpenseTreatmentIssue.EvidenceConflict);

        var unsupported = new List<CashExpenseTreatmentIssue>();
        if (method.Length == 1 && !method[0]) unsupported.Add(CashExpenseTreatmentIssue.AccountingMethod);
        if (ordinary.Length == 1 && !ordinary[0]) unsupported.Add(CashExpenseTreatmentIssue.OrdinaryExpense);
        if (prior.Length == 1 && !prior[0]) unsupported.Add(CashExpenseTreatmentIssue.PriorRecognition);
        if (payment.Length == 1 && payment[0] is not ("1930" or "1910" or "2018"))
            unsupported.Add(CashExpenseTreatmentIssue.PaymentAccount);
        if (vat.Length == 1 && !ExpensePostingPolicy.IsValidDeductibleVat(context.Gross, context.StatedVat, vat[0]))
            unsupported.Add(CashExpenseTreatmentIssue.DeductibleVat);
        if (unsupported.Count != 0)
            return new(CashExpenseTreatmentState.Unsupported, unsupported.AsReadOnly());

        var missing = new List<CashExpenseTreatmentIssue>();
        if (method.Length == 0) missing.Add(CashExpenseTreatmentIssue.AccountingMethod);
        if (ordinary.Length == 0) missing.Add(CashExpenseTreatmentIssue.OrdinaryExpense);
        if (prior.Length == 0) missing.Add(CashExpenseTreatmentIssue.PriorRecognition);
        if (payment.Length == 0) missing.Add(CashExpenseTreatmentIssue.PaymentAccount);
        if (vat.Length == 0) missing.Add(CashExpenseTreatmentIssue.DeductibleVat);

        // Even a zero stated VAT is not itself a verified tax decision.
        // Never default payment account from manual settlement or VAT from AI.
        var sources = Array.AsReadOnly(facts.Where(f => f.CashMethod.HasValue ||
            f.OrdinaryDomesticExpense.HasValue || f.NoPriorRecognition.HasValue ||
            f.PaymentAccount is not null || f.DeductibleVat.HasValue)
            .Select(f => f.EvidenceId).Distinct().OrderBy(id => id).ToArray());
        if (missing.Count != 0)
            return new(CashExpenseTreatmentState.Unresolved, missing.AsReadOnly(),
                payment.SingleOrDefault(), vat.Length == 0 ? null : vat[0], sources);

        var lines = ExpensePostingPolicy.BuildLines(context.Gross, context.StatedVat,
            context.ExpenseAccount, payment[0], vat[0]);
        if (lines.Count == 0)
            return Failure(CashExpenseTreatmentState.Unsupported, CashExpenseTreatmentIssue.InvalidTreatment);

        return new(CashExpenseTreatmentState.Resolved, Array.Empty<CashExpenseTreatmentIssue>(),
            payment[0], vat[0], sources, Array.AsReadOnly(lines.ToArray()));
    }

    private static CashExpenseTreatmentAssessment Failure(CashExpenseTreatmentState state,
        CashExpenseTreatmentIssue issue) => new(state, Array.AsReadOnly(new[] { issue }));
}
