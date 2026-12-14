using System.Security.Claims;
using System.Security.Cryptography;
using Bingo.Api.Data;
using Bingo.Api.Domain;
using Bingo.Api.Security;
using Microsoft.EntityFrameworkCore;

namespace Bingo.Api.Features.Invites;

public static class InviteEndpoints
{
    public sealed record CreateInviteRequest(int? ExpiresInDays, int? MaxUses, string? Role);

    public static IEndpointRouteBuilder MapInviteEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/rooms/{roomId:int}/invites", ListInvitesAsync).RequireAuthorization();
        app.MapPost("/api/rooms/{roomId:int}/invites", CreateInviteAsync).RequireAuthorization();
        app.MapDelete("/api/invites/{inviteId:int}", RevokeInviteAsync).RequireAuthorization();

        return app;
    }

    private static async Task<IResult> ListInvitesAsync(
        int roomId,
        BingoDbContext db,
        ClaimsPrincipal principal,
        CancellationToken ct)
    {
        var access = await RoomAuthorization.GetRoomAccessAsync(db, principal, roomId, ct);
        if (access is null)
        {
            return Results.NotFound();
        }

        if (!access.IsGmOrAbove)
        {
            return Results.Forbid();
        }

        var invites = await db.Invites
            .AsNoTracking()
            .Where(i => i.RoomId == roomId)
            .OrderByDescending(i => i.CreatedAt)
            .Select(i => new
            {
                i.Id,
                i.Code,
                role = i.Role.ToString(),
                i.CreatedAt,
                i.ExpiresAt,
                i.MaxUses,
                i.Uses,
                i.Revoked,
            })
            .ToListAsync(ct);

        return Results.Ok(invites);
    }

    private static async Task<IResult> CreateInviteAsync(
        int roomId,
        CreateInviteRequest req,
        BingoDbContext db,
        TimeProvider time,
        ClaimsPrincipal principal,
        CancellationToken ct)
    {
        var access = await RoomAuthorization.GetRoomAccessAsync(db, principal, roomId, ct);
        if (access is null)
        {
            return Results.NotFound();
        }

        if (!access.IsGmOrAbove)
        {
            return Results.Forbid();
        }

        var role = RoomRole.Player;
        if (!string.IsNullOrWhiteSpace(req.Role))
        {
            if (!Enum.TryParse<RoomRole>(req.Role, true, out role) || role == RoomRole.Owner)
            {
                return Results.BadRequest(new { error = "Invite role must be Player or GameMaster." });
            }

            if (role == RoomRole.GameMaster && !access.IsOwnerOrAdmin)
            {
                return Results.Forbid();
            }
        }

        if (req.MaxUses is <= 0)
        {
            return Results.BadRequest(new { error = "MaxUses must be positive." });
        }

        if (req.ExpiresInDays is <= 0)
        {
            return Results.BadRequest(new { error = "ExpiresInDays must be positive." });
        }

        var now = time.GetUtcNow().UtcDateTime;
        var invite = new Invite
        {
            RoomId = roomId,
            Code = GenerateCode(),
            Role = role,
            CreatedByUserId = access.User.Id,
            CreatedAt = now,
            ExpiresAt = req.ExpiresInDays is not null ? now.AddDays(req.ExpiresInDays.Value) : null,
            MaxUses = req.MaxUses,
        };

        db.Invites.Add(invite);
        await db.SaveChangesAsync(ct);

        return Results.Ok(new
        {
            invite.Id,
            invite.Code,
            role = invite.Role.ToString(),
            invite.CreatedAt,
            invite.ExpiresAt,
            invite.MaxUses,
            invite.Uses,
            invite.Revoked,
        });
    }

    private static async Task<IResult> RevokeInviteAsync(
        int inviteId,
        BingoDbContext db,
        ClaimsPrincipal principal,
        CancellationToken ct)
    {
        var invite = await db.Invites.FirstOrDefaultAsync(i => i.Id == inviteId, ct);
        if (invite is null)
        {
            return Results.NotFound();
        }

        var access = await RoomAuthorization.GetRoomAccessAsync(db, principal, invite.RoomId, ct);
        if (access is null)
        {
            return Results.NotFound();
        }

        if (!access.IsGmOrAbove)
        {
            return Results.Forbid();
        }

        invite.Revoked = true;
        await db.SaveChangesAsync(ct);
        return Results.Ok(new { ok = true });
    }

    public static string GenerateCode()
    {
        const string alphabet = "23456789ABCDEFGHJKLMNPQRSTUVWXYZabcdefghjkmnpqrstuvwxyz";
        Span<char> chars = stackalloc char[10];
        Span<byte> bytes = stackalloc byte[10];
        RandomNumberGenerator.Fill(bytes);
        for (var i = 0; i < chars.Length; i++)
        {
            chars[i] = alphabet[bytes[i] % alphabet.Length];
        }

        return new string(chars);
    }
}
