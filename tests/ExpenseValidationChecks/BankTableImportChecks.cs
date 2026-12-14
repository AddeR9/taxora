using System.Text;
using Taxora.Api.Accounting;
internal static class BankTableImportChecks
{
    public static void Run()
    {
        void Check(bool ok,string name){if(!ok)throw new Exception("Failed: "+name);}
        var today=new DateOnly(2026,12,14);
        var data="Bokföringsdag;Text;Belopp;Saldo\n2026-11-02;Glimra;-200,00;800,00\n2026-11-04;Uber;1200,00;2000,00";
        BankTableRead Read(string csv)=>BankTableImport.Read(Encoding.UTF8.GetBytes(csv),".csv");
        var table=Read(data).Table!;
        var map=BankTableImport.Suggest(table)!;
        var parsed=BankTableImport.Project(table,map,today);
        Check(parsed.Error is null&&parsed.Start==new DateOnly(2026,11,2)&&parsed.End==new DateOnly(2026,11,4)&&parsed.Count==2,"derive observed span");
        Check(Read(data.Replace("Glimra","Circle K").Replace("Uber","Bolt")).Table?.Signature==table.Signature,"structural identity not merchant");
        Check(Read(data.Replace("Text","Description")).Table?.Signature!=table.Signature,"changed headers new structure");
        Check(BankTableImport.Project(Read(data.Replace("2000,00","2001,00")).Table!,map,today).Error=="balance_mismatch","balance conflict fails whole file");
        Check(BankTableImport.Project(Read(data.Replace("-200,00","-200,001")).Table!,map,today).Error=="invalid_row","no silent rounding");
        Check(Read(data+"\nbad;row").Table is null,"no discarded malformed row");
        Check(BankTableImport.Project(table,map with {Amount=map.Date},today).Error=="invalid_mapping","duplicate column blocked");
        Check(BankTableImport.Project(table,map with {DecimalMark="."},today).Error=="invalid_row","explicit numeric culture");
        Check(Read("Date;Text;Amount\n2026-11-02;\"Taxi; fee\";-2").Table?.Rows[0][1]=="Taxi; fee","quoted delimiter preserved");
        Console.WriteLine("Bank table mapping and observed period checks passed.");
    }
}
