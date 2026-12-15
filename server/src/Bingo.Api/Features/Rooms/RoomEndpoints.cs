using System.Security.Claims;
using System.Text.RegularExpressions;
using Bingo.Api.Data;
using Bingo.Api.Domain;
using Bingo.Api.Options;
using Bingo.Api.Realtime;
using Bingo.Api.Scheduling;
using Bingo.Api.Security;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Bingo.Api.Features.Rooms;

public static partial class RoomEndpoints
{
    public sealed record CreateRoomRequest(
        string Name,
        string? Description,
        int? BoardSize,
        bool? FreeCenter,
        string? TimeZone,
        string? Mode,
        string? Theme = null);

    public sealed record UpdateRoomRequest(
        string? Name,
        string? Description,
        int? BoardSize,
        bool? FreeCenter,
        string? TimeZone,
        string? Mode,
        string? Theme,
        bool? AvoidRepeats,
        bool? AllowSuggestions,
        int? DefaultDurationMinutes,
        int? PointsPerMark,
        int? PointsPerLine,
        int? FirstBingoBonus,
        int? BlackoutBonus,
        bool? Archived);

    private static readonly HashSet<string> AllowedThemes = new(StringComparer.OrdinalIgnoreCase)
    {
        "cyan", "amber", "violet", "emerald", "rose", "sunset"
    };

    public sealed record UpdateMemberRequest(string Role);

    [GeneratedRegex("[^a-z0-9]+")]
    private static partial Regex SlugSplitRegex();

    public static IEndpointRouteBuilder MapRoomEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/rooms").RequireAuthorization();

        group.MapGet("/", ListMyRoomsAsync);
        group.MapPost("/", CreateRoomAsync);
        group.MapGet("/{roomId:int}", GetRoomAsync);
        group.MapPatch("/{roomId:int}", UpdateRoomAsync);
        group.MapDelete("/{roomId:int}", DeleteRoomAsync);
        group.MapGet("/{roomId:int}/members", ListMembersAsync);
        group.MapPatch("/{roomId:int}/members/{userId:int}", UpdateMemberAsync);
        group.MapDelete("/{roomId:int}/members/{userId:int}", RemoveMemberAsync);

