using System.Security.Claims;
using Bingo.Api.Data;
using Bingo.Api.Domain;
using Bingo.Api.Game;
using Bingo.Api.Realtime;
using Bingo.Api.Security;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;

namespace Bingo.Api.Features.Sessions;

public static class SessionEndpoints
{
    public sealed record CreateSessionRequest(string? Title, int? DurationMinutes, DateTime? StartsAt, bool OpenNow = true);

    public static IEndpointRouteBuilder MapSessionEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/rooms/{roomId:int}/sessions", ListSessionsAsync).RequireAuthorization();
        app.MapGet("/api/rooms/{roomId:int}/sessions/current", GetCurrentSessionAsync).RequireAuthorization();
        app.MapPost("/api/rooms/{roomId:int}/sessions", CreateSessionAsync).RequireAuthorization();
        app.MapDelete("/api/rooms/{roomId:int}/sessions", ClearHistoryAsync).RequireAuthorization();

        app.MapPost("/api/sessions/{sessionId:int}/open", OpenScheduledAsync).RequireAuthorization();
        app.MapPost("/api/sessions/{sessionId:int}/close", CloseAsync).RequireAuthorization();
        app.MapPost("/api/sessions/{sessionId:int}/cancel", CancelScheduledAsync).RequireAuthorization();
        app.MapDelete("/api/sessions/{sessionId:int}", DeleteSessionAsync).RequireAuthorization();

        app.MapGet("/api/sessions/{sessionId:int}", GetSessionDetailAsync).RequireAuthorization();
        app.MapGet("/api/sessions/{sessionId:int}/cards/{userId:int}", GetPlayerCardAsync).RequireAuthorization();

        app.MapPost("/api/sessions/{sessionId:int}/marks/{entryIndex:int}", MarkCellAsync).RequireAuthorization();
        app.MapDelete("/api/sessions/{sessionId:int}/marks/{entryIndex:int}", UnmarkCellAsync).RequireAuthorization();

        app.MapPost("/api/sessions/{sessionId:int}/marks/{markId:int}/reject", RejectMarkAsync).RequireAuthorization();
        app.MapPost("/api/sessions/{sessionId:int}/marks/{markId:int}/restore", RestoreMarkAsync).RequireAuthorization();
        app.MapPost("/api/sessions/{sessionId:int}/entries/{entryIndex:int}/reject", RejectEntryAsync).RequireAuthorization();
        app.MapPost("/api/sessions/{sessionId:int}/entries/{entryIndex:int}/restore", RestoreEntryAsync).RequireAuthorization();

