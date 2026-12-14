using System.Security.Claims;
using Bingo.Api.Data;
using Bingo.Api.Domain;
using Microsoft.EntityFrameworkCore;

namespace Bingo.Api.Security;

public sealed record RoomAccess(User User, Room Room, RoomMember? Membership)
{
    public bool IsAdmin => User.IsAdmin;
    public bool IsGmOrAbove => User.IsAdmin || (Membership is not null && Membership.Role >= RoomRole.GameMaster);
    public bool IsOwnerOrAdmin => User.IsAdmin || (Membership is not null && Membership.Role == RoomRole.Owner);
}

public static class RoomAuthorization
{
    public static async Task<User?> GetCurrentUserAsync(BingoDbContext db, ClaimsPrincipal principal, CancellationToken ct)
    {
        var userId = principal.GetUserId();
        if (userId is null)
        {
            return null;
        }

        return await db.Users.FirstOrDefaultAsync(u => u.Id == userId.Value && !u.IsDisabled, ct);
    }

    /// <summary>
    /// Returns the room and caller's membership if the caller is a member (or global admin).
    /// Returns null when the room does not exist or the caller has no access, so private rooms return 404.
    /// </summary>
    public static async Task<RoomAccess?> GetRoomAccessAsync(
        BingoDbContext db,
        ClaimsPrincipal principal,
        int roomId,
        CancellationToken ct)
    {
        var user = await GetCurrentUserAsync(db, principal, ct);
        if (user is null)
        {
            return null;
        }

        var room = await db.Rooms.FirstOrDefaultAsync(r => r.Id == roomId, ct);
        if (room is null)
        {
            return null;
        }

        var membership = await db.RoomMembers
            .FirstOrDefaultAsync(m => m.RoomId == roomId && m.UserId == user.Id, ct);

        if (membership is null && !user.IsAdmin)
        {
            return null;
        }

        return new RoomAccess(user, room, membership);
    }
}
