using Bingo.Api.Domain;

namespace Bingo.Api.Scheduling;

public sealed record UpcomingSlot(int ScheduleId, DateTime StartsAtUtc, DateTime ClosesAtUtc);

public static class ScheduleCalculator
{
    public static bool TryResolveTimeZone(string id, out TimeZoneInfo tz)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            tz = TimeZoneInfo.Utc;
            return false;
        }

        try
        {
            tz = TimeZoneInfo.FindSystemTimeZoneById(id.Trim());
            return true;
        }
        catch (TimeZoneNotFoundException)
        {
            tz = TimeZoneInfo.Utc;
            return false;
        }
        catch (InvalidTimeZoneException)
        {
            tz = TimeZoneInfo.Utc;
            return false;
        }
    }

    public static TimeZoneInfo ResolveOrUtc(string id) =>
        TryResolveTimeZone(id, out var tz) ? tz : TimeZoneInfo.Utc;

    public static DateTime LocalToUtcSafe(DateOnly date, TimeOnly time, TimeZoneInfo tz)
    {
        var local = DateTime.SpecifyKind(date.ToDateTime(time), DateTimeKind.Unspecified);
        if (tz.IsInvalidTime(local))
        {
            // Spring-forward gap: move forward until valid.
            for (var m = 1; m <= 180; m++)
            {
                var candidate = local.AddMinutes(m);
                if (!tz.IsInvalidTime(candidate))
                {
                    local = candidate;
                    break;
                }
            }
        }

        if (tz.IsAmbiguousTime(local))
        {
            var offsets = tz.GetAmbiguousTimeOffsets(local);
            var earlierOffset = offsets.Max();
            return DateTime.SpecifyKind(local - earlierOffset, DateTimeKind.Utc);
        }

        return TimeZoneInfo.ConvertTimeToUtc(local, tz);
    }

    public static DateTime? FindDueOccurrence(Schedule schedule, TimeZoneInfo tz, DateTime nowUtc)
    {
        if (!schedule.Enabled || schedule.DaysMask == 0 || schedule.DurationMinutes <= 0)
        {
            return null;
        }

        var localNow = TimeZoneInfo.ConvertTimeFromUtc(nowUtc, tz);
        var baseDate = DateOnly.FromDateTime(localNow);

        for (var delta = -1; delta <= 1; delta++)
        {
            var date = baseDate.AddDays(delta);
            if (!MatchesDay(schedule.DaysMask, date.DayOfWeek))
            {
                continue;
            }

            var startsAtUtc = LocalToUtcSafe(date, schedule.LocalStart, tz);
            var closesAtUtc = startsAtUtc.AddMinutes(schedule.DurationMinutes);
            if (nowUtc >= startsAtUtc && nowUtc < closesAtUtc)
            {
                if (schedule.LastFiredAt == startsAtUtc)
                {
                    return null;
                }

                return startsAtUtc;
            }
        }

        return null;
    }

    public static IReadOnlyList<UpcomingSlot> GetUpcoming(
        IEnumerable<Schedule> schedules,
        TimeZoneInfo tz,
        DateTime fromUtc,
        int count = 5)
    {
        var enabled = schedules.Where(s => s.Enabled && s.DaysMask != 0 && s.DurationMinutes > 0).ToList();
        if (enabled.Count == 0 || count <= 0)
        {
            return [];
        }

        var localStartDate = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(fromUtc, tz)).AddDays(-1);
        var slots = new List<UpcomingSlot>();

        for (var d = 0; d < 60 && slots.Count < count * 3; d++)
        {
            var date = localStartDate.AddDays(d);
            foreach (var s in enabled)
            {
                if (!MatchesDay(s.DaysMask, date.DayOfWeek))
                {
                    continue;
                }

                var startUtc = LocalToUtcSafe(date, s.LocalStart, tz);
                if (startUtc > fromUtc)
                {
                    slots.Add(new UpcomingSlot(s.Id, startUtc, startUtc.AddMinutes(s.DurationMinutes)));
                }
            }
        }

        return slots
            .OrderBy(s => s.StartsAtUtc)
            .Take(count)
            .ToList();
    }

    public static bool MatchesDay(int daysMask, DayOfWeek day) =>
        (daysMask & (1 << (int)day)) != 0;
}
