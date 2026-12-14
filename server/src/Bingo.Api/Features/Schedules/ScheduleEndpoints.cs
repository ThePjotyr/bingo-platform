using System.Security.Claims;
using Bingo.Api.Data;
using Bingo.Api.Domain;
using Bingo.Api.Scheduling;
using Bingo.Api.Security;
using Microsoft.EntityFrameworkCore;

namespace Bingo.Api.Features.Schedules;

public static class ScheduleEndpoints
{
    public sealed record CreateScheduleRequest(int DaysMask, string LocalStart, int? DurationMinutes, bool Enabled = true);
    public sealed record UpdateScheduleRequest(int? DaysMask, string? LocalStart, int? DurationMinutes, bool? Enabled);

    public static IEndpointRouteBuilder MapScheduleEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/rooms/{roomId:int}/schedules", ListSchedulesAsync).RequireAuthorization();
        app.MapPost("/api/rooms/{roomId:int}/schedules", CreateScheduleAsync).RequireAuthorization();
        app.MapPatch("/api/schedules/{scheduleId:int}", UpdateScheduleAsync).RequireAuthorization();
        app.MapDelete("/api/schedules/{scheduleId:int}", DeleteScheduleAsync).RequireAuthorization();
        app.MapGet("/api/rooms/{roomId:int}/upcoming", GetUpcomingAsync).RequireAuthorization();

        return app;
    }

    private static async Task<IResult> ListSchedulesAsync(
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

        var items = await db.Schedules
            .AsNoTracking()
            .Where(s => s.RoomId == roomId)
            .OrderBy(s => s.Id)
            .Select(s => new
            {
                s.Id,
                s.RoomId,
                s.DaysMask,
                localStart = s.LocalStart.ToString("HH:mm"),
                s.DurationMinutes,
                s.Enabled,
                s.LastFiredAt,
            })
            .ToListAsync(ct);

        return Results.Ok(items);
    }

    private static async Task<IResult> CreateScheduleAsync(
        int roomId,
        CreateScheduleRequest req,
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

        if (req.DaysMask is <= 0 or > 127)
        {
            return Results.BadRequest(new { error = "Select at least one day of the week." });
        }

        if (!TimeOnly.TryParse(req.LocalStart, out var localStart))
        {
            return Results.BadRequest(new { error = "Invalid LocalStart time (use HH:mm)." });
        }

        var duration = req.DurationMinutes ?? access.Room.DefaultDurationMinutes;
        if (duration is < 10 or > 1440)
        {
            return Results.BadRequest(new { error = "Duration must be between 10 and 1440 minutes." });
        }

        var schedule = new Schedule
        {
            RoomId = roomId,
            DaysMask = req.DaysMask,
            LocalStart = localStart,
            DurationMinutes = duration,
            Enabled = req.Enabled,
            CreatedAt = time.GetUtcNow().UtcDateTime,
        };
        db.Schedules.Add(schedule);
        await db.SaveChangesAsync(ct);

        return Results.Ok(new
        {
            schedule.Id,
            schedule.RoomId,
            schedule.DaysMask,
            localStart = schedule.LocalStart.ToString("HH:mm"),
            schedule.DurationMinutes,
            schedule.Enabled,
        });
    }

    private static async Task<IResult> UpdateScheduleAsync(
        int scheduleId,
        UpdateScheduleRequest req,
        BingoDbContext db,
        ClaimsPrincipal principal,
        CancellationToken ct)
    {
        var schedule = await db.Schedules.FirstOrDefaultAsync(s => s.Id == scheduleId, ct);
        if (schedule is null)
        {
            return Results.NotFound();
        }

        var access = await RoomAuthorization.GetRoomAccessAsync(db, principal, schedule.RoomId, ct);
        if (access is null)
        {
            return Results.NotFound();
        }

        if (!access.IsGmOrAbove)
        {
            return Results.Forbid();
        }

        if (req.DaysMask is not null)
        {
            if (req.DaysMask.Value is <= 0 or > 127)
            {
                return Results.BadRequest(new { error = "DaysMask must be 1..127." });
            }

            schedule.DaysMask = req.DaysMask.Value;
        }

        if (req.LocalStart is not null)
        {
            if (!TimeOnly.TryParse(req.LocalStart, out var localStart))
            {
                return Results.BadRequest(new { error = "Invalid LocalStart time (use HH:mm)." });
            }

            schedule.LocalStart = localStart;
        }

        if (req.DurationMinutes is not null)
        {
            if (req.DurationMinutes.Value is < 10 or > 1440)
            {
                return Results.BadRequest(new { error = "Duration must be between 10 and 1440 minutes." });
            }

            schedule.DurationMinutes = req.DurationMinutes.Value;
        }

        if (req.Enabled is not null)
        {
            schedule.Enabled = req.Enabled.Value;
        }

        await db.SaveChangesAsync(ct);
        return Results.Ok(new
        {
            schedule.Id,
            schedule.RoomId,
            schedule.DaysMask,
            localStart = schedule.LocalStart.ToString("HH:mm"),
            schedule.DurationMinutes,
            schedule.Enabled,
        });
    }

    private static async Task<IResult> DeleteScheduleAsync(
        int scheduleId,
        BingoDbContext db,
        ClaimsPrincipal principal,
        CancellationToken ct)
    {
        var schedule = await db.Schedules.FirstOrDefaultAsync(s => s.Id == scheduleId, ct);
        if (schedule is null)
        {
            return Results.NotFound();
        }

        var access = await RoomAuthorization.GetRoomAccessAsync(db, principal, schedule.RoomId, ct);
        if (access is null)
        {
            return Results.NotFound();
        }

        if (!access.IsGmOrAbove)
        {
            return Results.Forbid();
        }

        db.Schedules.Remove(schedule);
        await db.SaveChangesAsync(ct);
        return Results.Ok(new { ok = true });
    }

    private static async Task<IResult> GetUpcomingAsync(
        int roomId,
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

        var now = time.GetUtcNow().UtcDateTime;
        var schedules = await db.Schedules
            .AsNoTracking()
            .Where(s => s.RoomId == roomId && s.Enabled)
            .ToListAsync(ct);

        var tz = ScheduleCalculator.ResolveOrUtc(access.Room.TimeZone);
        var recurring = ScheduleCalculator.GetUpcoming(schedules, tz, now, 5)
            .Select(s => new
            {
                type = "recurring",
                scheduleId = (int?)s.ScheduleId,
                sessionId = (int?)null,
                title = (string?)null,
                startsAt = s.StartsAtUtc,
                closesAt = s.ClosesAtUtc,
            });

        var oneOffs = await db.Sessions
            .AsNoTracking()
            .Where(s => s.RoomId == roomId && s.Status == SessionStatus.Scheduled && s.StartsAt > now)
            .OrderBy(s => s.StartsAt)
            .Take(5)
            .Select(s => new
            {
                type = "scheduled",
                scheduleId = (int?)null,
                sessionId = (int?)s.Id,
                title = (string?)s.Title,
                startsAt = s.StartsAt,
                closesAt = s.ClosesAt ?? s.StartsAt.AddMinutes(access.Room.DefaultDurationMinutes),
            })
            .ToListAsync(ct);

        var combined = recurring.Concat(oneOffs)
            .OrderBy(x => x.startsAt)
            .Take(8)
            .ToList();

        return Results.Ok(combined);
    }
}
