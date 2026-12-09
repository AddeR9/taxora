using Taxora.Domain.Payments;

namespace Taxora.Domain.Accounting;

// Stable persistence values.
public enum PostingSide { Debit = 0, Credit = 1 }

// One positive amount on exactly one side. Account syntax is not proof that
// the account exists in the organization's chart or is suitable for the event.
public sealed class PostingLine
{
    public string Account { get; }
    public PostingSide Side { get; }
    public SekAmount Amount { get; }
    public decimal Debit => Side == PostingSide.Debit ? Amount.Value : 0m;
    public decimal Credit => Side == PostingSide.Credit ? Amount.Value : 0m;

    public PostingLine(string account, PostingSide side, SekAmount amount)
    {
        if (account is null || account.Length != 4 ||
            account[0] is < '1' or > '9' || account.Any(c => c is < '0' or > '9'))
            throw new ArgumentException("Expected a four-digit account code.", nameof(account));
        if (!Enum.IsDefined(side)) throw new ArgumentOutOfRangeException(nameof(side));
        ArgumentNullException.ThrowIfNull(amount);

        Account = account;
        Side = side;
        Amount = amount;
    }
}
