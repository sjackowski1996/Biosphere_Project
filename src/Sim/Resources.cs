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
    Meat,
    Bread,
    Pie,
    JarredVeg,
    Jerky,
    Blueprints,
    Schematics,
    DnaSamples,
    FissionCells,
    AlienTech,
    Rifles,
    Count,
}

public static class ResInfo
{
    public static readonly string[] Names =
    {
        "Food", "Water", "Stone", "Iron ore", "Copper ore", "Xeno-crystal", "Bio-resin",
        "Refined stone", "Refined iron", "Refined copper", "Refined xeno-crystal", "Alien remains",
        "Grain", "Fruit", "Vegetables", "Meat",
        "Bread", "Pie", "Jarred vegetables", "Jerky",
        "Blueprints", "Schematics", "DNA samples", "Fission cells", "Alien technology",
        "Rifles",
    };

    /// <summary>Short labels for the top bar.</summary>
    public static readonly string[] Short =
    {
        "Food", "Water", "Stone", "Iron", "Copper", "Xeno", "Resin",
        "R.Stone", "R.Iron", "R.Copper", "R.Xeno", "Remains",
        "Grain", "Fruit", "Veg", "Meat",
        "Bread", "Pie", "Jars", "Jerky",
        "Blueprint", "Schem", "DNA", "Fission", "A.Tech",
        "Rifles",
    };

    public static string Name(Res r) => Names[(int)r];

    /// <summary>Everything colonists can eat: lander rations ("Food"), raw food and prepared food.</summary>
    public static readonly Res[] Edible = { Res.Food, Res.Grain, Res.Fruit, Res.Vegetables, Res.Meat, Res.Bread, Res.Pie, Res.JarredVeg, Res.Jerky };
    public static readonly Res[] RawFood = { Res.Grain, Res.Fruit, Res.Vegetables, Res.Meat };
    public static readonly Res[] PreparedFood = { Res.Bread, Res.Pie, Res.JarredVeg, Res.Jerky };

    /// <summary>Research items, one per tech tier (tier 1 = Blueprints). The A.R.C. consumes them.</summary>
    public static readonly Res[] ResearchItems = { Res.Blueprints, Res.Schematics, Res.DnaSamples, Res.FissionCells, Res.AlienTech };
    public static bool IsResearchItem(Res r) => Array.IndexOf(ResearchItems, r) >= 0;

    public static bool IsEdible(Res r) => Array.IndexOf(Edible, r) >= 0;
    public static bool IsPrepared(Res r) => r is Res.Bread or Res.Pie or Res.JarredVeg or Res.Jerky;

    /// <summary>Hunger filled by one item (1 = a full stomach). Prepared food fills three times as much as raw.</summary>
    public static float FoodValue(Res r) => IsPrepared(r) ? 1.5f : 0.5f;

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
