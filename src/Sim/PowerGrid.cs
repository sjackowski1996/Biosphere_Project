using System;
using System.Collections.Generic;

namespace Biosphere.Sim;

public sealed class PowerNetwork
{
    public int Id;
    public float Generation;    // kW produced this tick
    public float Capacity;      // kW that could be produced right now
    public float Demand;        // kW wanted
    public float Stored, StorageCapacity; // kJ
    public float Satisfaction = 1f;
    public readonly List<Building> Poles = new();
    public readonly List<Building> Members = new();
}

/// <summary>
/// Factorio-style grid. Poles cover a square area; poles within wire reach of
/// each other join one network. A building joins the network of any pole whose
/// area touches its footprint. Rebuilt only when buildings change.
/// </summary>
public sealed class PowerGrid
{
    public readonly List<PowerNetwork> Networks = new();
    public readonly List<(Building a, Building b)> Wires = new();
    private readonly List<Building> _burners = new();

    public void Rebuild(IReadOnlyList<Building> buildings)
    {
        Networks.Clear();
        Wires.Clear();
        var poles = new List<Building>();
        foreach (var b in buildings)
        {
            if (b == null || !b.Alive) continue;
            b.Network = -1;
            if (b.Def.IsPole && !b.UnderConstruction) poles.Add(b);
        }

        // Union-find over poles.
        var parent = new int[poles.Count];
        for (int i = 0; i < parent.Length; i++) parent[i] = i;
        int Find(int x) { while (parent[x] != x) x = parent[x] = parent[parent[x]]; return x; }

        for (int i = 0; i < poles.Count; i++)
        for (int j = i + 1; j < poles.Count; j++)
        {
            float reach = Math.Min(poles[i].Def.WireReach, poles[j].Def.WireReach);
            float dx = poles[i].CenterX - poles[j].CenterX, dy = poles[i].CenterY - poles[j].CenterY;
            if (dx * dx + dy * dy <= reach * reach)
            {
                Wires.Add((poles[i], poles[j]));
                parent[Find(i)] = Find(j);
            }
        }

        var rootToNet = new Dictionary<int, PowerNetwork>();
        for (int i = 0; i < poles.Count; i++)
        {
            int r = Find(i);
            if (!rootToNet.TryGetValue(r, out var net))
            {
                net = new PowerNetwork { Id = Networks.Count };
                Networks.Add(net);
                rootToNet[r] = net;
            }
            net.Poles.Add(poles[i]);
            poles[i].Network = net.Id;
        }

        foreach (var b in buildings)
        {
            if (b == null || !b.Alive) continue;
            bool usesGrid = b.Def.PowerUse > 0 || b.Def.IsGenerator || b.Def.IsBattery;
            if (!usesGrid) continue;
            if (b.Network < 0)
            {
                foreach (var p in poles)
                {
                    if (Covers(p, b))
                    {
                        b.Network = p.Network;
                        break;
                    }
                }
            }
            if (b.Network >= 0) Networks[b.Network].Members.Add(b);
        }
    }

    public static bool Covers(Building pole, Building b) =>
        CoversRect(pole, b.X, b.Y, b.W, b.H);

    public static bool CoversRect(Building pole, int x, int y, int w, int h)
    {
        float r = pole.Def.SupplyRadius;
        float minX = pole.CenterX - r, maxX = pole.CenterX + r;
        float minY = pole.CenterY - r, maxY = pole.CenterY + r;
        return x < maxX && x + w > minX && y < maxY && y + h > minY;
    }

    /// <summary>
    /// Runs one tick of every network. <paramref name="wants"/> says how many kW
    /// a building wants right now (0 if idle). Fuel burners are only lit when
    /// other sources can't cover demand plus battery charging, and burn fuel
    /// that haulers delivered into their input.
    /// </summary>
    public void Tick(float dt, float daylight, Func<Building, float> wants)
    {
        foreach (var net in Networks)
        {
            float demand = 0, freeGen = 0, storage = 0, stored = 0;
            _burners.Clear();
            var burners = _burners;
            foreach (var b in net.Members)
            {
                b.PowerMade = 0;
                if (!b.Operational) { b.PowerDraw = 0; continue; }
                float want = wants(b);
                b.PowerDraw = want;
                demand += want;
                if (b.Def.IsBattery) { storage += b.Def.BatteryCapacity; stored += b.Stored; }
                if (b.Def.IsGenerator)
                {
                    if (b.Def.BurnsFuel) burners.Add(b);
                    else
                    {
                        b.PowerMade = b.Def.PowerGen * (b.Def.Solar ? daylight : 1f);
                        freeGen += b.PowerMade;
                    }
                }
            }

            float chargeRoom = (storage - stored) / Math.Max(dt, 1e-4f);
            float chargeRate = Math.Min(chargeRoom, storage > 0 ? 200f : 0f);
            float need = demand + chargeRate - freeGen;
            float burnGen = 0, burnCapacity = 0;
            foreach (var bn in burners)
            {
                bool hasFuel = bn.FuelSeconds > 0 || bn.Input[bn.Def.FuelRes] >= 1;
                if (hasFuel) burnCapacity += bn.Def.PowerGen;
                if (need <= 0 || !hasFuel)
                {
                    bn.Status = hasFuel ? BuildingStatus.Idle : BuildingStatus.NoFuel;
                    continue;
                }
                if (bn.FuelSeconds <= 0 && bn.Input.TryTake(bn.Def.FuelRes, 1)) bn.FuelSeconds += 15f;
                bn.FuelSeconds -= dt;
                bn.Status = BuildingStatus.Ok;
                float give = Math.Min(bn.Def.PowerGen, need);
                bn.PowerMade = give;
                burnGen += give;
                need -= give;
            }

            float gen = freeGen + burnGen;
            float balance = gen - demand; // kW
            float satisfaction = 1f;
            if (balance >= 0)
            {
                // Charge batteries with the surplus.
                float charge = Math.Min(balance, chargeRate) * dt;
                DistributeCharge(net, charge);
                stored += charge;
            }
            else
            {
                float deficitKJ = -balance * dt;
                float fromBattery = Math.Min(deficitKJ, Math.Min(stored, 400f * dt));
                DistributeCharge(net, -fromBattery);
                stored -= fromBattery;
                float delivered = gen * dt + fromBattery;
                satisfaction = demand <= 0 ? 1f : Math.Clamp(delivered / (demand * dt), 0f, 1f);
            }

            net.Demand = demand;
            net.Generation = gen;
            net.Capacity = freeGen + burnCapacity;
            net.Stored = stored;
            net.StorageCapacity = storage;
            net.Satisfaction = satisfaction;
            foreach (var b in net.Members) b.PowerSatisfaction = satisfaction;
        }
    }

    private static void DistributeCharge(PowerNetwork net, float kj)
    {
        if (Math.Abs(kj) < 1e-6f) return;
        // Spread evenly; clamp per battery.
        int count = 0;
        foreach (var b in net.Members) if (b.Def.IsBattery && b.Operational) count++;
        if (count == 0) return;
        float each = kj / count;
        foreach (var b in net.Members)
            if (b.Def.IsBattery && b.Operational)
                b.Stored = Math.Clamp(b.Stored + each, 0, b.Def.BatteryCapacity);
    }
}
