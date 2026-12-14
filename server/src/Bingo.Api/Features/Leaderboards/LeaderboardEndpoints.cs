using System.Security.Claims;
using Bingo.Api.Data;
using Bingo.Api.Domain;
using Bingo.Api.Security;
using Microsoft.EntityFrameworkCore;

namespace Bingo.Api.Features.Leaderboards;

public static class LeaderboardEndpoints
{
    public static IEndpointRouteBuilder MapLeaderboardEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/rooms/{roomId:int}/leaderboard", GetRoomLeaderboardAsync).RequireAuthorization();
        app.MapGet("/api/leaderboard", GetGlobalLeaderboardAsync).RequireAuthorization();
        return app;
    }

    private static async Task<IResult> GetRoomLeaderboardAsync(
        int roomId,
        string? range,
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

        var cutoff = string.Equals(range, "90d", StringComparison.OrdinalIgnoreCase)
            ? time.GetUtcNow().UtcDateTime.AddDays(-90)
            : (DateTime?)null;

        var rows = await AggregateAsync(db, [roomId], cutoff, includeSparkline: true, ct);
        return Results.Ok(rows);
    }

    private static async Task<IResult> GetGlobalLeaderboardAsync(
        string? range,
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

        var myRoomIds = await db.RoomMembers
            .AsNoTracking()
            .Where(m => m.UserId == user.Id)
            .Select(m => m.RoomId)
            .ToListAsync(ct);

        if (myRoomIds.Count == 0)
        {
            return Results.Ok(Array.Empty<object>());
        }

        var cutoff = string.Equals(range, "90d", StringComparison.OrdinalIgnoreCase)
            ? time.GetUtcNow().UtcDateTime.AddDays(-90)
            : (DateTime?)null;

        var rows = await AggregateAsync(db, myRoomIds, cutoff, includeSparkline: false, ct);
        return Results.Ok(rows);
    }

    private static async Task<IReadOnlyList<object>> AggregateAsync(
        BingoDbContext db,
        IReadOnlyCollection<int> roomIds,
        DateTime? cutoffUtc,
        bool includeSparkline,
        CancellationToken ct)
    {
        var query = db.SessionResults
            .AsNoTracking()
            .Where(r => roomIds.Contains(r.Session!.RoomId) && r.Session.Status == SessionStatus.Closed);

        if (cutoffUtc is not null)
        {
            query = query.Where(r => r.Session!.ClosedAt >= cutoffUtc.Value);
        }

        var results = await query
            .Select(r => new
            {
                r.UserId,
                username = r.User!.Username,
                displayName = r.User.DisplayName,
                sessionNumber = r.Session!.Number,
                closedAt = r.Session.ClosedAt,
                r.Points,
                r.Lines,
                r.Marks,
                r.FirstBingo,
                r.Blackout,
            })
            .ToListAsync(ct);

        var grouped = results
            .GroupBy(r => r.UserId)
            .Select(g =>
            {
                var first = g.First();
                var count = g.Count();
                var totalPoints = g.Sum(x => x.Points);
                var totalLines = g.Sum(x => x.Lines);
                var firstBingos = g.Count(x => x.FirstBingo);
                var blackouts = g.Count(x => x.Blackout);
                var totalMarks = g.Sum(x => x.Marks);
                var recent = includeSparkline
                    ? g.OrderBy(x => x.closedAt ?? DateTime.MinValue).ThenBy(x => x.sessionNumber).TakeLast(10).Select(x => x.Points).ToArray()
                    : [];

                return new
                {
                    userId = g.Key,
                    first.username,
                    first.displayName,
                    totalPoints,
                    sessionsPlayed = count,
                    totalLines,
                    firstBingos,
                    blackouts,
                    totalMarks,
                    avgPoints = Math.Round((double)totalPoints / count, 1),
                    recentPoints = recent,
                };
            })
            .OrderByDescending(x => x.totalPoints)
            .ThenByDescending(x => x.totalLines)
            .ThenByDescending(x => x.firstBingos)
            .ThenBy(x => x.userId)
            .ToList();

        var ranked = new List<object>(grouped.Count);
        var prevRank = 1;
        for (var i = 0; i < grouped.Count; i++)
        {
            var cur = grouped[i];
            var rank = i > 0 &&
                       grouped[i - 1].totalPoints == cur.totalPoints &&
                       grouped[i - 1].totalLines == cur.totalLines
                ? prevRank
                : i + 1;
            prevRank = rank;

            ranked.Add(new
            {
                rank,
                cur.userId,
                cur.username,
                cur.displayName,
                cur.totalPoints,
                cur.sessionsPlayed,
                cur.totalLines,
                cur.firstBingos,
                cur.blackouts,
                cur.totalMarks,
                cur.avgPoints,
                cur.recentPoints,
            });
        }

        return ranked;
    }
}
