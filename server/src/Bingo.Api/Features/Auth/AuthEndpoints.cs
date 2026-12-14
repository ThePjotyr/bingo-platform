using System.Security.Claims;
using System.Text.RegularExpressions;
using Bingo.Api.Data;
using Bingo.Api.Domain;
using Bingo.Api.Options;
using Bingo.Api.Security;
using Microsoft.AspNetCore.Authentication;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Bingo.Api.Features.Auth;

public static partial class AuthEndpoints
{
    public sealed record RegisterRequest(string Username, string Password, string DisplayName, string InviteCode);
    public sealed record LoginRequest(string Username, string Password);
    public sealed record ChangePasswordRequest(string CurrentPassword, string NewPassword);
    public sealed record UpdateProfileRequest(string DisplayName);

    public sealed record UserDto(int Id, string Username, string DisplayName, bool IsAdmin, bool AllowRoomCreation);

    [GeneratedRegex("^[a-zA-Z0-9_-]{3,32}$")]
    private static partial Regex UsernameRegex();

    public static IEndpointRouteBuilder MapAuthEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/auth");

        group.MapPost("/register", RegisterAsync)
            .RequireRateLimiting(AuthExtensions.AuthRatePolicy);

        group.MapPost("/login", LoginAsync)
            .RequireRateLimiting(AuthExtensions.AuthRatePolicy);

        group.MapPost("/logout", async (HttpContext ctx) =>
        {
            await ctx.SignOutAsync(AuthExtensions.AuthScheme);
            return Results.Ok(new { ok = true });
        });

        group.MapGet("/me", GetMeAsync).RequireAuthorization();
        group.MapPatch("/me", UpdateMeAsync).RequireAuthorization();
        group.MapPost("/password", ChangePasswordAsync).RequireAuthorization();

        app.MapPost("/api/invites/{code}/redeem", RedeemInviteAsync).RequireAuthorization();

