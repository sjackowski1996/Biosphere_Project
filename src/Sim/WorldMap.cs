using System;
using System.Collections.Generic;

namespace Biosphere.Sim;

public enum Terrain : byte
{
    Ground,
    Moss,
    Sand,
    Rock,
    Water,
}

public readonly record struct Hive(int X, int Y);

public sealed class WeakSpot
{
    public int Index;
    public float Angle;
    public List<int> Tiles = new();
    public float CenterX, CenterY;
}

/// <summary>
/// Plain tile data for one Biosphere. Index tiles with <see cref="Idx"/>.
/// Rendering code reads this but never writes it.
/// </summary>
public sealed class WorldMap
{
    public const byte RingNone = 0;
    public const byte RingSolid = 1;
    // Ring values >= 2 are weak spots: index = value - 2.

    public readonly int W, H;
    public readonly Terrain[] Terrain;
    public readonly Deposit[] Deposit;
    public readonly int[] Amount;
    public readonly bool[] InDome;
    public readonly byte[] Ring;
    /// <summary>Water tiles with a finished road on them: walkable.</summary>
    public readonly bool[] Bridged;
    /// <summary>Fertile soil: farms must sit on it. Denser near water.</summary>
    public readonly bool[] Fertile;

    public float CenterX, CenterY, DomeRadius;
    public readonly List<Hive> Hives = new();
    public readonly List<WeakSpot> WeakSpots = new();
    public ulong Seed;

    public WorldMap(int w, int h)
    {
        W = w;
        H = h;
        int n = w * h;
        Terrain = new Terrain[n];
        Deposit = new Deposit[n];
        Amount = new int[n];
        InDome = new bool[n];
        Ring = new byte[n];
        Bridged = new bool[n];
        Fertile = new bool[n];
    }

    public int Count => W * H;
    public int Idx(int x, int y) => y * W + x;
    public bool InBounds(int x, int y) => x >= 0 && y >= 0 && x < W && y < H;

    public static bool TerrainWalkable(Terrain t) => t != Sim.Terrain.Rock && t != Sim.Terrain.Water;
    public bool Walkable(int i) => TerrainWalkable(Terrain[i]) || Bridged[i];
    public bool IsWater(int i) => Terrain[i] == Sim.Terrain.Water;
    public bool IsLand(int i) => TerrainWalkable(Terrain[i]);

    /// <summary>Tiles changed since the renderer last looked (ore depleted, etc).</summary>
    public readonly HashSet<int> DirtyTiles = new();

    public int TakeFromDeposit(int i, int amount)
    {
        if (Deposit[i] == Sim.Deposit.None) return 0;
        int taken = Math.Min(amount, Amount[i]);
        Amount[i] -= taken;
        if (Amount[i] <= 0)
        {
            Amount[i] = 0;
            Deposit[i] = Sim.Deposit.None;
            DirtyTiles.Add(i);
        }
        return taken;
    }
}
