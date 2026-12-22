using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using Taxora.Api.Accounting;

internal static class TabularDocumentChecks
{
    private static void Check(bool condition,string message)
    {if(!condition)throw new InvalidOperationException(message);}

    // Synthetic workbook: valid OOXML, inline text only, no customer-specific template.
    internal static byte[] Workbook(params string[][][] worksheets)
    {
        XNamespace main="http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        XNamespace documentRel="http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        XNamespace packageRel="http://schemas.openxmlformats.org/package/2006/relationships";
        XNamespace types="http://schemas.openxmlformats.org/package/2006/content-types";
        using var buffer=new MemoryStream();
        using(var zip=new ZipArchive(buffer,ZipArchiveMode.Create,true))
        {
            void Write(string path,XElement xml)
            {using var stream=zip.CreateEntry(path).Open();new XDocument(xml).Save(stream);}
            Write("[Content_Types].xml",new XElement(types+"Types",
                new XElement(types+"Default",new XAttribute("Extension","rels"),new XAttribute("ContentType","application/vnd.openxmlformats-package.relationships+xml")),
                new XElement(types+"Default",new XAttribute("Extension","xml"),new XAttribute("ContentType","application/xml")),
                new XElement(types+"Override",new XAttribute("PartName","/xl/workbook.xml"),new XAttribute("ContentType","application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml")),
                worksheets.Select((_,i)=>new XElement(types+"Override",new XAttribute("PartName",$"/xl/worksheets/sheet{i+1}.xml"),new XAttribute("ContentType","application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml")))));
            Write("_rels/.rels",new XElement(packageRel+"Relationships",
                new XElement(packageRel+"Relationship",new XAttribute("Id","rId1"),new XAttribute("Type",documentRel.NamespaceName+"/officeDocument"),new XAttribute("Target","xl/workbook.xml"))));
            Write("xl/workbook.xml",new XElement(main+"workbook",new XAttribute(XNamespace.Xmlns+"r",documentRel.NamespaceName),
                new XElement(main+"sheets",worksheets.Select((_,i)=>new XElement(main+"sheet",new XAttribute("name",$"Synthetic {i+1}"),new XAttribute("sheetId",i+1),new XAttribute(documentRel+"id",$"rId{i+1}"))))));
            Write("xl/_rels/workbook.xml.rels",new XElement(packageRel+"Relationships",worksheets.Select((_,i)=>
                new XElement(packageRel+"Relationship",new XAttribute("Id",$"rId{i+1}"),new XAttribute("Type",documentRel.NamespaceName+"/worksheet"),new XAttribute("Target",$"worksheets/sheet{i+1}.xml")))));
            for(int i=0;i<worksheets.Length;i++)
            {
                var rows=worksheets[i];
                var sheetRows=rows.Select((row,ri)=>
                {
                    var cells=row.Select((cell,ci)=>new XElement(main+"c",new XAttribute("r",$"{(char)('A'+ci)}{ri+1}"),new XAttribute("t","inlineStr"),
                        new XElement(main+"is",new XElement(main+"t",cell))));
                    return new XElement(main+"row",new XAttribute("r",ri+1),cells);
                });
                Write($"xl/worksheets/sheet{i+1}.xml",new XElement(main+"worksheet",new XElement(main+"sheetData",sheetRows)));
            }
        }
        return buffer.ToArray();
    }

    internal static string[][] SyntheticRows=>
    [
        ["Bank","Synthetic bank","",""],
        ["Valuta","SEK","",""],
        ["Händelsedatum","Vad hände","Förändring","Kontoställning"],
        ["2026-11-02","Fixture A","-200","800"],
        ["2026-11-03","Fixture B","100","900"]
    ];

    public static void Run()
    {
        var rows=SyntheticRows;
        var bytes=Workbook(rows,[]);
        var document=TabularDocumentReader.Read(bytes,".xlsx");
        Check(document.Error is null&&document.Sources.Length==2,"all worksheets decoded, including an empty sheet");
        Check(document.Sources[0].PopulatedRows==5&&document.Sources[1].PopulatedRows==0,"source coverage distinguishes populated and empty sheets");
        var window=TabularDocumentReader.ReadWindow(document,0,2,2,0,4);
        Check(window is not null&&window.Rows[0].Row==2&&window.Rows[0].Cells[0].Value=="Händelsedatum"&&
            window.Rows[1].Cells[2].Value=="-200","unknown headers and actual indexed cells available");
        Check(TabularDocumentReader.ReadWindow(document,0,2,13,0,4) is null,"window size bounded");
        Check(TabularDocumentReader.ReadWindow(document,99,0,1,0,1) is null,"no other source access");
        var table=BankDocumentReader.Candidates(bytes,".xlsx").Single();
        Check(table.Headers[0]=="händelsedatum"&&table.Rows.Length==2&&
            table.Layout.Contains("metadata")&&table.Layout.Contains("single-populated-sheet"),"generic recognized prefix and blank worksheet handled");
        Check(BankDocumentReader.Select(bytes,".xlsx",table.Signature)?.Signature==table.Signature,"generic workbook candidate replayable");
        var mapping=new BankTableMapping(0,1,2,3,"yyyy-MM-dd",".");
        Check(BankTableImport.Project(table,mapping,new DateOnly(2026,12,18)) is {Error:null,Count:2},"all transactions projected with unfamiliar column names");
        var multi=Workbook(rows,[["Other populated sheet"]]);
        Check(TabularDocumentReader.Read(multi,".xlsx").Sources.Length==2,"multiple populated worksheets available for analysis");
        Check(BankDocumentReader.Read(multi,".xlsx").Error=="multiple_populated_sheets","no silent partial import of multiple populated sheets");
        string[][] unknownRows=[["Unknown preamble"],..rows];
        var unknown=Workbook(unknownRows);
        Check(TabularDocumentReader.Read(unknown,".xlsx").Sources.Length==1&&BankDocumentReader.Candidates(unknown,".xlsx").Length==0,"unknown preamble inspectable but never silently discarded");
        string[][] malformedRows=[..rows,["unparsed","entry","", ""]];
        var malformed=Workbook(malformedRows);
        var malformedTable=BankDocumentReader.Candidates(malformed,".xlsx").Single();
        Check(BankTableImport.Project(malformedTable,mapping,new DateOnly(2026,12,18)).Error=="invalid_row","malformed populated row not discarded");
        var csv=Encoding.UTF8.GetBytes("sep=;\nDatum;Text;Belopp\n"+string.Join("\n",Enumerable.Range(1,30).Select(i=>$"2026-11-01;Fixture {i};1")));
        var csvDoc=TabularDocumentReader.Read(csv,".csv");
        var later=TabularDocumentReader.ReadWindow(csvDoc,0,25,1,1,2);
        Check(later is not null&&later.Rows.Single().Cells[0].Value=="Fixture 25","later CSV records accessed beyond initial preview");
        var longCell=TabularDocumentReader.Read(Encoding.UTF8.GetBytes("sep=;\na;b;c\n1;"+new string('x',200)+";3"),".csv");
        Check(TabularDocumentReader.ReadWindow(longCell,0,1,1,1,1)?.Rows[0].Cells[0] is {Truncated:true,Value:{Length:160}},"cell preview truncation explicit");
        Console.WriteLine("Generic tabular source, window, workbook replay and coverage checks passed.");
    }
}
