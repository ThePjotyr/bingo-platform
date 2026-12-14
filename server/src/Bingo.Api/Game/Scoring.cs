using Bingo.Api.Domain;

namespace Bingo.Api.Game;

public sealed record PlayerStanding(
    int UserId,
    int Marks,
    int Lines,
    IReadOnlyList<string> CompletedLineKeys,
    bool FirstBingo,
    bool Blackout,
    int Points,
    int Rank);

public static class Scoring
{
    public static IReadOnlyList<PlayerStanding> ComputeStandings(
        Session session,
        IEnumerable<Card> cards,
        IEnumerable<SessionEntry> entries,
        IEnumerable<Mark> marks)
    {
        var rejectedEntries = entries
            .Where(e => e.Rejected)
            .Select(e => e.Index)
            .ToHashSet();

        var marksByUser = marks
            .Where(m => !m.Rejected && !rejectedEntries.Contains(m.EntryIndex))
            .GroupBy(m => m.UserId)
            .ToDictionary(
                g => g.Key,
                g => g.ToDictionary(m => m.EntryIndex, m => m.MarkedAt));

        var needed = CardGenerator.CellsNeeded(session.BoardSize, session.FreeCenter);
        var cardList = cards.ToList();

        var firstBingoUserId = (int?)null;
        var earliestBingoAt = DateTime.MaxValue;

        var raw = new List<(int UserId, int Marks, IReadOnlyList<CompletedLine> Completed, bool Blackout)>(cardList.Count);
        foreach (var card in cardList)
        {
            var layout = CardGenerator.Parse(card.Layout);
            var userMarks = marksByUser.GetValueOrDefault(card.UserId) ?? [];
            var completed = LineEvaluator.Completed(session.BoardSize, layout, userMarks);
            var validMarks = layout.Count(idx => idx != CardGenerator.FreeCell && userMarks.ContainsKey(idx));
            var blackout = validMarks == needed && needed > 0;

            foreach (var line in completed)
            {
                if (line.AchievedAt < earliestBingoAt ||
                    (line.AchievedAt == earliestBingoAt && (firstBingoUserId is null || card.UserId < firstBingoUserId.Value)))
                {
                    earliestBingoAt = line.AchievedAt;
                    firstBingoUserId = card.UserId;
                }
            }

            raw.Add((card.UserId, validMarks, completed, blackout));
        }

        var scored = raw
            .Select(r =>
            {
                var firstBingo = firstBingoUserId == r.UserId;
                var points =
                    (r.Marks * session.PointsPerMark) +
                    (r.Completed.Count * session.PointsPerLine) +
                    (firstBingo ? session.FirstBingoBonus : 0) +
                    (r.Blackout ? session.BlackoutBonus : 0);

                return new PlayerStanding(
                    r.UserId,
                    r.Marks,
                    r.Completed.Count,
                    r.Completed.Select(c => c.Key).ToArray(),
                    firstBingo,
                    r.Blackout,
                    points,
                    0);
            })
            .OrderByDescending(s => s.Points)
            .ThenByDescending(s => s.Lines)
            .ThenByDescending(s => s.Marks)
            .ThenBy(s => s.UserId)
            .ToList();

        // Competition ranking (1, 1, 3)
        var ranked = new List<PlayerStanding>(scored.Count);
        for (var i = 0; i < scored.Count; i++)
        {
            var cur = scored[i];
            var rank = i > 0 &&
                       scored[i - 1].Points == cur.Points &&
                       scored[i - 1].Lines == cur.Lines &&
                       scored[i - 1].Marks == cur.Marks
                ? ranked[i - 1].Rank
                : i + 1;
            ranked.Add(cur with { Rank = rank });
        }

        return ranked;
    }
}
