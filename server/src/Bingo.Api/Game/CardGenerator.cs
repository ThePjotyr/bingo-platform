namespace Bingo.Api.Game;

public static class CardGenerator
{
    public const int FreeCell = -1;

    public static int CellsNeeded(int boardSize, bool freeCenter) =>
        (boardSize * boardSize) - (HasFreeCell(boardSize, freeCenter) ? 1 : 0);

    public static bool HasFreeCell(int boardSize, bool freeCenter) => freeCenter && boardSize % 2 == 1;

    /// <summary>
    /// Picks <paramref name="count"/> entries for a session. Entries in <paramref name="avoid"/>
    /// (e.g. the previous session's draw) are only used when the rest of the pool is too small.
    /// </summary>
    public static IReadOnlyList<int> Draw(IReadOnlyCollection<int> poolIds, int count, long seed, IReadOnlySet<int>? avoid = null)
    {
        if (poolIds.Count < count)
        {
            throw new InvalidOperationException($"Need {count} active entries, the pool has {poolIds.Count}.");
        }

        var rng = new SeededRandom(SeededRandom.Mix(seed, 0));
        var ordered = poolIds.Distinct().Order().ToList();
        var fresh = ordered.Where(id => avoid is null || !avoid.Contains(id)).ToList();
        var stale = ordered.Where(id => avoid is not null && avoid.Contains(id)).ToList();
        rng.Shuffle(fresh);
        rng.Shuffle(stale);

        var picked = fresh.Take(count).ToList();
        if (picked.Count < count)
        {
            picked.AddRange(stale.Take(count - picked.Count));
        }

        rng.Shuffle(picked);
        return picked;
    }

    /// <summary>
    /// Builds a player's card: the same session entries for everyone, in a per-player order.
    /// Returns row-major session entry indexes, with <see cref="FreeCell"/> in the centre if enabled.
    /// </summary>
    public static int[] BuildLayout(long seed, int userId, int boardSize, bool freeCenter)
    {
        var needed = CellsNeeded(boardSize, freeCenter);
        var indexes = Enumerable.Range(0, needed).ToArray();
        new SeededRandom(SeededRandom.Mix(seed, userId + 1L)).Shuffle(indexes);

        var total = boardSize * boardSize;
        var center = HasFreeCell(boardSize, freeCenter) ? total / 2 : -1;
        var cells = new int[total];
        for (int cell = 0, next = 0; cell < total; cell++)
        {
            cells[cell] = cell == center ? FreeCell : indexes[next++];
        }

        return cells;
    }

    public static string Serialize(IEnumerable<int> cells) => string.Join(',', cells);

    public static int[] Parse(string layout) =>
        layout.Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Select(s => int.Parse(s, System.Globalization.CultureInfo.InvariantCulture))
            .ToArray();
}
