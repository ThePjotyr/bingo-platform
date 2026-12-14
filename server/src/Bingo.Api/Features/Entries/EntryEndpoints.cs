using System.Security.Claims;
using Bingo.Api.Data;
using Bingo.Api.Domain;
using Bingo.Api.Realtime;
using Bingo.Api.Security;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;

namespace Bingo.Api.Features.Entries;

public static class EntryEndpoints
{
    public sealed record EntryTextRequest(string Text);
    public sealed record BulkEntriesRequest(string Lines);
    public sealed record UpdateEntryRequest(string? Text, string? Status);

    public static IEndpointRouteBuilder MapEntryEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/rooms/{roomId:int}/entries", ListEntriesAsync).RequireAuthorization();
        app.MapPost("/api/rooms/{roomId:int}/entries", AddEntryAsync).RequireAuthorization();
        app.MapPost("/api/rooms/{roomId:int}/entries/bulk", BulkAddEntriesAsync).RequireAuthorization();
        app.MapPost("/api/rooms/{roomId:int}/entries/suggest", SuggestEntryAsync).RequireAuthorization();

        app.MapPatch("/api/entries/{entryId:int}", UpdateEntryAsync).RequireAuthorization();
        app.MapDelete("/api/entries/{entryId:int}", DeleteEntryAsync).RequireAuthorization();
        app.MapPost("/api/entries/{entryId:int}/approve", ApproveEntryAsync).RequireAuthorization();

