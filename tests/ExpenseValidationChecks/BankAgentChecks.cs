using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.AspNetCore.DataProtection;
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
            var next=responses.Dequeue();
            return next.StartsWith("HTTP400:",StringComparison.Ordinal)
                ?new(HttpStatusCode.BadRequest){Content=new StringContent(next[8..],Encoding.UTF8,"application/json")}
                :new(HttpStatusCode.OK){Content=new StringContent(next,Encoding.UTF8,"application/json")};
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
            Call("report_document","zero3",new{documentType="bank_statement",ambiguous=false,classificationLocation=(object?)null,facts=Array.Empty<object>()}),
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

        // Original-first regression: neither an unfamiliar preamble nor multiple
        // populated sheets is a reason to block document understanding or review.
        string[][] firstSheet=[["Unfamiliar introduction"],["Date label","Description label","Amount label"],["2026-01-01","Synthetic A","-20"]];
        string[][] secondSheet=[["Another introduction"],["Other date","Other text","Other amount"],["2026-01-02","Synthetic B","50"]];
        var irregular=TabularDocumentChecks.Workbook(firstSheet,secondSheet);
        Check(BankDocumentReader.Candidates(irregular,".xlsx").Length==0,"legacy candidate intentionally unavailable");
        int[][] plan=[[0,0,0,2],[0,1,1,1],[0,2,2,0],[1,0,0,2],[1,1,1,1],[1,2,2,0]];
        object PlanArgs(int[][] ranges)=>new{ranges=ranges.Select(r=>new{source=r[0],firstRow=r[1],lastRow=r[2],
            kind=new[]{"transaction","header","metadata","summary"}[r[3]]}).ToArray()};
        var sourceMap=new BankTableMapping(0,1,2,null,"yyyy-MM-dd",".");
        var flexible=new ScriptedHandler(Call("inspect_document","flex0",new{}),
            Call("create_source_plan","flex1",PlanArgs(plan[..3])),
            Call("create_source_plan","flex2",PlanArgs(plan)),
            Call("test_interpretation","flex3",Args(sourceMap)),
            Call("report_document","flex4",new{documentType="bank_statement",ambiguous=false,classificationLocation=(object?)null,facts=Array.Empty<object>()}),
            Answer("Originalets båda blad är tolkade för granskning."));
        using var flexibleClient=new HttpClient(flexible);
        var interpreted=await new BankFormatAiProposer(config,new Factory(flexibleClient)).AnalyzeAsync([],null,today,CancellationToken.None,null,"Analysera originalet",null,null,[],irregular,".xlsx");
        Check(interpreted.Proposal is {Mapping.SourceRanges:not null,Headers:not null}&&interpreted.Transactions?.Count==2,"AI can create a locally validated import proposal without a legacy candidate");
        Check(interpreted.Attempts.Any(a=>a.Result=="unclassified_source_rows"),"unclassified second sheet rejected before successful proposal");
        Check(interpreted.Proposal!.Mapping.SourceRanges!.Length==plan.Length,"the reviewed source plan travels with the proposed mapping");
        var replayed=BankSourcePlan.Select(irregular,".xlsx",interpreted.Proposal.Signature,interpreted.Proposal.Mapping);
        Check(replayed.Table is not null&&BankTableImport.Project(replayed.Table,interpreted.Proposal.Mapping,today) is {Error:null,Count:2},"preview and import can replay exact original");
        Check(BankSourcePlan.Select(irregular,".xlsx","different",interpreted.Proposal.Mapping).Table is null,"signature binds source plan to original");
        var excludedPlan=plan.Select(r=>r.ToArray()).ToArray();excludedPlan[^1][3]=3;
        var excludedTable=BankSourcePlan.Build(irregular,".xlsx",excludedPlan).Table!;
        Check(BankTableImport.Project(excludedTable,sourceMap with {SourceRanges=excludedPlan},today).Error=="excluded_transaction_like_row","cannot discard a transaction-shaped populated row as a summary");
        Check(BankSourcePlan.Build(irregular,".xlsx",[..plan,plan[0]]).Error=="overlapping_source_ranges","cannot classify a source row twice");
        Check(BankTableImport.VerifiedIdentityKey(replayed.Table!,interpreted.Proposal.Mapping,Guid.NewGuid()) is null,"original-bound plans do not establish automatic binding");
        Check(!flexible.Requests[0].Contains("test_reader")&&flexible.Requests[0].Contains("create_source_plan"),"zero-shot analysis does not use the legacy table reader tool");

        var structuredWorkbook=TabularDocumentChecks.Workbook(TabularDocumentChecks.SyntheticRows);
        var structuredCandidates=BankDocumentReader.Candidates(structuredWorkbook,".xlsx");
        var workbookMap=new BankTableMapping(0,1,2,3,"yyyy-MM-dd",".");
        object Location(int row,int column)=>new{source=0,row,column,page=(int?)null};
        object Fact(string field,string value,object? location)=>new{field,value,location};
        object Report(string kind,string balance="900")=>new{documentType=kind,ambiguous=false,
            classificationLocation=Location(2,0),facts=new[]{
                Fact("issuer","Synthetic bank",Location(0,1)),
                Fact("currency","SEK",Location(1,1)),
                Fact("closing_balance",balance,Location(4,3)),
                Fact("period_end","2026-11-03",Location(4,0))}};
        var structured=new ScriptedHandler(Call("report_document","report1",Report("bank_statement","999")),
            Call("report_document","report2",Report("bank_statement")),
            Call("test_interpretation","map1",Args(workbookMap)),Answer("Förslaget är granskningsbart."));
        using var fourth=new HttpClient(structured);
        var extracted=await new BankFormatAiProposer(config,new Factory(fourth)).AnalyzeAsync(structuredCandidates,null,today,CancellationToken.None,null,"Analysera",null,null,[],structuredWorkbook,".xlsx");
        Check(extracted.Document is {DocumentType:"bank_statement",Ambiguous:false}&&extracted.Document.Facts.Count==4&&
            extracted.Document.Facts.All(f=>f.EvidenceStatus=="source_matched"),"structured extraction returns matching source facts");
        Check(extracted.Proposal?.Mapping==workbookMap&&extracted.Transactions is {Count:2,BalanceChecked:true},"transaction count and verification from local projection");
        Check(extracted.Attempts.Any(a=>a.Result=="evidence_mismatch")&&structured.Requests.Last().Contains("evidence_mismatch"),"wrong cell value is rejected before accepted report");
        var notBank=new ScriptedHandler(Call("report_document","report3",Report("invoice")),
            Call("test_interpretation","map2",Args(workbookMap)),Answer("Faktura."));
        using var fifth=new HttpClient(notBank);
        var nonBank=await new BankFormatAiProposer(config,new Factory(fifth)).AnalyzeAsync(structuredCandidates,null,today,CancellationToken.None,null,"Analysera",null,null,[],structuredWorkbook,".xlsx");
        Check(nonBank.Document?.DocumentType=="invoice"&&nonBank.Proposal is null&&nonBank.Transactions is null,"non-bank classification blocks AI bank proposal even if shape projects");
        var noReport=new ScriptedHandler(Call("test_interpretation","map3",Args(workbookMap)),Answer("Mappning."));
        using var sixth=new HttpClient(noReport);
        var absentReport=await new BankFormatAiProposer(config,new Factory(sixth)).AnalyzeAsync(structuredCandidates,null,today,CancellationToken.None,null,"Analysera",null,null,[],structuredWorkbook,".xlsx");
        Check(absentReport.Proposal is null&&absentReport.Document is null&&absentReport.Status=="report_missing","zero-shot must classify before returning proposal");

        var pdfReport=new{documentType="invoice",ambiguous=false,classificationLocation=new{source=(int?)null,row=(int?)null,column=(int?)null,page=1},
            facts=new[]{Fact("issuer","Synthetic supplier",new{source=(int?)null,row=(int?)null,column=(int?)null,page=1}),Fact("total_amount","1250.00",null)}};
        var genericHandler=new ScriptedHandler(Answer(JsonSerializer.Serialize(pdfReport)));
        using var seventh=new HttpClient(genericHandler);
        var general=await new DocumentIntelligenceAnalyzer(config,new Factory(seventh)).AnalyzeAsync(Encoding.UTF8.GetBytes("%PDF-synthetic"),".pdf",CancellationToken.None);
        Check(general.Status=="completed"&&general.Document is {DocumentType:"invoice"}&&general.Document.Facts.All(f=>f.EvidenceStatus=="model_reported"),"generic direct extraction remains preliminary without local cell corroboration");
        Check(genericHandler.Requests.Single().Contains("json_schema")&&genericHandler.Requests.Single().Contains("document_understanding"),"generic response uses the shared strict schema");

        var invalidDate=JsonSerializer.SerializeToElement(new{documentType="receipt",ambiguous=false,classificationLocation=(object?)null,
            facts=new[]{Fact("document_date","2026-02-31",null)}});
        Check(DocumentUnderstanding.Validate(invalidDate).Error=="invalid_value","invalid normalized date rejected");
        var duplicate=JsonSerializer.SerializeToElement(new{documentType="receipt",ambiguous=false,classificationLocation=(object?)null,
            facts=new[]{Fact("total_amount","10",null),Fact("total_amount","20",null)}});
        Check(DocumentUnderstanding.Validate(duplicate).Error=="duplicate_field","duplicate contradictory totals rejected");
        var outside=JsonSerializer.SerializeToElement(new{documentType="bank_statement",ambiguous=false,classificationLocation=(object?)null,
            facts=new[]{Fact("currency","SEK",Location(999,1))}});
        Check(DocumentUnderstanding.Validate(outside,TabularDocumentReader.Read(structuredWorkbook,".xlsx")).Error=="invalid_location","nonexistent source reference rejected");
        // A follow-up carries only authenticated same-original context, never a
        // client-provided transcript or global approved mapping.
        var continuation=new BankAnalysisContinuation(new EphemeralDataProtectionProvider());
        var caseId=Guid.NewGuid();var revision=Guid.NewGuid();var actor=Guid.NewGuid();
        var now=new DateTimeOffset(2026,12,17,12,0,0,TimeSpan.Zero);
        Check(continuation.TryRead(null,caseId,revision,actor,now,out var fresh)&&fresh.Length==0,"fresh analysis has no history");
        var token=continuation.Issue(caseId,revision,actor,now,fresh,"Kontrollera just skiftet",extracted);
        Check(continuation.TryRead(token,caseId,revision,actor,now.AddMinutes(1),out var prior)&&
            prior.Length==1&&prior[0].Question=="Kontrollera just skiftet"&&prior[0].Proposal?.Mapping==workbookMap,
            "continuation contains authenticated previous question and validated candidate");
        Check(!continuation.TryRead(token,Guid.NewGuid(),revision,actor,now,out _)&&
            !continuation.TryRead(token,caseId,Guid.NewGuid(),actor,now,out _)&&
            !continuation.TryRead(token,caseId,revision,Guid.NewGuid(),now,out _)&&
            !continuation.TryRead(token,caseId,revision,actor,now.AddMinutes(31),out _)&&
            !continuation.TryRead("invalid-token",caseId,revision,actor,now,out _),"continuation rejects cross-case, changed original, actor, expired and invalid token");
        for(var i=0;i<4;i++)
        {
            token=continuation.Issue(caseId,revision,actor,now,prior,"follow-up "+i,extracted);
            Check(continuation.TryRead(token,caseId,revision,actor,now,out prior),"protected history readable");
        }
        Check(prior.Length==3&&prior[0].Question=="follow-up 1"&&prior[2].Question=="follow-up 3","history bounded to latest three turns");
        var followHandler=new ScriptedHandler(Call("report_document","follow1",Report("bank_statement")),
            Call("test_interpretation","follow2",Args(workbookMap)),Answer("Kontrollerat på nytt."));
        using var followClient=new HttpClient(followHandler);
        var follow=await new BankFormatAiProposer(config,new Factory(followClient)).AnalyzeAsync(structuredCandidates,"Nordea",today,CancellationToken.None,null,
            JsonSerializer.Serialize(new{previousDiscussion=prior,request="Kontrollera igen"}),null,null,[],structuredWorkbook,".xlsx");
        Check(follow.Proposal?.Mapping==workbookMap&&followHandler.Requests.First().Contains("follow-up 3")&&
            followHandler.Requests.First().Contains("input_file")&&!followHandler.Requests.First().Contains("search_knowledge"),
            "follow-up reattaches original and revalidates without knowledge lookup");
        Check(DocumentBlindTestInput.Matches(structuredWorkbook,".xlsx")&&
            !DocumentBlindTestInput.Matches(structuredWorkbook,".docx")&&
            DocumentBlindTestInput.Matches("%PDF-synthetic"u8.ToArray(),".pdf")&&
            !DocumentBlindTestInput.Matches("%PDF-synthetic"u8.ToArray(),".png")&&
            !DocumentBlindTestInput.Matches(new byte[DocumentBlindTestInput.MaxBytes+1],".txt")&&
            !DocumentBlindTestInput.Matches(bytes,".exe"),"standalone document test validates envelope, size and format");
        // V3: genuine provider access is exercised separately by the staging canary.
        // This regression verifies orchestration and preservation, not AI quality.
        config["AccountingAI:DocumentAssistantEnabled"]="true";
        config["AccountingAI:DocumentModel"]="synthetic-v3-model";
        var assistantFixture=Encoding.UTF8.GetBytes("Kontohistorik;\nClearingnummer;6150\nBokdag;Belopp\n2026-01-01;20\n");
        var assistantHandler=new ScriptedHandler(
            Call("find_cells","v3find",new{query="Clearing",source=(int?)null}),
            Call("lookup_clearing","v3lookup",new{clearing="6150"}),
            Call("report_identity","v3identity",new{documentType="bank_statement",name="Handelsbanken",certainty="inferred",evidence="Clearingregistret identifierar institutet för kontot."}),
            Call("report_document","v3wrong",new{documentType="bank_statement",ambiguous=false,classificationLocation=(object?)null,facts=new[]{Fact("document_date","not-a-date",null)}}),
            JsonSerializer.Serialize(new{status="incomplete",model="synthetic-v3-model",usage=new{input_tokens=100,output_tokens=200,output_tokens_details=new{reasoning_tokens=180}},incomplete_details=new{reason="max_output_tokens"},output=Array.Empty<object>()}));
        using var v3client=new HttpClient(assistantHandler);
        var understood=await new DocumentAssistant(config,new Factory(v3client)).AnalyzeAsync(assistantFixture,".csv","Vilken bank?",CancellationToken.None);
        Check(understood.Identity is {Name:"Handelsbanken",Certainty:"inferred",SuggestedInstitute:"Handelsbanken",RegistryMatch:true}&&
              understood.Status=="incomplete"&&understood.Document is null&&understood.Diagnostics?.ReasoningTokens==180,
              "preliminary identity survives failed report and incomplete later response");
        Check(assistantHandler.Requests.First().Contains("synthetic-v3-model")&&assistantHandler.Requests.First().Contains("25000")&&
            assistantHandler.Requests.First().Contains("medium")&&!assistantHandler.Requests.First().Contains("test_interpretation")&&
            !assistantHandler.Requests.First().Contains("create_source_plan"),"V3 has separate model and no import tools");
        Check(assistantHandler.Requests.Last().Contains("Handelsbanken")&&assistantHandler.Requests.Last().Contains("invalid_value"),"AI receives reference lookup and fact diagnostics");
        var genericV3Handler=new ScriptedHandler(
            Call("report_identity","v3generic",new{documentType="invoice",name="Synthetic supplier",certainty="observed",evidence="The supplier is stated in the heading."}),
            Answer("Faktura från Synthetic supplier."));
        using var genericV3Client=new HttpClient(genericV3Handler);
        var genericV3=await new DocumentAssistant(config,new Factory(genericV3Client)).AnalyzeAsync("%PDF-synthetic"u8.ToArray(),".pdf","Vad är detta?",CancellationToken.None);
        Check(genericV3.Status=="completed"&&genericV3.Identity?.DocumentType=="invoice"&&genericV3.Identity.SuggestedInstitute is null,"general V3 assistant is not limited to banks");
        var transportError="HTTP400:"+JsonSerializer.Serialize(new{error=new{code="invalid_file",param="input[0].content[1].file_data",message="File parse failed"}});
        var fallbackHandler=new ScriptedHandler(transportError,
            Call("lookup_clearing","retrylookup",new{clearing="6150"}),
            Call("report_identity","retryidentity",new{documentType="bank_statement",name="Handelsbanken",certainty="inferred",evidence="Clearingnummer för kontot."}),
            Answer("Kontohistorik, sannolikt Handelsbanken."));
        using var fallbackClient=new HttpClient(fallbackHandler);
        var fallback=await new DocumentAssistant(config,new Factory(fallbackClient)).AnalyzeAsync(assistantFixture,".csv","Vilken bank?",CancellationToken.None);
        Check(fallback.Status=="completed"&&fallback.Identity?.SuggestedInstitute=="Handelsbanken"&&
            fallback.Diagnostics is {Requests:4,ProviderErrorCode:"invalid_file",SyntheticErrorMessage:null}&&
            fallbackHandler.Requests.First().Contains("\"file_data\"")&&!fallbackHandler.Requests[1].Contains("\"file_data\""),
            "technical file rejection retries against decoded original and preserves safe metrics");
        var safetyHandler=new ScriptedHandler("HTTP400:"+JsonSerializer.Serialize(new{error=new{code="invalid_file",param="input[0].content[1].file_data",message="Content policy violation"}}));
        using var safetyClient=new HttpClient(safetyHandler);
        var safety=await new DocumentAssistant(config,new Factory(safetyClient)).AnalyzeAsync(assistantFixture,".csv","Vilken bank?",CancellationToken.None);
        Check(safety.Status=="provider_400"&&safety.Diagnostics is {Requests:1,ProviderErrorCode:"content_policy_violation"}&&safetyHandler.Requests.Count==1,
            "policy rejection never triggers alternate transport");
        var v3token=continuation.IssueUnderstanding(caseId,revision,actor,now,[], "Vilken bank?",understood);
        Check(continuation.TryRead(v3token,caseId,revision,actor,now,out var v3prior)&&v3prior[0].Identity?.SuggestedInstitute=="Handelsbanken",
            "identity context is protected and case bound");
        Check(!continuation.TryRead(v3token,Guid.NewGuid(),revision,actor,now,out _),"no cross-case V3 conversation");
        Check(!BankIntakeEndpoints.BlindTest(config),"blind test is opt-in");
        config["AccountingAI:DocumentIntelligenceBlindTestEnabled"]="true";
        Check(BankIntakeEndpoints.BlindTest(config),"explicit blind test switch");
        Console.WriteLine("Bank agent, zero-shot, continuation and structured document extraction checks passed.");
    }
}