        return app;
    }

    private static async Task<IResult> ListSessionsAsync(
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

        var sessions = await db.Sessions
            .AsNoTracking()
            .Where(s => s.RoomId == roomId)
            .OrderByDescending(s => s.Number)
            .Select(s => new
            {
                s.Id,
                s.Number,
                s.Title,
                status = s.Status.ToString(),
                s.StartsAt,
                s.ClosesAt,
                s.OpenedAt,
                s.ClosedAt,
                s.BoardSize,
                s.FreeCenter,
                winner = s.Results
                    .Where(r => r.Rank == 1)
                    .Select(r => r.User!.DisplayName)
                    .FirstOrDefault(),
            })
            .ToListAsync(ct);

        return Results.Ok(sessions);
    }

    private static async Task<IResult> GetCurrentSessionAsync(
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

        var current = await db.Sessions
            .AsNoTracking()
            .Where(s => s.RoomId == roomId && s.Status == SessionStatus.Open)
            .Select(s => new
            {
                s.Id,
                s.Number,
                s.Title,
                status = s.Status.ToString(),
                s.StartsAt,
                s.ClosesAt,
                s.OpenedAt,
                s.BoardSize,
                s.FreeCenter,
            })
            .FirstOrDefaultAsync(ct);

        return Results.Ok(new { session = current });
    }

    private static async Task<IResult> CreateSessionAsync(
        int roomId,
        CreateSessionRequest req,
        BingoDbContext db,
        SessionService sessions,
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

        if (req.OpenNow || req.StartsAt is null)
        {
            try
            {
                var opened = await sessions.OpenSessionAsync(roomId, req.Title, req.DurationMinutes, ct: ct);
                return Results.Ok(new { id = opened.Id, number = opened.Number, title = opened.Title, status = opened.Status.ToString() });
            }
            catch (InvalidOperationException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        }

        var startsAt = req.StartsAt.Value.Kind == DateTimeKind.Utc
            ? req.StartsAt.Value
            : req.StartsAt.Value.ToUniversalTime();

        var now = time.GetUtcNow().UtcDateTime;
        if (startsAt <= now)
        {
            return Results.BadRequest(new { error = "Scheduled start time must be in the future." });
        }

        var duration = req.DurationMinutes is > 0 ? req.DurationMinutes.Value : access.Room.DefaultDurationMinutes;
        var maxNumber = await db.Sessions.Where(s => s.RoomId == roomId).MaxAsync(s => (int?)s.Number, ct) ?? 0;
        var number = maxNumber + 1;

        var scheduled = new Session
        {
            RoomId = roomId,
            Number = number,
            Title = string.IsNullOrWhiteSpace(req.Title) ? $"Session #{number}" : req.Title.Trim(),
            Status = SessionStatus.Scheduled,
            StartsAt = startsAt,
            ClosesAt = startsAt.AddMinutes(duration),
            Mode = access.Room.Mode,
            BoardSize = access.Room.BoardSize,
            FreeCenter = access.Room.FreeCenter,
            PointsPerMark = access.Room.PointsPerMark,
            PointsPerLine = access.Room.PointsPerLine,
            FirstBingoBonus = access.Room.FirstBingoBonus,
            BlackoutBonus = access.Room.BlackoutBonus,
        };
        db.Sessions.Add(scheduled);
        await db.SaveChangesAsync(ct);

        return Results.Ok(new { id = scheduled.Id, number = scheduled.Number, title = scheduled.Title, status = scheduled.Status.ToString() });
    }

    private static async Task<IResult> OpenScheduledAsync(
        int sessionId,
        BingoDbContext db,
        SessionService sessions,
        ClaimsPrincipal principal,
        CancellationToken ct)
    {
        var session = await db.Sessions.AsNoTracking().FirstOrDefaultAsync(s => s.Id == sessionId, ct);
        if (session is null)
        {
            return Results.NotFound();
        }

        var access = await RoomAuthorization.GetRoomAccessAsync(db, principal, session.RoomId, ct);
        if (access is null)
        {
            return Results.NotFound();
        }

        if (!access.IsGmOrAbove)
        {
            return Results.Forbid();
        }

        try
        {
            var opened = await sessions.OpenSessionAsync(session.RoomId, null, null, scheduledSessionId: session.Id, ct: ct);
            return Results.Ok(new { id = opened.Id, status = opened.Status.ToString() });
        }
        catch (InvalidOperationException ex)
        {
            return Results.BadRequest(new { error = ex.Message });
        }
    }

    private static async Task<IResult> CloseAsync(
        int sessionId,
        BingoDbContext db,
        SessionService sessions,
        ClaimsPrincipal principal,
        CancellationToken ct)
    {
        var session = await db.Sessions.AsNoTracking().FirstOrDefaultAsync(s => s.Id == sessionId, ct);
        if (session is null)
        {
            return Results.NotFound();
        }

        var access = await RoomAuthorization.GetRoomAccessAsync(db, principal, session.RoomId, ct);
        if (access is null)
        {
            return Results.NotFound();
        }

        if (!access.IsGmOrAbove)
        {
            return Results.Forbid();
        }

        try
        {
            var closed = await sessions.CloseSessionAsync(sessionId, ct);
            return Results.Ok(new { id = closed.Id, status = closed.Status.ToString() });
        }
        catch (InvalidOperationException ex)
        {
            return Results.BadRequest(new { error = ex.Message });
        }
    }

    private static async Task<IResult> CancelScheduledAsync(
        int sessionId,
        BingoDbContext db,
        ClaimsPrincipal principal,
        CancellationToken ct)
    {
        var session = await db.Sessions.FirstOrDefaultAsync(s => s.Id == sessionId, ct);
        if (session is null)
        {
            return Results.NotFound();
        }

        var access = await RoomAuthorization.GetRoomAccessAsync(db, principal, session.RoomId, ct);
        if (access is null)
        {
            return Results.NotFound();
        }

        if (!access.IsGmOrAbove)
        {
            return Results.Forbid();
        }

        if (session.Status != SessionStatus.Scheduled)
        {
            return Results.BadRequest(new { error = "Only scheduled sessions can be cancelled." });
        }

        session.Status = SessionStatus.Cancelled;
        await db.SaveChangesAsync(ct);
        return Results.Ok(new { id = session.Id, status = session.Status.ToString() });
    }

    private static async Task<IResult> ClearHistoryAsync(
        int roomId,
        bool? includeOpen,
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

        var includeActive = includeOpen == true && access.IsOwnerOrAdmin;
        var targets = await db.Sessions
            .Where(s => s.RoomId == roomId &&
                        (includeActive || s.Status == SessionStatus.Closed || s.Status == SessionStatus.Cancelled))
            .ToListAsync(ct);

        if (targets.Count > 0)
        {
            db.Sessions.RemoveRange(targets);
            await db.SaveChangesAsync(ct);

            var group = RoomHub.RoomGroup(roomId);
            await hub.Clients.Group(group).SendAsync("SessionClosed", new { roomId, sessionId = 0 }, ct);
            await hub.Clients.Group(group).SendAsync("LeaderboardUpdated", new { roomId, sessionId = 0 }, ct);
        }

        return Results.Ok(new { deleted = targets.Count });
    }

    private static async Task<IResult> DeleteSessionAsync(
        int sessionId,
        BingoDbContext db,
        IHubContext<RoomHub> hub,
        ClaimsPrincipal principal,
        CancellationToken ct)
    {
        var session = await db.Sessions.FirstOrDefaultAsync(s => s.Id == sessionId, ct);
        if (session is null)
        {
            return Results.NotFound();
        }

        var access = await RoomAuthorization.GetRoomAccessAsync(db, principal, session.RoomId, ct);
        if (access is null)
        {
            return Results.NotFound();
        }

        if (!access.IsGmOrAbove)
        {
            return Results.Forbid();
        }

        if (session.Status == SessionStatus.Open && !access.IsOwnerOrAdmin)
        {
            return Results.Forbid();
        }

        var wasOpen = session.Status == SessionStatus.Open;
        var roomId = session.RoomId;
        db.Sessions.Remove(session);
        await db.SaveChangesAsync(ct);

        var group = RoomHub.RoomGroup(roomId);
        if (wasOpen)
        {
            await hub.Clients.Group(group).SendAsync("SessionClosed", new { roomId, sessionId }, ct);
        }

        await hub.Clients.Group(group).SendAsync("LeaderboardUpdated", new { roomId, sessionId }, ct);
        return Results.Ok(new { ok = true });
    }

    private static async Task<IResult> GetSessionDetailAsync(
        int sessionId,
        BingoDbContext db,
        SessionService sessions,
        ClaimsPrincipal principal,
        CancellationToken ct)
    {
        var session = await db.Sessions
            .Include(s => s.Entries)
            .Include(s => s.Cards)
            .Include(s => s.Marks)
            .Include(s => s.Results)
            .FirstOrDefaultAsync(s => s.Id == sessionId, ct);

        if (session is null)
        {
            return Results.NotFound();
        }

        var access = await RoomAuthorization.GetRoomAccessAsync(db, principal, session.RoomId, ct);
        if (access is null)
        {
            return Results.NotFound();
        }

        Card? myCard = null;
        if (session.Status == SessionStatus.Open)
        {
            myCard = await sessions.GetOrCreateCardAsync(session, access.User.Id, ct);
            if (session.Cards.All(c => c.UserId != access.User.Id))
            {
                session.Cards.Add(myCard);
            }
        }
        else
        {
            myCard = session.Cards.FirstOrDefault(c => c.UserId == access.User.Id);
        }

        var userIds = session.Cards.Select(c => c.UserId)
            .Concat(session.Marks.Select(m => m.UserId))
            .Concat(session.Results.Select(r => r.UserId))
            .Distinct()
            .ToList();

        var users = await db.Users
            .AsNoTracking()
            .Where(u => userIds.Contains(u.Id))
            .ToDictionaryAsync(u => u.Id, u => new { u.Username, u.DisplayName }, ct);

        var standingsRaw = Scoring.ComputeStandings(session, session.Cards, session.Entries, session.Marks);
        var standings = standingsRaw.Select(st =>
        {
            var u = users.GetValueOrDefault(st.UserId);
            return new
            {
                st.UserId,
                username = u?.Username ?? "?",
                displayName = u?.DisplayName ?? "?",
                st.Marks,
                st.Lines,
                st.CompletedLineKeys,
                st.FirstBingo,
                st.Blackout,
                st.Points,
                st.Rank,
            };
        });

        var entryTextByIndex = session.Entries.ToDictionary(e => e.Index, e => e.Text);
        var feed = session.Marks
            .OrderByDescending(m => m.MarkedAt)
            .Take(50)
            .Select(m =>
            {
                var u = users.GetValueOrDefault(m.UserId);
                return new
                {
                    m.Id,
                    m.UserId,
                    displayName = u?.DisplayName ?? "?",
                    m.EntryIndex,
                    entryText = entryTextByIndex.GetValueOrDefault(m.EntryIndex, ""),
                    m.MarkedAt,
                    m.Rejected,
                };
            });

        var myMarks = session.Marks
            .Where(m => m.UserId == access.User.Id)
            .Select(m => new { m.Id, m.EntryIndex, m.MarkedAt, m.Rejected });

        var claims = session.Marks
            .Where(m => !m.Rejected && !session.Entries.First(e => e.Index == m.EntryIndex).Rejected)
            .OrderBy(m => m.MarkedAt)
            .Select(m => new
            {
                m.EntryIndex,
                m.UserId,
                displayName = users.GetValueOrDefault(m.UserId)?.DisplayName ?? "?",
                markId = m.Id,
            });

        return Results.Ok(new
        {
            session = new
            {
                session.Id,
                session.RoomId,
                session.Number,
                session.Title,
                status = session.Status.ToString(),
                mode = session.Mode.ToString(),
                session.StartsAt,
                session.ClosesAt,
                session.OpenedAt,
                session.ClosedAt,
                session.BoardSize,
                session.FreeCenter,
                session.PointsPerMark,
                session.PointsPerLine,
                session.FirstBingoBonus,
                session.BlackoutBonus,
            },
            entries = session.Entries.OrderBy(e => e.Index).Select(e => new { e.Index, e.Text, e.Rejected }),
            myCard = myCard is null ? null : CardGenerator.Parse(myCard.Layout),
            myMarks,
            claims,
            standings,
            feed,
        });
    }

    private static async Task<IResult> GetPlayerCardAsync(
        int sessionId,
        int userId,
        BingoDbContext db,
        ClaimsPrincipal principal,
        CancellationToken ct)
    {
        var session = await db.Sessions
            .Include(s => s.Entries)
            .FirstOrDefaultAsync(s => s.Id == sessionId, ct);
        if (session is null)
        {
            return Results.NotFound();
        }

        var access = await RoomAuthorization.GetRoomAccessAsync(db, principal, session.RoomId, ct);
        if (access is null)
        {
            return Results.NotFound();
        }

        if (session.Status != SessionStatus.Closed && userId != access.User.Id && !access.IsGmOrAbove)
        {
            return Results.Forbid();
        }

        var card = await db.Cards.AsNoTracking().FirstOrDefaultAsync(c => c.SessionId == sessionId && c.UserId == userId, ct);
        if (card is null)
        {
            return Results.NotFound();
        }

        var marks = await db.Marks.AsNoTracking()
            .Where(m => m.SessionId == sessionId && m.UserId == userId)
            .Select(m => new { m.Id, m.EntryIndex, m.MarkedAt, m.Rejected })
            .ToListAsync(ct);

        var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId, ct);

        return Results.Ok(new
        {
            userId,
            displayName = user?.DisplayName ?? "?",
            layout = CardGenerator.Parse(card.Layout),
            marks,
        });
    }

    private static async Task<IResult> MarkCellAsync(
        int sessionId,
        int entryIndex,
        BingoDbContext db,
        SessionService sessions,
        TimeProvider time,
        IHubContext<RoomHub> hub,
        ClaimsPrincipal principal,
        CancellationToken ct)
    {
        var session = await db.Sessions
            .Include(s => s.Entries)
            .Include(s => s.Cards)
            .Include(s => s.Marks)
            .FirstOrDefaultAsync(s => s.Id == sessionId, ct);

        if (session is null)
        {
            return Results.NotFound();
        }

        var access = await RoomAuthorization.GetRoomAccessAsync(db, principal, session.RoomId, ct);
        if (access is null)
        {
            return Results.NotFound();
        }

        if (session.Status != SessionStatus.Open)
        {
            return Results.BadRequest(new { error = "Session is not open." });
        }

        var entry = session.Entries.FirstOrDefault(e => e.Index == entryIndex);
        if (entry is null)
        {
            return Results.BadRequest(new { error = "Invalid entry index." });
        }

        if (entry.Rejected)
        {
            return Results.BadRequest(new { error = "This entry was rejected by the GM." });
        }

        await sessions.GetOrCreateCardAsync(session, access.User.Id, ct);

        var existing = session.Marks.FirstOrDefault(m => m.UserId == access.User.Id && m.EntryIndex == entryIndex);
        if (existing is not null)
        {
            if (existing.Rejected)
            {
                return Results.BadRequest(new { error = "This mark was rejected by the GM." });
            }

            return Results.Ok(new { id = existing.Id, entryIndex, markedAt = existing.MarkedAt });
        }

        if (session.Mode is RoomMode.Lockout or RoomMode.Coop)
        {
            var claimedBy = session.Marks.FirstOrDefault(m => m.EntryIndex == entryIndex && !m.Rejected && m.UserId != access.User.Id);
            if (claimedBy is not null)
            {
                var claimerName = await db.Users
                    .AsNoTracking()
                    .Where(u => u.Id == claimedBy.UserId)
                    .Select(u => u.DisplayName)
                    .FirstOrDefaultAsync(ct) ?? "another player";
                return Results.Conflict(new { error = $"Already claimed by {claimerName}." });
            }
        }

        var beforeLines = Scoring.ComputeStandings(session, session.Cards, session.Entries, session.Marks)
            .FirstOrDefault(s => s.UserId == access.User.Id)?.Lines ?? 0;

        var mark = new Mark
        {
            SessionId = sessionId,
            UserId = access.User.Id,
            EntryIndex = entryIndex,
            MarkedAt = time.GetUtcNow().UtcDateTime,
            Rejected = false,
        };
        db.Marks.Add(mark);
        await db.SaveChangesAsync(ct);

        var afterStanding = Scoring.ComputeStandings(session, session.Cards, session.Entries, session.Marks)
            .FirstOrDefault(s => s.UserId == access.User.Id);

        var group = RoomHub.RoomGroup(session.RoomId);
        await hub.Clients.Group(group).SendAsync("MarkChanged", new
        {
            sessionId,
            userId = access.User.Id,
            displayName = access.User.DisplayName,
            markId = mark.Id,
            entryIndex,
            marked = true,
        }, ct);

        var sessionClosed = false;
        if (afterStanding is not null && afterStanding.Lines > beforeLines)
        {
            await hub.Clients.Group(group).SendAsync("BingoAchieved", new
            {
                sessionId,
                userId = access.User.Id,
                displayName = access.User.DisplayName,
                lines = afterStanding.Lines,
                firstBingo = afterStanding.FirstBingo,
                blackout = afterStanding.Blackout,
            }, ct);

            if (session.Mode == RoomMode.Blitz)
            {
                await sessions.CloseSessionAsync(session.Id, ct);
                sessionClosed = true;
            }
        }

        await hub.Clients.Group(group).SendAsync("LeaderboardUpdated", new { roomId = session.RoomId, sessionId }, ct);

        return Results.Ok(new { id = mark.Id, entryIndex, markedAt = mark.MarkedAt, sessionClosed });
    }

    private static async Task<IResult> UnmarkCellAsync(
        int sessionId,
        int entryIndex,
        BingoDbContext db,
        IHubContext<RoomHub> hub,
        ClaimsPrincipal principal,
        CancellationToken ct)
    {
        var session = await db.Sessions.AsNoTracking().FirstOrDefaultAsync(s => s.Id == sessionId, ct);
        if (session is null)
        {
            return Results.NotFound();
        }

        var access = await RoomAuthorization.GetRoomAccessAsync(db, principal, session.RoomId, ct);
        if (access is null)
        {
            return Results.NotFound();
        }

        if (session.Status != SessionStatus.Open)
        {
            return Results.BadRequest(new { error = "Session is not open." });
        }

        var mark = await db.Marks.FirstOrDefaultAsync(
            m => m.SessionId == sessionId && m.UserId == access.User.Id && m.EntryIndex == entryIndex, ct);

        if (mark is null)
        {
            return Results.Ok(new { ok = true });
        }

        if (mark.Rejected)
        {
            return Results.BadRequest(new { error = "Rejected marks cannot be removed; ask the GM to restore it." });
        }

        db.Marks.Remove(mark);
        await db.SaveChangesAsync(ct);

        var group = RoomHub.RoomGroup(session.RoomId);
        await hub.Clients.Group(group).SendAsync("MarkChanged", new
        {
            sessionId,
            userId = access.User.Id,
            displayName = access.User.DisplayName,
            markId = mark.Id,
            entryIndex,
            marked = false,
        }, ct);
        await hub.Clients.Group(group).SendAsync("LeaderboardUpdated", new { roomId = session.RoomId, sessionId }, ct);

        return Results.Ok(new { ok = true });
    }

    private static Task<IResult> RejectMarkAsync(
        int sessionId,
        int markId,
        BingoDbContext db,
        IHubContext<RoomHub> hub,
        ClaimsPrincipal principal,
        CancellationToken ct) =>
        SetMarkRejectedAsync(sessionId, markId, true, db, hub, principal, ct);

    private static Task<IResult> RestoreMarkAsync(
        int sessionId,
        int markId,
        BingoDbContext db,
        IHubContext<RoomHub> hub,
        ClaimsPrincipal principal,
        CancellationToken ct) =>
        SetMarkRejectedAsync(sessionId, markId, false, db, hub, principal, ct);

    private static async Task<IResult> SetMarkRejectedAsync(
        int sessionId,
        int markId,
        bool rejected,
        BingoDbContext db,
        IHubContext<RoomHub> hub,
        ClaimsPrincipal principal,
        CancellationToken ct)
    {
        var session = await db.Sessions.AsNoTracking().FirstOrDefaultAsync(s => s.Id == sessionId, ct);
        if (session is null)
        {
            return Results.NotFound();
        }

        var access = await RoomAuthorization.GetRoomAccessAsync(db, principal, session.RoomId, ct);
        if (access is null)
        {
            return Results.NotFound();
        }

        if (!access.IsGmOrAbove)
        {
            return Results.Forbid();
        }

        if (session.Status != SessionStatus.Open)
        {
            return Results.BadRequest(new { error = "Session is not open." });
        }

        var mark = await db.Marks.FirstOrDefaultAsync(m => m.Id == markId && m.SessionId == sessionId, ct);
        if (mark is null)
        {
            return Results.NotFound();
        }

        mark.Rejected = rejected;
        mark.RejectedByUserId = rejected ? access.User.Id : null;
        await db.SaveChangesAsync(ct);

        var group = RoomHub.RoomGroup(session.RoomId);
        await hub.Clients.Group(group).SendAsync(rejected ? "MarkRejected" : "MarkChanged", new
        {
            sessionId,
            markId = mark.Id,
            userId = mark.UserId,
            entryIndex = mark.EntryIndex,
            rejected,
        }, ct);
        await hub.Clients.Group(group).SendAsync("LeaderboardUpdated", new { roomId = session.RoomId, sessionId }, ct);

        return Results.Ok(new { mark.Id, mark.Rejected });
    }

    private static Task<IResult> RejectEntryAsync(
        int sessionId,
        int entryIndex,
        BingoDbContext db,
        IHubContext<RoomHub> hub,
        ClaimsPrincipal principal,
        CancellationToken ct) =>
        SetEntryRejectedAsync(sessionId, entryIndex, true, db, hub, principal, ct);

    private static Task<IResult> RestoreEntryAsync(
        int sessionId,
        int entryIndex,
        BingoDbContext db,
        IHubContext<RoomHub> hub,
        ClaimsPrincipal principal,
        CancellationToken ct) =>
        SetEntryRejectedAsync(sessionId, entryIndex, false, db, hub, principal, ct);

    private static async Task<IResult> SetEntryRejectedAsync(
        int sessionId,
        int entryIndex,
        bool rejected,
        BingoDbContext db,
        IHubContext<RoomHub> hub,
        ClaimsPrincipal principal,
        CancellationToken ct)
    {
        var session = await db.Sessions.AsNoTracking().FirstOrDefaultAsync(s => s.Id == sessionId, ct);
        if (session is null)
        {
            return Results.NotFound();
        }

        var access = await RoomAuthorization.GetRoomAccessAsync(db, principal, session.RoomId, ct);
        if (access is null)
        {
            return Results.NotFound();
        }

        if (!access.IsGmOrAbove)
        {
            return Results.Forbid();
        }

        if (session.Status != SessionStatus.Open)
        {
            return Results.BadRequest(new { error = "Session is not open." });
        }

        var entry = await db.SessionEntries.FirstOrDefaultAsync(e => e.SessionId == sessionId && e.Index == entryIndex, ct);
        if (entry is null)
        {
            return Results.NotFound();
        }

        entry.Rejected = rejected;
        await db.SaveChangesAsync(ct);

        var group = RoomHub.RoomGroup(session.RoomId);
        await hub.Clients.Group(group).SendAsync("EntryRejected", new
        {
            sessionId,
            entryIndex,
            rejected,
        }, ct);
        await hub.Clients.Group(group).SendAsync("LeaderboardUpdated", new { roomId = session.RoomId, sessionId }, ct);

        return Results.Ok(new { entry.Index, entry.Rejected });
    }
}
