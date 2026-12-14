using Bingo.Api.Game;

namespace Bingo.Tests;

public sealed class LineEvaluatorTests
{
    [Fact]
    public void Completed_DetectsRowColumnAndDiagonalWithFreeCenter()
    {
        var layout = CardGenerator.BuildLayout(seed: 100L, userId: 1, boardSize: 5, freeCenter: true);
        var t0 = new DateTime(2026, 12, 1, 19, 0, 0, DateTimeKind.Utc);

        // Mark middle row (row 2: cells 10, 11, [12=free], 13, 14)
        var marks = new Dictionary<int, DateTime>
        {
            [layout[10]] = t0.AddSeconds(1),
            [layout[11]] = t0.AddSeconds(2),
            [layout[13]] = t0.AddSeconds(3),
            [layout[14]] = t0.AddSeconds(4),
        };

        var completed = LineEvaluator.Completed(5, layout, marks);
        var row2 = Assert.Single(completed);
        Assert.Equal("r2", row2.Key);
        Assert.Equal(t0.AddSeconds(4), row2.AchievedAt);

        // Complete main diagonal (cells 0, 6, [12=free], 18, 24)
        marks[layout[0]] = t0.AddSeconds(5);
        marks[layout[6]] = t0.AddSeconds(6);
        marks[layout[18]] = t0.AddSeconds(7);
        marks[layout[24]] = t0.AddSeconds(8);

        completed = LineEvaluator.Completed(5, layout, marks);
        Assert.Equal(2, completed.Count);
        Assert.Contains(completed, c => c.Key == "r2");
        Assert.Contains(completed, c => c.Key == "d0");
    }

    [Fact]
    public void Completed_3x3WithoutFreeCenter_DetectsAllLinesOnFullBoard()
    {
        var layout = CardGenerator.BuildLayout(seed: 5L, userId: 2, boardSize: 3, freeCenter: false);
        var t0 = new DateTime(2026, 12, 1, 19, 0, 0, DateTimeKind.Utc);
        var marks = layout.ToDictionary(idx => idx, _ => t0);

        var completed = LineEvaluator.Completed(3, layout, marks);
        Assert.Equal(8, completed.Count); // 3 rows + 3 cols + 2 diagonals
    }
}
