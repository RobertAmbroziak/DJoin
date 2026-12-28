using Microsoft.AspNetCore.DataProtection;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using DJoin.Api;
using DJoin.Api.Data;
using DJoin.Api.Hubs;
using DJoin.Api.Services;

var builder = WebApplication.CreateBuilder(args);

// ---- baza: SqlServer (domyślnie LocalDB) albo Postgres – wybór w appsettings: Database:Provider ----
var provider = builder.Configuration["Database:Provider"] ?? "SqlServer";
builder.Services.AddDbContext<AppDb>(o =>
{
    if (provider.Equals("Postgres", StringComparison.OrdinalIgnoreCase))
        o.UseNpgsql(builder.Configuration.GetConnectionString("Postgres"));
    else
        o.UseSqlServer(builder.Configuration.GetConnectionString("SqlServer"));
});

var enumConverter = new JsonStringEnumConverter(JsonNamingPolicy.CamelCase);
builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.Converters.Add(enumConverter));
builder.Services.AddSignalR().AddJsonProtocol(o => o.PayloadSerializerOptions.Converters.Add(enumConverter));

builder.Services.AddDataProtection().SetApplicationName("DJoin");
builder.Services.AddMemoryCache();
builder.Services.AddProblemDetails();

builder.Services.AddSingleton(new HttpClient(new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(5) })
{
    Timeout = TimeSpan.FromSeconds(15)
});
builder.Services.AddSingleton<SettingsService>();
builder.Services.AddSingleton<YouTubeService>();
builder.Services.AddSingleton<SpotifyService>();
builder.Services.AddSingleton<PushService>();
builder.Services.AddSingleton<SessionLocks>();
builder.Services.AddSingleton<PartyNotifier>();
builder.Services.AddScoped<PartyService>();
builder.Services.AddHostedService<PlaybackMonitor>();

var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    // MVP: schemat tworzony automatycznie (bez migracji, bo różne providery)
    await scope.ServiceProvider.GetRequiredService<AppDb>().Database.EnsureCreatedAsync();
}

// błędy biznesowe -> JSON { error }
app.Use(async (ctx, next) =>
{
    try { await next(); }
    catch (AppException ex) when (!ctx.Response.HasStarted)
    {
        ctx.Response.StatusCode = ex.Status;
        await ctx.Response.WriteAsJsonAsync(new { error = ex.Message });
    }
    catch (HttpRequestException ex) when (!ctx.Response.HasStarted)
    {
        app.Logger.LogWarning(ex, "Zewnętrzne API");
        ctx.Response.StatusCode = 502;
        await ctx.Response.WriteAsJsonAsync(new { error = "Zewnętrzna usługa nie odpowiada." });
    }
});

app.UseDefaultFiles();
app.UseStaticFiles();

app.MapPartyApi();
app.MapHub<PartyHub>("/hubs/party");
app.MapFallbackToFile("index.html");

app.Run();

