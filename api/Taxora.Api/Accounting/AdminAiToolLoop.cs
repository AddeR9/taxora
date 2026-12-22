using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace Taxora.Api.Accounting;

// Bounded request-local tool loop. No provider conversation storage, arbitrary
// execution, database writes or access to other cases. Tool handlers own policy.
internal sealed class AdminAiToolLoop(IConfiguration config,IHttpClientFactory clients)
{
    internal static readonly JsonSerializerOptions JsonOptions=new(JsonSerializerDefaults.Web);
    internal sealed record Tool(string Name,string Description,JsonElement Parameters,Func<JsonElement,object> Execute);
    internal sealed record Result(string Text,string Status,int Calls);
    internal async Task<Result> RunAsync(string instructions,string question,IReadOnlyList<Tool> tools,CancellationToken ct,object? document=null)
    {
        var input=new List<object>();
        if(document is null)input.Add(new{role="user",content=question});
        else input.Add(new{role="user",content=new object[]{new{type="input_text",text=question},document}});
        var definitions=tools.Select(t=>new{type="function",name=t.Name,description=t.Description,parameters=t.Parameters,strict=true}).ToArray();
        using var budget=CancellationTokenSource.CreateLinkedTokenSource(ct);
        budget.CancelAfter(TimeSpan.FromSeconds(75));
        var calls=0;
        var roundLimit=document is null?6:10;
        var callLimit=document is null?8:12;
        try
        {
            for(var round=0;round<roundLimit;round++)
            {
                using var request=new HttpRequestMessage(HttpMethod.Post,"https://api.openai.com/v1/responses");
                request.Headers.Authorization=new AuthenticationHeaderValue("Bearer",config["AccountingAI:ApiKey"]);
                request.Content=JsonContent.Create(new{model=config["AccountingAI:Model"],instructions,input,tools=definitions,
                    parallel_tool_calls=false,store=false,include=new[]{"reasoning.encrypted_content"},max_output_tokens=2200});
                using var response=await clients.CreateClient("accounting-ai").SendAsync(request,budget.Token);
                if(!response.IsSuccessStatusCode)return new("","provider_"+(int)response.StatusCode,calls);
                using var json=JsonDocument.Parse(await response.Content.ReadAsStringAsync(budget.Token));
                if(json.RootElement.GetProperty("status").GetString()!="completed")return new("","incomplete",calls);
                var output=json.RootElement.GetProperty("output").EnumerateArray().Select(x=>x.Clone()).ToArray();
                var functionCalls=output.Where(x=>x.GetProperty("type").GetString()=="function_call").ToArray();
                if(functionCalls.Length==0)
                {
                    var parts=output.Where(x=>x.GetProperty("type").GetString()=="message")
                        .SelectMany(x=>x.GetProperty("content").EnumerateArray())
                        .Where(x=>x.GetProperty("type").GetString()=="output_text")
                        .Select(x=>x.GetProperty("text").GetString());
                    var answer=string.Join("\n",parts);
                    return new(answer.Length>4000?answer[..4000]:answer,"completed",calls);
                }
                input.AddRange(output.Cast<object>());
                foreach(var call in functionCalls)
                {
                    if(++calls>callLimit)return new("","tool_limit",calls-1);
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
            return new("","round_limit",calls);
        }
        catch(OperationCanceledException) when(!ct.IsCancellationRequested){return new("","timeout",calls);}
        catch(Exception ex) when(ex is HttpRequestException or JsonException or InvalidOperationException or KeyNotFoundException)
        {return new("","provider_error",calls);}
    }
}
