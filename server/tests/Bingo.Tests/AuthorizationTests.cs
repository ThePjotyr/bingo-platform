using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Bingo.Tests;

public sealed class AuthorizationTests
{
    [Fact]
    public async Task NonMembersGet404_AndPlayersCannotManageRooms()
    {
        await using var factory = new TestWebAppFactory();
        await factory.SeedUserAsync("admin", "Password123!", isAdmin: true);
        var admin = await factory.LoginAsync("admin", "Password123!");

        var r1 = await (await admin.PostAsJsonAsync("/api/rooms", new { name = "Private Room" })).Content.ReadFromJsonAsync<JsonElement>();
        var r2 = await (await admin.PostAsJsonAsync("/api/rooms", new { name = "Other Room" })).Content.ReadFromJsonAsync<JsonElement>();
        var r1Id = r1.GetProperty("id").GetInt32();
        var r2Id = r2.GetProperty("id").GetInt32();

        var inv1 = (await (await admin.PostAsJsonAsync($"/api/rooms/{r1Id}/invites", new { })).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString()!;
        var inv2 = (await (await admin.PostAsJsonAsync($"/api/rooms/{r2Id}/invites", new { })).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString()!;

        var p1 = factory.CreateApiClient();
        (await p1.PostAsJsonAsync("/api/auth/register", new { username = "player1", password = "Password123!", displayName = "P1", inviteCode = inv1 })).EnsureSuccessStatusCode();

        var gm2 = factory.CreateApiClient();
        (await gm2.PostAsJsonAsync("/api/auth/register", new { username = "gm2", password = "Password123!", displayName = "GM2", inviteCode = inv2 })).EnsureSuccessStatusCode();

        // Non-member gets 404 on room endpoints
        Assert.Equal(HttpStatusCode.NotFound, (await p1.GetAsync($"/api/rooms/{r2Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await gm2.GetAsync($"/api/rooms/{r1Id}")).StatusCode);

        // Player in room 1 cannot add entries, create invites, or open sessions
        Assert.Equal(HttpStatusCode.Forbidden, (await p1.PostAsJsonAsync($"/api/rooms/{r1Id}/entries", new { text = "Hack" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await p1.PostAsJsonAsync($"/api/rooms/{r1Id}/invites", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await p1.PostAsJsonAsync($"/api/rooms/{r1Id}/sessions", new { openNow = true })).StatusCode);

        // Non-admin cannot access admin endpoints
        Assert.Equal(HttpStatusCode.Forbidden, (await p1.GetAsync("/api/admin/users")).StatusCode);
    }
}
