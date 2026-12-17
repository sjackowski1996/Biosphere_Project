using System;
using System.Collections.Generic;

namespace Biosphere.Sim;

public sealed class FluidNetwork
{
    public int Id;
    public readonly List<Building> Members = new();
    public float Pumped;   // water per second last tick
    public float Stored, Capacity;
    /// <summary>Buildings that draw water from this network without being part of it (infirmaries, irrigated farms).</summary>
    public readonly List<Building> Users = new();
    /// <summary>Water per second those users drew last tick.</summary>
    public float UsedByBuildings;
}

/// <summary>
/// Water pipes, Factorio-style but simple: every pipe, pump, tank and drink
/// station that touches another (side by side, or a pipe under a building)
/// joins one network. Buildings that use water (infirmaries, irrigated farms)
/// draw from a network through a pipe under them (or beside them, for the
/// infirmary). Pumps fill drink stations and those buildings first, then
/// tanks; when pumps fall short, tanks cover the rest.
/// </summary>
public sealed partial class Simulation
{
    private const float TankFlowPerSecond = 30f;
    public readonly List<FluidNetwork> FluidNetworks = new();

    private void RebuildFluids()
    {
        _fluidDirty = false;
        FluidNetworks.Clear();
        var nodes = new List<Building>();
        foreach (var b in Buildings)
        {
            if (b == null || !b.Alive) continue;
            b.FluidNetwork = -1;
            if (b.Def.IsFluid && !b.UnderConstruction) nodes.Add(b);
        }

        var index = new Dictionary<int, int>(); // building id -> node index
        for (int i = 0; i < nodes.Count; i++) index[nodes[i].Id] = i;
        var parent = new int[nodes.Count];
        for (int i = 0; i < parent.Length; i++) parent[i] = i;
        int Find(int x) { while (parent[x] != x) x = parent[x] = parent[parent[x]]; return x; }
        void Union(int a, int b) { parent[Find(a)] = Find(b); }

        int FluidAt(int tile, bool pipeLayer)
        {
            int id = (pipeLayer ? PipeAt[tile] : BuildingAt[tile]) - 1;
            return id >= 0 && index.TryGetValue(id, out int n) ? n : -1;
        }

        int[] dx = { 1, -1, 0, 0 }, dy = { 0, 0, 1, -1 };
        for (int i = 0; i < nodes.Count; i++)
        {
            var b = nodes[i];
            for (int ty = b.Y; ty < b.Y + b.H; ty++)
            for (int tx = b.X; tx < b.X + b.W; tx++)
            {
                int t = Map.Idx(tx, ty);
                // A pipe under a fluid building connects to it.
                int under = FluidAt(t, b.Def.Layer != BuildLayer.Pipe);
                if (under >= 0) Union(i, under);
                for (int k = 0; k < 4; k++)
                {
                    int nx = tx + dx[k], ny = ty + dy[k];
                    if (!Map.InBounds(nx, ny)) continue;
                    int nt = Map.Idx(nx, ny);
                    int a = FluidAt(nt, true), m = FluidAt(nt, false);
                    if (a >= 0) Union(i, a);
                    // Two non-pipe buildings side by side don't connect; something has to be a pipe.
                    if (m >= 0 && (b.Def.Layer == BuildLayer.Pipe || nodes[m].Def.Layer == BuildLayer.Pipe)) Union(i, m);
                }
            }
        }

        var rootToNet = new Dictionary<int, FluidNetwork>();
        for (int i = 0; i < nodes.Count; i++)
        {
            int r = Find(i);
            if (!rootToNet.TryGetValue(r, out var net))
            {
                net = new FluidNetwork { Id = FluidNetworks.Count };
                FluidNetworks.Add(net);
                rootToNet[r] = net;
            }
            net.Members.Add(nodes[i]);
            nodes[i].FluidNetwork = net.Id;
        }

        // Water users hook onto a pipe under them (farms) or under or beside them (other buildings).
        foreach (var b in Buildings)
        {
            if (b == null || !b.Alive || !b.Def.UsesWater || b.Def.IsFluid || b.UnderConstruction || b.Planned) continue;
            int net = -1;
            for (int ty = b.Y; ty < b.Y + b.H && net < 0; ty++)
            for (int tx = b.X; tx < b.X + b.W && net < 0; tx++)
            {
                if (!b.Contains(tx, ty)) continue;
                int under = FluidAt(Map.Idx(tx, ty), true);
                if (under >= 0) { net = nodes[under].FluidNetwork; break; }
                if (b.Def.PaintedZone) continue;
                for (int k = 0; k < 4; k++)
                {
                    int nx = tx + dx[k], ny = ty + dy[k];
                    if (!Map.InBounds(nx, ny) || b.Contains(nx, ny)) continue;
                    int side = FluidAt(Map.Idx(nx, ny), true);
                    if (side < 0) side = FluidAt(Map.Idx(nx, ny), false);
                    if (side >= 0) { net = nodes[side].FluidNetwork; break; }
                }
            }
            if (net < 0) continue;
            b.FluidNetwork = net;
            FluidNetworks[net].Users.Add(b);
        }
    }