        return app;
    }

    private static async Task<IResult> ListEntriesAsync(
        int roomId,
        string? status,
        BingoDbContext db,
        ClaimsPrincipal principal,
        CancellationToken ct)
    {
        var access = await RoomAuthorization.GetRoomAccessAsync(db, principal, roomId, ct);
        if (access is null)
        {
            return Results.NotFound();
        }

        var query = db.Entries
            .AsNoTracking()
            .Where(e => e.RoomId == roomId);

        if (!access.IsGmOrAbove)
        {
            query = query.Where(e =>
                e.Status == EntryStatus.Active ||
                (e.Status == EntryStatus.Suggested && e.CreatedByUserId == access.User.Id));
        }
        else if (!string.IsNullOrWhiteSpace(status) && Enum.TryParse<EntryStatus>(status, true, out var filterStatus))
        {
            query = query.Where(e => e.Status == filterStatus);
        }

        var items = await query
            .Include(e => e.CreatedBy)
            .OrderBy(e => e.Status)
            .ThenByDescending(e => e.Id)
            .Select(e => new
            {
                e.Id,
                e.RoomId,
                e.Text,
                status = e.Status.ToString(),
                createdBy = e.CreatedBy != null ? e.CreatedBy.DisplayName : null,
                e.CreatedByUserId,
                e.CreatedAt,
            })
            .ToListAsync(ct);

        return Results.Ok(items);
    }

    private static async Task<IResult> AddEntryAsync(
        int roomId,
        EntryTextRequest req,
        BingoDbContext db,
        TimeProvider time,
        IHubContext<RoomHub> hub,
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

        var text = (req.Text ?? "").Trim();
        if (text.Length is < 2 or > 200)
        {
            return Results.BadRequest(new { error = "Entry text must be 2-200 characters." });
        }

        var entry = new Entry
        {
            RoomId = roomId,
            Text = text,
            Status = EntryStatus.Active,
            CreatedByUserId = access.User.Id,
            CreatedAt = time.GetUtcNow().UtcDateTime,
        };
        db.Entries.Add(entry);
        await db.SaveChangesAsync(ct);

        await hub.Clients.Group(RoomHub.RoomGroup(roomId)).SendAsync("EntriesChanged", new { roomId }, ct);
        return Results.Ok(new { entry.Id, entry.Text, status = entry.Status.ToString(), entry.CreatedAt });
    }

    private static async Task<IResult> BulkAddEntriesAsync(
        int roomId,
        BulkEntriesRequest req,
        BingoDbContext db,
        TimeProvider time,
        IHubContext<RoomHub> hub,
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

        var existingTexts = await db.Entries
            .AsNoTracking()
            .Where(e => e.RoomId == roomId && e.Status != EntryStatus.Retired)
            .Select(e => e.Text.ToLower())
            .ToListAsync(ct);

        var seen = existingTexts.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var now = time.GetUtcNow().UtcDateTime;
        var added = 0;

        var lines = (req.Lines ?? "").Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
        foreach (var raw in lines)
        {
            var text = raw.Trim();
            if (text.Length is < 2 or > 200)
            {
                continue;
            }

            if (!seen.Add(text))
            {
                continue;
            }

            db.Entries.Add(new Entry
            {
                RoomId = roomId,
                Text = text,
                Status = EntryStatus.Active,
                CreatedByUserId = access.User.Id,
                CreatedAt = now,
            });
            added++;
        }

        if (added > 0)
        {
            await db.SaveChangesAsync(ct);
            await hub.Clients.Group(RoomHub.RoomGroup(roomId)).SendAsync("EntriesChanged", new { roomId }, ct);
        }

        return Results.Ok(new { added });
    }

    private static async Task<IResult> SuggestEntryAsync(
        int roomId,
        EntryTextRequest req,
        BingoDbContext db,
        TimeProvider time,
        IHubContext<RoomHub> hub,
        ClaimsPrincipal principal,
        CancellationToken ct)
    {
        var access = await RoomAuthorization.GetRoomAccessAsync(db, principal, roomId, ct);
        if (access is null)
        {
            return Results.NotFound();
        }

        if (!access.Room.AllowSuggestions && !access.IsGmOrAbove)
        {
            return Results.BadRequest(new { error = "Suggestions are disabled in this room." });
        }

        var text = (req.Text ?? "").Trim();
        if (text.Length is < 2 or > 200)
        {
            return Results.BadRequest(new { error = "Entry text must be 2-200 characters." });
        }

        var entry = new Entry
        {
            RoomId = roomId,
            Text = text,
            Status = EntryStatus.Suggested,
            CreatedByUserId = access.User.Id,
            CreatedAt = time.GetUtcNow().UtcDateTime,
        };
        db.Entries.Add(entry);
        await db.SaveChangesAsync(ct);

        await hub.Clients.Group(RoomHub.RoomGroup(roomId)).SendAsync("EntriesChanged", new { roomId }, ct);
        return Results.Ok(new { entry.Id, entry.Text, status = entry.Status.ToString(), entry.CreatedAt });
    }

    private static async Task<IResult> UpdateEntryAsync(
        int entryId,
        UpdateEntryRequest req,
        BingoDbContext db,
        IHubContext<RoomHub> hub,
        ClaimsPrincipal principal,
        CancellationToken ct)
    {
        var entry = await db.Entries.FirstOrDefaultAsync(e => e.Id == entryId, ct);
        if (entry is null)
        {
            return Results.NotFound();
        }

        var access = await RoomAuthorization.GetRoomAccessAsync(db, principal, entry.RoomId, ct);
        if (access is null)
        {
            return Results.NotFound();
        }

        if (!access.IsGmOrAbove)
        {
            return Results.Forbid();
        }

        if (req.Text is not null)
        {
            var text = req.Text.Trim();
            if (text.Length is < 2 or > 200)
            {
                return Results.BadRequest(new { error = "Entry text must be 2-200 characters." });
            }

            entry.Text = text;
        }

        if (req.Status is not null)
        {
            if (!Enum.TryParse<EntryStatus>(req.Status, true, out var status))
            {
                return Results.BadRequest(new { error = "Invalid status. Use Active, Suggested, or Retired." });
            }

            entry.Status = status;
        }

        await db.SaveChangesAsync(ct);
        await hub.Clients.Group(RoomHub.RoomGroup(entry.RoomId)).SendAsync("EntriesChanged", new { roomId = entry.RoomId }, ct);
        return Results.Ok(new { entry.Id, entry.Text, status = entry.Status.ToString() });
    }

    private static async Task<IResult> DeleteEntryAsync(
        int entryId,
        BingoDbContext db,
        IHubContext<RoomHub> hub,
        ClaimsPrincipal principal,
        CancellationToken ct)
    {
        var entry = await db.Entries.FirstOrDefaultAsync(e => e.Id == entryId, ct);
        if (entry is null)
        {
            return Results.NotFound();
        }

        var access = await RoomAuthorization.GetRoomAccessAsync(db, principal, entry.RoomId, ct);
        if (access is null)
        {
            return Results.NotFound();
        }

        var isOwnSuggestion = entry.Status == EntryStatus.Suggested && entry.CreatedByUserId == access.User.Id;
        if (!access.IsGmOrAbove && !isOwnSuggestion)
        {
            return Results.Forbid();
        }

        db.Entries.Remove(entry);
        await db.SaveChangesAsync(ct);
        await hub.Clients.Group(RoomHub.RoomGroup(entry.RoomId)).SendAsync("EntriesChanged", new { roomId = entry.RoomId }, ct);
        return Results.Ok(new { ok = true });
    }

    private static async Task<IResult> ApproveEntryAsync(
        int entryId,
        BingoDbContext db,
        IHubContext<RoomHub> hub,
        ClaimsPrincipal principal,
        CancellationToken ct)
    {
        var entry = await db.Entries.FirstOrDefaultAsync(e => e.Id == entryId, ct);
        if (entry is null)
        {
            return Results.NotFound();
        }

        var access = await RoomAuthorization.GetRoomAccessAsync(db, principal, entry.RoomId, ct);
        if (access is null)
        {
            return Results.NotFound();
        }

        if (!access.IsGmOrAbove)
        {
            return Results.Forbid();
        }

        entry.Status = EntryStatus.Active;
        await db.SaveChangesAsync(ct);
        await hub.Clients.Group(RoomHub.RoomGroup(entry.RoomId)).SendAsync("EntriesChanged", new { roomId = entry.RoomId }, ct);
        return Results.Ok(new { entry.Id, entry.Text, status = entry.Status.ToString() });
    }
}
