using Taxora.Domain.Accounting;

namespace Taxora.Application.Accounting;

public enum BankLedgerMappingError { None, InvalidRequest, NotAuthorized, NotFound, UnsupportedAccount, AlreadyMapped, AccountInUse, Conflict }
public sealed record BankLedgerMappingResult(BankLedgerMappingError Error, BankLedgerMapping? Mapping = null);
public sealed record GetBankLedgerMappingRequest(Guid OrganizationId, Guid ActorId, Guid BankAccountId);
public sealed record AssignBankLedgerMappingRequest(Guid OrganizationId, Guid ActorId, Guid BankAccountId,
    Guid MappingId, string LedgerAccount);

public interface IBankLedgerMappingStore
{
    Task<BankLedgerMappingResult> ReadAsync(GetBankLedgerMappingRequest request,CancellationToken ct);
    Task<BankLedgerMappingResult> AssignAsync(AssignBankLedgerMappingRequest request,DateTimeOffset now,CancellationToken ct);
}

// One explicit account-level configuration action, never a repeated
// document confirmation. Actor comes from trusted application context.
public sealed class BankLedgerMappings(IBankLedgerMappingStore store,TimeProvider clock)
{
    public Task<BankLedgerMappingResult> ReadAsync(GetBankLedgerMappingRequest request,CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        return Valid(request.OrganizationId,request.ActorId,request.BankAccountId)
            ? store.ReadAsync(request,ct) : Invalid();
    }
    public Task<BankLedgerMappingResult> AssignAsync(AssignBankLedgerMappingRequest request,CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        var now=clock.GetUtcNow();
        return Valid(request.OrganizationId,request.ActorId,request.BankAccountId) &&
            request.MappingId!=Guid.Empty && BankLedgerMapping.IsSupportedAccount(request.LedgerAccount) &&
            now!=default ? store.AssignAsync(request,now,ct) : Invalid();
    }
    private static bool Valid(Guid org,Guid actor,Guid account) =>
        org!=Guid.Empty && actor!=Guid.Empty && account!=Guid.Empty;
    private static Task<BankLedgerMappingResult> Invalid() =>
        Task.FromResult(new BankLedgerMappingResult(BankLedgerMappingError.InvalidRequest));
}