        return app;
    }

    private static async Task<IResult> RegisterAsync(
        RegisterRequest req,
        BingoDbContext db,
        TimeProvider time,
        HttpContext ctx,
        IOptions<BingoOptions> options,
        CancellationToken ct)
    {
        var username = (req.Username ?? "").Trim();
        var displayName = (req.DisplayName ?? "").Trim();
        var password = req.Password ?? "";
        var code = (req.InviteCode ?? "").Trim();

        if (!UsernameRegex().IsMatch(username))
        {
            return Results.BadRequest(new { error = "Username must be 3-32 characters (letters, digits, _ or -)." });
        }

        if (displayName.Length is < 1 or > 40)
        {
            return Results.BadRequest(new { error = "Display name must be 1-40 characters." });
        }

        if (password.Length < 8)
        {
            return Results.BadRequest(new { error = "Password must be at least 8 characters." });
        }

        if (string.IsNullOrEmpty(code))
        {
            return Results.BadRequest(new { error = "An invite code is required to register." });
        }

        var now = time.GetUtcNow().UtcDateTime;
        var invite = await db.Invites
            .Include(i => i.Room)
            .FirstOrDefaultAsync(i => i.Code == code, ct);

        if (invite is null || !invite.IsUsable(now) || invite.Room is null || invite.Room.Archived)
        {
            return Results.BadRequest(new { error = "Invite code is invalid, expired, or has reached its limit." });
        }

        var normalized = username.ToUpperInvariant();
        if (await db.Users.AnyAsync(u => u.NormalizedUsername == normalized, ct))
        {
            return Results.Conflict(new { error = "Username is already taken." });
        }

        var user = new User
        {
            Username = username,
            NormalizedUsername = normalized,
            DisplayName = displayName,
            PasswordHash = PasswordHasher.Hash(password),
            SecurityStamp = Guid.NewGuid().ToString("N"),
            IsAdmin = false,
            CreatedAt = now,
            LastLoginAt = now,
        };

        db.Users.Add(user);
        await db.SaveChangesAsync(ct);

        db.RoomMembers.Add(new RoomMember
        {
            RoomId = invite.RoomId,
            UserId = user.Id,
            Role = invite.Role,
            JoinedAt = now,
        });

        invite.Uses += 1;
        await db.SaveChangesAsync(ct);

        await ctx.SignInAsync(AuthExtensions.AuthScheme, AuthExtensions.BuildPrincipal(user));
        return Results.Ok(new
        {
            user = ToDto(user, options.Value),
            joinedRoom = new { id = invite.Room.Id, name = invite.Room.Name, slug = invite.Room.Slug },
        });
    }

    private static async Task<IResult> LoginAsync(
        LoginRequest req,
        BingoDbContext db,
        TimeProvider time,
        HttpContext ctx,
        IOptions<BingoOptions> options,
        CancellationToken ct)
    {
        var normalized = (req.Username ?? "").Trim().ToUpperInvariant();
        var password = req.Password ?? "";

        var user = await db.Users.FirstOrDefaultAsync(u => u.NormalizedUsername == normalized, ct);
        if (user is null || user.IsDisabled || !PasswordHasher.Verify(password, user.PasswordHash))
        {
            return Results.Unauthorized();
        }

        user.LastLoginAt = time.GetUtcNow().UtcDateTime;
        await db.SaveChangesAsync(ct);

        await ctx.SignInAsync(AuthExtensions.AuthScheme, AuthExtensions.BuildPrincipal(user));
        return Results.Ok(new { user = ToDto(user, options.Value) });
    }

    private static async Task<IResult> GetMeAsync(
        BingoDbContext db,
        ClaimsPrincipal principal,
        IOptions<BingoOptions> options,
        CancellationToken ct)
    {
        var user = await RoomAuthorization.GetCurrentUserAsync(db, principal, ct);
        return user is null ? Results.Unauthorized() : Results.Ok(ToDto(user, options.Value));
    }

    private static async Task<IResult> UpdateMeAsync(
        UpdateProfileRequest req,
        BingoDbContext db,
        ClaimsPrincipal principal,
        IOptions<BingoOptions> options,
        CancellationToken ct)
    {
        var user = await RoomAuthorization.GetCurrentUserAsync(db, principal, ct);
        if (user is null)
        {
            return Results.Unauthorized();
        }

        var displayName = (req.DisplayName ?? "").Trim();
        if (displayName.Length is < 1 or > 40)
        {
            return Results.BadRequest(new { error = "Display name must be 1-40 characters." });
        }

        user.DisplayName = displayName;
        await db.SaveChangesAsync(ct);
        return Results.Ok(ToDto(user, options.Value));
    }

    private static async Task<IResult> ChangePasswordAsync(
        ChangePasswordRequest req,
        BingoDbContext db,
        ClaimsPrincipal principal,
        HttpContext ctx,
        CancellationToken ct)
    {
        var user = await RoomAuthorization.GetCurrentUserAsync(db, principal, ct);
        if (user is null)
        {
            return Results.Unauthorized();
        }

        if (!PasswordHasher.Verify(req.CurrentPassword ?? "", user.PasswordHash))
        {
            return Results.BadRequest(new { error = "Current password is incorrect." });
        }

        if (string.IsNullOrEmpty(req.NewPassword) || req.NewPassword.Length < 8)
        {
            return Results.BadRequest(new { error = "New password must be at least 8 characters." });
        }

        user.PasswordHash = PasswordHasher.Hash(req.NewPassword);
        user.SecurityStamp = Guid.NewGuid().ToString("N");
        await db.SaveChangesAsync(ct);

        await ctx.SignInAsync(AuthExtensions.AuthScheme, AuthExtensions.BuildPrincipal(user));
        return Results.Ok(new { ok = true });
    }

    private static async Task<IResult> RedeemInviteAsync(
        string code,
        BingoDbContext db,
        ClaimsPrincipal principal,
        TimeProvider time,
        CancellationToken ct)
    {
        var user = await RoomAuthorization.GetCurrentUserAsync(db, principal, ct);
        if (user is null)
        {
            return Results.Unauthorized();
        }

        var now = time.GetUtcNow().UtcDateTime;
        var invite = await db.Invites
            .Include(i => i.Room)
            .FirstOrDefaultAsync(i => i.Code == code.Trim(), ct);

        if (invite is null || !invite.IsUsable(now) || invite.Room is null || invite.Room.Archived)
        {
            return Results.BadRequest(new { error = "Invite code is invalid, expired, or has reached its limit." });
        }

        var existing = await db.RoomMembers
            .FirstOrDefaultAsync(m => m.RoomId == invite.RoomId && m.UserId == user.Id, ct);

        if (existing is not null)
        {
            return Results.Ok(new
            {
                roomId = invite.Room.Id,
                roomName = invite.Room.Name,
                alreadyMember = true,
            });
        }

        db.RoomMembers.Add(new RoomMember
        {
            RoomId = invite.RoomId,
            UserId = user.Id,
            Role = invite.Role,
            JoinedAt = now,
        });
        invite.Uses += 1;
        await db.SaveChangesAsync(ct);

        return Results.Ok(new
        {
            roomId = invite.Room.Id,
            roomName = invite.Room.Name,
            alreadyMember = false,
        });
    }

    public static UserDto ToDto(User user, BingoOptions options) =>
        new(user.Id, user.Username, user.DisplayName, user.IsAdmin, user.IsAdmin || options.AllowRoomCreation);
}
