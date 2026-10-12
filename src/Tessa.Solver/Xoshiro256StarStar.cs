namespace Tessa.Solver;

/// <summary>
/// xoshiro256** RNG — identical algorithm to core/rng.py in Lamella-2.2_.
/// Reference: https://prng.di.unimi.it/xoshiro256starstar.c
/// State: four uint64 values initialised from a single integer via splitmix64.
/// </summary>
public sealed class Xoshiro256StarStar
{
    private ulong _s0, _s1, _s2, _s3;

    public Xoshiro256StarStar(int seed)
    {
        ulong s = (ulong)seed;
        _s0 = SplitMix64(ref s);
        _s1 = SplitMix64(ref s);
        _s2 = SplitMix64(ref s);
        _s3 = SplitMix64(ref s);
    }

    public ulong NextUInt64()
    {
        ulong result = RotL(_s1 * 5, 7) * 9;
        ulong t = _s1 << 17;
        _s2 ^= _s0;
        _s3 ^= _s1;
        _s1 ^= _s2;
        _s0 ^= _s3;
        _s2 ^= t;
        _s3 = RotL(_s3, 45);
        return result;
    }

    /// <summary>Uniform double in [0, 1) — top 53 bits, mirrors Python next_double().</summary>
    public double NextDouble() => (NextUInt64() >> 11) * (1.0 / (1UL << 53));

    /// <summary>
    /// Uniform integer in [lo, hiExclusive) — drop-in for System.Random.Next(lo, hiExclusive).
    /// Python equivalent: next_int(lo, hiExclusive - 1).
    /// </summary>
    public int Next(int lo, int hiExclusive) =>
        lo + (int)(NextUInt64() % (ulong)(hiExclusive - lo));

    private static ulong RotL(ulong x, int k) => (x << k) | (x >> (64 - k));

    private static ulong SplitMix64(ref ulong state)
    {
        state += 0x9E3779B97F4A7C15UL;
        ulong z = state;
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        return z ^ (z >> 31);
    }
}
