using Taxora.Api.Composition;

var mode = StartupMaintenance.ParseMode(args);
var builder = StartupMaintenance.CreateBuilder(args, mode);

if (mode != StartupMaintenance.Mode.Normal)
{
    await StartupMaintenance.RunAsync(builder, mode);
    return;
}

// A maintenance deployment has no database access or hosted workers.
// Only the exact staging environment can enter this mode.
if (builder.Configuration.GetValue<bool>("Staging:AccountingMaintenance"))
{
    if (builder.Configuration["RAILWAY_ENVIRONMENT_ID"] != "77a0b6e9-011c-45c5-8ece-41a4e8c7c2fe" ||
        string.IsNullOrWhiteSpace(builder.Configuration["Staging:PreviewPassword"]))
        throw new InvalidOperationException("Accounting maintenance is restricted to staging.");
    var maintenance = builder.Build();
    maintenance.MapGet("/api/health", () => Results.Ok(new { status = "maintenance" }));
    maintenance.MapFallback(() => Results.Text("Taxora staging underhall",statusCode:503));
    Console.WriteLine("ACCOUNTING_MAINTENANCE_NO_WRITERS");
    maintenance.Run();
    return;
}

var settings = builder.AddTaxoraServices();
var app = builder.Build();

app.UseTaxoraPipeline(settings);
await app.InitializeTaxoraDatabaseAsync();
app.MapTaxoraEndpoints(settings);

app.Run();
