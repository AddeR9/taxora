using Taxora.Api.Accounting;

namespace Taxora.Domain.Accounting;

public sealed record VerificationLine(string Account, int Side, decimal Amount);

public enum VerificationPlan { None, Register, Correct, ReverseOnly, Unchanged }

// A completed document becomes a numbered verification once the payment is known.
// Corrections never edit history: the active verification is reversed and replaced.
public static class DocumentVerificationPolicy
{
    public const string RuleVersion = "document-verification-v1";

    // Cash method: the payment date is the accounting date. Unpaid invoices wait for payment.
    public static DateOnly? AccountingDate(string kind, DateOnly? documentDate, string? paymentAccount,
        DateOnly? paymentDate, DateOnly today)
    {
        if (paymentAccount is not ("1930" or "1910" or "2018")) return null;
        var date = paymentDate ?? (kind == "receipt" ? documentDate : null);
        return date is DateOnly d && d <= today && d.Year >= 2000 ? d : null;
    }

    public static IReadOnlyList<VerificationLine>? Lines(IEnumerable<ExpenseDraftLine> draft)
    {
        var lines = new List<VerificationLine>();
        foreach (var l in draft)
        {
            if (l.Account is not { Length: 4 } account || account[0] is < '1' or > '9' || !account.All(char.IsAsciiDigit) ||
                l.Debit < 0m || l.Credit < 0m || (l.Debit > 0m) == (l.Credit > 0m))
                return null;
            var amount = l.Debit > 0m ? l.Debit : l.Credit;
            if (decimal.Round(amount, 2) != amount) return null;
            lines.Add(new(account, l.Debit > 0m ? 0 : 1, amount));
        }
        return lines.Count is >= 2 and <= 1000 && Total(lines) == lines.Where(l => l.Side == 1).Sum(l => l.Amount)
            ? lines.AsReadOnly() : null;
    }

    public static decimal Total(IEnumerable<VerificationLine> lines) => lines.Where(l => l.Side == 0).Sum(l => l.Amount);

    // Monthly sales summary is booked on the last day of the report month, once that day has passed.
    public static DateOnly? SalesDate(DateOnly period, DateOnly today)
    {
        var last = new DateOnly(period.Year, period.Month, DateTime.DaysInMonth(period.Year, period.Month));
        return last <= today && last.Year >= 2000 ? last : null;
    }

    public static string? PaidFromAccount(string? paidFrom) => paidFrom switch
    {
        "business" => "1930", "private" => "2018", "cash" => "1910", _ => null
    };

    // The confirmed payment replaces the single settling credit line; costs and VAT stay as approved.
    public static IReadOnlyList<ExpenseDraftLine>? WithPayment(IReadOnlyList<ExpenseDraftLine> lines, string? approvedAccount, string paidAccount)
    {
        var settling = lines.Select((l, i) => (l, i)).Where(x => x.l.Account == approvedAccount && x.l.Credit > 0m && x.l.Debit == 0m).ToArray();
        if (approvedAccount is null || settling.Length != 1 || paidAccount is not ("1930" or "1910" or "2018")) return null;
        return lines.Select((l, i) => i == settling[0].i ? l with { Account = paidAccount } : l).ToArray();
    }

    public static IReadOnlyList<VerificationLine> Reverse(IReadOnlyList<VerificationLine> lines) =>
        lines.Select(l => l with { Side = 1 - l.Side }).ToArray();

    public static VerificationPlan Plan(IReadOnlyList<VerificationLine>? activeLines, DateOnly? activeDate,
        IReadOnlyList<VerificationLine>? newLines, DateOnly? newDate)
    {
        var wanted = newLines is not null && newDate is not null;
        if (activeLines is null) return wanted ? VerificationPlan.Register : VerificationPlan.None;
        if (!wanted) return VerificationPlan.ReverseOnly;
        return activeDate == newDate && activeLines.SequenceEqual(newLines!) ? VerificationPlan.Unchanged : VerificationPlan.Correct;
    }

    // A reversal stays in the original fiscal year, dated today or at that year's end.
    public static DateOnly ReversalDate(DateOnly original, DateOnly today) =>
        today.Year == original.Year ? (today < original ? original : today) : new DateOnly(original.Year, 12, 31);
}
