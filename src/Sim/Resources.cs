using System;

namespace Biosphere.Sim;

/// <summary>Every item the colony can hold. Add new ones at the end, before Count.</summary>
public enum Res
{
    Food,
    Water,
    Stone,
    Iron,
    Copper,
    Xeno,
    Resin,
    RefStone,
    RefIron,
    RefCopper,
    RefXeno,
    AlienRemains,
    Grain,
    Fruit,
    Vegetables,
    Count,
}

public static class ResInfo
{
    public static readonly string[] Names =
    {
        "Food", "Water", "Stone", "Iron ore", "Copper ore", "Xeno-crystal", "Bio-resin",
        "Refined stone", "Refined iron", "Refined copper", "Refined xeno-crystal", "Alien remains",
        "Grain", "Fruit", "Vegetables",
    };

    /// <summary>Short labels for the top bar.</summary>
    public static readonly string[] Short =
    {
        "Food", "Water", "Stone", "Iron", "Copper", "Xeno", "Resin",
        "R.Stone", "R.Iron", "R.Copper", "R.Xeno", "Remains",
        "Grain", "Fruit", "Veg",
    };

    public static string Name(Res r) => Names[(int)r];

    /// <summary>Everything colonists can eat: packaged rations ("Food") and the three crops.</summary>
    public static readonly Res[] Edible = { Res.Food, Res.Grain, Res.Fruit, Res.Vegetables };

    public static bool IsEdible(Res r) => r is Res.Food or Res.Grain or Res.Fruit or Res.Vegetables;

    public static double TotalEdible(Inventory inv)
    {
        double t = 0;
        foreach (var r in Edible) t += inv[r];
        return t;
    }
}

/// <summary>
/// The colony stockpile. The prototype uses one shared pool (no hauling yet);
/// conveyors and storage buildings come later.
/// </summary>
public sealed class Inventory
{
    private readonly double[] _amounts = new double[(int)Res.Count];

    public double this[Res r]
    {
        get => _amounts[(int)r];
        set => _amounts[(int)r] = Math.Max(0, value);
    }

    public int Whole(Res r) => (int)Math.Floor(_amounts[(int)r] + 1e-6);

    public bool Has(Cost[] costs, float multiplier = 1f)
    {
        foreach (var c in costs)
            if (_amounts[(int)c.Res] + 1e-6 < c.Amount * multiplier) return false;
        return true;
    }

    public bool TrySpend(Cost[] costs)
    {
        if (!Has(costs)) return false;
        foreach (var c in costs) _amounts[(int)c.Res] -= c.Amount;
        return true;
    }

    public void Refund(Cost[] costs, float fraction)
    {
        foreach (var c in costs) _amounts[(int)c.Res] += Math.Floor(c.Amount * fraction);
    }

    public bool TryTake(Res r, double amount)
    {
        if (_amounts[(int)r] + 1e-6 < amount) return false;
        _amounts[(int)r] -= amount;
        return true;
    }

    public void Add(Res r, double amount) => _amounts[(int)r] += amount;

    public double Total()
    {
        double t = 0;
        foreach (double a in _amounts) t += a;
        return t;
    }

    public void Clear() => System.Array.Clear(_amounts);

    public void AddAll(Inventory other)
    {
        for (int i = 0; i < _amounts.Length; i++) _amounts[i] += other._amounts[i];
    }

    public bool IsEmpty
    {
        get
        {
            foreach (double a in _amounts) if (a > 1e-6) return false;
            return true;
        }
    }
}

public readonly record struct Cost(Res Res, int Amount)
{
    public override string ToString() => $"{Amount} {ResInfo.Name(Res)}";
}
