using Bingo.Api.Domain;
using Bingo.Api.Game;

namespace Bingo.Tests;

public sealed class ScoringTests
{
    [Fact]
    public void ComputeStandings_AwardsFirstBingoAndRevokesOnReject()
    {
        var session = new Session
        {
            Id = 1,
            RoomId = 1,
            Number = 1,
            BoardSize = 3,
            FreeCenter = true,
            PointsPerMark = 1,
            PointsPerLine = 5,
            FirstBingoBonus = 10,
            BlackoutBonus = 15,
        };

        var layout1 = new[] { 0, 1, 2, 3, -1, 4, 5, 6, 7 };
        var layout2 = new[] { 7, 6, 5, 4, -1, 3, 2, 1, 0 };

        var cards = new[]
        {
            new Card { SessionId = 1, UserId = 1, Layout = CardGenerator.Serialize(layout1) },
            new Card { SessionId = 1, UserId = 2, Layout = CardGenerator.Serialize(layout2) },
        };

        var entries = Enumerable.Range(0, 8)
            .Select(i => new SessionEntry { SessionId = 1, Index = i, Text = $"E{i}" })
            .ToList();

        var t0 = new DateTime(2026, 12, 1, 19, 0, 0, DateTimeKind.Utc);

        // User 1 completes row 0 at t+10s; User 2 completes row 0 (entries 7,6,5) at t+20s.
        var marks = new List<Mark>
        {
            new() { Id = 1, SessionId = 1, UserId = 1, EntryIndex = 0, MarkedAt = t0.AddSeconds(1) },
            new() { Id = 2, SessionId = 1, UserId = 1, EntryIndex = 1, MarkedAt = t0.AddSeconds(2) },
            new() { Id = 3, SessionId = 1, UserId = 1, EntryIndex = 2, MarkedAt = t0.AddSeconds(10) },
            new() { Id = 4, SessionId = 1, UserId = 2, EntryIndex = 7, MarkedAt = t0.AddSeconds(5) },
            new() { Id = 5, SessionId = 1, UserId = 2, EntryIndex = 6, MarkedAt = t0.AddSeconds(6) },
            new() { Id = 6, SessionId = 1, UserId = 2, EntryIndex = 5, MarkedAt = t0.AddSeconds(20) },
        };

        var standings = Scoring.ComputeStandings(session, cards, entries, marks);
        Assert.Equal(1, standings[0].UserId);
        Assert.True(standings[0].FirstBingo);
        Assert.Equal(3 + 5 + 10, standings[0].Points);
        Assert.Equal(1, standings[0].Rank);

        Assert.Equal(2, standings[1].UserId);
        Assert.False(standings[1].FirstBingo);
        Assert.Equal(3 + 5, standings[1].Points);
        Assert.Equal(2, standings[1].Rank);

        // Reject User 1's mark on entry 2 -> User 1 loses line + first bingo, User 2 gets first bingo!
        marks[2].Rejected = true;
        standings = Scoring.ComputeStandings(session, cards, entries, marks);

        Assert.Equal(2, standings[0].UserId);
        Assert.True(standings[0].FirstBingo);
        Assert.Equal(3 + 5 + 10, standings[0].Points);

        Assert.Equal(1, standings[1].UserId);
        Assert.False(standings[1].FirstBingo);
        Assert.Equal(0, standings[1].Lines);
        Assert.Equal(2, standings[1].Points);
    }

    [Fact]
    public void ComputeStandings_TiesShareSameRank()
    {
        var session = new Session
        {
            Id = 1,
            RoomId = 1,
            Number = 1,
            BoardSize = 3,
            FreeCenter = true,
            PointsPerMark = 1,
            PointsPerLine = 5,
            FirstBingoBonus = 10,
            BlackoutBonus = 15,
        };

        var layout = CardGenerator.Serialize([0, 1, 2, 3, -1, 4, 5, 6, 7]);
        var cards = new[]
        {
            new Card { SessionId = 1, UserId = 1, Layout = layout },
            new Card { SessionId = 1, UserId = 2, Layout = layout },
            new Card { SessionId = 1, UserId = 3, Layout = layout },
        };
        var entries = Enumerable.Range(0, 8)
            .Select(i => new SessionEntry { SessionId = 1, Index = i, Text = $"E{i}" })
            .ToList();

        var t0 = new DateTime(2026, 12, 1, 19, 0, 0, DateTimeKind.Utc);
        var marks = new[]
        {
            new Mark { Id = 1, SessionId = 1, UserId = 1, EntryIndex = 0, MarkedAt = t0 },
            new Mark { Id = 2, SessionId = 1, UserId = 2, EntryIndex = 0, MarkedAt = t0 },
        };

        var standings = Scoring.ComputeStandings(session, cards, entries, marks);
        Assert.Equal(1, standings[0].Rank);
        Assert.Equal(1, standings[1].Rank);
        Assert.Equal(3, standings[2].Rank);
    }

    [Fact]
    public void ComputeStandings_CoopMode_SharesLinesAndRewardsSpotters()
    {
        var session = new Session
        {
            Id = 1,
            RoomId = 1,
            Number = 1,
            Mode = RoomMode.Coop,
            BoardSize = 3,
            FreeCenter = true,
            PointsPerMark = 1,
            PointsPerLine = 5,
            FirstBingoBonus = 10,
            BlackoutBonus = 15,
        };

        var layout = CardGenerator.Serialize([0, 1, 2, 3, -1, 4, 5, 6, 7]);
        var cards = new[]
        {
            new Card { SessionId = 1, UserId = 1, Layout = layout },
            new Card { SessionId = 1, UserId = 2, Layout = layout },
            new Card { SessionId = 1, UserId = 3, Layout = layout },
        };
        var entries = Enumerable.Range(0, 8)
            .Select(i => new SessionEntry { SessionId = 1, Index = i, Text = $"E{i}" })
            .ToList();

        var t0 = new DateTime(2026, 12, 1, 19, 0, 0, DateTimeKind.Utc);
        // User 1 marks 0, 1; User 2 completes row 0 with 2; User 3 marks nothing.
        var marks = new[]
        {
            new Mark { Id = 1, SessionId = 1, UserId = 1, EntryIndex = 0, MarkedAt = t0.AddSeconds(1) },
            new Mark { Id = 2, SessionId = 1, UserId = 1, EntryIndex = 1, MarkedAt = t0.AddSeconds(2) },
            new Mark { Id = 3, SessionId = 1, UserId = 2, EntryIndex = 2, MarkedAt = t0.AddSeconds(3) },
        };

        var standings = Scoring.ComputeStandings(session, cards, entries, marks);
        // User 2 gets 1 mark + 1 shared line (5) + first bingo (10) = 16
        Assert.Equal(2, standings[0].UserId);
        Assert.Equal(16, standings[0].Points);
        Assert.True(standings[0].FirstBingo);

        // User 1 gets 2 marks + 1 shared line (5) = 7
        Assert.Equal(1, standings[1].UserId);
        Assert.Equal(7, standings[1].Points);
        Assert.False(standings[1].FirstBingo);

        // User 3 marked nothing -> 0 pts, 0 lines
        Assert.Equal(3, standings[2].UserId);
        Assert.Equal(0, standings[2].Points);
        Assert.Equal(0, standings[2].Lines);
    }
}
