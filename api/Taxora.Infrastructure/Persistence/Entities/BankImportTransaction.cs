namespace Taxora.Api.Data;

public sealed class BankImportTransaction
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid BatchId { get; set; }
    public int RowNumber { get; set; }
    public DateOnly BookingDate { get; set; }
    public string Description { get; set; } = "";
    public decimal Amount { get; set; }
}
