using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Bingo.Tests;

public sealed class AuthAndInvitesTests
{
    [Fact]
    public async Task RegisterWithInvite_JoinsRoom_AndRejectsInvalidOrExhaustedInvites()
    {
        await using var factory = new TestWebAppFactory();
        await factory.SeedUserAsync("gm", "Password123!", isAdmin: true);
        var gm = await factory.LoginAsync("gm", "Password123!");

        var roomRes = await gm.PostAsJsonAsync("/api/rooms", new { name = "Curse of Strahd", boardSize = 3, freeCenter = true });
        roomRes.EnsureSuccessStatusCode();
        var room = await roomRes.Content.ReadFromJsonAsync<JsonElement>();
        var roomId = room.GetProperty("id").GetInt32();

        // Single-use invite
        var invRes = await gm.PostAsJsonAsync($"/api/rooms/{roomId}/invites", new { maxUses = 1, expiresInDays = 7 });
        invRes.EnsureSuccessStatusCode();
        var code = (await invRes.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString()!;

        // Bad invite fails
        var anon = factory.CreateApiClient();
        var badReg = await anon.PostAsJsonAsync("/api/auth/register", new
        {
            username = "alice",
            password = "Password123!",
            displayName = "Alice",
            inviteCode = "NOPE123",
        });
        Assert.Equal(HttpStatusCode.BadRequest, badReg.StatusCode);

        // Valid invite succeeds and joins room
        var aliceClient = factory.CreateApiClient();
        var goodReg = await aliceClient.PostAsJsonAsync("/api/auth/register", new
        {
            username = "alice",
            password = "Password123!",
            displayName = "Alice",
            inviteCode = code,
        });
        goodReg.EnsureSuccessStatusCode();

        var myRooms = await aliceClient.GetFromJsonAsync<JsonElement[]>("/api/rooms");
        Assert.Single(myRooms!);
        Assert.Equal(roomId, myRooms![0].GetProperty("id").GetInt32());

        // Second registration with same maxUses=1 invite fails
        var bobClient = factory.CreateApiClient();
        var exhaustedReg = await bobClient.PostAsJsonAsync("/api/auth/register", new
        {
            username = "bob",
            password = "Password123!",
            displayName = "Bob",
            inviteCode = code,
        });
        Assert.Equal(HttpStatusCode.BadRequest, exhaustedReg.StatusCode);
    }

    [Fact]
    public async Task ExistingUser_CanRedeemInviteToJoinSecondRoom()
    {
        await using var factory = new TestWebAppFactory();
        await factory.SeedUserAsync("gm", "Password123!", isAdmin: true);
        var gm = await factory.LoginAsync("gm", "Password123!");

        var r1 = await (await gm.PostAsJsonAsync("/api/rooms", new { name = "Campaign 1" })).Content.ReadFromJsonAsync<JsonElement>();
        var r2 = await (await gm.PostAsJsonAsync("/api/rooms", new { name = "Campaign 2" })).Content.ReadFromJsonAsync<JsonElement>();
        var c1 = (await (await gm.PostAsJsonAsync($"/api/rooms/{r1.GetProperty("id").GetInt32()}/invites", new { })).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString()!;
        var c2 = (await (await gm.PostAsJsonAsync($"/api/rooms/{r2.GetProperty("id").GetInt32()}/invites", new { })).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString()!;

        var player = factory.CreateApiClient();
        (await player.PostAsJsonAsync("/api/auth/register", new { username = "player1", password = "Password123!", displayName = "P1", inviteCode = c1 })).EnsureSuccessStatusCode();

        // Redeem second invite
        var redeem = await player.PostAsync($"/api/invites/{c2}/redeem", null);
        redeem.EnsureSuccessStatusCode();

        var rooms = await player.GetFromJsonAsync<JsonElement[]>("/api/rooms");
        Assert.Equal(2, rooms!.Length);
    }

    [Fact]
    public async Task UserAndAdmin_CanUpdateDisplayName()
    {
        await using var factory = new TestWebAppFactory();
        var adminUser = await factory.SeedUserAsync("admin", "Password123!", isAdmin: true);
        var admin = await factory.LoginAsync("admin", "Password123!");

        var meRes = await admin.PatchAsJsonAsync("/api/auth/me", new { displayName = "Dungeon Master" });
        meRes.EnsureSuccessStatusCode();
        var me = await meRes.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Dungeon Master", me.GetProperty("displayName").GetString());

        var adminRes = await admin.PatchAsJsonAsync($"/api/admin/users/{adminUser.Id}", new { displayName = "ThePjotyr" });
        adminRes.EnsureSuccessStatusCode();
        var updated = await adminRes.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("ThePjotyr", updated.GetProperty("displayName").GetString());
    }

    [Fact]
    public async Task Admin_CanDeleteUser_CannotDeleteSelf()
    {
        await using var factory = new TestWebAppFactory();
        var adminUser = await factory.SeedUserAsync("admin", "Password123!", isAdmin: true);
        var playerUser = await factory.SeedUserAsync("player", "Password123!", isAdmin: false);

        var admin = await factory.LoginAsync("admin", "Password123!");
        var player = await factory.LoginAsync("player", "Password123!");

        // Non-admin cannot delete users
        Assert.Equal(HttpStatusCode.Forbidden, (await player.DeleteAsync($"/api/admin/users/{adminUser.Id}")).StatusCode);

        // Admin cannot delete themselves
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.DeleteAsync($"/api/admin/users/{adminUser.Id}")).StatusCode);

        // Admin deletes player
        (await admin.DeleteAsync($"/api/admin/users/{playerUser.Id}")).EnsureSuccessStatusCode();

        var users = await admin.GetFromJsonAsync<JsonElement[]>("/api/admin/users");
        Assert.DoesNotContain(users!, u => u.GetProperty("id").GetInt32() == playerUser.Id);
        Assert.Equal(HttpStatusCode.Unauthorized, (await player.GetAsync("/api/auth/me")).StatusCode);
    }
}
