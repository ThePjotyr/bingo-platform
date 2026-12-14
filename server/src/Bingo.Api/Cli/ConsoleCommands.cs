using System.Security.Cryptography;
using Bingo.Api.Data;
using Bingo.Api.Domain;
using Bingo.Api.Features.Invites;
using Bingo.Api.Features.Sessions;
using Bingo.Api.Options;
using Bingo.Api.Security;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Bingo.Api.Cli;

public static class ConsoleCommands
{
    public static async Task<int> RunAsync(IServiceProvider services, string[] args)
    {
        if (args.Length == 0 || args[0] is "help" or "--help" or "-h")
        {
            PrintHelp();
            return 0;
        }

        using var scope = services.CreateScope();
        var sp = scope.ServiceProvider;
        var db = sp.GetRequiredService<BingoDbContext>();
        var opts = sp.GetRequiredService<IOptions<BingoOptions>>().Value;
        var time = sp.GetRequiredService<TimeProvider>();

        var cmd = args[0].ToLowerInvariant();
        switch (cmd)
        {
            case "status":
                return await StatusAsync(db, opts);
            case "backup":
                return Backup(db, opts, time);
            case "user":
                return await HandleUserAsync(db, time, args[1..]);
            case "admin":
                return await HandleAdminAsync(db, args[1..]);
            case "invite":
                return await HandleInviteAsync(db, time, args[1..]);
            case "session":
                return await HandleSessionAsync(sp, db, args[1..]);
            case "history":
                return await HandleHistoryAsync(db, args[1..]);
            default:
                Console.Error.WriteLine($"Unknown command '{args[0]}'. Run 'help' for usage.");
                return 2;
        }
    }

    public static void PrintHelp()
    {
        Console.WriteLine("""
            Bingo Console Commands:
              help                                            Show this help
              status                                          Show database path and entity counts
              backup                                          Create an online SQLite backup
              user create <username> [--admin] [--password P] [--display N]
              user password <username> [--password P]         Reset a user's password
              admin grant <username>                          Grant admin role
              admin revoke <username>                         Revoke admin role
              invite create <room-slug> [--uses N] [--days N] Create a room invite code
              session open <room-slug>                        Open a session now
              session close <room-slug>                       Close the open session
              history clear <room-slug|--all> [--include-open] Clear past sessions & results
            """);
    }

    private static async Task<int> StatusAsync(BingoDbContext db, BingoOptions opts)
    {
        var users = await db.Users.CountAsync();
        var rooms = await db.Rooms.CountAsync(r => !r.Archived);
        var open = await db.Sessions.CountAsync(s => s.Status == SessionStatus.Open);
        Console.WriteLine($"DataDir: {Path.GetFullPath(opts.DataDir)}");
        Console.WriteLine($"Users: {users} | Active rooms: {rooms} | Open sessions: {open}");
        return 0;
    }

