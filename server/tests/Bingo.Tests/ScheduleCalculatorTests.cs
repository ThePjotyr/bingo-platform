using Bingo.Api.Domain;
using Bingo.Api.Scheduling;

namespace Bingo.Tests;

public sealed class ScheduleCalculatorTests
{
    [Fact]
    public void FindDueOccurrence_RespectsEuropeWarsawDstTransitions()
    {
        var tz = ScheduleCalculator.ResolveOrUtc("Europe/Warsaw");
        // Every Sunday (bit 0) at 19:00 local, 180 minutes.
        var schedule = new Schedule
        {
            Id = 1,
            RoomId = 1,
            DaysMask = 1 << (int)DayOfWeek.Sunday,
            LocalStart = new TimeOnly(19, 0),
            DurationMinutes = 180,
            Enabled = true,
        };

        // Winter (CET = UTC+1): 2026-02-01 19:00 local = 18:00 UTC
        var winterDue = ScheduleCalculator.FindDueOccurrence(schedule, tz, new DateTime(2026, 2, 1, 18, 5, 0, DateTimeKind.Utc));
        Assert.Equal(new DateTime(2026, 2, 1, 18, 0, 0, DateTimeKind.Utc), winterDue);

        // Summer (CEST = UTC+2): 2026-07-05 19:00 local = 17:00 UTC
        var summerDue = ScheduleCalculator.FindDueOccurrence(schedule, tz, new DateTime(2026, 7, 5, 17, 5, 0, DateTimeKind.Utc));
        Assert.Equal(new DateTime(2026, 7, 5, 17, 0, 0, DateTimeKind.Utc), summerDue);

        // Marking LastFiredAt prevents double-open on the same slot.
        schedule.LastFiredAt = summerDue;
        var secondCheck = ScheduleCalculator.FindDueOccurrence(schedule, tz, new DateTime(2026, 7, 5, 17, 30, 0, DateTimeKind.Utc));
        Assert.Null(secondCheck);
    }

    [Fact]
    public void GetUpcoming_ReturnsChronologicalOccurrencesAcrossWeekdays()
    {
        var tz = ScheduleCalculator.ResolveOrUtc("Europe/Warsaw");
        // Tuesday (bit 2) and Friday (bit 5) at 20:00
        var schedule = new Schedule
        {
            Id = 1,
            RoomId = 1,
            DaysMask = (1 << (int)DayOfWeek.Tuesday) | (1 << (int)DayOfWeek.Friday),
            LocalStart = new TimeOnly(20, 0),
            DurationMinutes = 120,
            Enabled = true,
        };

        // 2026-12-14 is Monday
        var from = new DateTime(2026, 12, 14, 12, 0, 0, DateTimeKind.Utc);
        var upcoming = ScheduleCalculator.GetUpcoming([schedule], tz, from, count: 4);

        Assert.Equal(4, upcoming.Count);
        Assert.Equal(new DateTime(2026, 12, 15, 19, 0, 0, DateTimeKind.Utc), upcoming[0].StartsAtUtc);
        Assert.Equal(new DateTime(2026, 12, 18, 19, 0, 0, DateTimeKind.Utc), upcoming[1].StartsAtUtc);
        Assert.Equal(new DateTime(2026, 12, 22, 19, 0, 0, DateTimeKind.Utc), upcoming[2].StartsAtUtc);
        Assert.Equal(new DateTime(2026, 12, 25, 19, 0, 0, DateTimeKind.Utc), upcoming[3].StartsAtUtc);
    }
}
