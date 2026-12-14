namespace Bingo.Api.Game;

public sealed record BoardLine(string Key, int[] Cells);

public static class LineEvaluator
{
    private static readonly Dictionary<int, BoardLine[]> Cache = [];
    private static readonly Lock CacheLock = new();

    /// <summary>All rows, columns and both diagonals of a square board (cell indexes, row-major).</summary>
    public static IReadOnlyList<BoardLine> Lines(int size)
    {
        lock (CacheLock)
        {
            if (Cache.TryGetValue(size, out var cached))
            {
                return cached;
            }

            var lines = new List<BoardLine>(size * 2 + 2);
            for (var r = 0; r < size; r++)
            {
                lines.Add(new BoardLine($"r{r}", Enumerable.Range(0, size).Select(c => r * size + c).ToArray()));
            }

            for (var c = 0; c < size; c++)
            {
                lines.Add(new BoardLine($"c{c}", Enumerable.Range(0, size).Select(r => r * size + c).ToArray()));
            }

            lines.Add(new BoardLine("d0", Enumerable.Range(0, size).Select(i => i * size + i).ToArray()));
            lines.Add(new BoardLine("d1", Enumerable.Range(0, size).Select(i => i * size + (size - 1 - i)).ToArray()));

            var result = lines.ToArray();
            Cache[size] = result;
            return result;
        }
    }

    /// <summary>
    /// Completed lines for a card. <paramref name="markedAt"/> maps session entry index to the time
    /// of a valid mark. A line counts as completed at the time of its last mark.
    /// </summary>
    public static IReadOnlyList<CompletedLine> Completed(int size, IReadOnlyList<int> layout, IReadOnlyDictionary<int, DateTime> markedAt)
    {
        var completed = new List<CompletedLine>();
        foreach (var line in Lines(size))
        {
            var latest = DateTime.MinValue;
            var full = true;
            foreach (var cell in line.Cells)
            {
                var entryIndex = layout[cell];
                if (entryIndex == CardGenerator.FreeCell)
                {
                    continue;
                }

                if (!markedAt.TryGetValue(entryIndex, out var at))
                {
                    full = false;
                    break;
                }

                if (at > latest)
                {
                    latest = at;
                }
            }

            if (full)
            {
                completed.Add(new CompletedLine(line.Key, latest));
            }
        }

        return completed;
    }
}

public sealed record CompletedLine(string Key, DateTime AchievedAt);
