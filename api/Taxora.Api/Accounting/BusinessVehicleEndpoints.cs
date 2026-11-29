using System.Security.Claims;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Taxora.Api.Data;

namespace Taxora.Api.Accounting;

public static class BusinessVehicleEndpoints
{
    public sealed record CreateInput(string? Registration,string? Model,bool Confirmed);
    internal static string? NormalizeRegistration(string? value)
    {
        var normalized=value?.Trim().Replace(" ","").ToUpperInvariant();
        return normalized is {Length:6} && Regex.IsMatch(normalized,@"^[A-Z]{3}[0-9]{2}[0-9A-Z]$") ? normalized:null;
    }
    private static async Task<(Guid User,Guid Organization)?> Owner(HttpContext http,TaxoraDb db,CancellationToken ct)
    {
        if(!Guid.TryParse(http.User.FindFirstValue(ClaimTypes.NameIdentifier),out var user))return null;
        var memberships=await db.OrganizationMembers.AsNoTracking().Where(m=>m.UserId==user).Take(2).ToListAsync(ct);
        if(memberships.Count!=1 || memberships[0].Role is not ("owner" or "admin"))return null;
        return (user,memberships[0].OrganizationId);
    }
    private static object Dto(BusinessVehicle v)=>new {v.Id,v.Registration,v.Model,v.CreatedAt};
    public static void MapBusinessVehicleEndpoints(this WebApplication app)
    {
        var api=app.MapGroup("/api/business-vehicles").RequireAuthorization();
        api.MapGet("",async(HttpContext http,TaxoraDb db,CancellationToken ct)=>
        {
            var owner=await Owner(http,db,ct);
            if(owner is null)return Results.StatusCode(403);
            http.Response.Headers.CacheControl="no-store";
            var vehicles=await db.BusinessVehicles.AsNoTracking().Where(v=>v.OrganizationId==owner.Value.Organization)
                .OrderBy(v=>v.Registration).ToListAsync(ct);
            return Results.Ok(vehicles.Select(Dto));
        });
        api.MapPost("",async(CreateInput input,HttpContext http,TaxoraDb db,IAntiforgery csrf,CancellationToken ct)=>
        {
            var owner=await Owner(http,db,ct);
            if(owner is null)return Results.StatusCode(403);
            http.Response.Headers.CacheControl="no-store";
            if(!await csrf.IsRequestValidAsync(http)||!input.Confirmed)return Results.BadRequest();
            var registration=NormalizeRegistration(input.Registration);
            var model=string.IsNullOrWhiteSpace(input.Model)?null:input.Model.Trim();
            if(registration is null||model is {Length:>60}||model?.Any(char.IsControl)==true)
                return Results.BadRequest(new {message="Ange ett giltigt svenskt registreringsnummer."});
            var vehicle=new BusinessVehicle {OrganizationId=owner.Value.Organization,CreatedByUserId=owner.Value.User,
                Registration=registration,Model=model};
            db.BusinessVehicles.Add(vehicle);
            try{await db.SaveChangesAsync(ct);}
            catch(DbUpdateException ex) when(ex.InnerException is PostgresException {SqlState:"23505"})
            {return Results.Conflict(new {message="Fordonet finns redan i registret."});}
            return Results.Ok(Dto(vehicle));
        }).RequireRateLimiting("profile-update");
    }
}
