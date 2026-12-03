using Taxora.Api.Composition;

var mode = StartupMaintenance.ParseMode(args);
var builder = StartupMaintenance.CreateBuilder(args, mode);

if (mode != StartupMaintenance.Mode.Normal)
{
    await StartupMaintenance.RunAsync(builder, mode);
    return;
}

var settings = builder.AddTaxoraServices();
var app = builder.Build();

app.UseTaxoraPipeline(settings);
await app.InitializeTaxoraDatabaseAsync();
app.MapTaxoraEndpoints(settings);

app.Run();
