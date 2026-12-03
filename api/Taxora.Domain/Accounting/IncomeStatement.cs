namespace Taxora.Api.Accounting;

// Reported facts only, never a posting or a confirmed bank settlement.
public sealed record IncomeStatement(
    string Source, DateOnly PeriodStart, DateOnly PeriodEnd, string Currency,
    decimal GrossFare, decimal? Tips, decimal? Incentives, decimal? OtherIncome,
    decimal PlatformFee, decimal ReportedVat, decimal? ReportedPlatformVat,
    int? TripCount, decimal? DistanceKm, string ParserVersion,
    decimal? ReportedFareTotal = null);

public interface IIncomeStatementParser
{
    IncomeStatement? Parse(string text);
}
