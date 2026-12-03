namespace Taxora.Domain.Payments;

// Positive, exact settlement amount. No implicit rounding or currency conversion.
public sealed record SekAmount
{
    public const decimal Maximum = 9999999999999999.99m;
    public decimal Value { get; }

    public SekAmount(decimal value)
    {
        if (value <= 0m || value > Maximum || decimal.Round(value, 2) != value)
            throw new ArgumentOutOfRangeException(nameof(value), "Expected a positive SEK amount with at most two decimals.");
        Value = value;
    }
}
