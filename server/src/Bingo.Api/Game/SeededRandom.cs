namespace Bingo.Api.Game;

/// <summary>
/// Small deterministic PRNG (SplitMix64). Unlike <see cref="Random"/>, its output is part of
/// this codebase, so draws and layouts stay reproducible across runtime versions.
/// </summary>
public sealed class SeededRandom(ulong seed)
{
    private ulong _state = seed;

    public static ulong Mix(long seed, long salt)
    {
        var z = unchecked((ulong)seed ^ ((ulong)salt * 0xD1B54A32D192ED03UL));
        return Finalize(z + 0x9E3779B97F4A7C15UL);
    }

    public ulong NextUInt64()
    {
        _state = unchecked(_state + 0x9E3779B97F4A7C15UL);
        return Finalize(_state);
    }

    /// <summary>Uniform integer in [0, maxExclusive).</summary>
    public int Next(int maxExclusive)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxExclusive);
        var bound = (ulong)maxExclusive;
        var limit = ulong.MaxValue - (ulong.MaxValue % bound);
        ulong value;
        do
        {
            value = NextUInt64();
        }
        while (value >= limit);
        return (int)(value % bound);
    }

    public void Shuffle<T>(IList<T> items)
    {
        for (var i = items.Count - 1; i > 0; i--)
        {
            var j = Next(i + 1);
            (items[i], items[j]) = (items[j], items[i]);
        }
    }

    private static ulong Finalize(ulong z)
    {
        z = unchecked((z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL);
        z = unchecked((z ^ (z >> 27)) * 0x94D049BB133111EBUL);
        return z ^ (z >> 31);
    }
}
