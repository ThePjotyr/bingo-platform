namespace Bingo.Api.Domain;

public sealed class User
{
    public int Id { get; set; }
    public required string Username { get; set; }
    public required string NormalizedUsername { get; set; }
    public required string DisplayName { get; set; }
    public required string PasswordHash { get; set; }
    public required string SecurityStamp { get; set; }
    public bool IsAdmin { get; set; }
    public bool IsDisabled { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? LastLoginAt { get; set; }

    public List<RoomMember> Memberships { get; set; } = [];
}

public enum RoomRole
{
    Player = 0,
    GameMaster = 1,
    Owner = 2,
}

public enum RoomMode
{
    Classic = 0,
    Lockout = 1,
    Coop = 2,
    Blitz = 3,
}

public sealed class Room
{
    public int Id { get; set; }
    public required string Name { get; set; }
    public required string Slug { get; set; }
    public string Description { get; set; } = "";
    public RoomMode Mode { get; set; } = RoomMode.Classic;
    public string Theme { get; set; } = "cyan";
    public int BoardSize { get; set; } = 5;
    public bool FreeCenter { get; set; } = true;
    public required string TimeZone { get; set; }
    public bool AvoidRepeats { get; set; } = true;
    public bool AllowSuggestions { get; set; } = true;
    public int DefaultDurationMinutes { get; set; } = 240;
    public int PointsPerMark { get; set; } = 1;
    public int PointsPerLine { get; set; } = 5;
    public int FirstBingoBonus { get; set; } = 10;
    public int BlackoutBonus { get; set; } = 15;
    public bool Archived { get; set; }
    public DateTime CreatedAt { get; set; }

    public List<RoomMember> Members { get; set; } = [];
    public List<Entry> Entries { get; set; } = [];
    public List<Schedule> Schedules { get; set; } = [];
    public List<Session> Sessions { get; set; } = [];
    public List<Invite> Invites { get; set; } = [];
}

public sealed class RoomMember
{
    public int RoomId { get; set; }
    public Room? Room { get; set; }
    public int UserId { get; set; }
    public User? User { get; set; }
    public RoomRole Role { get; set; }
    public DateTime JoinedAt { get; set; }
}

public enum EntryStatus
{
    Active = 0,
    Suggested = 1,
    Retired = 2,
}

public sealed class Entry
{
    public int Id { get; set; }
    public int RoomId { get; set; }
    public Room? Room { get; set; }
    public required string Text { get; set; }
    public EntryStatus Status { get; set; }
    public int? CreatedByUserId { get; set; }
    public User? CreatedBy { get; set; }
    public DateTime CreatedAt { get; set; }
}

public sealed class Invite
{
    public int Id { get; set; }
    public int RoomId { get; set; }
    public Room? Room { get; set; }
    public required string Code { get; set; }
    public RoomRole Role { get; set; }
    public int? CreatedByUserId { get; set; }
    public User? CreatedBy { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? ExpiresAt { get; set; }
    public int? MaxUses { get; set; }
    public int Uses { get; set; }
    public bool Revoked { get; set; }

    public bool IsUsable(DateTime nowUtc) =>
        !Revoked
        && (ExpiresAt is null || ExpiresAt > nowUtc)
        && (MaxUses is null || Uses < MaxUses);
}

public sealed class Schedule
{
    public int Id { get; set; }
    public int RoomId { get; set; }
    public Room? Room { get; set; }

    /// <summary>Bit n set means <see cref="DayOfWeek"/> n (Sunday = bit 0).</summary>
    public int DaysMask { get; set; }

    public TimeOnly LocalStart { get; set; }
    public int DurationMinutes { get; set; }
    public bool Enabled { get; set; } = true;
    public DateTime CreatedAt { get; set; }

    /// <summary>Most recent slot (UTC) that has been handled, so a slot never fires twice.</summary>
    public DateTime? LastFiredAt { get; set; }
}

public enum SessionStatus
{
    Scheduled = 0,
    Open = 1,
    Closed = 2,
    Cancelled = 3,
}

public sealed class Session
{
    public int Id { get; set; }
    public int RoomId { get; set; }
    public Room? Room { get; set; }
    public int Number { get; set; }
    public string Title { get; set; } = "";
    public SessionStatus Status { get; set; }
    public DateTime StartsAt { get; set; }
    public DateTime? ClosesAt { get; set; }
    public DateTime? OpenedAt { get; set; }
    public DateTime? ClosedAt { get; set; }
    public int? ScheduleId { get; set; }
    public long Seed { get; set; }
    public RoomMode Mode { get; set; } = RoomMode.Classic;

    public int BoardSize { get; set; }
    public bool FreeCenter { get; set; }
    public int PointsPerMark { get; set; }
    public int PointsPerLine { get; set; }
    public int FirstBingoBonus { get; set; }
    public int BlackoutBonus { get; set; }

    public List<SessionEntry> Entries { get; set; } = [];
    public List<Card> Cards { get; set; } = [];
    public List<Mark> Marks { get; set; } = [];
    public List<SessionResult> Results { get; set; } = [];
}

public sealed class SessionEntry
{
    public int SessionId { get; set; }
    public Session? Session { get; set; }
    public int Index { get; set; }
    public int? EntryId { get; set; }
    public Entry? Entry { get; set; }
    public required string Text { get; set; }
    public bool Rejected { get; set; }
}

public sealed class Card
{
    public int SessionId { get; set; }
    public Session? Session { get; set; }
    public int UserId { get; set; }
    public User? User { get; set; }

    /// <summary>Comma separated session entry indexes, row-major; -1 is the free cell.</summary>
    public required string Layout { get; set; }

    public DateTime CreatedAt { get; set; }
}

public sealed class Mark
{
    public int Id { get; set; }
    public int SessionId { get; set; }
    public Session? Session { get; set; }
    public int UserId { get; set; }
    public User? User { get; set; }
    public int EntryIndex { get; set; }
    public DateTime MarkedAt { get; set; }
    public bool Rejected { get; set; }
    public int? RejectedByUserId { get; set; }
}

public sealed class SessionResult
{
    public int SessionId { get; set; }
    public Session? Session { get; set; }
    public int UserId { get; set; }
    public User? User { get; set; }
    public int Marks { get; set; }
    public int Lines { get; set; }
    public bool FirstBingo { get; set; }
    public bool Blackout { get; set; }
    public int Points { get; set; }
    public int Rank { get; set; }
}
