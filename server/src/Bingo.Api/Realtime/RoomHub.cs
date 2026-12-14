using Bingo.Api.Data;
using Bingo.Api.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace Bingo.Api.Realtime;

[Authorize]
public sealed class RoomHub(BingoDbContext db) : Hub
{
    public static string RoomGroup(int roomId) => $"room:{roomId}";

    public async Task JoinRoom(int roomId)
    {
        if (Context.User is null)
        {
            throw new HubException("Unauthorized.");
        }

        var access = await RoomAuthorization.GetRoomAccessAsync(db, Context.User, roomId, Context.ConnectionAborted);
        if (access is null)
        {
            throw new HubException("Room not found.");
        }

        await Groups.AddToGroupAsync(Context.ConnectionId, RoomGroup(roomId), Context.ConnectionAborted);
    }

    public async Task LeaveRoom(int roomId)
    {
        await Groups.RemoveFromGroupAsync(Context.ConnectionId, RoomGroup(roomId), Context.ConnectionAborted);
    }
}
