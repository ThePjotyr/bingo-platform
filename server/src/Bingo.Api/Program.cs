using System.Net;
using Bingo.Api.Cli;
using Bingo.Api.Data;
using Bingo.Api.Domain;
using Bingo.Api.Features.Admin;
using Bingo.Api.Features.Auth;
using Bingo.Api.Features.Entries;
using Bingo.Api.Features.Invites;
using Bingo.Api.Features.Leaderboards;
using Bingo.Api.Features.Rooms;
using Bingo.Api.Features.Schedules;
using Bingo.Api.Features.Sessions;
using Bingo.Api.Options;
using Bingo.Api.Realtime;
using Bingo.Api.Scheduling;
using Bingo.Api.Security;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

var builder = WebApplication.CreateBuilder(args);

var bingoOptions = new BingoOptions();
builder.Configuration.GetSection(BingoOptions.SectionName).Bind(bingoOptions);
ApplyEnvOverrides(bingoOptions);

builder.Services.Configure<BingoOptions>(o =>
{
    o.DataDir = bingoOptions.DataDir;
    o.PublicOrigin = bingoOptions.PublicOrigin;
    o.DefaultTimeZone = bingoOptions.DefaultTimeZone;
    o.AllowRoomCreation = bingoOptions.AllowRoomCreation;
    o.BackupKeep = bingoOptions.BackupKeep;
    o.AdminUsername = bingoOptions.AdminUsername;
    o.AdminPassword = bingoOptions.AdminPassword;
});

var isTesting = builder.Environment.IsEnvironment("Testing");
var isCliMode = args.Length > 0 && string.Equals(args[0], "cli", StringComparison.OrdinalIgnoreCase);

if (isCliMode && (args.Length == 1 || args[1] is "help" or "--help" or "-h"))
{
    ConsoleCommands.PrintHelp();
    return;
}

if (!isTesting)
{
    Directory.CreateDirectory(bingoOptions.DataDir);
    var keysDir = Path.Combine(bingoOptions.DataDir, "keys");
    Directory.CreateDirectory(keysDir);

    builder.Services.AddDataProtection()
        .SetApplicationName("BingoPlatform")
        .PersistKeysToFileSystem(new DirectoryInfo(keysDir));

    var dbPath = Path.Combine(bingoOptions.DataDir, "bingo.db");
    builder.Services.AddDbContext<BingoDbContext>(o =>
        o.UseSqlite($"Data Source={dbPath}", s => s.UseQuerySplittingBehavior(QuerySplittingBehavior.SplitQuery)));
}

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddBingoAuth(bingoOptions, builder.Environment);
builder.Services.AddSignalR();
builder.Services.AddScoped<SessionService>();
builder.Services.AddSingleton<SessionScheduler>();

if (!isTesting && !isCliMode)
{
    builder.Services.AddHostedService(sp => sp.GetRequiredService<SessionScheduler>());
}

builder.Services.AddHealthChecks()
    .AddCheck("db", () => Microsoft.Extensions.Diagnostics.HealthChecks.HealthCheckResult.Healthy());

builder.Services.Configure<ForwardedHeadersOptions>(o =>
{
    o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    o.KnownProxies.Add(IPAddress.Loopback);
    o.KnownProxies.Add(IPAddress.IPv6Loopback);
    if (IPAddress.TryParse("172.18.0.1", out var dockerHost))
    {
        o.KnownProxies.Add(dockerHost);
    }
});

var app = builder.Build();

await InitializeDatabaseAsync(app.Services, isTesting);

if (isCliMode)
{
    var exitCode = await ConsoleCommands.RunAsync(app.Services, args[1..]);
    Environment.ExitCode = exitCode;
    return;
}

await BootstrapAdminAsync(app.Services);

app.UseForwardedHeaders();
var hasWebRoot = !string.IsNullOrEmpty(app.Environment.WebRootPath) && Directory.Exists(app.Environment.WebRootPath);
if (hasWebRoot)
{
    app.UseDefaultFiles();
    app.UseStaticFiles();
}

app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();
app.UseBingoCsrfGuard();

app.MapHealthChecks("/health/live");
app.MapGet("/health/ready", async (BingoDbContext db, CancellationToken ct) =>
{
    var ok = await db.Database.CanConnectAsync(ct);
    return ok ? Results.Ok(new { status = "ready" }) : Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
});

