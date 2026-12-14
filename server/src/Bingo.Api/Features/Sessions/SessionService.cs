using System.Security.Cryptography;
using Bingo.Api.Data;
using Bingo.Api.Domain;
using Bingo.Api.Game;
using Bingo.Api.Realtime;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;

namespace Bingo.Api.Features.Sessions;

public sealed class SessionService(
    BingoDbContext db,
    TimeProvider time,
    IHubContext<RoomHub> hub)
{
    public async Task<Session> OpenSessionAsync(
        int roomId,
        string? title,
        int? durationMinutes,
        int? scheduledSessionId = null,
        int? scheduleId = null,
        DateTime? startsAtUtc = null,
        CancellationToken ct = default)
    {
        var room = await db.Rooms.FirstOrDefaultAsync(r => r.Id == roomId, ct)
            ?? throw new InvalidOperationException("Room not found.");

        if (room.Archived)
        {
            throw new InvalidOperationException("Cannot open a session in an archived room.");
        }

        var hasOpen = await db.Sessions.AnyAsync(s => s.RoomId == roomId && s.Status == SessionStatus.Open, ct);
        if (hasOpen)
        {
            throw new InvalidOperationException("A session is already open in this room.");
        }

        var activeEntries = await db.Entries
            .Where(e => e.RoomId == roomId && e.Status == EntryStatus.Active)
            .OrderBy(e => e.Id)
            .ToListAsync(ct);

        var needed = CardGenerator.CellsNeeded(room.BoardSize, room.FreeCenter);
        if (activeEntries.Count < needed)
        {
            throw new InvalidOperationException($"Need {needed} active entries, room has {activeEntries.Count}.");
        }

        HashSet<int>? avoid = null;
        if (room.AvoidRepeats)
        {
            var lastClosedId = await db.Sessions
                .Where(s => s.RoomId == roomId && s.Status == SessionStatus.Closed)
                .OrderByDescending(s => s.Number)
                .Select(s => (int?)s.Id)
                .FirstOrDefaultAsync(ct);

            if (lastClosedId is not null)
            {
                var prevEntryIds = await db.SessionEntries
                    .Where(se => se.SessionId == lastClosedId.Value && se.EntryId != null)
                    .Select(se => se.EntryId!.Value)
                    .ToListAsync(ct);
                avoid = prevEntryIds.ToHashSet();
            }
        }

        var seed = GenerateSeed();
        var drawnIds = CardGenerator.Draw(activeEntries.Select(e => e.Id).ToList(), needed, seed, avoid);
        var entryById = activeEntries.ToDictionary(e => e.Id);

        var now = time.GetUtcNow().UtcDateTime;
        var effectiveStart = startsAtUtc ?? now;
        var duration = durationMinutes is > 0 ? durationMinutes.Value : room.DefaultDurationMinutes;

        Session session;
        if (scheduledSessionId is not null)
        {
            session = await db.Sessions.FirstOrDefaultAsync(s => s.Id == scheduledSessionId.Value && s.RoomId == roomId, ct)
                ?? throw new InvalidOperationException("Scheduled session not found.");
            if (session.Status != SessionStatus.Scheduled)
            {
                throw new InvalidOperationException("Session is not in Scheduled state.");
            }

            session.Status = SessionStatus.Open;
            session.OpenedAt = now;
            session.Seed = seed;
            session.Mode = room.Mode;
            session.BoardSize = room.BoardSize;
            session.FreeCenter = room.FreeCenter;
            session.PointsPerMark = room.PointsPerMark;
            session.PointsPerLine = room.PointsPerLine;
            session.FirstBingoBonus = room.FirstBingoBonus;
            session.BlackoutBonus = room.BlackoutBonus;
            if (!string.IsNullOrWhiteSpace(title))
            {
                session.Title = title.Trim();
            }

            session.ClosesAt ??= effectiveStart.AddMinutes(duration);
        }
        else
        {
            var maxNumber = await db.Sessions
                .Where(s => s.RoomId == roomId)
                .MaxAsync(s => (int?)s.Number, ct) ?? 0;

            var number = maxNumber + 1;
            session = new Session
            {
                RoomId = roomId,
                Number = number,
                Title = string.IsNullOrWhiteSpace(title) ? $"Session #{number}" : title.Trim(),
                Status = SessionStatus.Open,
                StartsAt = effectiveStart,
                ClosesAt = effectiveStart.AddMinutes(duration),
                OpenedAt = now,
                ScheduleId = scheduleId,
                Seed = seed,
                Mode = room.Mode,
                BoardSize = room.BoardSize,
                FreeCenter = room.FreeCenter,
                PointsPerMark = room.PointsPerMark,
                PointsPerLine = room.PointsPerLine,
                FirstBingoBonus = room.FirstBingoBonus,
                BlackoutBonus = room.BlackoutBonus,
            };
            db.Sessions.Add(session);
            await db.SaveChangesAsync(ct);
        }

        for (var i = 0; i < drawnIds.Count; i++)
        {
            var entry = entryById[drawnIds[i]];
            db.SessionEntries.Add(new SessionEntry
            {
                SessionId = session.Id,
                Index = i,
                EntryId = entry.Id,
                Text = entry.Text,
                Rejected = false,
            });
        }

        await db.SaveChangesAsync(ct);

        await hub.Clients.Group(RoomHub.RoomGroup(roomId))
            .SendAsync("SessionOpened", new { roomId, sessionId = session.Id, number = session.Number, title = session.Title }, ct);

        return session;
    }

    public async Task<Session> CloseSessionAsync(int sessionId, CancellationToken ct = default)
    {
        var session = await db.Sessions
            .Include(s => s.Entries)
            .Include(s => s.Cards)
            .Include(s => s.Marks)
            .FirstOrDefaultAsync(s => s.Id == sessionId, ct)
            ?? throw new InvalidOperationException("Session not found.");

        if (session.Status == SessionStatus.Closed)
        {
            return session;
        }

        if (session.Status != SessionStatus.Open)
        {
            throw new InvalidOperationException("Only an open session can be closed.");
        }

        var standings = Scoring.ComputeStandings(session, session.Cards, session.Entries, session.Marks);
        var existingResults = await db.SessionResults.Where(r => r.SessionId == sessionId).ToListAsync(ct);
        if (existingResults.Count > 0)
        {
            db.SessionResults.RemoveRange(existingResults);
        }

        foreach (var st in standings)
        {
            db.SessionResults.Add(new SessionResult
            {
                SessionId = session.Id,
                UserId = st.UserId,
                Marks = st.Marks,
                Lines = st.Lines,
                FirstBingo = st.FirstBingo,
                Blackout = st.Blackout,
                Points = st.Points,
                Rank = st.Rank,
            });
        }

        session.Status = SessionStatus.Closed;
        session.ClosedAt = time.GetUtcNow().UtcDateTime;
        await db.SaveChangesAsync(ct);

        await hub.Clients.Group(RoomHub.RoomGroup(session.RoomId))
            .SendAsync("SessionClosed", new { roomId = session.RoomId, sessionId = session.Id }, ct);
        await hub.Clients.Group(RoomHub.RoomGroup(session.RoomId))
            .SendAsync("LeaderboardUpdated", new { roomId = session.RoomId, sessionId = session.Id }, ct);

        return session;
    }

    public async Task<Card> GetOrCreateCardAsync(Session session, int userId, CancellationToken ct = default)
    {
        var card = await db.Cards.FirstOrDefaultAsync(c => c.SessionId == session.Id && c.UserId == userId, ct);
        if (card is not null)
        {
            return card;
        }

        var shuffleKey = session.Mode == RoomMode.Coop ? 0 : userId;
        var layout = CardGenerator.BuildLayout(session.Seed, shuffleKey, session.BoardSize, session.FreeCenter);
        card = new Card
        {
            SessionId = session.Id,
            UserId = userId,
            Layout = CardGenerator.Serialize(layout),
            CreatedAt = time.GetUtcNow().UtcDateTime,
        };
        db.Cards.Add(card);
        await db.SaveChangesAsync(ct);
        return card;
    }

    private static long GenerateSeed()
    {
        Span<byte> buf = stackalloc byte[8];
        RandomNumberGenerator.Fill(buf);
        var val = BitConverter.ToInt64(buf);
        return val == 0 ? 1L : val;
    }
}
