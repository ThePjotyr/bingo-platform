using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;

namespace Bingo.Tests;

public sealed class RealtimeTests
{
    [Fact]
    public async Task RoomHub_MemberReceivesMarkChanged_NonMemberRejected()
    {
        await using var factory = new TestWebAppFactory();
        await factory.SeedUserAsync("gm", "Password123!", isAdmin: true);
        var gm = await factory.LoginAsync("gm", "Password123!");

        var room = await (await gm.PostAsJsonAsync("/api/rooms", new { name = "Live Room", boardSize = 3, freeCenter = true })).Content.ReadFromJsonAsync<JsonElement>();
        var roomId = room.GetProperty("id").GetInt32();

        var lines = string.Join('\n', Enumerable.Range(1, 10).Select(i => $"Live {i}"));
        (await gm.PostAsJsonAsync($"/api/rooms/{roomId}/entries/bulk", new { lines })).EnsureSuccessStatusCode();

        var inv = (await (await gm.PostAsJsonAsync($"/api/rooms/{roomId}/invites", new { })).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString()!;

        var playerHandler = factory.Server.CreateHandler();
        var playerClient = new HttpClient(playerHandler) { BaseAddress = factory.Server.BaseAddress };
        playerClient.DefaultRequestHeaders.Add("X-Bingo-Request", "1");

        var reg = await playerClient.PostAsJsonAsync("/api/auth/register", new { username = "player1", password = "Password123!", displayName = "P1", inviteCode = inv });
        reg.EnsureSuccessStatusCode();

        // Extract auth cookie from Set-Cookie
        var cookieHeader = string.Join("; ", reg.Headers.GetValues("Set-Cookie").Select(v => v.Split(';')[0]));

        var received = new TaskCompletionSource<int>();
        var hub = new HubConnectionBuilder()
            .WithUrl(new Uri(factory.Server.BaseAddress, "/hubs/room"), o =>
            {
                o.HttpMessageHandlerFactory = _ => factory.Server.CreateHandler();
                o.Headers.Add("Cookie", cookieHeader);
            })
            .Build();

        hub.On<JsonElement>("MarkChanged", payload =>
        {
            received.TrySetResult(payload.GetProperty("entryIndex").GetInt32());
        });

        await hub.StartAsync();
        await hub.InvokeAsync("JoinRoom", roomId);

        var sess = await (await gm.PostAsJsonAsync($"/api/rooms/{roomId}/sessions", new { openNow = true })).Content.ReadFromJsonAsync<JsonElement>();
        var sessionId = sess.GetProperty("id").GetInt32();

        (await gm.PostAsync($"/api/sessions/{sessionId}/marks/0", null)).EnsureSuccessStatusCode();

        var entryIndex = await received.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(0, entryIndex);

        // Non-member cannot join room
        await factory.SeedUserAsync("outsider", "Password123!");
        var outsiderLogin = await factory.CreateApiClient().PostAsJsonAsync("/api/auth/login", new { username = "outsider", password = "Password123!" });
        outsiderLogin.EnsureSuccessStatusCode();
        var outsiderCookie = string.Join("; ", outsiderLogin.Headers.GetValues("Set-Cookie").Select(v => v.Split(';')[0]));

        var outsiderHub = new HubConnectionBuilder()
            .WithUrl(new Uri(factory.Server.BaseAddress, "/hubs/room"), o =>
            {
                o.HttpMessageHandlerFactory = _ => factory.Server.CreateHandler();
                o.Headers.Add("Cookie", outsiderCookie);
            })
            .Build();

        await outsiderHub.StartAsync();
        await Assert.ThrowsAsync<HubException>(() => outsiderHub.InvokeAsync("JoinRoom", roomId));

        await hub.DisposeAsync();
        await outsiderHub.DisposeAsync();
    }
}