app.MapAuthEndpoints();
app.MapRoomEndpoints();
app.MapEntryEndpoints();
app.MapInviteEndpoints();
app.MapScheduleEndpoints();
app.MapSessionEndpoints();
app.MapLeaderboardEndpoints();
app.MapAdminEndpoints();

app.MapHub<RoomHub>("/hubs/room");

app.Map("/api/{**catchAll}", () => Results.NotFound());
if (hasWebRoot)
{
    app.MapFallbackToFile("/login", "index.html");
    app.MapFallbackToFile("/register", "index.html");
    app.MapFallbackToFile("/join/{**rest}", "index.html");
    app.MapFallbackToFile("/rooms/{**rest}", "index.html");
    app.MapFallbackToFile("/leaderboard", "index.html");
    app.MapFallbackToFile("/admin", "index.html");
}

await app.RunAsync();

static void ApplyEnvOverrides(BingoOptions o)
{
    if (Environment.GetEnvironmentVariable("BINGO_DATA_DIR") is { Length: > 0 } dataDir)
    {
        o.DataDir = dataDir;
    }

    if (Environment.GetEnvironmentVariable("BINGO_PUBLIC_ORIGIN") is { Length: > 0 } origin)
    {
        o.PublicOrigin = origin;
    }

    if (Environment.GetEnvironmentVariable("BINGO_TIMEZONE") is { Length: > 0 } tz)
    {
        o.DefaultTimeZone = tz;
    }

    if (Environment.GetEnvironmentVariable("BINGO_ALLOW_ROOM_CREATION") is { Length: > 0 } allowCreate)
    {
        o.AllowRoomCreation = allowCreate is "1" or "true" or "TRUE";
    }

    if (int.TryParse(Environment.GetEnvironmentVariable("BINGO_BACKUP_KEEP"), out var keep) && keep > 0)
    {
        o.BackupKeep = keep;
    }

    if (Environment.GetEnvironmentVariable("BINGO_ADMIN_USERNAME") is { Length: > 0 } adminUser)
    {
        o.AdminUsername = adminUser;
    }

    if (Environment.GetEnvironmentVariable("BINGO_ADMIN_PASSWORD") is { Length: > 0 } adminPass)
    {
        o.AdminPassword = adminPass;
    }
}

static async Task InitializeDatabaseAsync(IServiceProvider services, bool isTesting)
{
    using var scope = services.CreateScope();
    var db = scope.ServiceProvider.GetRequiredService<BingoDbContext>();

    if (isTesting)
    {
        await db.Database.EnsureCreatedAsync();
        await db.Database.ExecuteSqlRawAsync("PRAGMA foreign_keys=ON;");
        return;
    }

    await db.Database.MigrateAsync();
    await db.Database.ExecuteSqlRawAsync("PRAGMA journal_mode=WAL; PRAGMA foreign_keys=ON; PRAGMA busy_timeout=5000;");
}

static async Task BootstrapAdminAsync(IServiceProvider services)
{
    using var scope = services.CreateScope();
    var opts = scope.ServiceProvider.GetRequiredService<IOptions<BingoOptions>>().Value;
    if (string.IsNullOrWhiteSpace(opts.AdminUsername) || string.IsNullOrWhiteSpace(opts.AdminPassword))
    {
        return;
    }

    var db = scope.ServiceProvider.GetRequiredService<BingoDbContext>();
    if (await db.Users.AnyAsync(u => u.IsAdmin))
    {
        return;
    }

    var username = opts.AdminUsername.Trim();
    var normalized = username.ToUpperInvariant();
    if (await db.Users.AnyAsync(u => u.NormalizedUsername == normalized))
    {
        return;
    }

    var time = scope.ServiceProvider.GetRequiredService<TimeProvider>();
    db.Users.Add(new User
    {
        Username = username,
        NormalizedUsername = normalized,
        DisplayName = username,
        PasswordHash = PasswordHasher.Hash(opts.AdminPassword),
        SecurityStamp = Guid.NewGuid().ToString("N"),
        IsAdmin = true,
        CreatedAt = time.GetUtcNow().UtcDateTime,
    });
    await db.SaveChangesAsync();
}

public partial class Program;
