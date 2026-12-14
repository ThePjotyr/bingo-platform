using System.Net.Http.Json;
using System.Text.Json;
using Bingo.Api.Scheduling;
using Microsoft.Extensions.DependencyInjection;

namespace Bingo.Tests;

public sealed class SchedulerTests
{
    [Fact]
    public async Task Scheduler_OpensWeeklySlotOnce_AndAutoClosesAfterDuration()
    {
        await using var factory = new TestWebAppFactory();
        // 2026-12-14 is Monday; set clock to 17:50 UTC (18:50 Warsaw CET)
        factory.FakeTime.SetUtcNow(new DateTimeOffset(2026, 12, 14, 17, 50, 0, TimeSpan.Zero));

        await factory.SeedUserAsync("gm", "Password123!", isAdmin: true);
        var gm = await factory.LoginAsync("gm", "Password123!");

        var room = await (await gm.PostAsJsonAsync("/api/rooms", new
        {
            name = "Weekly Campaign",
            boardSize = 3,
            freeCenter = true,
            timeZone = "Europe/Warsaw",
        })).Content.ReadFromJsonAsync<JsonElement>();
        var roomId = room.GetProperty("id").GetInt32();

        var lines = string.Join('\n', Enumerable.Range(1, 10).Select(i => $"Item {i}"));
        (await gm.PostAsJsonAsync($"/api/rooms/{roomId}/entries/bulk", new { lines })).EnsureSuccessStatusCode();

        // Monday (bit 1 = 2) at 19:00 local (18:00 UTC), duration 120m
        (await gm.PostAsJsonAsync($"/api/rooms/{roomId}/schedules", new
        {
            daysMask = 1 << (int)DayOfWeek.Monday,
            localStart = "19:00",
            durationMinutes = 120,
            enabled = true,
        })).EnsureSuccessStatusCode();

        var scheduler = factory.Services.GetRequiredService<SessionScheduler>();

        // Before 19:00 local -> nothing opens
        await scheduler.RunOnceAsync();
        var cur1 = await gm.GetFromJsonAsync<JsonElement>($"/api/rooms/{roomId}/sessions/current");
        Assert.Equal(JsonValueKind.Null, cur1.GetProperty("session").ValueKind);

        // Advance to 19:05 local (18:05 UTC) -> opens
        factory.FakeTime.SetUtcNow(new DateTimeOffset(2026, 12, 14, 18, 5, 0, TimeSpan.Zero));
        await scheduler.RunOnceAsync();

        var cur2 = await gm.GetFromJsonAsync<JsonElement>($"/api/rooms/{roomId}/sessions/current");
        Assert.Equal(JsonValueKind.Object, cur2.GetProperty("session").ValueKind);
        var sessionId = cur2.GetProperty("session").GetProperty("id").GetInt32();

        // Running again inside window does not double-open
        factory.FakeTime.Advance(TimeSpan.FromMinutes(10));
        await scheduler.RunOnceAsync();
        var allSessions = await gm.GetFromJsonAsync<JsonElement[]>($"/api/rooms/{roomId}/sessions");
        Assert.Single(allSessions!);

        // Advance past 120m duration (20:05 UTC) -> auto-closes
        factory.FakeTime.SetUtcNow(new DateTimeOffset(2026, 12, 14, 20, 5, 0, TimeSpan.Zero));
        await scheduler.RunOnceAsync();

        var cur3 = await gm.GetFromJsonAsync<JsonElement>($"/api/rooms/{roomId}/sessions/current");
        Assert.Equal(JsonValueKind.Null, cur3.GetProperty("session").ValueKind);

        var detail = await gm.GetFromJsonAsync<JsonElement>($"/api/sessions/{sessionId}");
        Assert.Equal("Closed", detail.GetProperty("session").GetProperty("status").GetString());
    }
}
