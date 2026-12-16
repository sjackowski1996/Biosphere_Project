using System;

namespace Biosphere.Sim;

/// <summary>
/// Small deterministic random number generator (SplitMix64).
/// The same seed always gives the same sequence on every machine, which keeps
/// map generation repeatable. Never use System.Random in the simulation.
/// </summary>
public sealed class Rng
{
    private ulong _state;

    public Rng(ulong seed)
    {
        _state = seed ^ 0x9E3779B97F4A7C15UL;
        if (_state == 0) _state = 1;
    }

    /// <summary>The generator's position in its sequence, for save games.</summary>
    public ulong State
    {
        get => _state;
        set => _state = value;
    }

    public ulong NextU64()
    {
        ulong z = _state += 0x9E3779B97F4A7C15UL;
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        return z ^ (z >> 31);
    }

    public double NextDouble() => (NextU64() >> 11) * (1.0 / (1UL << 53));
    public float NextFloat() => (float)NextDouble();

    /// <summary>Integer in [min, maxExclusive).</summary>
    public int Range(int min, int maxExclusive)
    {
        if (maxExclusive <= min) return min;
        return min + (int)(NextU64() % (ulong)(maxExclusive - min));
    }

    public float Range(float min, float max) => min + (max - min) * NextFloat();
    public bool Chance(float p) => NextFloat() < p;

    public T Pick<T>(T[] items) => items[Range(0, items.Length)];

    /// <summary>FNV-1a hash, used to turn seed text into a number.</summary>
    public static ulong Hash(string text)
    {
        ulong h = 14695981039346656037UL;
        foreach (char c in text)
        {
            h ^= c;
            h *= 1099511628211UL;
        }
        return h;
    }

    /// <summary>Turns any seed text into a 64-bit seed. Plain numbers are used as-is.</summary>
    public static ulong SeedFromText(string text)
    {
        text = (text ?? "").Trim();
        if (ulong.TryParse(text, out ulong n)) return n;
        return Hash(text);
    }

    public static ulong Mix(ulong seed, ulong salt)
    {
        var r = new Rng(seed ^ (salt * 0xD1B54A32D192ED03UL));
        return r.NextU64();
    }
}
