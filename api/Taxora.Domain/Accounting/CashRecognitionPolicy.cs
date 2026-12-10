using Taxora.Domain.Payments;
using Taxora.Api.Accounting;

namespace Taxora.Domain.Accounting;

public enum CashRecognitionError { None, InvalidEvidence, UnsupportedTreatment, PriorRecognition, PeriodUnavailable }
public sealed record CashExpenseFacts(Guid OrganizationId, Guid DocumentId, Guid DocumentRevision,
    decimal Gross, decimal StatedVat, decimal DeductibleVat, string ExpenseAccount, string PaymentAccount,
    bool ConfirmedOrdinaryDomesticExpense, bool ConfirmedNoPriorRecognition);
public sealed record CashRecognitionResult(CashRecognitionError Error, Posting? Proposal = null);

// Full ordinary expenses only. Tax deductibility and account ownership are
// explicit facts; the payment date comes exclusively from the economic event.
public static class CashRecognitionPolicy
{
    public const string RuleVersion = "cash-ordinary-expense-v1";
    public static CashRecognitionResult ProposeExpense(Guid postingId, AccountingEvent settlement,
        CashExpenseFacts facts, FiscalPeriod period, Guid expectedRevision)
    {
        ArgumentNullException.ThrowIfNull(settlement);
        ArgumentNullException.ThrowIfNull(facts);
        ArgumentNullException.ThrowIfNull(period);
        if (postingId == Guid.Empty || settlement.Direction != PaymentDirection.Outgoing ||
            settlement.OrganizationId != facts.OrganizationId || settlement.DocumentId != facts.DocumentId ||
            settlement.DocumentRevision != facts.DocumentRevision || settlement.Amount.Value != facts.Gross)
            return new(CashRecognitionError.InvalidEvidence);
        if (!facts.ConfirmedNoPriorRecognition) return new(CashRecognitionError.PriorRecognition);
        if (!facts.ConfirmedOrdinaryDomesticExpense || facts.PaymentAccount is not ("1930" or "1910" or "2018") ||
            !ExpensePostingPolicy.IsValidMoney(facts.Gross) || !ExpensePostingPolicy.IsValidMoney(facts.StatedVat))
            return new(CashRecognitionError.UnsupportedTreatment);
        var draft = ExpensePostingPolicy.BuildLines(facts.Gross, facts.StatedVat,
            facts.ExpenseAccount, facts.PaymentAccount, facts.DeductibleVat);
        if (draft.Count == 0) return new(CashRecognitionError.UnsupportedTreatment);
        var lines = draft.Select(line => line.Debit > 0m
            ? new PostingLine(line.Account, PostingSide.Debit, new SekAmount(line.Debit))
            : new PostingLine(line.Account, PostingSide.Credit, new SekAmount(line.Credit))).ToArray();
        var proposal = new Posting(postingId, settlement, settlement.OccurredOn, RuleVersion, lines);
        return PeriodPostingPolicy.Check(proposal, period, expectedRevision) == PeriodPostingError.None
            ? new(CashRecognitionError.None, proposal) : new(CashRecognitionError.PeriodUnavailable);
    }
}
