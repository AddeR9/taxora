using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;

namespace Taxora.Api.Accounting;

// An encrypted, authenticated, short-lived context for a single admin and
// unchanged original. It is not approval, evidence, or shared format knowledge.
internal sealed class BankAnalysisContinuation(IDataProtectionProvider provider)
{
    internal sealed record Turn(string Question,string Answer,string? DocumentType,BankFormatAiProposer.Proposal? Proposal,DocumentAssistant.Identity? Identity=null);
    private sealed record State(Guid CaseId,Guid Revision,Guid Actor,DateTimeOffset ExpiresAt,Turn[] Turns);
    private readonly IDataProtector protector=provider.CreateProtector("Taxora.BankAnalysisContinuation.v1");
    private static readonly JsonSerializerOptions Options=new(JsonSerializerDefaults.Web);
    private const int MaxTokenLength=65536;
    private static string Limit(string text,int max)=>text.Length<=max?text:text[..max];

    internal string Issue(Guid caseId,Guid revision,Guid actor,DateTimeOffset now,IEnumerable<Turn> prior,
        string question,BankFormatAiProposer.Analysis result)
    {
        var turns=prior.Append(new Turn(Limit(question,1000),Limit(result.Answer,1000),result.Document?.DocumentType,result.Proposal))
            .TakeLast(3).ToArray();
        return protector.Protect(JsonSerializer.Serialize(new State(caseId,revision,actor,now.AddMinutes(30),turns),Options));
    }

    internal string IssueUnderstanding(Guid caseId,Guid revision,Guid actor,DateTimeOffset now,IEnumerable<Turn> prior,
        string question,DocumentAssistant.Result result)
    {
        var turns=prior.Append(new Turn(Limit(question,1000),Limit(result.Answer,2000),result.Identity?.DocumentType??result.Document?.DocumentType,null,result.Identity))
            .TakeLast(8).ToArray();
        return protector.Protect(JsonSerializer.Serialize(new State(caseId,revision,actor,now.AddMinutes(30),turns),Options));
    }

    internal bool TryRead(string? token,Guid caseId,Guid revision,Guid actor,DateTimeOffset now,out Turn[] turns)
    {
        turns=[];
        if(token is null)return true; // Explicit fresh analysis.
        if(token.Length is 0 or >MaxTokenLength)return false;
        try
        {
            var state=JsonSerializer.Deserialize<State>(protector.Unprotect(token),Options);
            if(state is null||state.CaseId!=caseId||state.Revision!=revision||state.Actor!=actor||
                state.ExpiresAt<=now||state.Turns is null||state.Turns.Length>8)return false;
            turns=state.Turns;
            return true;
        }
        catch(Exception e) when(e is CryptographicException or JsonException or FormatException or ArgumentException)
        {return false;}
    }
}

