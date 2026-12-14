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

        var validMarksList = marks
            .Where(m => !m.Rejected && !rejectedEntries.Contains(m.EntryIndex))
            .ToList();

        var needed = CardGenerator.CellsNeeded(session.BoardSize, session.FreeCenter);
        var cardList = cards.ToList();

        if (session.Mode == RoomMode.Coop)
        {
            return ComputeCoopStandings(session, cardList, validMarksList, needed);
        }

        var marksByUser = validMarksList
            .GroupBy(m => m.UserId)
            .ToDictionary(
                g => g.Key,
                g => g.ToDictionary(m => m.EntryIndex, m => m.MarkedAt));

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

        return RankStandings(session, raw, firstBingoUserId);
    }

    private static IReadOnlyList<PlayerStanding> ComputeCoopStandings(
        Session session,
        List<Card> cardList,
        List<Mark> validMarksList,
        int needed)
    {
        if (cardList.Count == 0)
        {
            return [];
        }

        var earliestByEntry = validMarksList
            .GroupBy(m => m.EntryIndex)
            .ToDictionary(g => g.Key, g => g.OrderBy(m => m.MarkedAt).ThenBy(m => m.Id).First());

        var sharedLayout = CardGenerator.Parse(cardList[0].Layout);
        var sharedMarkedAt = earliestByEntry.ToDictionary(kv => kv.Key, kv => kv.Value.MarkedAt);
        var sharedCompleted = LineEvaluator.Completed(session.BoardSize, sharedLayout, sharedMarkedAt);
        var partyBlackout = sharedLayout.Count(idx => idx != CardGenerator.FreeCell && sharedMarkedAt.ContainsKey(idx)) == needed && needed > 0;

        int? firstBingoUserId = null;
        if (sharedCompleted.Count > 0)
        {
            var earliestLine = sharedCompleted.OrderBy(c => c.AchievedAt).First();
            var lineDef = LineEvaluator.Lines(session.BoardSize).First(l => l.Key == earliestLine.Key);
            var decidingMark = lineDef.Cells
                .Select(c => sharedLayout[c])
                .Where(idx => idx != CardGenerator.FreeCell && earliestByEntry.ContainsKey(idx))
                .Select(idx => earliestByEntry[idx])
                .OrderByDescending(m => m.MarkedAt)
                .FirstOrDefault();
            firstBingoUserId = decidingMark?.UserId;
        }

        var markCountsByUser = validMarksList
            .GroupBy(m => m.UserId)
            .ToDictionary(g => g.Key, g => g.Count());

        var raw = new List<(int UserId, int Marks, IReadOnlyList<CompletedLine> Completed, bool Blackout)>(cardList.Count);
        foreach (var card in cardList)
        {
            var myMarks = markCountsByUser.GetValueOrDefault(card.UserId);
            raw.Add(myMarks > 0
                ? (card.UserId, myMarks, sharedCompleted, partyBlackout)
                : (card.UserId, 0, Array.Empty<CompletedLine>(), false));
        }

        return RankStandings(session, raw, firstBingoUserId);
    }

    private static IReadOnlyList<PlayerStanding> RankStandings(
        Session session,
        List<(int UserId, int Marks, IReadOnlyList<CompletedLine> Completed, bool Blackout)> raw,
        int? firstBingoUserId)
    {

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