        return app;
    }

    private static async Task<IResult> ListMyRoomsAsync(
        BingoDbContext db,
        TimeProvider time,
        ClaimsPrincipal principal,
        CancellationToken ct)
    {
        var user = await RoomAuthorization.GetCurrentUserAsync(db, principal, ct);
        if (user is null)
        {
            return Results.Unauthorized();
        }

        var now = time.GetUtcNow().UtcDateTime;

        var memberships = await db.RoomMembers
            .AsNoTracking()
            .Where(m => m.UserId == user.Id)
            .Include(m => m.Room)
            .ThenInclude(r => r!.Schedules)
            .ToListAsync(ct);

        var roomIds = memberships.Select(m => m.RoomId).ToList();

        var openSessions = await db.Sessions
            .AsNoTracking()
            .Where(s => roomIds.Contains(s.RoomId) && s.Status == SessionStatus.Open)
            .Select(s => new { s.Id, s.RoomId, s.Number, s.Title, s.ClosesAt })
            .ToDictionaryAsync(s => s.RoomId, ct);

        var scheduledSessions = await db.Sessions
            .AsNoTracking()
            .Where(s => roomIds.Contains(s.RoomId) && s.Status == SessionStatus.Scheduled && s.StartsAt > now)
            .OrderBy(s => s.StartsAt)
            .Select(s => new { s.Id, s.RoomId, s.StartsAt, s.Title })
            .ToListAsync(ct);

        var entryCounts = await db.Entries
            .AsNoTracking()
            .Where(e => roomIds.Contains(e.RoomId) && e.Status == EntryStatus.Active)
            .GroupBy(e => e.RoomId)
            .Select(g => new { RoomId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.RoomId, x => x.Count, ct);

        var memberCounts = await db.RoomMembers
            .AsNoTracking()
            .Where(m => roomIds.Contains(m.RoomId))
            .GroupBy(m => m.RoomId)
            .Select(g => new { RoomId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.RoomId, x => x.Count, ct);

        var results = memberships
            .Where(m => m.Room is not null && !m.Room.Archived)
            .OrderBy(m => m.Room!.Name)
            .Select(m =>
            {
                var room = m.Room!;
                var tz = ScheduleCalculator.ResolveOrUtc(room.TimeZone);
                var nextSlot = ScheduleCalculator.GetUpcoming(room.Schedules, tz, now, 1).FirstOrDefault();
                var nextOneOff = scheduledSessions.FirstOrDefault(s => s.RoomId == room.Id);
                DateTime? nextSessionAt = (nextSlot, nextOneOff) switch
                {
                    (not null, not null) => nextSlot.StartsAtUtc < nextOneOff.StartsAt ? nextSlot.StartsAtUtc : nextOneOff.StartsAt,
                    (not null, null) => nextSlot.StartsAtUtc,
                    (null, not null) => nextOneOff.StartsAt,
                    _ => null,
                };

                openSessions.TryGetValue(room.Id, out var open);
                return new
                {
                    room.Id,
                    room.Name,
                    room.Slug,
                    room.Description,
                    mode = room.Mode.ToString(),
                    room.Theme,
                    room.BoardSize,
                    room.FreeCenter,
                    room.TimeZone,
                    myRole = m.Role.ToString(),
                    activeEntries = entryCounts.GetValueOrDefault(room.Id),
                    memberCount = memberCounts.GetValueOrDefault(room.Id),
                    openSession = open is null ? null : new { open.Id, open.Number, open.Title, open.ClosesAt },
                    nextSessionAt,
                };
            });

        return Results.Ok(results);
    }

    private static async Task<IResult> CreateRoomAsync(
        CreateRoomRequest req,
        BingoDbContext db,
        TimeProvider time,
        IOptions<BingoOptions> options,
        ClaimsPrincipal principal,
        CancellationToken ct)
    {
        var user = await RoomAuthorization.GetCurrentUserAsync(db, principal, ct);
        if (user is null)
        {
            return Results.Unauthorized();
        }

        if (!user.IsAdmin && !options.Value.AllowRoomCreation)
        {
            return Results.Forbid();
        }

        var name = (req.Name ?? "").Trim();
        if (name.Length is < 2 or > 80)
        {
            return Results.BadRequest(new { error = "Room name must be 2-80 characters." });
        }

        var boardSize = req.BoardSize ?? 5;
        if (boardSize is not (3 or 4 or 5))
        {
            return Results.BadRequest(new { error = "Board size must be 3, 4, or 5." });
        }

        var tzId = string.IsNullOrWhiteSpace(req.TimeZone) ? options.Value.DefaultTimeZone : req.TimeZone.Trim();
        if (!ScheduleCalculator.TryResolveTimeZone(tzId, out _))
        {
            return Results.BadRequest(new { error = $"Unknown time zone '{tzId}'." });
        }

        var mode = RoomMode.Classic;
        if (!string.IsNullOrWhiteSpace(req.Mode) && !Enum.TryParse(req.Mode, ignoreCase: true, out mode))
        {
            return Results.BadRequest(new { error = "Invalid mode. Use Classic, Lockout, Coop, or Blitz." });
        }

        var theme = "cyan";
        if (!string.IsNullOrWhiteSpace(req.Theme))
        {
            var candidate = req.Theme.Trim().ToLowerInvariant();
            if (!AllowedThemes.Contains(candidate))
            {
                return Results.BadRequest(new { error = "Invalid theme. Use cyan, amber, violet, emerald, rose, or sunset." });
            }

            theme = candidate;
        }

        var slug = await GenerateUniqueSlugAsync(db, name, ct);
        var now = time.GetUtcNow().UtcDateTime;

        var room = new Room
        {
            Name = name,
            Slug = slug,
            Description = (req.Description ?? "").Trim(),
            Mode = mode,
            Theme = theme,
            BoardSize = boardSize,
            FreeCenter = req.FreeCenter ?? (boardSize % 2 == 1),
            TimeZone = tzId,
            CreatedAt = now,
        };
        db.Rooms.Add(room);
        await db.SaveChangesAsync(ct);

        db.RoomMembers.Add(new RoomMember
        {
            RoomId = room.Id,
            UserId = user.Id,
            Role = RoomRole.Owner,
            JoinedAt = now,
        });
        await db.SaveChangesAsync(ct);

        return Results.Ok(ToRoomDto(room, RoomRole.Owner));
    }

    private static async Task<IResult> GetRoomAsync(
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

        var effectiveRole = access.Membership?.Role ?? (access.IsAdmin ? RoomRole.Owner : RoomRole.Player);
        return Results.Ok(ToRoomDto(access.Room, effectiveRole));
    }

    private static async Task<IResult> UpdateRoomAsync(
        int roomId,
        UpdateRoomRequest req,
        BingoDbContext db,
        IHubContext<RoomHub> hub,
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

        var room = access.Room;
        if (req.Name is not null)
        {
            var name = req.Name.Trim();
            if (name.Length is < 2 or > 80)
            {
                return Results.BadRequest(new { error = "Room name must be 2-80 characters." });
            }

            room.Name = name;
        }

        if (req.Description is not null)
        {
            var desc = req.Description.Trim();
            if (desc.Length > 500)
            {
                return Results.BadRequest(new { error = "Description cannot exceed 500 characters." });
            }

            room.Description = desc;
        }

        if (req.BoardSize is not null)
        {
            if (req.BoardSize.Value is not (3 or 4 or 5))
            {
                return Results.BadRequest(new { error = "Board size must be 3, 4, or 5." });
            }

            room.BoardSize = req.BoardSize.Value;
        }

        if (req.FreeCenter is not null)
        {
            room.FreeCenter = req.FreeCenter.Value;
        }

        if (req.TimeZone is not null)
        {
            var tzId = req.TimeZone.Trim();
            if (!ScheduleCalculator.TryResolveTimeZone(tzId, out _))
            {
                return Results.BadRequest(new { error = $"Unknown time zone '{tzId}'." });
            }

            room.TimeZone = tzId;
        }

        if (req.Mode is not null)
        {
            if (!Enum.TryParse<RoomMode>(req.Mode, ignoreCase: true, out var mode))
            {
                return Results.BadRequest(new { error = "Invalid mode. Use Classic, Lockout, Coop, or Blitz." });
            }

            room.Mode = mode;
        }

        if (req.Theme is not null)
        {
            var candidate = req.Theme.Trim().ToLowerInvariant();
            if (!AllowedThemes.Contains(candidate))
            {
                return Results.BadRequest(new { error = "Invalid theme. Use cyan, amber, violet, emerald, rose, or sunset." });
            }

            room.Theme = candidate;
        }

        if (req.AvoidRepeats is not null)
        {
            room.AvoidRepeats = req.AvoidRepeats.Value;
        }

        if (req.AllowSuggestions is not null)
        {
            room.AllowSuggestions = req.AllowSuggestions.Value;
        }

        if (req.DefaultDurationMinutes is not null)
        {
            if (req.DefaultDurationMinutes.Value is < 10 or > 1440)
            {
                return Results.BadRequest(new { error = "Duration must be between 10 and 1440 minutes." });
            }

            room.DefaultDurationMinutes = req.DefaultDurationMinutes.Value;
        }

        if (req.PointsPerMark is not null)
        {
            if (req.PointsPerMark.Value < 0)
            {
                return Results.BadRequest(new { error = "PointsPerMark must be >= 0." });
            }

            room.PointsPerMark = req.PointsPerMark.Value;
        }

        if (req.PointsPerLine is not null)
        {
            if (req.PointsPerLine.Value < 0)
            {
                return Results.BadRequest(new { error = "PointsPerLine must be >= 0." });
            }

            room.PointsPerLine = req.PointsPerLine.Value;
        }

        if (req.FirstBingoBonus is not null)
        {
            if (req.FirstBingoBonus.Value < 0)
            {
                return Results.BadRequest(new { error = "FirstBingoBonus must be >= 0." });
            }

            room.FirstBingoBonus = req.FirstBingoBonus.Value;
        }

        if (req.BlackoutBonus is not null)
        {
            if (req.BlackoutBonus.Value < 0)
            {
                return Results.BadRequest(new { error = "BlackoutBonus must be >= 0." });
            }

            room.BlackoutBonus = req.BlackoutBonus.Value;
        }

        if (req.Archived is not null)
        {
            if (!access.IsOwnerOrAdmin)
            {
                return Results.Forbid();
            }

            room.Archived = req.Archived.Value;
        }

        await db.SaveChangesAsync(ct);
        await hub.Clients.Group(RoomHub.RoomGroup(roomId)).SendAsync("RoomUpdated", new { roomId }, ct);
        var effectiveRole = access.Membership?.Role ?? RoomRole.Owner;
        return Results.Ok(ToRoomDto(room, effectiveRole));
    }

    private static async Task<IResult> DeleteRoomAsync(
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

        if (!access.IsOwnerOrAdmin)
        {
            return Results.Forbid();
        }

        db.Rooms.Remove(access.Room);
        await db.SaveChangesAsync(ct);
        return Results.Ok(new { ok = true });
    }

    private static async Task<IResult> ListMembersAsync(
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

        var members = await db.RoomMembers
            .AsNoTracking()
            .Where(m => m.RoomId == roomId)
            .Include(m => m.User)
            .OrderByDescending(m => m.Role)
            .ThenBy(m => m.User!.DisplayName)
            .Select(m => new
            {
                m.UserId,
                username = m.User!.Username,
                displayName = m.User.DisplayName,
                role = m.Role.ToString(),
                m.JoinedAt,
            })
            .ToListAsync(ct);

        return Results.Ok(members);
    }

    private static async Task<IResult> UpdateMemberAsync(
        int roomId,
        int userId,
        UpdateMemberRequest req,
        BingoDbContext db,
        ClaimsPrincipal principal,
        CancellationToken ct)
    {
        var access = await RoomAuthorization.GetRoomAccessAsync(db, principal, roomId, ct);
        if (access is null)
        {
            return Results.NotFound();
        }

        if (!access.IsOwnerOrAdmin)
        {
            return Results.Forbid();
        }

        if (!Enum.TryParse<RoomRole>(req.Role, ignoreCase: true, out var newRole))
        {
            return Results.BadRequest(new { error = "Invalid role. Use Player, GameMaster, or Owner." });
        }

        var member = await db.RoomMembers.FirstOrDefaultAsync(m => m.RoomId == roomId && m.UserId == userId, ct);
        if (member is null)
        {
            return Results.NotFound();
        }

        if (member.Role == RoomRole.Owner && newRole != RoomRole.Owner)
        {
            var ownerCount = await db.RoomMembers.CountAsync(m => m.RoomId == roomId && m.Role == RoomRole.Owner, ct);
            if (ownerCount <= 1)
            {
                return Results.BadRequest(new { error = "Cannot demote the last room owner." });
            }
        }

        member.Role = newRole;
        await db.SaveChangesAsync(ct);
        return Results.Ok(new { member.UserId, role = member.Role.ToString() });
    }

    private static async Task<IResult> RemoveMemberAsync(
        int roomId,
        int userId,
        BingoDbContext db,
        ClaimsPrincipal principal,
        CancellationToken ct)
    {
        var access = await RoomAuthorization.GetRoomAccessAsync(db, principal, roomId, ct);
        if (access is null)
        {
            return Results.NotFound();
        }

        var isSelf = access.User.Id == userId;
        if (!isSelf && !access.IsOwnerOrAdmin)
        {
            return Results.Forbid();
        }

        var member = await db.RoomMembers.FirstOrDefaultAsync(m => m.RoomId == roomId && m.UserId == userId, ct);
        if (member is null)
        {
            return Results.NotFound();
        }

        if (member.Role == RoomRole.Owner)
        {
            var ownerCount = await db.RoomMembers.CountAsync(m => m.RoomId == roomId && m.Role == RoomRole.Owner, ct);
            if (ownerCount <= 1)
            {
                return Results.BadRequest(new { error = "Cannot remove the last room owner." });
            }
        }

        db.RoomMembers.Remove(member);
        await db.SaveChangesAsync(ct);
        return Results.Ok(new { ok = true });
    }

    private static async Task<string> GenerateUniqueSlugAsync(BingoDbContext db, string name, CancellationToken ct)
    {
        var baseSlug = SlugSplitRegex().Replace(name.ToLowerInvariant(), "-").Trim('-');
        if (string.IsNullOrEmpty(baseSlug))
        {
            baseSlug = "room";
        }

        if (baseSlug.Length > 64)
        {
            baseSlug = baseSlug[..64].TrimEnd('-');
        }

        var candidate = baseSlug;
        var suffix = 2;
        while (await db.Rooms.AnyAsync(r => r.Slug == candidate, ct))
        {
            candidate = $"{baseSlug}-{suffix++}";
        }

        return candidate;
    }

    private static object ToRoomDto(Room r, RoomRole role) => new
    {
        r.Id,
        r.Name,
        r.Slug,
        r.Description,
        mode = r.Mode.ToString(),
        r.Theme,
        r.BoardSize,
        r.FreeCenter,
        r.TimeZone,
        r.AvoidRepeats,
        r.AllowSuggestions,
        r.DefaultDurationMinutes,
        r.PointsPerMark,
        r.PointsPerLine,
        r.FirstBingoBonus,
        r.BlackoutBonus,
        r.Archived,
        r.CreatedAt,
        myRole = role.ToString(),
    };
}
