namespace Taxora.Domain.Accounting;

public sealed record TaxiSettlementCandidate(TaxiIncomeReport Report, TaxiPayoutExpectation Expectation);
public sealed record TaxiSettlementMatch(Guid SettlementId, TaxiPayoutMatch Match);

public static class TaxiPayoutBatchMatching
{
    // One bank credit may not be proposed for two competing settlements.
    // The adapter must supply all competing expectations and credits; this
    // remains a read-only suggestion, not an atomic reservation.
    public static IReadOnlyList<TaxiSettlementMatch> Find(IReadOnlyList<TaxiSettlementCandidate> candidates,
        IReadOnlyList<TaxiBankCredit> credits)
    {
        ArgumentNullException.ThrowIfNull(candidates);
        ArgumentNullException.ThrowIfNull(credits);
        var matches = candidates.Select(c => new TaxiSettlementMatch(c.Expectation.SettlementId,
            TaxiPayoutMatching.Find(c.Report, c.Expectation, credits))).ToArray();
        // An ambiguous expectation must still compete for each of its eligible
        // credits. Match against each credit individually to detect competition.
        var competingCredits = candidates.SelectMany(c => credits
            .Where(credit => TaxiPayoutMatching.Find(c.Report, c.Expectation,
                [credit with { Available = true }]).State == TaxiPayoutMatchState.Suggested)
            .Select(credit => (credit.TransactionId, c.Expectation.SettlementId)))
            .GroupBy(x => x.TransactionId).Where(g => g.Select(x => x.SettlementId).Distinct().Count() > 1)
            .Select(g => g.Key).ToHashSet();
        var duplicateSettlements = matches.GroupBy(m => m.SettlementId)
            .Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet();
        return Array.AsReadOnly(matches.Select(m => duplicateSettlements.Contains(m.SettlementId) ||
            (m.Match.TransactionId is Guid id && competingCredits.Contains(id))
                ? m with { Match = new(TaxiPayoutMatchState.Ambiguous) } : m).ToArray());
    }
}

public sealed record TaxiSettlementEventInput(TaxiIncomeEventFacts Facts, TaxiIncomePeriodEvidence Period);
public sealed record TaxiSettlementPlan(TaxiIncomePreviewState State, Guid? SettlementId = null,
    IReadOnlyList<TaxiIncomePostingPreview>? Events = null);

// One independently established gross collection, optionally one domestic fee
// offset, and one bank payout. No partial, mixed, cross-currency, negative or
// foreign fee cases. Events retain distinct identities and period revisions.
// This plan is advisory, never an accounting event or journal entry.
public static class TaxiSettlementPlanPolicy
{
    public static TaxiSettlementPlan Preview(TaxiIncomeReport report, TaxiPayoutExpectation expectation,
        TaxiBankCredit credit, IReadOnlyList<TaxiSettlementMatch> batchMatches,
        TaxiSettlementEventInput collection, TaxiSettlementEventInput? fee, TaxiSettlementEventInput payout)
    {
        ArgumentNullException.ThrowIfNull(report);
        ArgumentNullException.ThrowIfNull(expectation);
        ArgumentNullException.ThrowIfNull(credit);
        ArgumentNullException.ThrowIfNull(batchMatches);
        ArgumentNullException.ThrowIfNull(collection);
        ArgumentNullException.ThrowIfNull(payout);
        var c = collection.Facts;
        var p = payout.Facts;
        var f = fee?.Facts;
        if (c.Kind != TaxiIncomeEventKind.IntermediaryCollection || p.Kind != TaxiIncomeEventKind.Payout ||
            (f is not null && f.Kind != TaxiIncomeEventKind.DomesticFeeOffset) ||
            c.Origin != report.Origin || p.Origin != report.Origin ||
            (f is not null && f.Origin != report.Origin) ||
            c.EventId == p.EventId || (f is not null && (f.EventId == c.EventId || f.EventId == p.EventId)) ||
            c.ClearingAccount != p.ClearingAccount || (f is not null && f.ClearingAccount != c.ClearingAccount) ||
            !TaxiIncomeSettlementPolicy.IsBankLedgerAccount(credit.LedgerAccount) ||
            p.Account != credit.LedgerAccount || p.OccurredOn != credit.BookingDate ||
            p.Amount != expectation.Amount || p.OccurredOn < c.OccurredOn ||
            (f is not null && (f.OccurredOn < c.OccurredOn || f.OccurredOn > p.OccurredOn)))
            return new(TaxiIncomePreviewState.Conflict);
        if (!Taxora.Api.Accounting.ExpensePostingPolicy.IsValidMoney(c.Amount) ||
            !Taxora.Api.Accounting.ExpensePostingPolicy.IsValidMoney(p.Amount) ||
            (f is not null && !Taxora.Api.Accounting.ExpensePostingPolicy.IsValidMoney(f.Amount)) ||
            c.Amount != p.Amount + (f?.Amount ?? 0m))
            return new(TaxiIncomePreviewState.Conflict);
        var match = TaxiPayoutMatching.Find(report, expectation, [credit]);
        if (match.State != TaxiPayoutMatchState.Suggested)
            return new(match.State == TaxiPayoutMatchState.NeedsEvidence
                ? TaxiIncomePreviewState.NeedsEvidence : TaxiIncomePreviewState.Conflict);
        var own = batchMatches.Where(m => m.SettlementId == expectation.SettlementId).ToArray();
        if (own.Length != 1 || own[0].Match.State != TaxiPayoutMatchState.Suggested ||
            own[0].Match.TransactionId != credit.TransactionId ||
            batchMatches.Count(m => m.Match.TransactionId == credit.TransactionId) != 1)
            return new(TaxiIncomePreviewState.Conflict);
        var events = new List<TaxiIncomePostingPreview> {
            TaxiIncomeSettlementPolicy.Preview(report, c, collection.Period)
        };
        if (fee is not null) events.Add(TaxiIncomeSettlementPolicy.Preview(report, fee.Facts, fee.Period));
        events.Add(TaxiIncomeSettlementPolicy.Preview(report, p, payout.Period));
        foreach (var ev in events)
            if (ev.State != TaxiIncomePreviewState.PreviewReady) return new(ev.State);
        var clearing = events.SelectMany(ev => ev.Lines!).Where(l => l.Account == c.ClearingAccount);
        if (clearing.Sum(l => l.Debit) != clearing.Sum(l => l.Credit))
            return new(TaxiIncomePreviewState.Conflict);
        return new(TaxiIncomePreviewState.PreviewReady, expectation.SettlementId, events.AsReadOnly());
    }
}
