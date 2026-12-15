using System.Security.Claims;
using Bingo.Api.Data;
using Bingo.Api.Security;
using Microsoft.EntityFrameworkCore;

namespace Bingo.Api.Features.Admin;

public static class AdminEndpoints
{
    public sealed record UpdateUserRequest(bool? IsAdmin, bool? IsDisabled, string? NewPassword, string? DisplayName);

    public static IEndpointRouteBuilder MapAdminEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/admin").RequireAuthorization();
        group.MapGet("/users", ListUsersAsync);
        group.MapPatch("/users/{userId:int}", UpdateUserAsync);
        group.MapDelete("/users/{userId:int}", DeleteUserAsync);
        group.MapGet("/rooms", ListAllRoomsAsync);
        return app;
    }

    private static async Task<IResult> ListUsersAsync(
        BingoDbContext db,
        ClaimsPrincipal principal,
        CancellationToken ct)
    {
        var caller = await RoomAuthorization.GetCurrentUserAsync(db, principal, ct);
        if (caller is null || !caller.IsAdmin)
        {
            return Results.Forbid();
        }

        var users = await db.Users
            .AsNoTracking()
            .OrderBy(u => u.Id)
            .Select(u => new
            {
                u.Id,
                u.Username,
                u.DisplayName,
                u.IsAdmin,
                u.IsDisabled,
                u.CreatedAt,
                u.LastLoginAt,
                roomCount = u.Memberships.Count,
            })
            .ToListAsync(ct);

        return Results.Ok(users);
    }

    private static async Task<IResult> UpdateUserAsync(
        int userId,
        UpdateUserRequest req,
        BingoDbContext db,
        ClaimsPrincipal principal,
        CancellationToken ct)
    {
        var caller = await RoomAuthorization.GetCurrentUserAsync(db, principal, ct);
        if (caller is null || !caller.IsAdmin)
        {
            return Results.Forbid();
        }

        var target = await db.Users.FirstOrDefaultAsync(u => u.Id == userId, ct);
        if (target is null)
        {
            return Results.NotFound();
        }

        if (req.DisplayName is not null)
        {
            var displayName = req.DisplayName.Trim();
            if (displayName.Length is < 1 or > 40)
            {
                return Results.BadRequest(new { error = "Display name must be 1-40 characters." });
            }

            target.DisplayName = displayName;
        }

        if (req.IsAdmin is not null)
        {
            if (target.Id == caller.Id && !req.IsAdmin.Value)
            {
                return Results.BadRequest(new { error = "You cannot remove your own admin flag." });
            }

            target.IsAdmin = req.IsAdmin.Value;
            target.SecurityStamp = Guid.NewGuid().ToString("N");
        }

        if (req.IsDisabled is not null)
        {
            if (target.Id == caller.Id && req.IsDisabled.Value)
            {
                return Results.BadRequest(new { error = "You cannot disable your own account." });
            }

            target.IsDisabled = req.IsDisabled.Value;
            target.SecurityStamp = Guid.NewGuid().ToString("N");
        }

        if (!string.IsNullOrEmpty(req.NewPassword))
        {
            if (req.NewPassword.Length < 8)
            {
                return Results.BadRequest(new { error = "Password must be at least 8 characters." });
            }

            target.PasswordHash = PasswordHasher.Hash(req.NewPassword);
            target.SecurityStamp = Guid.NewGuid().ToString("N");
        }

        await db.SaveChangesAsync(ct);
        return Results.Ok(new
        {
            target.Id,
            target.Username,
            target.DisplayName,
            target.IsAdmin,
            target.IsDisabled,
        });
    }

    private static async Task<IResult> DeleteUserAsync(
        int userId,
        BingoDbContext db,
        ClaimsPrincipal principal,
        CancellationToken ct)
    {
        var caller = await RoomAuthorization.GetCurrentUserAsync(db, principal, ct);
        if (caller is null || !caller.IsAdmin)
        {
            return Results.Forbid();
        }

        var target = await db.Users.FirstOrDefaultAsync(u => u.Id == userId, ct);
        if (target is null)
        {
            return Results.NotFound();
        }

        if (target.Id == caller.Id)
        {
            return Results.BadRequest(new { error = "You cannot delete your own account." });
        }

        db.Users.Remove(target);
        await db.SaveChangesAsync(ct);
        return Results.Ok(new { ok = true });
    }

    private static async Task<IResult> ListAllRoomsAsync(
        BingoDbContext db,
        ClaimsPrincipal principal,
        CancellationToken ct)
    {
        var caller = await RoomAuthorization.GetCurrentUserAsync(db, principal, ct);
        if (caller is null || !caller.IsAdmin)
        {
            return Results.Forbid();
        }

        var rooms = await db.Rooms
            .AsNoTracking()
            .OrderBy(r => r.Id)
            .Select(r => new
            {
                r.Id,
                r.Name,
                r.Slug,
                mode = r.Mode.ToString(),
                r.BoardSize,
                r.FreeCenter,
                r.TimeZone,
                r.Archived,
                r.CreatedAt,
                memberCount = r.Members.Count,
                entryCount = r.Entries.Count,
                sessionCount = r.Sessions.Count,
            })
            .ToListAsync(ct);

        return Results.Ok(rooms);
    }
}
