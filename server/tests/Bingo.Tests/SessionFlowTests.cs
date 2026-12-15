using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Bingo.Api.Game;

namespace Bingo.Tests;

public sealed class SessionFlowTests
{
    [Fact]
    public async Task FullSessionLifecycle_SharedDraw_DistinctLayouts_RejectRevokesBingo_LeaderboardUpdates()
    {
        await using var factory = new TestWebAppFactory();
        await factory.SeedUserAsync("gm", "Password123!", isAdmin: true);
        var gm = await factory.LoginAsync("gm", "Password123!");

        var room = await (await gm.PostAsJsonAsync("/api/rooms", new { name = "Dungeons", boardSize = 3, freeCenter = true })).Content.ReadFromJsonAsync<JsonElement>();
        var roomId = room.GetProperty("id").GetInt32();

        var lines = string.Join('\n', Enumerable.Range(1, 10).Select(i => $"Event {i}"));
        (await gm.PostAsJsonAsync($"/api/rooms/{roomId}/entries/bulk", new { lines })).EnsureSuccessStatusCode();

        var inv = (await (await gm.PostAsJsonAsync($"/api/rooms/{roomId}/invites", new { })).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString()!;

        var alice = factory.CreateApiClient();
        (await alice.PostAsJsonAsync("/api/auth/register", new { username = "alice", password = "Password123!", displayName = "Alice", inviteCode = inv })).EnsureSuccessStatusCode();

        var bob = factory.CreateApiClient();
        (await bob.PostAsJsonAsync("/api/auth/register", new { username = "bob", password = "Password123!", displayName = "Bob", inviteCode = inv })).EnsureSuccessStatusCode();

        // Open session
        var sessRes = await gm.PostAsJsonAsync($"/api/rooms/{roomId}/sessions", new { title = "Episode 1", openNow = true });
        sessRes.EnsureSuccessStatusCode();
        var sessionId = (await sessRes.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();

        var aliceDetail = await alice.GetFromJsonAsync<JsonElement>($"/api/sessions/{sessionId}");
        var bobDetail = await bob.GetFromJsonAsync<JsonElement>($"/api/sessions/{sessionId}");

        var aliceLayout = aliceDetail.GetProperty("myCard").EnumerateArray().Select(e => e.GetInt32()).ToArray();
        var bobLayout = bobDetail.GetProperty("myCard").EnumerateArray().Select(e => e.GetInt32()).ToArray();

        Assert.Equal(9, aliceLayout.Length);
        Assert.Equal(CardGenerator.FreeCell, aliceLayout[4]);
        Assert.Equal(aliceLayout.Order().ToArray(), bobLayout.Order().ToArray());
        Assert.NotEqual(aliceLayout, bobLayout);

        // Alice completes row 0 (cells 0, 1, 2)
        var markIds = new List<int>();
        for (var cell = 0; cell < 3; cell++)
        {
            factory.FakeTime.Advance(TimeSpan.FromSeconds(5));
            var m = await (await alice.PostAsync($"/api/sessions/{sessionId}/marks/{aliceLayout[cell]}", null)).Content.ReadFromJsonAsync<JsonElement>();
            markIds.Add(m.GetProperty("id").GetInt32());
        }

        // Bob completes row 0 (cells 0, 1, 2) afterwards
        for (var cell = 0; cell < 3; cell++)
        {
            factory.FakeTime.Advance(TimeSpan.FromSeconds(5));
            (await bob.PostAsync($"/api/sessions/{sessionId}/marks/{bobLayout[cell]}", null)).EnsureSuccessStatusCode();
        }

        // Verify Alice has FirstBingo (3*1 + 5 + 10 = 18 pts), Bob has 8 pts
        var midDetail = await gm.GetFromJsonAsync<JsonElement>($"/api/sessions/{sessionId}");
        var midStandings = midDetail.GetProperty("standings").EnumerateArray().ToList();
        Assert.Equal("alice", midStandings[0].GetProperty("username").GetString());
        Assert.True(midStandings[0].GetProperty("firstBingo").GetBoolean());
        Assert.Equal(18, midStandings[0].GetProperty("points").GetInt32());

        // GM rejects Alice's third mark -> Alice loses bingo, Bob inherits FirstBingo
        (await gm.PostAsync($"/api/sessions/{sessionId}/marks/{markIds[2]}/reject", null)).EnsureSuccessStatusCode();

        // Close session
        (await gm.PostAsync($"/api/sessions/{sessionId}/close", null)).EnsureSuccessStatusCode();

        var roomLb = await alice.GetFromJsonAsync<JsonElement[]>($"/api/rooms/{roomId}/leaderboard?range=all");
        Assert.Equal(3, roomLb!.Length);
        Assert.Equal("bob", roomLb[0].GetProperty("username").GetString());
        Assert.Equal(18, roomLb[0].GetProperty("totalPoints").GetInt32());
        Assert.Equal(1, roomLb[0].GetProperty("firstBingos").GetInt32());

        Assert.Equal("alice", roomLb[1].GetProperty("username").GetString());
        Assert.Equal(2, roomLb[1].GetProperty("totalPoints").GetInt32());
        Assert.Equal(0, roomLb[1].GetProperty("firstBingos").GetInt32());

        Assert.Equal("gm", roomLb[2].GetProperty("username").GetString());
        Assert.Equal(0, roomLb[2].GetProperty("totalPoints").GetInt32());

        // Global leaderboard scoped to shared rooms
        var globalLb = await alice.GetFromJsonAsync<JsonElement[]>("/api/leaderboard");
        Assert.Equal(3, globalLb!.Length);
    }

    [Fact]
    public async Task LockoutMode_FirstClaimLocksEntry_UntilGmRejects()
    {
        await using var factory = new TestWebAppFactory();
        await factory.SeedUserAsync("gm", "Password123!", isAdmin: true);
        var gm = await factory.LoginAsync("gm", "Password123!");

        var room = await (await gm.PostAsJsonAsync("/api/rooms", new { name = "Lockout Room", mode = "Lockout", boardSize = 3, freeCenter = true })).Content.ReadFromJsonAsync<JsonElement>();
        var roomId = room.GetProperty("id").GetInt32();
        Assert.Equal("Lockout", room.GetProperty("mode").GetString());

        var lines = string.Join('\n', Enumerable.Range(1, 10).Select(i => $"Event {i}"));
        (await gm.PostAsJsonAsync($"/api/rooms/{roomId}/entries/bulk", new { lines })).EnsureSuccessStatusCode();
        var inv = (await (await gm.PostAsJsonAsync($"/api/rooms/{roomId}/invites", new { })).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString()!;

        var alice = factory.CreateApiClient();
        (await alice.PostAsJsonAsync("/api/auth/register", new { username = "alice", password = "Password123!", displayName = "Alice", inviteCode = inv })).EnsureSuccessStatusCode();
        var bob = factory.CreateApiClient();
        (await bob.PostAsJsonAsync("/api/auth/register", new { username = "bob", password = "Password123!", displayName = "Bob", inviteCode = inv })).EnsureSuccessStatusCode();

        var sessionId = (await (await gm.PostAsJsonAsync($"/api/rooms/{roomId}/sessions", new { openNow = true })).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();

        // Alice claims entry 0
        var aliceMark = await (await alice.PostAsync($"/api/sessions/{sessionId}/marks/0", null)).Content.ReadFromJsonAsync<JsonElement>();
        var markId = aliceMark.GetProperty("id").GetInt32();

        // Bob tries to claim entry 0 -> 409 Conflict
        var bobTry = await bob.PostAsync($"/api/sessions/{sessionId}/marks/0", null);
        Assert.Equal(HttpStatusCode.Conflict, bobTry.StatusCode);

        // GM rejects Alice's mark -> Bob can now claim entry 0
        (await gm.PostAsync($"/api/sessions/{sessionId}/marks/{markId}/reject", null)).EnsureSuccessStatusCode();
        (await bob.PostAsync($"/api/sessions/{sessionId}/marks/0", null)).EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task CoopMode_SharedLayoutAndPartyLines()
    {
        await using var factory = new TestWebAppFactory();
        await factory.SeedUserAsync("gm", "Password123!", isAdmin: true);
        var gm = await factory.LoginAsync("gm", "Password123!");

        var room = await (await gm.PostAsJsonAsync("/api/rooms", new { name = "Coop Room", mode = "Coop", boardSize = 3, freeCenter = true })).Content.ReadFromJsonAsync<JsonElement>();
        var roomId = room.GetProperty("id").GetInt32();

        var lines = string.Join('\n', Enumerable.Range(1, 10).Select(i => $"Event {i}"));
        (await gm.PostAsJsonAsync($"/api/rooms/{roomId}/entries/bulk", new { lines })).EnsureSuccessStatusCode();
        var inv = (await (await gm.PostAsJsonAsync($"/api/rooms/{roomId}/invites", new { })).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString()!;

        var alice = factory.CreateApiClient();
        (await alice.PostAsJsonAsync("/api/auth/register", new { username = "alice", password = "Password123!", displayName = "Alice", inviteCode = inv })).EnsureSuccessStatusCode();
        var bob = factory.CreateApiClient();
        (await bob.PostAsJsonAsync("/api/auth/register", new { username = "bob", password = "Password123!", displayName = "Bob", inviteCode = inv })).EnsureSuccessStatusCode();

        var sessionId = (await (await gm.PostAsJsonAsync($"/api/rooms/{roomId}/sessions", new { openNow = true })).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();

        var aLayout = (await alice.GetFromJsonAsync<JsonElement>($"/api/sessions/{sessionId}")).GetProperty("myCard").EnumerateArray().Select(e => e.GetInt32()).ToArray();
        var bLayout = (await bob.GetFromJsonAsync<JsonElement>($"/api/sessions/{sessionId}")).GetProperty("myCard").EnumerateArray().Select(e => e.GetInt32()).ToArray();
        Assert.Equal(aLayout, bLayout);

        // Alice marks cells 0 & 1; Bob completes row 0 with cell 2
        (await alice.PostAsync($"/api/sessions/{sessionId}/marks/{aLayout[0]}", null)).EnsureSuccessStatusCode();
        factory.FakeTime.Advance(TimeSpan.FromSeconds(5));
        (await alice.PostAsync($"/api/sessions/{sessionId}/marks/{aLayout[1]}", null)).EnsureSuccessStatusCode();
        factory.FakeTime.Advance(TimeSpan.FromSeconds(5));
        (await bob.PostAsync($"/api/sessions/{sessionId}/marks/{bLayout[2]}", null)).EnsureSuccessStatusCode();

        var detail = await alice.GetFromJsonAsync<JsonElement>($"/api/sessions/{sessionId}");
        var standings = detail.GetProperty("standings").EnumerateArray().ToList();
        Assert.Equal("bob", standings[0].GetProperty("username").GetString());
        Assert.Equal(16, standings[0].GetProperty("points").GetInt32());
        Assert.Equal("alice", standings[1].GetProperty("username").GetString());
        Assert.Equal(7, standings[1].GetProperty("points").GetInt32());
    }

    [Fact]
    public async Task DeleteRoom_OwnerCanDelete_PlayerForbidden()
    {
        await using var factory = new TestWebAppFactory();
        await factory.SeedUserAsync("gm", "Password123!", isAdmin: true);
        var gm = await factory.LoginAsync("gm", "Password123!");

        var room = await (await gm.PostAsJsonAsync("/api/rooms", new { name = "Temp Room" })).Content.ReadFromJsonAsync<JsonElement>();
        var roomId = room.GetProperty("id").GetInt32();
        var inv = (await (await gm.PostAsJsonAsync($"/api/rooms/{roomId}/invites", new { })).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString()!;

        var player = factory.CreateApiClient();
        (await player.PostAsJsonAsync("/api/auth/register", new { username = "player1", password = "Password123!", displayName = "P1", inviteCode = inv })).EnsureSuccessStatusCode();

        Assert.Equal(HttpStatusCode.Forbidden, (await player.DeleteAsync($"/api/rooms/{roomId}")).StatusCode);
        (await gm.DeleteAsync($"/api/rooms/{roomId}")).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.NotFound, (await gm.GetAsync($"/api/rooms/{roomId}")).StatusCode);
    }

    [Fact]
    public async Task ClearHistory_DeletesClosedSessionsAndResetsLeaderboard()
    {
        await using var factory = new TestWebAppFactory();
        await factory.SeedUserAsync("gm", "Password123!", isAdmin: true);
        var gm = await factory.LoginAsync("gm", "Password123!");

        var room = await (await gm.PostAsJsonAsync("/api/rooms", new { name = "History Room", boardSize = 3, freeCenter = true })).Content.ReadFromJsonAsync<JsonElement>();
        var roomId = room.GetProperty("id").GetInt32();
        var lines = string.Join('\n', Enumerable.Range(1, 10).Select(i => $"Event {i}"));
        (await gm.PostAsJsonAsync($"/api/rooms/{roomId}/entries/bulk", new { lines })).EnsureSuccessStatusCode();
        var inv = (await (await gm.PostAsJsonAsync($"/api/rooms/{roomId}/invites", new { })).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString()!;

        var player = factory.CreateApiClient();
        (await player.PostAsJsonAsync("/api/auth/register", new { username = "player1", password = "Password123!", displayName = "P1", inviteCode = inv })).EnsureSuccessStatusCode();

        // Open and close two sessions
        var s1 = (await (await gm.PostAsJsonAsync($"/api/rooms/{roomId}/sessions", new { openNow = true })).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();
        (await player.PostAsync($"/api/sessions/{s1}/marks/0", null)).EnsureSuccessStatusCode();
        (await gm.PostAsync($"/api/sessions/{s1}/close", null)).EnsureSuccessStatusCode();

        var s2 = (await (await gm.PostAsJsonAsync($"/api/rooms/{roomId}/sessions", new { openNow = true })).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();
        (await player.PostAsync($"/api/sessions/{s2}/marks/0", null)).EnsureSuccessStatusCode();
        (await gm.PostAsync($"/api/sessions/{s2}/close", null)).EnsureSuccessStatusCode();

        // Player cannot delete a session or clear history
        Assert.Equal(HttpStatusCode.Forbidden, (await player.DeleteAsync($"/api/sessions/{s1}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await player.DeleteAsync($"/api/rooms/{roomId}/sessions")).StatusCode);

        // GM deletes session 1, then clears remaining history
        (await gm.DeleteAsync($"/api/sessions/{s1}")).EnsureSuccessStatusCode();
        Assert.Single((await gm.GetFromJsonAsync<JsonElement[]>($"/api/rooms/{roomId}/sessions"))!);

        var cleared = await (await gm.DeleteAsync($"/api/rooms/{roomId}/sessions")).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(1, cleared.GetProperty("deleted").GetInt32());
        Assert.Empty((await gm.GetFromJsonAsync<JsonElement[]>($"/api/rooms/{roomId}/sessions"))!);
        Assert.Empty((await gm.GetFromJsonAsync<JsonElement[]>($"/api/rooms/{roomId}/leaderboard?range=all"))!);
    }

    [Fact]
    public async Task BlitzMode_FirstBingo_AutoClosesSessionAndRecordsLeaderboard()
    {
        await using var factory = new TestWebAppFactory();
        await factory.SeedUserAsync("gm", "Password123!", isAdmin: true);
        var gm = await factory.LoginAsync("gm", "Password123!");

        var room = await (await gm.PostAsJsonAsync("/api/rooms", new { name = "Blitz Room", mode = "Blitz", boardSize = 3, freeCenter = true })).Content.ReadFromJsonAsync<JsonElement>();
        var roomId = room.GetProperty("id").GetInt32();
        Assert.Equal("Blitz", room.GetProperty("mode").GetString());

        var lines = string.Join('\n', Enumerable.Range(1, 10).Select(i => $"Event {i}"));
        (await gm.PostAsJsonAsync($"/api/rooms/{roomId}/entries/bulk", new { lines })).EnsureSuccessStatusCode();
        var inv = (await (await gm.PostAsJsonAsync($"/api/rooms/{roomId}/invites", new { })).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString()!;

        var alice = factory.CreateApiClient();
        (await alice.PostAsJsonAsync("/api/auth/register", new { username = "alice", password = "Password123!", displayName = "Alice", inviteCode = inv })).EnsureSuccessStatusCode();
        var bob = factory.CreateApiClient();
        (await bob.PostAsJsonAsync("/api/auth/register", new { username = "bob", password = "Password123!", displayName = "Bob", inviteCode = inv })).EnsureSuccessStatusCode();

        var sessionId = (await (await gm.PostAsJsonAsync($"/api/rooms/{roomId}/sessions", new { openNow = true })).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();
        var aliceLayout = (await alice.GetFromJsonAsync<JsonElement>($"/api/sessions/{sessionId}")).GetProperty("myCard").EnumerateArray().Select(e => e.GetInt32()).ToArray();
        var bobLayout = (await bob.GetFromJsonAsync<JsonElement>($"/api/sessions/{sessionId}")).GetProperty("myCard").EnumerateArray().Select(e => e.GetInt32()).ToArray();

        // Mark 2 cells in row 0 -> session stays Open
        var m1 = await (await alice.PostAsync($"/api/sessions/{sessionId}/marks/{aliceLayout[0]}", null)).Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(m1.GetProperty("sessionClosed").GetBoolean());
        var m2 = await (await alice.PostAsync($"/api/sessions/{sessionId}/marks/{aliceLayout[1]}", null)).Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(m2.GetProperty("sessionClosed").GetBoolean());

        // Mark 3rd cell in row 0 -> first Bingo auto-closes session
        var m3 = await (await alice.PostAsync($"/api/sessions/{sessionId}/marks/{aliceLayout[2]}", null)).Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(m3.GetProperty("sessionClosed").GetBoolean());

        var detail = await gm.GetFromJsonAsync<JsonElement>($"/api/sessions/{sessionId}");
        Assert.Equal("Closed", detail.GetProperty("session").GetProperty("status").GetString());

        // Bob cannot mark after session auto-closed
        var bobRes = await bob.PostAsync($"/api/sessions/{sessionId}/marks/{bobLayout[0]}", null);
        Assert.Equal(HttpStatusCode.BadRequest, bobRes.StatusCode);

        var lb = await alice.GetFromJsonAsync<JsonElement[]>($"/api/rooms/{roomId}/leaderboard?range=all");
        Assert.NotNull(lb);
        Assert.Equal("alice", lb![0].GetProperty("username").GetString());
        Assert.Equal(1, lb[0].GetProperty("firstBingos").GetInt32());
    }

    [Fact]
    public async Task CustomRoomTheme_CreateUpdateAndValidate()
    {
        await using var factory = new TestWebAppFactory();
        await factory.SeedUserAsync("gm", "Password123!", isAdmin: true);
        var gm = await factory.LoginAsync("gm", "Password123!");

        var created = await (await gm.PostAsJsonAsync("/api/rooms", new { name = "Arcane Room", theme = "violet" })).Content.ReadFromJsonAsync<JsonElement>();
        var roomId = created.GetProperty("id").GetInt32();
        Assert.Equal("violet", created.GetProperty("theme").GetString());

        var fetched = await gm.GetFromJsonAsync<JsonElement>($"/api/rooms/{roomId}");
        Assert.Equal("violet", fetched.GetProperty("theme").GetString());

        var listed = await gm.GetFromJsonAsync<JsonElement[]>("/api/rooms");
        Assert.Contains(listed!, r => r.GetProperty("id").GetInt32() == roomId && r.GetProperty("theme").GetString() == "violet");

        var updated = await (await gm.PatchAsJsonAsync($"/api/rooms/{roomId}", new { theme = "amber" })).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("amber", updated.GetProperty("theme").GetString());

        var badRes = await gm.PatchAsJsonAsync($"/api/rooms/{roomId}", new { theme = "neon-invalid" });
        Assert.Equal(HttpStatusCode.BadRequest, badRes.StatusCode);
    }
}
