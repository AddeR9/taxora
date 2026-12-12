namespace Taxora.Application.Payments;

// Both evidence sources use the same Swedish calendar day.
internal static class PaymentEvidenceDate
{
    internal static bool IsValid(DateOnly date, DateTimeOffset now) =>
        date != default && now != default &&
        date <= DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeBySystemTimeZoneId(now, "Europe/Stockholm").DateTime);
}
