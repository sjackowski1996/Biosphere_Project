using System;
using System.Collections.Generic;

namespace Biosphere.Sim;

public sealed class FluidNetwork
{
    public int Id;
    public readonly List<Building> Members = new();
    public float Pumped;   // water per second last tick
    public float Stored, Capacity;
}

/// <summary>
/// Water pipes, Factorio-style but simple: every pipe, pump, tank and drink
/// station that touches another (side by side, or a pipe under a building)
/// joins one network. Pumps fill drink stations and buildings first, then
/// tanks; when pumps fall short, tanks top up the drink stations.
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
            for (int ty = b.Y; ty < b.Y + b.Def.H; ty++)
            for (int tx = b.X; tx < b.X + b.Def.W; tx++)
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
    }

    private void TickFluids()
    {
        foreach (var net in FluidNetworks)
        {
            float supply = 0, demand = 0, stored = 0, cap = 0;
            foreach (var b in net.Members)
            {
                if (!b.Operational) continue;
                if (b.Def.PumpRate > 0)
                {
                    float power = b.Network >= 0 ? b.PowerSatisfaction : 0f;
                    b.PumpedLastTick = b.Def.PumpRate * power * Dt;
                    supply += b.PumpedLastTick;
                }
                else if (b.Def.DrinkSource) demand += Math.Max(0, b.Def.StorageCapacity - (float)b.Store[Res.Water]);
                else if (b.Def.IsWaterTank) { stored += (float)b.Store[Res.Water]; cap += b.Def.StorageCapacity; }
            }

            // 1. Pumps fill consumers.
            float fromPumps = Math.Min(supply, demand);
            // 2. Tanks cover the rest of the consumers' demand, up to a flow limit.
            float fromTanks = Math.Min(Math.Min(demand - fromPumps, stored), TankFlowPerSecond * Dt);
            float toConsumers = fromPumps + fromTanks;
            // 3. Leftover pump output goes into tanks.
            float surplus = supply - fromPumps;
            float intoTanks = Math.Min(surplus, cap - stored);

            if (demand > 0 && toConsumers > 0)
            {
                float share = toConsumers / demand;
                foreach (var b in net.Members)
                    if (b.Operational && b.Def.DrinkSource)
                        b.Store.Add(Res.Water, Math.Max(0, b.Def.StorageCapacity - (float)b.Store[Res.Water]) * share);
            }
            float tankDelta = intoTanks - fromTanks;
            if (Math.Abs(tankDelta) > 1e-6f && cap > 0)
            {
                // Spread evenly by free space (filling) or by contents (draining).
                foreach (var b in net.Members)
                {
                    if (!b.Operational || !b.Def.IsWaterTank) continue;
                    float w = tankDelta > 0
                        ? (b.Def.StorageCapacity - (float)b.Store[Res.Water]) / Math.Max(1e-3f, cap - stored)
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
