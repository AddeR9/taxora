#:package Aspire.Hosting.AppHost@17.0.1
#:package Aspire.Hosting.Dotnet@17.0.1

var builder = DistributedApplication.CreateBuilder(args);
var taxoraDb = builder.AddConnectionString("TaxoraDb");

builder.AddDotnetProject("api", "api/Taxora.Api/Taxora.Api.csproj", options =>
{
    options.ExcludeLaunchProfile = true;
    options.ExcludeKestrelEndpoints = true;
})
    .WithReference(taxoraDb)
    .WithHttpEndpoint(port: 5080, name: "http")
    .WithExternalHttpEndpoints()
    .WithEnvironment("ASPNETCORE_ENVIRONMENT", "Development");

builder.Build().Run();