    /// <summary>Water a user building wants this tick.</summary>
    private float WaterWanted(Building b)
    {
        if (!b.Operational || b.Paused) return 0f;
        if (b.Type == BType.Farm) return IsResearched(Techs.Irrigation) ? b.Def.WaterUse * b.Area * Dt : 0f;
        if (b.Def.PatientBeds > 0) return b.Def.WaterUse * PatientsOf(b) * Dt;
        return b.Def.WaterUse * Dt;
    }

    private void TickFluids()
    {
        foreach (var net in FluidNetworks)
        {
            float supply = 0, demand = 0, stored = 0, cap = 0, used = 0;
            foreach (var u in net.Users) { u.WaterWant = WaterWanted(u); used += u.WaterWant; }
            demand += used;
            foreach (var b in net.Members)
            {
                if (!b.Operational) continue;
                if (b.Def.PumpRate > 0)
                {
                    float power = b.Network >= 0 ? b.PowerSatisfaction : 0f;
                    b.PumpedLastTick = b.Def.PumpRate * power * Dt;
                    supply += b.PumpedLastTick;
                }
                else if (b.Def.DrinkSource) demand += Math.Max(0, b.Capacity - (float)b.Store[Res.Water]);
                else if (b.Def.IsWaterTank) { stored += (float)b.Store[Res.Water]; cap += b.Capacity; }
            }

            // 1. Pumps fill consumers.
            float fromPumps = Math.Min(supply, demand);
            // 2. Tanks cover the rest of the consumers' demand, up to a flow limit.
            float fromTanks = Math.Min(Math.Min(demand - fromPumps, stored), TankFlowPerSecond * Dt);
            float toConsumers = fromPumps + fromTanks;
            // 3. Leftover pump output goes into tanks.
            float surplus = supply - fromPumps;
            float intoTanks = Math.Min(surplus, cap - stored);

            float share = demand > 0 ? toConsumers / demand : 1f;
            if (demand > 0 && toConsumers > 0)
            {
                foreach (var b in net.Members)
                    if (b.Operational && b.Def.DrinkSource)
                        b.Store.Add(Res.Water, Math.Max(0, b.Capacity - (float)b.Store[Res.Water]) * share);
            }
            // Users get the same share; 1 means they got all they asked for.
            foreach (var u in net.Users) u.WaterSat = u.WaterWant > 0 ? share : 0f;
            net.UsedByBuildings = used * share / Dt;
            float tankDelta = intoTanks - fromTanks;
            if (Math.Abs(tankDelta) > 1e-6f && cap > 0)
            {
                // Spread evenly by free space (filling) or by contents (draining).
                foreach (var b in net.Members)
                {
                    if (!b.Operational || !b.Def.IsWaterTank) continue;
                    float w = tankDelta > 0
                        ? (b.Capacity - (float)b.Store[Res.Water]) / Math.Max(1e-3f, cap - stored)
                        : (float)b.Store[Res.Water] / Math.Max(1e-3f, stored);
                    b.Store.Add(Res.Water, tankDelta * w);
                }
            }

            // Pumps with nowhere to send water idle (and stop drawing power).
            bool full = surplus - intoTanks > 1e-4f && toConsumers <= fromTanks + 1e-4f;
            foreach (var b in net.Members)
                if (b.Operational && b.Def.PumpRate > 0)
                    SetStatus(b, b.Network < 0 ? BuildingStatus.NoPower : full ? BuildingStatus.Idle : b.PowerSatisfaction < 0.99f ? BuildingStatus.LowPower : BuildingStatus.Ok);

            net.Pumped = (fromPumps + intoTanks) / Dt;
            net.Stored = stored + tankDelta;
            net.Capacity = cap;
        }
    }
}
