using Bingo.Api.Data;
using Bingo.Api.Domain;
using Bingo.Api.Features.Sessions;
using Microsoft.EntityFrameworkCore;

namespace Bingo.Api.Scheduling;

public sealed class SessionScheduler(
    IServiceScopeFactory scopeFactory,
    TimeProvider time,
    ILogger<SessionScheduler> logger) : BackgroundService
{
    private static readonly TimeSpan TickInterval = TimeSpan.FromSeconds(30);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TickInterval, time);
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await RunOnceAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Unhandled error in SessionScheduler tick.");
            }

            try
            {
                if (!await timer.WaitForNextTickAsync(stoppingToken))
                {
                    break;
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
        }
    }

    public async Task RunOnceAsync(CancellationToken ct = default)
    {
        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BingoDbContext>();
        var sessionService = scope.ServiceProvider.GetRequiredService<SessionService>();
        var now = time.GetUtcNow().UtcDateTime;

        // 1. Close expired open sessions.
        var toClose = await db.Sessions
            .Where(s => s.Status == SessionStatus.Open && s.ClosesAt != null && s.ClosesAt <= now)
            .Select(s => s.Id)
            .ToListAsync(ct);

        foreach (var id in toClose)
        {
            try
            {
                await sessionService.CloseSessionAsync(id, ct);
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Failed to auto-close session {SessionId}.", id);
            }
        }

        // 2. Open due one-off scheduled sessions.
        var dueOneOffs = await db.Sessions
            .Where(s => s.Status == SessionStatus.Scheduled && s.StartsAt <= now)
            .OrderBy(s => s.StartsAt)
            .Select(s => new { s.Id, s.RoomId })
            .ToListAsync(ct);

        foreach (var item in dueOneOffs)
        {
            try
            {
                await sessionService.OpenSessionAsync(item.RoomId, null, null, scheduledSessionId: item.Id, ct: ct);
            }
            catch (InvalidOperationException ex)
            {
                logger.LogWarning("Skipped opening scheduled session {SessionId}: {Reason}", item.Id, ex.Message);
            }
        }

        // 3. Open due weekly schedule slots.
        var schedules = await db.Schedules
            .Include(s => s.Room)
            .Where(s => s.Enabled && s.Room != null && !s.Room.Archived)
            .ToListAsync(ct);

        foreach (var schedule in schedules)
        {
            var tz = ScheduleCalculator.ResolveOrUtc(schedule.Room!.TimeZone);
            var dueStart = ScheduleCalculator.FindDueOccurrence(schedule, tz, now);
            if (dueStart is null)
            {
                continue;
            }

            schedule.LastFiredAt = dueStart.Value;
            await db.SaveChangesAsync(ct);

            var hasOpen = await db.Sessions.AnyAsync(
                s => s.RoomId == schedule.RoomId && s.Status == SessionStatus.Open, ct);

            if (hasOpen)
            {
                logger.LogInformation("Skipped weekly schedule {ScheduleId} for room {RoomId}: a session is already open.", schedule.Id, schedule.RoomId);
                continue;
            }

            try
            {
                await sessionService.OpenSessionAsync(
                    schedule.RoomId,
                    null,
                    schedule.DurationMinutes,
                    scheduleId: schedule.Id,
                    startsAtUtc: dueStart.Value,
                    ct: ct);
            }
            catch (InvalidOperationException ex)
            {
                logger.LogWarning("Failed to open scheduled slot {ScheduleId} for room {RoomId}: {Reason}", schedule.Id, schedule.RoomId, ex.Message);
            }
        }
    }
}