    private static int Backup(BingoDbContext db, BingoOptions opts, TimeProvider time)
    {
        var backupsDir = Path.Combine(opts.DataDir, "backups");
        Directory.CreateDirectory(backupsDir);

        var stamp = time.GetUtcNow().UtcDateTime.ToString("yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture);
        var destPath = Path.Combine(backupsDir, $"bingo-{stamp}.db");

        var sourceConn = (SqliteConnection)db.Database.GetDbConnection();
        if (sourceConn.State != System.Data.ConnectionState.Open)
        {
            sourceConn.Open();
        }

        using (var destConn = new SqliteConnection($"Data Source={destPath}"))
        {
            destConn.Open();
            sourceConn.BackupDatabase(destConn);
        }

        Console.WriteLine($"Backup written: {destPath}");

        var keep = Math.Max(1, opts.BackupKeep);
        var oldFiles = new DirectoryInfo(backupsDir)
            .GetFiles("bingo-*.db")
            .OrderByDescending(f => f.Name, StringComparer.Ordinal)
            .Skip(keep)
            .ToList();

        foreach (var file in oldFiles)
        {
            file.Delete();
        }

        return 0;
    }

    private static async Task<int> HandleUserAsync(BingoDbContext db, TimeProvider time, string[] args)
    {
        if (args.Length < 2)
        {
            Console.Error.WriteLine("Usage: user create|password <username> ...");
            return 2;
        }

        var sub = args[0].ToLowerInvariant();
        var username = args[1].Trim();
        var normalized = username.ToUpperInvariant();

        if (sub == "create")
        {
            var isAdmin = args.Contains("--admin");
            var password = ReadOption(args, "--password") ?? GenerateRandomPassword();
            var display = ReadOption(args, "--display") ?? username;

            if (await db.Users.AnyAsync(u => u.NormalizedUsername == normalized))
            {
                Console.Error.WriteLine($"User '{username}' already exists.");
                return 1;
            }

            db.Users.Add(new User
            {
                Username = username,
                NormalizedUsername = normalized,
                DisplayName = display,
                PasswordHash = PasswordHasher.Hash(password),
                SecurityStamp = Guid.NewGuid().ToString("N"),
                IsAdmin = isAdmin,
                CreatedAt = time.GetUtcNow().UtcDateTime,
            });
            await db.SaveChangesAsync();
            Console.WriteLine($"Created user '{username}' (admin={isAdmin}). Password: {password}");
            return 0;
        }

        if (sub == "password")
        {
            var user = await db.Users.FirstOrDefaultAsync(u => u.NormalizedUsername == normalized);
            if (user is null)
            {
                Console.Error.WriteLine($"User '{username}' not found.");
                return 1;
            }

            var password = ReadOption(args, "--password") ?? GenerateRandomPassword();
            user.PasswordHash = PasswordHasher.Hash(password);
            user.SecurityStamp = Guid.NewGuid().ToString("N");
            await db.SaveChangesAsync();
            Console.WriteLine($"Updated password for '{username}'. Password: {password}");
            return 0;
        }

        Console.Error.WriteLine($"Unknown user subcommand '{sub}'.");
        return 2;
    }

    private static async Task<int> HandleAdminAsync(BingoDbContext db, string[] args)
    {
        if (args.Length < 2)
        {
            Console.Error.WriteLine("Usage: admin grant|revoke <username>");
            return 2;
        }

        var sub = args[0].ToLowerInvariant();
        var normalized = args[1].Trim().ToUpperInvariant();
        var user = await db.Users.FirstOrDefaultAsync(u => u.NormalizedUsername == normalized);
        if (user is null)
        {
            Console.Error.WriteLine($"User '{args[1]}' not found.");
            return 1;
        }

        user.IsAdmin = sub switch
        {
            "grant" => true,
            "revoke" => false,
            _ => throw new ArgumentException($"Unknown subcommand '{sub}'."),
        };
        user.SecurityStamp = Guid.NewGuid().ToString("N");
        await db.SaveChangesAsync();
        Console.WriteLine($"User '{user.Username}' admin={user.IsAdmin}.");
        return 0;
    }

    private static async Task<int> HandleInviteAsync(BingoDbContext db, TimeProvider time, string[] args)
    {
        if (args.Length < 2 || args[0].ToLowerInvariant() != "create")
        {
            Console.Error.WriteLine("Usage: invite create <room-slug> [--uses N] [--days N]");
            return 2;
        }

        var slug = args[1].Trim().ToLowerInvariant();
        var room = await db.Rooms.FirstOrDefaultAsync(r => r.Slug == slug);
        if (room is null)
        {
            Console.Error.WriteLine($"Room '{slug}' not found.");
            return 1;
        }

        int? maxUses = int.TryParse(ReadOption(args, "--uses"), out var u) ? u : null;
        int? days = int.TryParse(ReadOption(args, "--days"), out var d) ? d : null;
        var now = time.GetUtcNow().UtcDateTime;

        var invite = new Invite
        {
            RoomId = room.Id,
            Code = InviteEndpoints.GenerateCode(),
            Role = RoomRole.Player,
            CreatedAt = now,
            MaxUses = maxUses,
            ExpiresAt = days is not null ? now.AddDays(days.Value) : null,
        };
        db.Invites.Add(invite);
        await db.SaveChangesAsync();
        Console.WriteLine($"Invite created for '{room.Name}': {invite.Code}");
        return 0;
    }

    private static async Task<int> HandleSessionAsync(IServiceProvider sp, BingoDbContext db, string[] args)
    {
        if (args.Length < 2)
        {
            Console.Error.WriteLine("Usage: session open|close <room-slug>");
            return 2;
        }

        var sub = args[0].ToLowerInvariant();
        var slug = args[1].Trim().ToLowerInvariant();
        var room = await db.Rooms.FirstOrDefaultAsync(r => r.Slug == slug);
        if (room is null)
        {
            Console.Error.WriteLine($"Room '{slug}' not found.");
            return 1;
        }

        var svc = sp.GetRequiredService<SessionService>();
        if (sub == "open")
        {
            var s = await svc.OpenSessionAsync(room.Id, null, null);
            Console.WriteLine($"Opened session #{s.Number} (id={s.Id}) in '{room.Name}'.");
            return 0;
        }

        if (sub == "close")
        {
            var open = await db.Sessions.FirstOrDefaultAsync(s => s.RoomId == room.Id && s.Status == SessionStatus.Open);
            if (open is null)
            {
                Console.Error.WriteLine($"No open session in '{room.Name}'.");
                return 1;
            }

            await svc.CloseSessionAsync(open.Id);
            Console.WriteLine($"Closed session #{open.Number} (id={open.Id}).");
            return 0;
        }

        Console.Error.WriteLine($"Unknown session subcommand '{sub}'.");
        return 2;
    }

    private static async Task<int> HandleHistoryAsync(BingoDbContext db, string[] args)
    {
        if (args.Length < 2 || !string.Equals(args[0], "clear", StringComparison.OrdinalIgnoreCase))
        {
            Console.Error.WriteLine("Usage: history clear <room-slug|--all> [--include-open]");
            return 2;
        }

        var target = args[1].Trim().ToLowerInvariant();
        var includeOpen = args.Contains("--include-open");

        IQueryable<Session> query = db.Sessions;
        if (target != "--all")
        {
            var room = await db.Rooms.FirstOrDefaultAsync(r => r.Slug == target);
            if (room is null)
            {
                Console.Error.WriteLine($"Room '{target}' not found.");
                return 1;
            }

            query = query.Where(s => s.RoomId == room.Id);
        }

        if (!includeOpen)
        {
            query = query.Where(s => s.Status == SessionStatus.Closed || s.Status == SessionStatus.Cancelled);
        }

        var sessions = await query.ToListAsync();
        db.Sessions.RemoveRange(sessions);
        await db.SaveChangesAsync();
        Console.WriteLine($"Deleted {sessions.Count} session(s).");
        return 0;
    }

    private static string? ReadOption(string[] args, string name)
    {
        for (var i = 0; i < args.Length - 1; i++)
        {
            if (string.Equals(args[i], name, StringComparison.Ordinal))
            {
                return args[i + 1];
            }
        }

        return null;
    }

    private static string GenerateRandomPassword()
    {
        const string chars = "ABCDEFGHJKLMNPQRSTUVWXYZabcdefghjkmnpqrstuvwxyz23456789";
        return RandomNumberGenerator.GetString(chars, 16);
    }
}
