using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Taxora.Api.Accounting;

internal static class BankAgentChecks
{
    private static void Check(bool condition,string message)
    {if(!condition)throw new InvalidOperationException(message);}
    private sealed class ScriptedHandler:HttpMessageHandler
    {
        public readonly List<string> Requests=[];
        private readonly Queue<string> responses;
        public ScriptedHandler(params string[] output){responses=new(output);}
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
        {
            Requests.Add(await request.Content!.ReadAsStringAsync(ct));
            return new(HttpStatusCode.OK){Content=new StringContent(responses.Dequeue(),Encoding.UTF8,"application/json")};
        }
    }
    private sealed class Factory(HttpClient client):IHttpClientFactory
    {public HttpClient CreateClient(string name)=>client;}
    private static string Call(string name,string id,object args)=>JsonSerializer.Serialize(new{status="completed",output=new[]{
        new{type="function_call",name,call_id=id,arguments=JsonSerializer.Serialize(args)}}});
    private static string Answer(string text)=>JsonSerializer.Serialize(new{status="completed",output=new[]{
        new{type="message",content=new[]{new{type="output_text",text}}}}});
    public static async Task RunAsync()
    {
        var config=new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>{
            ["AccountingAI:Enabled"]="true",["AccountingAI:BankFormatEnabled"]="true",
            ["AccountingAI:Model"]="synthetic-model",["AccountingAI:ApiKey"]="synthetic-key"}).Build();
        var bytes=Encoding.UTF8.GetBytes("Datum;Text;Uttag;Insättning;Saldo;Valuta\n2026-01-01;Synthetic private merchant;20;;80;SEK\n2026-01-02;Synthetic private merchant;;50;130;SEK");
        var tables=BankDocumentReader.Candidates(bytes,".csv");
        var today=new DateOnly(2026,12,17);
        Check(tables.Length==1,"synthetic split statement readable");
        var map=new BankTableMapping(0,1,-1,4,"yyyy-MM-dd",".",Currency:5,Debit:2,Credit:3);
        var projection=BankTableImport.Project(tables[0],map,today);
        Check(projection.Error is null&&projection.Count==2,"split debit and credit projected");
        var bad=map with {Debit=3,Credit=2};
        Check(BankTableImport.Project(tables[0],bad,today).Error=="balance_mismatch","incorrect direction rejected");
        var malformed=BankDocumentReader.Candidates(Encoding.UTF8.GetBytes("Datum;Text;Uttag;Insättning;Saldo;Valuta\n2026-01-01;Synthetic;20;10;80;SEK"),".csv").Single();
        Check(BankTableImport.Project(malformed,map,today) is {Error:"invalid_row",FailedRow:1,FailedField:"debit_credit"},"split row ambiguity rejected with diagnostic");
        object Args(BankTableMapping m)=>new{candidate=0,date=m.Date,description=m.Description,amount=m.Amount,balance=m.Balance,dateFormat=m.DateFormat,decimalMark=m.DecimalMark,source=m.Source,account=m.Account,currency=m.Currency,debit=m.Debit,credit=m.Credit,debitNegative=m.DebitNegative,invertAmount=m.InvertAmount};
        var handler=new ScriptedHandler(Call("inspect_document","call1",new{}),
            Call("test_interpretation","call2",Args(bad)),Call("test_interpretation","call3",Args(map)),Answer("Validerat med verktyget."));
        using var client=new HttpClient(handler);
        var result=await new BankFormatAiProposer(config,new Factory(client)).AnalyzeAsync(tables,null,today,CancellationToken.None,bytes,"Testa tolkningen",null,null,[]);
        Check(result.Status=="completed"&&result.Calls==3&&result.Proposal?.Mapping==map,"agent corrects a failed mapping using tool results");
        Check(result.Attempts.Any(a=>a.Result=="balance_mismatch")&&result.Attempts.Any(a=>a.Result=="validated"),"trace includes failed and successful attempts");
        Check(handler.Requests.Last().Contains("balance_mismatch")&&handler.Requests.Last().Contains("validated"),"model receives actual tool outcomes");
        Check(handler.Requests.All(x=>!x.Contains("Synthetic private merchant")&&!x.Contains("2026-01-01")),"no original values sent");
        var unsupported=new ScriptedHandler(Call("test_interpretation","call4",Args(map with {Balance=null})),Answer("Jag tror det fungerar."));
        using var second=new HttpClient(unsupported);
        var rejected=await new BankFormatAiProposer(config,new Factory(second)).AnalyzeAsync(tables,null,today,CancellationToken.None,bytes,"Test",null,null,[]);
        Check(rejected.Proposal is null&&rejected.Attempts.Any(a=>a.Result=="required_evidence"),"AI cannot omit explicit balance evidence");
        var fileInput=JsonSerializer.SerializeToElement(DocumentAiInput.ByExtension(bytes,".xlsx"));
        Check(fileInput.GetProperty("type").GetString()=="input_file"&&fileInput.GetProperty("filename").GetString()=="document.xlsx","generic spreadsheet file input");
        var imageInput=JsonSerializer.SerializeToElement(DocumentAiInput.ByMediaType([1,2],"image/png"));
        Check(imageInput.GetProperty("type").GetString()=="input_image","image input shared with accounting analyzer");
        try{DocumentAiInput.ByExtension(bytes,".exe");throw new Exception("unsupported extension accepted");}
        catch(NotSupportedException){}
        config["AccountingAI:DocumentIntelligenceEnabled"]="true";
        var workbook=TabularDocumentChecks.Workbook(TabularDocumentChecks.SyntheticRows,[["Another populated sheet"]]);
        var direct=new ScriptedHandler(Call("inspect_document","zero1",new{}),
            Call("read_rows","zero2",new{source=0,startRow=2,rowCount=2,startColumn=0,columnCount=4}),
            Answer("Originalet är bifogat, men flera fyllda kalkylblad kräver vidare hantering."));
        using var third=new HttpClient(direct);
        var directResult=await new BankFormatAiProposer(config,new Factory(third)).AnalyzeAsync([],null,today,CancellationToken.None,null,"Undersök originalet",map,"unused",[new("unused",map)],workbook,".xlsx");
        Check(directResult.Status=="completed"&&directResult.Proposal is null,"original analysis is distinct from validated import");
        using var sent=JsonDocument.Parse(direct.Requests[0]);
        var content=sent.RootElement.GetProperty("input")[0].GetProperty("content");
        Check(content[1].GetProperty("filename").GetString()=="document.xlsx"&&content[1].GetProperty("file_data").GetString()!.EndsWith(Convert.ToBase64String(workbook)),"original bytes available even when no candidates");
        Check(!sent.RootElement.GetProperty("tools").EnumerateArray().Any(t=>t.GetProperty("name").GetString()=="search_knowledge"),"zero-shot excludes learned formats");
        Check(direct.Requests.Last().Contains("originalAttached")&&!direct.Requests.Last().Contains("unused"),"zero-shot does not expose prior mapping or signature");
        Check(directResult.Attempts.Any(a=>a.Tool=="read_rows"&&a.Result=="read")&&
            direct.Requests.Last().Contains("Fixture A")&&direct.Requests.Last().Contains("Kontost"),"zero-shot gets real cells including unknown header even with zero import candidates");
        Check(handler.Requests.All(x=>!x.Contains("read_rows")),"legacy masked analysis cannot read raw cell windows");
        var missing=await new BankFormatAiProposer(config,new Factory(third)).AnalyzeAsync([],null,today,CancellationToken.None,null,"Undersök",null,null,[]);
        Check(missing.Status=="original_unavailable","zero-shot never silently falls back to empty context");
        Console.WriteLine("Bank agent tool loop, split mapping, masked data and zero-shot original input checks passed.");
    }
}
