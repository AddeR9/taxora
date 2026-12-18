using System.Diagnostics;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Taxora.Api.Accounting;

// Bounded request-local tool loop. No provider conversation storage, arbitrary
// execution, database writes or access to other cases. Tool handlers own policy.
internal sealed class AdminAiToolLoop(IConfiguration config,IHttpClientFactory clients)
{
    internal static readonly JsonSerializerOptions JsonOptions=new(JsonSerializerDefaults.Web);
    internal sealed record Tool(string Name,string Description,JsonElement Parameters,Func<JsonElement,object> Execute);
    internal sealed record Options(string Model,string ReasoningEffort,int MaxOutputTokens=25000,int MaxRounds=10,int MaxCalls=12,int Seconds=120,int TotalOutputTokens=60000,bool CaptureSyntheticError=false);
    internal sealed record Diagnostics(string Model,string? ReturnedModel,int Requests,int InputTokens,int OutputTokens,int ReasoningTokens,long ElapsedMs,string? IncompleteReason,int HostedToolCalls=0,string? ProviderErrorCode=null,string? ProviderErrorParam=null,string? SyntheticErrorMessage=null);
    internal sealed record Result(string Text,string Status,int Calls,Diagnostics? Metrics=null);
    internal static bool MayRetryDecodedSource(Result result)
    {
        if(result.Status!="provider_400"||result.Metrics is not {Requests:1} metrics||result.Calls!=0)return false;
        // Never retry a policy rejection or an invalid model/tool configuration.
        var code=metrics.ProviderErrorCode??"";
        var param=metrics.ProviderErrorParam??"";
        if(code.Contains("policy",StringComparison.OrdinalIgnoreCase)||code.Contains("safety",StringComparison.OrdinalIgnoreCase)||
            code.Contains("moderation",StringComparison.OrdinalIgnoreCase)||code.Contains("content_filter",StringComparison.OrdinalIgnoreCase)||
            code.Contains("model",StringComparison.OrdinalIgnoreCase))return false;
        // Only a positively identified attachment transport/parsing problem warrants
        // switching to the same original's decoded representation.
        return code is "invalid_file" or "unsupported_file" or "file_parse_error" or "invalid_file_data" or "file_processing_error"
            ||(param.StartsWith("input",StringComparison.OrdinalIgnoreCase)&&
                (param.Contains("file",StringComparison.OrdinalIgnoreCase)||param.Contains("content",StringComparison.OrdinalIgnoreCase)));
    }
    internal static Diagnostics? CombineDiagnostics(Diagnostics? first,Diagnostics? second)=>first is null?second:second is null?first:
        second with {Requests=first.Requests+second.Requests,InputTokens=first.InputTokens+second.InputTokens,OutputTokens=first.OutputTokens+second.OutputTokens,
            ReasoningTokens=first.ReasoningTokens+second.ReasoningTokens,ElapsedMs=first.ElapsedMs+second.ElapsedMs,HostedToolCalls=first.HostedToolCalls+second.HostedToolCalls,
            ProviderErrorCode=first.ProviderErrorCode??second.ProviderErrorCode,ProviderErrorParam=first.ProviderErrorParam??second.ProviderErrorParam,
            SyntheticErrorMessage=first.SyntheticErrorMessage??second.SyntheticErrorMessage};
    internal async Task<Result> RunAsync(string instructions,string question,IReadOnlyList<Tool> tools,CancellationToken ct,object? document=null,Options? options=null,object? hostedTool=null)
    {
        var input=new List<object>();
        if(document is null)input.Add(new{role="user",content=question});
        else input.Add(new{role="user",content=new object[]{new{type="input_text",text=question},document}});
        var definitions=tools.Select(t=>(object)new{type="function",name=t.Name,description=t.Description,parameters=t.Parameters,strict=true}).ToList();
        if(hostedTool is not null)definitions.Add(hostedTool);
        using var budget=CancellationTokenSource.CreateLinkedTokenSource(ct);
        budget.CancelAfter(TimeSpan.FromSeconds(options?.Seconds??75));
        var timer=Stopwatch.StartNew();
        var requests=0;var hostedCalls=0;var inputTokens=0;var outputTokens=0;var reasoningTokens=0;
        string? returnedModel=null;string? incompleteReason=null;string? errorCode=null;string? errorParam=null;string? syntheticErrorMessage=null;
        var model=options?.Model??config["AccountingAI:Model"]??"";
        Result Finish(string text,string status,int toolCalls)=>new(text,status,toolCalls,
            options is null?null:new(model,returnedModel,requests,inputTokens,outputTokens,reasoningTokens,timer.ElapsedMilliseconds,incompleteReason,hostedCalls,errorCode,errorParam,syntheticErrorMessage));
        static int Tokens(JsonElement item,string key)=>item.ValueKind==JsonValueKind.Object&&item.TryGetProperty(key,out var value)&&value.TryGetInt32(out var count)?count:0;
        var calls=0;
        var roundLimit=options?.MaxRounds??(document is null?6:10);
        var callLimit=options?.MaxCalls??(document is null?8:12);
        try
        {
            for(var round=0;round<roundLimit;round++)
            {
                using var request=new HttpRequestMessage(HttpMethod.Post,"https://api.openai.com/v1/responses");
                request.Headers.Authorization=new AuthenticationHeaderValue("Bearer",config["AccountingAI:ApiKey"]);
                var payload=new Dictionary<string,object?>{["model"]=model,["instructions"]=instructions,["input"]=input,["tools"]=definitions,
                    ["parallel_tool_calls"]=false,["store"]=false,["include"]=new[]{"reasoning.encrypted_content"},["max_output_tokens"]=2200};
                if(options is not null)
                {
                    var remaining=options.TotalOutputTokens-outputTokens;
                    if(remaining<1000)return Finish("","reasoning_budget",calls);
                    payload["max_output_tokens"]=Math.Min(options.MaxOutputTokens,remaining);
                    payload["reasoning"]=new{effort=options.ReasoningEffort};
                }
                request.Content=JsonContent.Create(payload);
                requests++;
                using var response=await clients.CreateClient(options is null?"accounting-ai":"document-ai").SendAsync(request,budget.Token);
                if(!response.IsSuccessStatusCode)
                {
                    if(options is not null)
                    {
                        try
                        {
                            using var error=JsonDocument.Parse(await response.Content.ReadAsStringAsync(budget.Token));
                            if(error.RootElement.TryGetProperty("error",out var detail)&&detail.ValueKind==JsonValueKind.Object)
                            {
                                string? SafeCode(string field)=>detail.TryGetProperty(field,out var v)&&v.ValueKind==JsonValueKind.String&&
                                    v.GetString() is {Length:>0 and <=100} value&&Regex.IsMatch(value,@"^[a-zA-Z0-9_.\[\]-]+$")?value:null;
                                errorCode=SafeCode("code")??SafeCode("type");errorParam=SafeCode("param");
                                if(detail.TryGetProperty("message",out var message)&&message.ValueKind==JsonValueKind.String)
                                {
                                    var providerMessage=message.GetString()??"";
                                    if(new[]{"content policy","content_policy","safety","policy violation","content filter","moderation"}.Any(
                                        term=>providerMessage.Contains(term,StringComparison.OrdinalIgnoreCase)))errorCode="content_policy_violation";
                                    if(options.CaptureSyntheticError)
                                    {
                                        var safe=Regex.Replace(providerMessage,@"sk-[A-Za-z0-9_-]+","[redacted]").Replace('\n',' ').Replace('\r',' ');
                                        syntheticErrorMessage=safe.Length>300?safe[..300]:safe;
                                    }
                                }
                            }
                        }
                        catch(JsonException){}
                    }
                    return Finish("","provider_"+(int)response.StatusCode,calls);
                }
                using var json=JsonDocument.Parse(await response.Content.ReadAsStringAsync(budget.Token));
                if(json.RootElement.TryGetProperty("model",out var reportedModel)&&reportedModel.ValueKind==JsonValueKind.String)returnedModel=reportedModel.GetString();
                if(json.RootElement.TryGetProperty("usage",out var usage))
                {
                    inputTokens+=Tokens(usage,"input_tokens");outputTokens+=Tokens(usage,"output_tokens");
                    if(usage.ValueKind==JsonValueKind.Object&&usage.TryGetProperty("output_tokens_details",out var details))reasoningTokens+=Tokens(details,"reasoning_tokens");
                }
                if(json.RootElement.GetProperty("status").GetString()!="completed")
                {
                    if(json.RootElement.TryGetProperty("incomplete_details",out var incomplete)&&incomplete.ValueKind==JsonValueKind.Object&&incomplete.TryGetProperty("reason",out var reason))incompleteReason=reason.GetString();
                    return Finish("","incomplete",calls);
                }
                var output=json.RootElement.GetProperty("output").EnumerateArray().Select(x=>x.Clone()).ToArray();
                hostedCalls+=output.Count(x=>x.GetProperty("type").GetString()=="shell_call");
                var functionCalls=output.Where(x=>x.GetProperty("type").GetString()=="function_call").ToArray();
                if(functionCalls.Length==0)
                {
                    var parts=output.Where(x=>x.GetProperty("type").GetString()=="message")
                        .SelectMany(x=>x.GetProperty("content").EnumerateArray())
                        .Where(x=>x.GetProperty("type").GetString()=="output_text")
                        .Select(x=>x.GetProperty("text").GetString());
                    var answer=string.Join("\n",parts);
                    return Finish(answer.Length>8000?answer[..8000]:answer,"completed",calls);
                }
                input.AddRange(output.Cast<object>());
                foreach(var call in functionCalls)
                {
                    if(++calls>callLimit)return Finish("","tool_limit",calls-1);
                    var name=call.GetProperty("name").GetString();
                    var tool=tools.SingleOrDefault(t=>t.Name==name);
                    object result;
                    try
                    {
                        using var args=JsonDocument.Parse(call.GetProperty("arguments").GetString()??"{}");
                        result=tool is null?new{error="unsupported_tool"}:tool.Execute(args.RootElement);
                    }
                    catch(Exception ex) when(ex is JsonException or InvalidOperationException or ArgumentException or KeyNotFoundException or FormatException)
                    {result=new{error="invalid_tool_arguments"};}
                    input.Add(new{type="function_call_output",call_id=call.GetProperty("call_id").GetString(),output=JsonSerializer.Serialize(result,JsonOptions)});
                }
            }
            return Finish("","round_limit",calls);
        }
        catch(OperationCanceledException) when(!ct.IsCancellationRequested){return Finish("","timeout",calls);}
        catch(Exception ex) when(ex is HttpRequestException or JsonException or InvalidOperationException or KeyNotFoundException)
        {return Finish("","provider_error",calls);}
    }
}

