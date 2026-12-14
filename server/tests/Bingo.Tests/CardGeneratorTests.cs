using Bingo.Api.Game;

namespace Bingo.Tests;

public sealed class CardGeneratorTests
{
    [Fact]
    public void Draw_ReturnsExactCountWithNoDuplicates()
    {
        var pool = Enumerable.Range(1, 30).ToList();
        var drawn = CardGenerator.Draw(pool, 24, seed: 12345L);

        Assert.Equal(24, drawn.Count);
        Assert.Equal(24, drawn.Distinct().Count());
        Assert.All(drawn, id => Assert.InRange(id, 1, 30));
    }

    [Fact]
    public void Draw_ThrowsWhenPoolTooSmall()
    {
        var pool = Enumerable.Range(1, 10).ToList();
        var ex = Assert.Throws<InvalidOperationException>(() => CardGenerator.Draw(pool, 24, seed: 99L));
        Assert.Contains("Need 24", ex.Message);
    }

    [Fact]
    public void Draw_AvoidsPreviousEntriesWhenPoolIsLargeEnough()
    {
        var pool = Enumerable.Range(1, 50).ToList();
        var avoid = Enumerable.Range(1, 24).ToHashSet();

        var drawn = CardGenerator.Draw(pool, 24, seed: 777L, avoid);
        Assert.Equal(24, drawn.Count);
        Assert.DoesNotContain(drawn, id => avoid.Contains(id));
    }

    [Fact]
    public void Draw_FallsBackToAvoidedEntriesWhenNecessary()
    {
        var pool = Enumerable.Range(1, 30).ToList();
        var avoid = Enumerable.Range(1, 24).ToHashSet();

        var drawn = CardGenerator.Draw(pool, 24, seed: 777L, avoid);
        Assert.Equal(24, drawn.Count);
        Assert.Equal(24, drawn.Distinct().Count());
        // All 6 fresh entries (25..30) must be included.
        for (var id = 25; id <= 30; id++)
        {
            Assert.Contains(id, drawn);
        }
    }

    [Fact]
    public void BuildLayout_PlacesFreeCenterAndUsesSameEntrySetAcrossPlayers()
    {
        var alice = CardGenerator.BuildLayout(seed: 42L, userId: 1, boardSize: 5, freeCenter: true);
        var bob = CardGenerator.BuildLayout(seed: 42L, userId: 2, boardSize: 5, freeCenter: true);

        Assert.Equal(25, alice.Length);
        Assert.Equal(CardGenerator.FreeCell, alice[12]);
        Assert.Equal(CardGenerator.FreeCell, bob[12]);

        var aliceEntries = alice.Where(x => x != CardGenerator.FreeCell).Order().ToArray();
        var bobEntries = bob.Where(x => x != CardGenerator.FreeCell).Order().ToArray();
        Assert.Equal(Enumerable.Range(0, 24).ToArray(), aliceEntries);
        Assert.Equal(aliceEntries, bobEntries);
        Assert.NotEqual(alice, bob);
    }

    [Fact]
    public void BuildLayout_EvenBoardHasNoFreeCenterEvenIfFlagged()
    {
        var layout = CardGenerator.BuildLayout(seed: 42L, userId: 1, boardSize: 4, freeCenter: true);
        Assert.Equal(16, layout.Length);
        Assert.DoesNotContain(CardGenerator.FreeCell, layout);
        Assert.Equal(Enumerable.Range(0, 16).ToArray(), layout.Order().ToArray());
    }
}
