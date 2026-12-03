namespace Taxora.Api.Data;

public sealed class AgencyNoticePreference
{
    public Guid UserId { get; set; }
    public bool Requests { get; set; } = true;
    public bool Reports { get; set; } = true;
    public bool Documents { get; set; }
}
