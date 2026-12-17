using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Biosphere.Sim;

// Generates maps, checks determinism, and runs a few in-game days with a
// scripted starter base. Exits with code 1 if a check fails.
int failures = 0;
void Check(bool ok, string what) { Console.WriteLine((ok ? "PASS " : "FAIL ") + what); if (!ok) failures++; }

var settings = new MapSettings { Seed = "suits" };
var sw = Stopwatch.StartNew();
var m1 = MapGenerator.Generate(settings);
Console.WriteLine($"Generated {m1.W}x{m1.H} in {sw.ElapsedMilliseconds} ms");
var m2 = MapGenerator.Generate(settings.Clone());
Check(m1.Terrain.SequenceEqual(m2.Terrain) && m1.Amount.SequenceEqual(m2.Amount), "same seed gives same map");
var m3 = MapGenerator.Generate(new MapSettings { Seed = "other" });
Check(!m1.Terrain.SequenceEqual(m3.Terrain), "different seed gives different map");

int n = m1.Count;
string Pct(Func<int, bool> f) => $"{100.0 * Enumerable.Range(0, n).Count(f) / n:0.0}%";
Console.WriteLine($"rock {Pct(i => m1.Terrain[i] == Terrain.Rock)}, water {Pct(i => m1.Terrain[i] == Terrain.Water)}, in dome {Pct(i => m1.InDome[i])}, hives {m1.Hives.Count}, weak spots {m1.WeakSpots.Count}");
foreach (var kv in MapGenerator.CountDepositsInDome(m1)) Console.WriteLine($"  in dome: {kv.Key} {kv.Value}");
Check(MapGenerator.CountDepositsInDome(m1).Keys.Count(k => !MapGenerator.IsWildFood(k)) == 5, "all five deposit kinds inside the dome");
{
    // Wild food: 4 small plots of each kind, inside the shield, already grown.
    foreach (var kind in new[] { Deposit.WildGrain, Deposit.WildFruit, Deposit.WildVeg })
    {
        var tiles = Enumerable.Range(0, n).Where(i => m1.Deposit[i] == kind).ToList();
        int plots = 0;
        var seen = new System.Collections.Generic.HashSet<int>();
        foreach (int t in tiles)
        {
            if (!seen.Add(t)) continue;
            plots++;
            var q = new System.Collections.Generic.Queue<int>(); q.Enqueue(t);
            while (q.Count > 0) { int c = q.Dequeue(); foreach (int nb in new[] { c - 1, c + 1, c - m1.W, c + m1.W }) if (nb >= 0 && nb < n && m1.Deposit[nb] == kind && seen.Add(nb)) q.Enqueue(nb); }
        }
        Console.WriteLine($"  wild {kind}: {tiles.Count} tiles in {plots} patches, {tiles.Sum(i => m1.Amount[i])} items");
        Check(tiles.Count >= 4 * 3 && tiles.All(i => m1.InDome[i]) && plots >= 4, $"wild {kind} plots spawn inside the shield");
    }
    int interior = 0, rockIn = 0;
    for (int y = 2; y < m1.H - 2; y++) for (int x = 2; x < m1.W - 2; x++) { interior++; if (m1.Terrain[m1.Idx(x, y)] == Terrain.Rock) rockIn++; }
    Console.WriteLine($"  interior rock {100.0 * rockIn / interior:0.0}% (was about 3.5% before halving)");
    Check(100.0 * rockIn / interior < 2.6, "unbuildable rock is roughly halved");
}
{
    // Fertile soil: present in the dome, and much denser beside water than far from it.
    int near = 0, nearF = 0, far = 0, farF = 0;
    for (int y = 3; y < m1.H - 3; y++)
    for (int x = 3; x < m1.W - 3; x++)
    {
        int i = m1.Idx(x, y);
        if (!m1.InDome[i] || !m1.IsLand(i)) continue;
        bool wet = false;
        for (int dy = -3; dy <= 3 && !wet; dy++)
        for (int dx = -3; dx <= 3 && !wet; dx++)
            wet = m1.IsWater(m1.Idx(x + dx, y + dy));
        if (wet) { near++; if (m1.Fertile[i]) nearF++; } else { far++; if (m1.Fertile[i]) farF++; }
    }
    Console.WriteLine($"fertile: {100.0 * nearF / Math.Max(1, near):0}% of land near water, {100.0 * farF / Math.Max(1, far):0}% elsewhere");
    Check(nearF > 0 && (double)nearF / near > 2 * (double)farF / Math.Max(1, far), "fertile soil is denser near water");
}

var parsed = MapSettings.TryParseExchangeString(settings.ToExchangeString(), out var round);
Check(parsed && round.ToExchangeString() == settings.ToExchangeString(), "exchange string round-trips");

foreach (int size in new[] { 128, 512 })
{
    sw.Restart();
    var big = MapGenerator.Generate(new MapSettings { Seed = "x", MapSize = size });
    Console.WriteLine($"  {size}x{size} generated in {sw.ElapsedMilliseconds} ms");
}

// Every test colony starts with a finished Warehouse by the lander: the lander only holds
// its landing supplies (nothing can be added), so gathering needs somewhere to go.
static Simulation Colony(MapSettings settings)
{
    var s = new Simulation(settings);
    var l = s.Lander;
    s.FreeBuild = true;
    bool placed = false;
    for (float r = 5; r < 20 && !placed; r += 0.5f)
    for (float a = 0; a < MathF.Tau && !placed; a += 0.2f)
    {
        int x = (int)(l.CenterX + MathF.Cos(a) * r), y = (int)(l.CenterY + MathF.Sin(a) * r);
        if (s.CanPlace(BType.Warehouse, x, y, out _)) placed = s.Place(BType.Warehouse, x, y) != null;
    }
    s.SandboxFinishSites();
    s.FreeBuild = false;
    // No warehouse workers, so tests decide what gets gathered. A roomy test warehouse that takes
    // a fair share of everything (a new warehouse takes nothing).
    foreach (var b in s.Buildings) if (b != null && b.Type == BType.Warehouse) { s.SetDesiredWorkers(b, 0); b.Capacity = 6000; s.AllocateEvenly(b, Storable()); }
    return s;
}
// Test warehouses: roomy, with a share of every item.
static Building Stocked(Simulation s, Building b)
{
    if (b != null && b.Type == BType.Warehouse) { b.Capacity = 6000; s.AllocateEvenly(b, Storable()); }
    return b;
}
// Space the test-helper warehouses (not the one under test) give an item.
static double Stocked0(Simulation s, Res r)
{
    double n = 0;
    foreach (var b in s.Buildings) if (b != null && b.Type == BType.Warehouse && b.Capacity == 6000) n += b.Limit[(int)r];
    return n;
}
static IEnumerable<Res> Storable()
{
    for (int r = 0; r < (int)Res.Count; r++) if (r != (int)Res.Water) yield return (Res)r;
}

// ---- Run the simulation with a small scripted base, built the hauling way.
var sim = Colony(new MapSettings { Seed = "suits", StartingCrew = 16 });
// Early resin comes from hand harvesting now; this base skips that step.
sim.Lander.Store.Add(Res.Resin, 200);
Building PlaceNear(BType t, float r0 = 4, Func<int, int, bool> extra = null)
{
    for (float r = r0; r < 45; r += 1)
    for (float a = 0; a < MathF.Tau; a += 0.1f)
    {
        int x = (int)(sim.Map.CenterX + MathF.Cos(a) * r), y = (int)(sim.Map.CenterY + MathF.Sin(a) * r);
        if (extra != null && !extra(x, y)) continue;
        if (sim.CanPlace(t, x, y, out _)) return Stocked(sim, sim.Place(t, x, y));
    }
    return null;
}
var well = PlaceNear(BType.Well, 4);
Check(well != null, "place well near the pond");
var warehouse = PlaceNear(BType.Warehouse, 6);
Check(warehouse != null, "place warehouse");
int fx = (int)sim.Map.CenterX + 9, fy = (int)sim.Map.CenterY + 9;
Check(!sim.CanPlace(BType.Farm, fx, fy, out _) || (sim.Map.Fertile[sim.Map.Idx(fx, fy)]), "farms only on fertile soil");
var farm = PlaceNear(BType.Farm, 8);
Check(!sim.CanPlace(BType.Mine, (int)sim.Map.CenterX + 8, (int)sim.Map.CenterY + 8, out var drillWhy) && drillWhy.StartsWith("Needs research"), "drills are locked behind Tier 1 research");
Check(!BuildingDefs.Get(BType.ResinHarvester).Buildable && BuildingDefs.Get(BType.LaunchPad).Buildable && BuildingDefs.Get(BType.Lander).Beds == 0 && !BuildingDefs.Get(BType.Lander).IsPad, "harvesters are retired; the Launch Pad is back and the lander is no pad and has no beds");
sim.GrantTech(Techs.Drills);
var mine = PlaceNear(BType.Mine, 5);
var smelter = PlaceNear(BType.Smelter, 4);
var hab = PlaceNear(BType.Habitat, 7);
Check(farm != null && mine != null && smelter != null && hab != null, "place farm, mine, smelter, habitat");
// A painted, irregular grain field: every fertile free tile in a blob near the start.
var paint = new System.Collections.Generic.List<int>();
for (float r = 6; r < 40 && paint.Count < 20; r += 1)
for (float a = 0; a < MathF.Tau && paint.Count < 20; a += 0.05f)
{
    int x = (int)(sim.Map.CenterX + MathF.Cos(a) * r), y = (int)(sim.Map.CenterY + MathF.Sin(a) * r);
    int i = sim.Map.Idx(x, y);
    if (!paint.Contains(i) && sim.CanFarmTile(x, y, out _)) paint.Add(i);
}
var field = sim.PlaceFarm(paint, Crop.Grain);
Check(field != null && field.Area == paint.Count && field.Mask != null, $"paint a {paint.Count}-tile grain field");
Check(field.BuildCost[0].Res == Res.Resin && field.BuildCost[0].Amount == Crops.Cost(field.Area) && field.MaxWorkers == Crops.Workers(field.Area), "farm cost and workers scale with area");
var harvester = PlaceNear(BType.Mine, 5, (x, y) => sim.Map.Deposit[sim.Map.Idx(x, y)] == Deposit.Resin);
Check(harvester != null, "place a drill on bio-resin flora (farms run on bio-resin)");
foreach (var b in new[] { farm, mine, smelter, field, harvester }) sim.SetBuildingGather(b, true);
var grocery = PlaceNear(BType.GroceryStore, 5);
Check(grocery != null, "place grocery store");

// A planned building stays an outline until Start Job.
var planned = PlaceNear(BType.Habitat, 12);
planned.Planned = false; sim.Deconstruct(planned);
planned = null;
for (float r = 12; r < 40 && planned == null; r += 1)
for (float a = 0; a < MathF.Tau && planned == null; a += 0.1f)
{
    int x = (int)(sim.Map.CenterX + MathF.Cos(a) * r), y = (int)(sim.Map.CenterY + MathF.Sin(a) * r);
    planned = sim.Place(BType.Habitat, x, y, plan: true);
}
Check(planned != null && planned.Planned, "place a plan");

// Water: pump at the shore, a pipe on the shore tile with a drink station on top, and a tank beside it.
Building pump = null, station = null, tank = null, road = null;
for (int y = 2; y < sim.Map.H - 2 && pump == null; y++)
for (int x = 2; x < sim.Map.W - 2 && pump == null; x++)
{
    if (!sim.CanPlace(BType.WaterPump, x, y, out _)) continue;
    if (Math.Abs(x - sim.Map.CenterX) + Math.Abs(y - sim.Map.CenterY) > 60) continue;
    foreach (var (dx, dy) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
    {
        int lx = x + dx, ly = y + dy;
        if (!sim.CanPlace(BType.Pipe, lx, ly, out _) || !sim.CanPlace(BType.DrinkStation, lx, ly, out _)) continue;
        // Tank two tiles further inland, joined by one more pipe.
        int px = lx + dx, py = ly + dy, tx = lx + 2 * dx - (dx < 0 ? 1 : 0), ty = ly + 2 * dy - (dy < 0 ? 1 : 0);
        if (!sim.CanPlace(BType.Pipe, px, py, out _) || !sim.CanPlace(BType.WaterTank, tx, ty, out _)) continue;
        if (!sim.CanPlace(BType.DrinkStation, lx, ly, out _)) continue;
        pump = sim.Place(BType.WaterPump, x, y);
        sim.Place(BType.Pipe, lx, ly);
        station = sim.Place(BType.DrinkStation, lx, ly);
        sim.Place(BType.Pipe, px, py);
        tank = sim.Place(BType.WaterTank, tx, ty);
        if (tank == null) { tank = PlaceNear(BType.WaterTank, 3); }
        break;
    }
}
Check(pump != null && station != null, "place pump, pipe and drink station at the shore");
for (int y = 2; y < sim.Map.H - 2 && road == null; y++)
for (int x = 2; x < sim.Map.W - 2 && road == null; x++)
{
    int i = sim.Map.Idx(x, y);
    if (sim.Map.IsWater(i) && sim.Map.InDome[i] && sim.CanPlace(BType.Road, x, y, out _) && Math.Abs(x - sim.Map.CenterX) + Math.Abs(y - sim.Map.CenterY) < 60)
        road = sim.Place(BType.Road, x, y);
}
Check(road != null, "place a road out over water");
Check(!sim.CanPlace(BType.Well, (int)sim.Map.CenterX + 30, (int)sim.Map.CenterY + 30, out _) || sim.WaterNear((int)sim.Map.CenterX + 30, (int)sim.Map.CenterY + 30, 2, 2, 4), "wells only near water");

// String power poles from the lander to the smelter and pump.
void ConnectPower(Building b)
{
    if (b == null) return;
    float x0 = sim.Lander.CenterX, y0 = sim.Lander.CenterY, x1 = b.CenterX, y1 = b.CenterY;
    float len = MathF.Sqrt((x1 - x0) * (x1 - x0) + (y1 - y0) * (y1 - y0));
    int steps = (int)MathF.Ceiling(len / 5f);
    for (int k = 1; k <= steps; k++)
    {
        float f = k / (float)steps;
        int px = (int)(x0 + (x1 - x0) * f), py = (int)(y0 + (y1 - y0) * f);
        bool placed = false;
        for (int r = 0; r < 4 && !placed; r++)
        for (int dy = -r; dy <= r && !placed; dy++)
        for (int dx = -r; dx <= r && !placed; dx++)
            placed = sim.Place(BType.PowerPole, px + dx, py + dy) != null;
    }
}
ConnectPower(smelter);
ConnectPower(pump);
ConnectPower(mine);
ConnectPower(harvester);

// Damage the shield generator: it must not heal by itself, only through repair jobs.
sim.DamageBuilding(sim.ShieldGenerator, 3000);
double startStone = sim.Stock[Res.Stone];
for (int t = 0; t < 10 * Simulation.TickRate; t++) sim.Tick();
Check(sim.ShieldGenerator.Hp <= 3000.01f, "shield generator does not self-heal");
for (int t = 0; t < 60 * Simulation.TickRate; t++) sim.Tick();
Check(sim.ShieldGenerator.Hp <= 3000.01f && !sim.ShieldGenerator.Repairing, "no repair without a repair order");
Check(planned.Planned && planned.Materials.IsEmpty && planned.BuildProgress == 0, "plans get no materials or work");
sim.SetRepairOrder(sim.ShieldGenerator, true);
Check(sim.StartPlans(planned.X, planned.Y, planned.X, planned.Y) == 1, "start job on the plan");

sw.Restart();
int ticks = Simulation.TickRate * 60 * 12 * 2; // two 12-minute days
int maxAliens = 0;
for (int t = 0; t < ticks && !sim.IsGameOver; t++)
{
    sim.Tick();
    // Fields now grow for a week: skip ahead to the last day of growing so the two-day run still sees a harvest.
    foreach (var fb in new[] { farm, field })
        if (fb != null && fb.FarmStage == FarmStage.Growing && fb.Progress < 6f / 7f) fb.Progress = 6f / 7f;
    maxAliens = Math.Max(maxAliens, sim.Aliens.Count);
    if (sim.PendingShots.Count > 1000) sim.PendingShots.Clear();
}
double ms = sw.Elapsed.TotalMilliseconds;
Console.WriteLine($"Simulated {ticks} ticks in {ms:0} ms ({ms / ticks:0.000} ms/tick). Day {sim.Day.Day}, pop {sim.Population}, max aliens {maxAliens}, killed {sim.AliensKilled}, pollution {sim.Pollution:0.0}");
Console.WriteLine($"Stock: rations {sim.Stock.Whole(Res.Food)}, resin {sim.Stock.Whole(Res.Resin)}, grain {sim.Stock.Whole(Res.Grain)}, veg {sim.Stock.Whole(Res.Vegetables)}, water {sim.Stock.Whole(Res.Water)}, stone {sim.Stock.Whole(Res.Stone)}, iron {sim.Stock.Whole(Res.Iron)}, refined iron {sim.Stock.Whole(Res.RefIron)}; in bins: {sim.InBins.Total():0}");
foreach (var b in sim.Buildings)
    if (b != null && b.Def.Buildable && b.Type != BType.Pipe)
        Console.WriteLine($"  {b.Def.Name,-16} {(b.UnderConstruction ? "SITE" : "done"),-5} {b.Status,-20} store {b.Store.Total():0} input {b.Input.Total():0} mats {b.Materials.Total():0}");
int built = sim.Buildings.Count(b => b != null && !b.UnderConstruction);
int total = sim.Buildings.Count(b => b != null);
Console.WriteLine($"Buildings finished: {built}/{total}. Shield generator {sim.ShieldGenerator.Hp:0}/{sim.ShieldGenerator.Def.MaxHp:0}");
foreach (var e in sim.Events.TakeLast(10)) Console.WriteLine($"  [{e.Level}] {e.Text}");
Check(built == total, "colonists hauled materials and finished every building");
Check(sim.Stock[Res.Vegetables] + sim.Stock[Res.Grain] > 0, "crops were gathered into storage");
Check(sim.Stock[Res.Grain] + field.Store[Res.Grain] > 0, "the painted grain field harvested grain");
Check(sim.Stock[Res.RefIron] > 40 - 15, "smelter output reached a warehouse");
Check(tank == null || tank.Store[Res.Water] > 10, "pump filled the water tank through pipes");
Check(road == null || sim.Map.Bridged[sim.Map.Idx(road.X, road.Y)], "road over water is walkable once built");
Check(sim.ShieldGenerator.Hp > 3000.01f, "colonists repaired the shield generator");
Check(sim.Population == 16, "nobody died of hunger or thirst");
Check(maxAliens > 0, "a raid spawned");
Check(ResInfo.TotalEdible(grocery.Store) > 0 || sim.Colonists.Any(c => c.MealAtShop || c.MoraleReasons.Any(m => m.Text.StartsWith("Ate at a grocery"))), "grocery clerks stocked food from warehouses");
float morale = sim.Colonists.Average(c => c.Morale);
Console.WriteLine($"Average morale {morale:0.00}; grocery holds {ResInfo.TotalEdible(grocery.Store):0} food");
Check(morale > 0.6f, "eating at the grocery store keeps morale up");
Check(!sim.ShieldGenerator.RepairOrdered || sim.ShieldGenerator.Hp < sim.ShieldGenerator.Def.MaxHp, "repair order clears when the generator is fully repaired");

// ---- Orders: manual harvest, cancel, ground piles, aliens ignoring floors.
{
    var o = Colony(new MapSettings { Seed = "suits" });
    Building zone = null;
    // Find bio-resin near the start and order a 3x3 harvest over it.
    for (float r = 4; r < 45 && zone == null; r += 1)
    for (float a = 0; a < MathF.Tau && zone == null; a += 0.1f)
    {
        int x = (int)(o.Map.CenterX + MathF.Cos(a) * r), y = (int)(o.Map.CenterY + MathF.Sin(a) * r);
        if (o.CanHarvestTile(x, y) && o.Map.Deposit[o.Map.Idx(x, y)] == Deposit.Resin) zone = o.OrderHarvest(x - 1, y - 1, x + 1, y + 1);
    }
    Check(zone != null && zone.MaxWorkers == zone.Area, $"harvest order: one worker per tile ({zone?.Area} tiles)");
    double resin0 = o.Stock[Res.Resin];
    for (int t = 0; t < 240 * Simulation.TickRate; t++) o.Tick();
    Console.WriteLine($"  hand-harvested bio-resin in 4 min: {o.Stock[Res.Resin] - resin0:0} ({zone.WorkersPresent} working, max carry {o.Colonists.Max(c => c.CarryAmount)})");
    Check(o.Stock[Res.Resin] > resin0, "manual harvest delivers bio-resin to a warehouse");
    Check(o.Colonists.All(c => c.CarryAmount <= Simulation.HandCarry), "hand harvesters carry at most 10");
    int cancelled = o.CancelOrders(zone.X, zone.Y, zone.X + zone.W - 1, zone.Y + zone.H - 1);
    Check(cancelled > 0 && !zone.Alive, "cancel order removes the harvest zone");

    // A plan, a road and a farm sit in the aliens' way; they must walk over them.
    int gx = (int)o.Map.CenterX, gy = (int)o.Map.CenterY;
    var road2 = o.Place(BType.Road, gx + 5, gy + 5);
    var plan = o.Place(BType.Habitat, gx + 6, gy + 6, plan: true);
    for (int k = 0; k < 6; k++)
    {
        var al = o.SpawnAlien(AlienKind.Skitter, gx + 5.5f + k * 0.3f, gy + 5.5f);
        al.Damage = 50;
    }
    for (int t = 0; t < 5 * Simulation.TickRate; t++) o.Tick();
    Check(road2 == null || road2.Hp >= road2.Def.MaxHp * 0.25f - 0.01f, "aliens don't attack roads");
    Check(plan == null || (plan.Alive && plan.Hp >= plan.Def.MaxHp * 0.25f - 0.01f), "aliens don't attack plans");
    if (plan != null) o.CancelOrders(plan.X, plan.Y, plan.X, plan.Y);
    Check(plan == null || !plan.Alive, "cancel order removes a plan");

    // Ground piles: fill every warehouse, then refund something big.
    foreach (var w in o.Buildings) if (w != null && w.Def.IsWarehouse) w.Store.Add(Res.Stone, w.Capacity);
    var site = o.Place(BType.Warehouse, gx - 12, gy + 8) ?? o.Place(BType.Warehouse, gx + 10, gy - 12);
    if (site != null) { site.Materials.Add(Res.Stone, 40); site.Materials.Add(Res.Iron, 10); o.Deconstruct(site); }
    o.Tick();
    var pile = o.Buildings.FirstOrDefault(b => b != null && b.Alive && b.Def.IsPile);
    Check(pile != null && o.Events.Any(e => e.Text.StartsWith("Warehouses are full")), "full storage leaves a ground pile and warns");
    double before = pile?.Store.Total() ?? 0;
    for (int t = 0; t < 30 * Simulation.TickRate; t++) o.Tick();
    Check(pile != null && (!pile.Alive || pile.Store.Total() < before), "ground piles decay");
}

// ---- Playtest 2: thirst loop, fishing, food chain, rules, raid waves, sleeping indoors.
{
    // Regression: with nothing to drink, thirsty colonists used to drop and re-take jobs every tick
    // (jittering in place), so pipe sites never got built.
    var p = Colony(new MapSettings { Seed = "suits", StartingCrew = 16 });
    int px = (int)p.Map.CenterX, py = (int)p.Map.CenterY;
    p.Lander.Store[Res.Water] = 0;
    int pipes = 0;
    for (int d = -12; d <= 12; d++) if (p.Place(BType.Pipe, px + d, py + 6) != null) pipes++;
    foreach (var c in p.Colonists) c.DrinksToday = 0;
    for (int t = 0; t < 120 * Simulation.TickRate; t++) p.Tick();
    int laid = p.Buildings.Count(b => b != null && b.Type == BType.Pipe && !b.UnderConstruction);
    Check(laid == pipes, $"thirsty colonists with nothing to drink keep working ({laid}/{pipes} pipes laid)");
    Check(p.Events.Any(e => e.Text.StartsWith("Colonists are thirsty")), "warns when there is nothing to drink");
    Check(p.ColonistPassable(p.Map.Idx(px, py + 6)), "pipes never block walking");

    // Fishing: a harvest order on shore water brings in raw meat, forever.
    var f = Colony(new MapSettings { Seed = "suits" });
    Building fish = null;
    for (float r = 3; r < 60 && fish == null; r += 1)
    for (float a = 0; a < MathF.Tau && fish == null; a += 0.05f)
    {
        int x = (int)(f.Map.CenterX + MathF.Cos(a) * r), y = (int)(f.Map.CenterY + MathF.Sin(a) * r);
        if (f.Map.InBounds(x, y) && f.Map.IsWater(f.Map.Idx(x, y)) && f.CanHarvestTile(x, y)) fish = f.OrderHarvest(x, y, x, y);
    }
    Check(fish != null, "harvest order works on water by the shore (fishing)");
    for (int t = 0; t < 480 * Simulation.TickRate; t++) f.Tick();
    Console.WriteLine($"  fish in 8 min: {f.Stock[Res.Meat]:0} stored, {f.Colonists.Where(c => c.CarryRes == Res.Meat).Sum(c => c.CarryAmount)} in hand ({fish?.Def.Name} staff {f.WorkersAssigned(fish)})");
    Check(f.Stock[Res.Meat] > 0 && fish.Alive, "fishing delivers raw meat and the zone never runs out");

    // Kitchen: 2 grain -> 1 bread, powered by the lander.
    var k = Colony(new MapSettings { Seed = "suits", StartingCrew = 16 });
    Building kitchen = null;
    for (float r = 3; r < 12 && kitchen == null; r += 1)
    for (float a = 0; a < MathF.Tau && kitchen == null; a += 0.2f)
    {
        int x = (int)(k.Lander.CenterX + MathF.Cos(a) * r), y = (int)(k.Lander.CenterY + MathF.Sin(a) * r);
        if (k.CanPlace(BType.Kitchen, x, y, out _)) kitchen = k.Place(BType.Kitchen, x, y);
    }
    Check(!k.CanPlace(BType.Stable, (int)k.Map.CenterX - 14, (int)k.Map.CenterY - 2, out var lockReason) && lockReason.StartsWith("Needs research"), "the stable is locked behind research");
    k.GrantTech(Techs.Husbandry);
    var stable = k.Place(BType.Stable, (int)k.Map.CenterX - 14, (int)k.Map.CenterY - 2) ?? k.Place(BType.Stable, (int)k.Map.CenterX + 12, (int)k.Map.CenterY + 2);
    k.Lander.Store.Add(Res.Grain, 120);
    k.SetForbidden(Res.Food, true);
    foreach (var c in k.Colonists) c.AteToday = false;
    double rations0 = k.Stock[Res.Food];
    for (int t = 0; t < 300 * Simulation.TickRate; t++) k.Tick();
    Check(kitchen != null && kitchen.Network >= 0, "place a powered kitchen");
    double bread = k.Stock[Res.Bread] + (kitchen?.Store[Res.Bread] ?? 0) + k.Buildings.Where(b => b != null && b.Def.IsShop).Sum(b => b.Store[Res.Bread]);
    Console.WriteLine($"  kitchen: {bread:0} bread left after colonists ate; rations {rations0:0} -> {k.Stock[Res.Food]:0}");
    Check(k.Stock[Res.Grain] < 120 - 10, "the kitchen turned grain into bread");
    Check(k.Stock[Res.Food] >= rations0 - 0.01, "forbidden rations are left alone");
    Check(k.Colonists.All(c => c.AteToday && c.MealToday != Res.Food), "colonists ate allowed food instead");
    Check(stable != null, "place a stable");
    if (stable != null)
    {
        // A week's feed already eaten: the batch is paid out as soon as the week is up.
        stable.Progress = 1f;
        stable.FedGrain = 70f;
        for (int t = 0; t < 2 * Simulation.TickRate; t++) k.Tick();
        double meat = stable.Store[Res.Meat] + k.Stock[Res.Meat];
        Console.WriteLine($"  stable: {meat:0} meat from a week of grain");
        Check(Math.Abs(meat - 210) < 0.5 && k.Events.Any(e => e.Text.Contains("meat ready from 70 grain")), "the stable pays exactly 3 meat per grain once its week is up");
        // No staff: it neither eats nor ages. Staffed: it eats and grows in step (3 meat per grain).
        stable.Input.Add(Res.Grain, 10);
        stable.Paused = false;
        foreach (var c in k.Colonists) if (c.Workplace == stable.Id) c.Workplace = -1;
        double grain0 = stable.Input[Res.Grain]; float prog0 = stable.Progress;
        stable.WorkersPresent = 0;
        typeof(Simulation).GetMethod("StableTick", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).Invoke(k, new object[] { stable });
        Check(stable.Input[Res.Grain] == grain0 && stable.Progress == prog0 && stable.Status == BuildingStatus.NoWorkers, "an unstaffed stable stops (no grain eaten, no progress)");
        stable.WorkersPresent = 5; stable.CrewCount = 0;
        typeof(Simulation).GetMethod("StableTick", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).Invoke(k, new object[] { stable });
        float halfDay = (float)(grain0 - stable.Input[Res.Grain]) * Simulation.TickRate * k.Day.DayLengthSeconds;
        Check(Math.Abs(halfDay - 5f) < 0.01f && BuildingDefs.Get(BType.Stable).Workers == 10, $"half staff (5 of 10) runs at half speed: {halfDay:0.0} grain a day");
        Check(Stables.MeatBatch == 210 && Stables.GrainPerDay == 10, "stable: 10 grain a day, up to 210 meat a week");
    }

    // Raids come in waves over the first half of the night; colonists sleep inside.
    var ni = Colony(new MapSettings { Seed = "suits", StartingCrew = 16 });
    // The lander has no bunks: put up two habitats first.
    ni.FreeBuild = true;
    for (int r = 6, placed = 0; r < 40 && placed < 2; r++)
    for (float a = 0; a < MathF.Tau && placed < 2; a += 0.2f)
        if (ni.Place(BType.Habitat, (int)(ni.Map.CenterX + MathF.Cos(a) * r), (int)(ni.Map.CenterY + MathF.Sin(a) * r)) != null) placed++;
    ni.SandboxFinishSites();
    ni.FreeBuild = false;
    ni.Day.Day = 6;
    ni.Day.TimeOfDay = ni.Day.NightStart - 0.002f;
    for (int t = 0; t < 4 * Simulation.TickRate; t++) ni.Tick();
    int raidSize = ni.NextRaidSize;
    Check(raidSize > 3 && ni.Aliens.Count > 0 && ni.Aliens.Count < raidSize, $"raid starts with a first wave ({ni.Aliens.Count} of {raidSize})");
    while (ni.Day.Phase == DayPhase.Night && (ni.Day.TimeOfDay - ni.Day.NightStart) / (1 - ni.Day.NightStart) < Simulation.RaidSpawnWindow + 0.02f) ni.Tick();
    Check(ni.RaidLeftToSpawn == 0, "the whole raid is out by half way through the night");
    Check(ni.Colonists.Any(c => c.Indoors), $"colonists sleep inside ({ni.Colonists.Count(c => c.Indoors)} indoors)");
}


// ---- HUD history: made/spent ledger, per-item warehouse limits, radar.
{
    var h = Colony(new MapSettings { Seed = "suits", StartingCrew = 4 });
    h.Tick();
    double made0 = h.Made[0, (int)Res.Pie], spent0 = h.Spent[0, (int)Res.Pie];
    h.Lander.Store.Add(Res.Pie, 30);
    h.Tick();
    h.Lander.Store[Res.Pie] -= 10;
    h.Tick();
    Check(Math.Abs(h.Made[0, (int)Res.Pie] - made0 - 30) < 1e-6 && Math.Abs(h.Spent[0, (int)Res.Pie] - spent0 - 10) < 1e-6,
        $"ledger counts items appearing as made and vanishing as spent ({h.Made[0, (int)Res.Pie]:0}/{h.Spent[0, (int)Res.Pie]:0})");
    var c0 = h.Colonists[0];
    double stoneMade = h.Made[0, (int)Res.Stone], stoneSpent = h.Spent[0, (int)Res.Stone];
    h.Lander.Store[Res.Stone] -= 7; c0.CarryRes = Res.Stone; c0.CarryAmount += 7;
    h.Tick();
    Check(Math.Abs(h.Made[0, (int)Res.Stone] - stoneMade) < 1e-6 && Math.Abs(h.Spent[0, (int)Res.Stone] - stoneSpent) < 1e-6, "picking items up to haul them is neither made nor spent");
    c0.CarryAmount = 0; h.Lander.Store[Res.Stone] += 7;
    h.Tick();

    // Warehouses: a new one takes nothing; the player shares its space out (Song of Syx style).
    h.FreeBuild = true;
    Building hw = null;
    for (float rr = 6; rr < 25 && hw == null; rr += 0.5f)
    for (float a = 0; a < MathF.Tau && hw == null; a += 0.2f)
    {
        int x = (int)(h.Lander.CenterX + MathF.Cos(a) * rr), y = (int)(h.Lander.CenterY + MathF.Sin(a) * rr);
        if (h.CanPlace(BType.Warehouse, x, y, out _)) hw = h.Place(BType.Warehouse, x, y);
    }
    h.SandboxFinishSites();
    h.FreeBuild = false;
    h.SetDesiredWorkers(hw, 0);
    Check(hw.Capacity == 600 && h.AllocatedSpace(hw) == 0 && h.SpaceFor(hw, Res.Stone) == 0 && !hw.Accepts.Any(x => x), "a new warehouse takes nothing");
    h.SetLimit(hw, Res.Stone, 200);
    Check(h.SpaceFor(hw, Res.Stone) == 200 && h.SpaceFor(hw, Res.Iron) == 0, "an item with 200 space allocated takes 200; others nothing");
    h.SetLimit(hw, Res.Iron, 500);
    Check(hw.Limit[(int)Res.Iron] == 400 && h.UnallocatedSpace(hw) == 0, $"shares can't add up to more than the warehouse holds (iron got {hw.Limit[(int)Res.Iron]})");
    h.SetLimit(hw, Res.Iron, 0);
    h.SetLimit(hw, Res.Copper, -1);
    Check(hw.Limit[(int)Res.Copper] == 400 && !hw.Accepts[(int)Res.Iron], "removing an item frees its space; -1 gives an item all that's left");
    hw.Store.Add(Res.Stone, 150);
    Check(h.SpaceFor(hw, Res.Stone) == 50, "stored items use up their share");
    h.Tick();
    double landerIron = h.Lander.Store[Res.Iron];
    Check(Math.Abs(h.StockCap[Res.Stone] - 200 - h.Lander.Store[Res.Stone] - Stocked0(h, Res.Stone)) < 1e-6 && Math.Abs(h.StockCap[Res.Iron] - landerIron - Stocked0(h, Res.Iron)) < 1e-6,
        $"storage room per item is the shares, plus what's left in the lander ({h.StockCap[Res.Stone]:0})");
    Check(!h.HasRadar, "no radar at landfall: the raid forecast is hidden");

    for (int t = 0; t < 2 * Simulation.TickRate; t++) h.Tick();
    int day = h.Day.Day;
    double pieToday = h.Made[0, (int)Res.Pie];
    h.Day.Day = day + 1;
    h.Tick();
    Check(h.HistoryDay == day + 1 && Math.Abs(h.Made[1, (int)Res.Pie] - pieToday) < 1e-6 && h.Made[0, (int)Res.Pie] == 0, "history rolls over at a new day");
    Check(h.NeedSamples[1] > 0 && h.NeedAverage(1, 1) > 0, $"colony needs are averaged per day (food {h.NeedAverage(1, 1):0.00})");

    // Save/load keeps the history and limits.
    byte[] hbytes;
    using (var hms = new System.IO.MemoryStream())
    {
        using (var bw = new System.IO.BinaryWriter(hms, System.Text.Encoding.UTF8, true)) h.WriteState(bw);
        hbytes = hms.ToArray();
    }
    Simulation hl;
    using (var br = new System.IO.BinaryReader(new System.IO.MemoryStream(hbytes))) hl = Simulation.ReadState(br);
    Check(hl.Made[1, (int)Res.Pie] == h.Made[1, (int)Res.Pie] && hl.GetBuilding(hw.Id).Limit[(int)Res.Copper] == 400 && hl.GetBuilding(hw.Id).Limit[(int)Res.Stone] == 200, "save/load keeps history and warehouse limits");
}

// ---- Wild food: picked by hand once, never regrows.
{
    var w = Colony(new MapSettings { Seed = "suits", StartingCrew = 16 });
    int wt = Enumerable.Range(0, w.Map.Count).Where(i => w.Map.Deposit[i] == Deposit.WildGrain)
        .OrderBy(i => (i % w.Map.W - w.Map.CenterX) * (i % w.Map.W - w.Map.CenterX) + (i / w.Map.W - w.Map.CenterY) * (i / w.Map.W - w.Map.CenterY)).First();
    int wx = wt % w.Map.W, wy = wt / w.Map.W;
    var wz = w.OrderHarvest(wx - 3, wy - 3, wx + 3, wy + 3);
    Check(wz != null, "harvest order works on wild grain");
    long left0 = Enumerable.Range(0, w.Map.Count).Where(i => w.Map.Deposit[i] == Deposit.WildGrain).Sum(i => (long)w.Map.Amount[i]);
    for (int t = 0; t < 360 * Simulation.TickRate; t++) w.Tick();
    long left1 = Enumerable.Range(0, w.Map.Count).Where(i => w.Map.Deposit[i] == Deposit.WildGrain).Sum(i => (long)w.Map.Amount[i]);
    Console.WriteLine($"  wild grain left {left0} -> {left1}, stored grain {w.Stock[Res.Grain]:0}");
    Check(w.Stock[Res.Grain] > 0 && left1 < left0, "picked wild grain counts as normal grain");
    Check(!w.Map.Fertile[wt] || !w.CanFarmTile(wx, wy, out _) || w.Map.Deposit[wt] == Deposit.None, "no farm on unpicked wild plants");
}

// ---- Research: a Research Facility makes Blueprints, the A.R.C. studies them.
{
    var r = Colony(new MapSettings { Seed = "suits", StartingCrew = 16 });
    Building Near(BType t, float maxR)
    {
        for (float rad = 3; rad < maxR; rad += 0.5f)
        for (float a = 0; a < MathF.Tau; a += 0.15f)
        {
            int x = (int)(r.Lander.CenterX + MathF.Cos(a) * rad), y = (int)(r.Lander.CenterY + MathF.Sin(a) * rad);
            if (r.CanPlace(t, x, y, out _)) return Stocked(r, r.Place(t, x, y));
        }
        return null;
    }
    Check(!r.TierUnlocked(2), "tier 2 starts locked");
    Check(!r.CanResearch(Techs.Get(Techs.Smelting3), out _), "Smelting III needs Smelting II first");
    var arc = Near(BType.Arc, 30);
    var lab = Near(BType.ResearchFacility, 30);
    Check(arc != null && lab != null, "place the A.R.C. and a Research Facility");
    Check(!r.CanPlace(BType.Arc, (int)r.Map.CenterX + 12, (int)r.Map.CenterY + 12, out var why) && why == "You can only have one", "only one A.R.C.");
    // Power them with a chain of poles from the lander.
    void Wire(Building b)
    {
        float lx = r.Lander.CenterX, ly = r.Lander.CenterY;
        int steps = (int)MathF.Ceiling(MathF.Sqrt((b.CenterX - lx) * (b.CenterX - lx) + (b.CenterY - ly) * (b.CenterY - ly)) / 6f);
        for (int s = 1; s <= steps; s++)
        {
            float f = s / (float)steps;
            int px = (int)(lx + (b.CenterX - lx) * f), py = (int)(ly + (b.CenterY - ly) * f);
            for (int d = 0; d < 9; d++) if (r.Place(BType.PowerPole, px + d % 3 - 1, py + d / 3 - 1) != null) break;
        }
    }
    Wire(arc); Wire(lab);
    r.Lander.Store.Add(Res.Resin, 100);
    r.Lander.Store.Add(Res.RefCopper, 20);
    r.SetBuildingGather(lab, true);
    r.SetResearch(Techs.Husbandry);
    for (int t = 0; t < 600 * Simulation.TickRate && !r.IsResearched(Techs.Husbandry); t++) r.Tick();
    Console.WriteLine($"  research: arc power net {arc.Network}, lab {lab.Status}, blueprints made {r.Stock[Res.Blueprints] + lab.Store[Res.Blueprints] + arc.Input[Res.Blueprints] + r.TechProgress(Techs.Husbandry)} (progress {r.TechProgress(Techs.Husbandry)}), day {r.Day.Day}");
    Check(r.IsResearched(Techs.Husbandry), "Blueprints hauled to the A.R.C. finished Animal Husbandry");
    Check(r.TechProgress(Techs.Husbandry) == 0 && Techs.Get(Techs.Husbandry).Cost >= 10, "research is fed item by item, not bought");

    // Queue: up to 5 techs; the next starts on its own; prerequisites can be queued ahead.
    Check(r.QueueResearch(Techs.Smelting2) && r.CurrentResearch == Techs.Smelting2, "queueing with the A.R.C. idle starts that tech");
    Check(r.QueueResearch(Techs.Smelting3), "Smelting III can be queued behind Smelting II");
    Check(r.QueueResearch(Techs.Drills) && r.QueueResearch(Techs.Labs2) && r.QueueResearch(Techs.Conveyors), "five techs fit in the queue");
    Check(!r.QueueResearch(Techs.Transformers) && r.ResearchQueueCount == Techs.QueueLength, "a sixth tech doesn't fit");
    Check(r.QueuePosition(Techs.Smelting3) == 2 && r.QueuePosition(Techs.Conveyors) == 5, "queue keeps its order");
    r.UnqueueResearch(Techs.Smelting2);
    Check(r.QueuePosition(Techs.Smelting3) == 0 && r.CurrentResearch == Techs.Drills, "taking out Smelting II drops Smelting III and starts the next");
    for (int t = 0; t < 600 * Simulation.TickRate && !r.IsResearched(Techs.Drills); t++) r.Tick();
    Check(r.IsResearched(Techs.Drills) && r.CurrentResearch == Techs.Labs2, $"after Drills the A.R.C. moves on to the queue on its own ({r.CurrentResearch})");
    for (int t = 0; t < 20 * Simulation.TickRate && r.TechProgress(Techs.Labs2) == 0; t++) r.Tick();
    int kept = r.TechProgress(Techs.Labs2);
    Check(r.ResearchNow(Techs.Transformers) && r.CurrentResearch == Techs.Transformers && r.QueuePosition(Techs.Labs2) == 2 && r.TechProgress(Techs.Labs2) == kept && kept > 0,
        $"research now jumps the queue and the old tech keeps its progress ({kept})");
    r.GrantTech(Techs.Labs2);
    float slow = Simulation.ArcSecondsPerItem(arc);
    arc.Level = 2;
    Check(Simulation.ArcSecondsPerItem(arc) < slow && Simulation.ArcShelf(arc) > Techs.ArcShelf && arc.Def.MaxLevel == 3, "upgrading the A.R.C. studies faster and keeps more on the shelf");
    arc.Level = 1;
    using var qms = new System.IO.MemoryStream();
    using (var qw = new System.IO.BinaryWriter(qms, System.Text.Encoding.UTF8, true)) r.WriteState(qw);
    qms.Position = 0;
    var qs = Simulation.ReadState(new System.IO.BinaryReader(qms));
    Check(qs.ResearchQueue.SequenceEqual(r.ResearchQueue), "save/load keeps the research queue");
    r.SetResearch(null);
    int sx = (int)r.Map.CenterX + 10, sy = (int)r.Map.CenterY + 10;
    bool canStable = false;
    for (int d = 0; d < 400 && !canStable; d++) canStable = r.CanPlace(BType.Stable, sx + d % 20 - 10, sy + d / 20 - 10, out _);
    Check(canStable, "the stable unlocks after Animal Husbandry");
    var smelt = Near(BType.Smelter, 30);
    if (smelt != null) { smelt.UnderConstruction = false; }
    Check(smelt != null && !r.CanUpgrade(smelt), "smelter upgrades need Smelting II");
    foreach (var t in Techs.InTier(1)) r.GrantTech(t.Id);
    Check(smelt != null && r.CanUpgrade(smelt), "Smelting II allows the smelter upgrade");
    Check(r.TierUnlocked(2) && r.CanResearch(Techs.Get(Techs.Radar), out _), "maxing tier 1 opens tier 2");
    Check(r.TurretDamageMultiplier > 1f, "Turret Calibration boosts turrets");
    Check(!r.CanPlace(BType.ResearchFacility, (int)r.Map.CenterX + 12, (int)r.Map.CenterY + 12, out var why2) && why2 == "You can only have one", "only one Research Facility");
}

// ---- Tier 2: Prototype Facility, Schematics, radar, geothermal, mines, rifles, infirmary, irrigation, harnesses, uplink.
{
    var t2 = Colony(new MapSettings { Seed = "suits", StartingCrew = 16 });
    (int x, int y) Spot(BType t, float minR = 4, float maxR = 40)
    {
        for (float rad = minR; rad < maxR; rad += 0.5f)
        for (float a = 0; a < MathF.Tau; a += 0.12f)
        {
            int x = (int)(t2.Lander.CenterX + MathF.Cos(a) * rad), y = (int)(t2.Lander.CenterY + MathF.Sin(a) * rad);
            if (t2.CanPlace(t, x, y, out _)) return (x, y);
        }
        return (-1, -1);
    }
    int ox = (int)t2.Map.CenterX + 8, oy = (int)t2.Map.CenterY + 8;
    Check(!t2.CanPlace(BType.PrototypeFacility, ox, oy, out var protoWhy) && protoWhy.StartsWith("Opens with Tier 2"), $"the Prototype Facility waits for tier 2 ({protoWhy})");
    Check(!t2.CanResearch(Techs.Get(Techs.Radar), out _), "tier 2 techs are locked at landfall");
    bool radarLocked = !t2.IsUnlocked(BType.RadarTower);
    foreach (var t in Techs.InTier(1)) t2.GrantTech(t.Id);
    Check(radarLocked && !t2.IsUnlocked(BType.RadarTower) && t2.IsUnlocked(BType.PrototypeFacility), "tier 2 opens the Prototype Facility; the Radar Tower still needs its research");
    Check(Techs.Get(Techs.MechAutonomy).Tier == 3 && Techs.Get(Techs.MechMk3).Tier == 4 && Techs.Get(Techs.FastBelts).Tier == 3, "mech upgrades moved to tiers 3 and 4, fast belts to tier 3");
    Check(Techs.InTier(2).All(t => t.Implemented) && Techs.InTier(2).Count() == 10, "all ten tier 2 techs are playable");

    // Free build for the setup, then real time for production.
    t2.FreeBuild = true;
    var protoSpot = Spot(BType.PrototypeFacility);
    var proto = t2.Place(BType.PrototypeFacility, protoSpot.x, protoSpot.y);
    var arcSpot = Spot(BType.Arc);
    var arc2 = t2.Place(BType.Arc, arcSpot.x, arcSpot.y);
    t2.Tick();
    Check(proto != null && proto.Operational && arc2 != null, "place the Prototype Facility and the A.R.C.");
    Check(!t2.CanPlace(BType.PrototypeFacility, ox + 6, oy + 6, out var onlyOne) && onlyOne == "You can only have one", "only one Prototype Facility");
    // Power everything from biomass burners right beside them.
    void PowerUp(Building b)
    {
        for (int d = 0; d < 60; d++)
        {
            int px = b.X - 1 + d % 8 - 2, py = b.Y - 1 + d / 8 - 2;
            if (t2.CanPlace(BType.PowerPole, px, py, out _)) { t2.Place(BType.PowerPole, px, py); break; }
        }
    }
    for (int i = 0; i < 6; i++) { var g = Spot(BType.SolarPanel, 3, 12); if (g.x >= 0) t2.Place(BType.SolarPanel, g.x, g.y); }
    var bat = Spot(BType.Battery, 3, 12); for (int i = 0; i < 8; i++) { bat = Spot(BType.Battery, 3, 12); if (bat.x >= 0) t2.Place(BType.Battery, bat.x, bat.y); }
    PowerUp(proto); PowerUp(arc2);
    t2.Tick();
    t2.FreeBuild = false;
    t2.Lander.Store.Add(Res.Blueprints, 60);
    t2.SetBuildingGather(proto, true);
    t2.SetResearch(Techs.Radar);
    for (int t = 0; t < 900 * Simulation.TickRate && !t2.IsResearched(Techs.Radar); t++) t2.Tick();
    Console.WriteLine($"  tier 2: proto {proto.Status} net {proto.Network}, arc {arc2.Status}, schematics made {t2.Stock[Res.Schematics] + proto.Store[Res.Schematics] + arc2.Input[Res.Schematics]} (progress {t2.TechProgress(Techs.Radar)}/{Techs.Get(Techs.Radar).Cost}), day {t2.Day.Day}");
    Check(t2.IsResearched(Techs.Radar), "Blueprints became Schematics and the A.R.C. finished Radar Tower");
    Check(t2.IsUnlocked(BType.RadarTower), "the Radar Tower is buildable after its research");
    Check(!t2.CanUpgrade(proto), "Prototype Facility upgrades need Prototyping Methods");
    t2.GrantTech(Techs.Prototyping2);
    Check(t2.CanUpgrade(proto), "Prototyping Methods allows the level 2 Prototype Facility");

    // Geothermal: vents exist inside the dome, the plant must sit on one and makes steady power.
    t2.GrantTech(Techs.Geothermal);
    int vents = MapGenerator.CountVentTilesInDome(t2.Map);
    Check(vents >= 2, $"geothermal vents spawn inside the dome ({vents} tiles)");
    bool lone = true;
    for (int i = 0; i < t2.Map.Count; i++)
        if (t2.Map.Deposit[i] == Deposit.Vent)
            foreach (int nb in new[] { i - 1, i + 1, i - t2.Map.W, i + t2.Map.W })
                if (nb >= 0 && nb < t2.Map.Count && t2.Map.Deposit[nb] == Deposit.Vent) lone = false;
    Check(lone && BuildingDefs.Get(BType.GeothermalPlant).W == 1 && BuildingDefs.Get(BType.GeothermalPlant).H == 1, "each vent is a single tile and the plant is one tile");
    Check(!t2.CanPlace(BType.GeothermalPlant, ox, oy, out var geoWhy) || t2.Map.Deposit[t2.Map.Idx(ox, oy)] == Deposit.Vent, $"geothermal plants need a vent ({geoWhy})");
    Building geo = null;
    for (int i = 0; i < t2.Map.Count && geo == null; i++)
    {
        if (t2.Map.Deposit[i] != Deposit.Vent) continue;
        int vx = i % t2.Map.W, vy = i / t2.Map.W;
        if (t2.CanPlace(BType.GeothermalPlant, vx, vy, out _)) { t2.FreeBuild = true; geo = t2.Place(BType.GeothermalPlant, vx, vy); t2.Tick(); t2.FreeBuild = false; }
    }
    Check(geo != null && geo.Operational, "a geothermal plant goes up over a vent");
    Check(!t2.Harvestable(t2.Map.Idx(geo.X, geo.Y)) || t2.Map.Deposit[t2.Map.Idx(geo.X, geo.Y)] != Deposit.Vent, "vents can't be dug up by hand");
    var noVentSettings = new MapSettings { Seed = "suits" };
    noVentSettings.Dep(Deposit.Vent).Frequency = 0;
    var noVents = MapGenerator.Generate(noVentSettings);
    Check(MapGenerator.CountVentTilesInDome(noVents) == 0, "the vent slider at 0 removes vents");
    var sameElse = MapGenerator.Generate(new MapSettings { Seed = "suits" });
    bool othersSame = true;
    for (int i = 0; i < sameElse.Count; i++)
        if (sameElse.Deposit[i] != Deposit.Vent && noVents.Deposit[i] != sameElse.Deposit[i]) { othersSame = false; break; }
    Check(othersSame, "vents don't move a seed's other deposits");

    // Cargo harnesses and the Earth uplink.
    int carry0 = t2.CarryCapacityOf(t2.Colonists[0]), hand0 = t2.HarvestCarry(t2.Colonists[0]);
    int offers0 = t2.MaxOpenOffers; float days0 = t2.OfferDays;
    t2.GrantTech(Techs.CargoHarnesses);
    t2.GrantTech(Techs.EarthUplink);
    Check(t2.CarryCapacityOf(t2.Colonists[0]) == carry0 * 2 && t2.HarvestCarry(t2.Colonists[0]) == hand0 * 2, $"cargo harnesses double what colonists carry ({carry0} -> {t2.CarryCapacityOf(t2.Colonists[0])})");
    Check(t2.MaxOpenOffers == offers0 + 1 && t2.OfferDays > days0, "the Earth uplink adds an offer slot and longer offers");

    // Rifles: the armory makes them, colonists pick them up, armed soldiers reach farther.
    t2.GrantTech(Techs.Armory);
    t2.Lander.Store.Add(Res.Rifles, 3);
    for (int t = 0; t < 40 * Simulation.TickRate && t2.ArmedColonists < 3; t++) t2.Tick();
    Check(t2.ArmedColonists == 3 && t2.Stock[Res.Rifles] < 0.5, $"colonists picked up the rifles in storage ({t2.ArmedColonists} armed)");
    var armed = t2.Colonists.First(c => c.Armed);
    Check(Simulation.SoldierRangeOf(armed) > Simulation.SoldierRange && Simulation.SoldierDamageOf(armed) > Simulation.SoldierDamage, "a rifle adds range and damage");
    var armorySpot = Spot(BType.Armory);
    t2.FreeBuild = true; var armory = t2.Place(BType.Armory, armorySpot.x, armorySpot.y); PowerUp(armory); t2.Tick(); t2.FreeBuild = false;
    t2.Lander.Store.Add(Res.RefIron, 30);
    int crew0 = t2.Crew;
    t2.Crew = 0; // everyone takes a workplace, so the armory gets staff
    double RiflesMade() => armory.Store[Res.Rifles] + armory.StoreIncoming[Res.Rifles] + t2.Stock[Res.Rifles] + t2.ArmedColonists + t2.Colonists.Count(c => c.CarryRes == Res.Rifles && c.CarryAmount > 0);
    double rif0 = RiflesMade();
    for (int t = 0; t < 240 * Simulation.TickRate && RiflesMade() <= rif0; t++) t2.Tick();
    Check(RiflesMade() > rif0, $"the armory makes rifles from refined iron and copper ({armory.Status})");
    t2.Crew = crew0;

    // Landmines: aliens walk over them; the first one to step on it sets it off; then it waits to be re-armed.
    t2.GrantTech(Techs.Landmines);
    var mineSpot = Spot(BType.Landmine, 14, 30);
    t2.FreeBuild = true; var t2mine = t2.Place(BType.Landmine, mineSpot.x, mineSpot.y); t2.Tick(); t2.FreeBuild = false;
    Check(t2mine != null && t2mine.Operational && t2mine.IsFloor, "landmines are armed floors aliens ignore");
    var victim = new Alien { Id = 90001, Kind = AlienKind.Skitter, X = t2mine.CenterX, Y = t2mine.CenterY, MaxHp = 28, Hp = 28, Speed = 0f, Damage = 0, AttackInterval = 99 };
    var bystander = new Alien { Id = 90002, Kind = AlienKind.Brute, X = t2mine.CenterX + 1.5f, Y = t2mine.CenterY, MaxHp = 220, Hp = 220, Speed = 0f, Damage = 0, AttackInterval = 99 };
    var faraway = new Alien { Id = 90003, Kind = AlienKind.Brute, X = t2mine.CenterX + 6f, Y = t2mine.CenterY, MaxHp = 220, Hp = 220, Speed = 0f, Damage = 0, AttackInterval = 99 };
    t2.Aliens.Add(victim); t2.Aliens.Add(bystander); t2.Aliens.Add(faraway);
    t2.Tick();
    Check(!victim.Alive && bystander.Hp < 220 && faraway.Hp >= 220 - 1e-3, "a mine blast hurts aliens within its radius only");
    Check(t2mine.Alive && t2mine.UnderConstruction && t2.MinesDetonated == 1, "a spent mine becomes a site to re-arm");
    foreach (var a in t2.Aliens) a.Alive = false;
    t2.Lander.Store.Add(Res.RefIron, 10);
    // Builders sleep at night: wait for morning.
    for (int t = 0; t < 15 * 60 * Simulation.TickRate && t2.Day.Phase != DayPhase.Day; t++) { t2.Tick(); t2.PendingShots.Clear(); }
    for (int t = 0; t < 24 * 60 * Simulation.TickRate && t2mine.UnderConstruction; t++) { t2.Tick(); t2.PendingShots.Clear(); }
    Console.WriteLine($"  mine: pop {t2.Population} over {t2.IsGameOver} {t2mine.Status} mats {t2mine.Materials.Total()} stock iron {t2.Stock[Res.RefIron]} resin {t2.Stock[Res.Resin]} phase {t2.Day.Phase}");
    Check(t2mine.Operational, "builders re-armed the mine");

    // Infirmary: a hurt colonist takes a cot and heals faster with power and water.
    t2.GrantTech(Techs.Infirmary);
    (int x, int y) infSpot = (-1, -1);
    for (float rad = 6; rad < 40 && infSpot.x < 0; rad += 0.5f)
    for (float a = 0; a < MathF.Tau && infSpot.x < 0; a += 0.12f)
    {
        int x = (int)(t2.Lander.CenterX + MathF.Cos(a) * rad), y = (int)(t2.Lander.CenterY + MathF.Sin(a) * rad);
        if (t2.CanPlace(BType.Infirmary, x, y, out _) && t2.CanPlace(BType.WaterTank, x - 3, y, out _) && t2.CanPlace(BType.Pipe, x - 1, y, out _)) infSpot = (x, y);
    }
    t2.FreeBuild = true;
    var inf = t2.Place(BType.Infirmary, infSpot.x, infSpot.y);
    PowerUp(inf);
    // Water: a t2tank beside it, joined by a pipe under the infirmary.
    t2.Place(BType.Pipe, inf.X, inf.Y);
    t2.Place(BType.Pipe, inf.X - 1, inf.Y);
    var t2tank = t2.Place(BType.WaterTank, inf.X - 3, inf.Y);
    t2.Tick();
    t2tank?.Store.Add(Res.Water, 400);
    t2.Tick();
    t2.FreeBuild = false;
    Console.WriteLine($"  infirmary water: tank {(t2tank == null ? "none" : $"{t2tank.Store[Res.Water]:0} net {t2tank.FluidNetwork} op {t2tank.Operational}")}, net members {(inf.FluidNetwork >= 0 ? string.Join(",", t2.FluidNetworks[inf.FluidNetwork].Members.Select(m => m.Type)) : "-")}");
    Check(inf.Operational && inf.FluidNetwork >= 0, $"the infirmary hooks onto the pipes (network {inf.FluidNetwork})");
    var hurt = t2.Colonists.First(c => !c.Drafted && c.Workplace < 0) ?? t2.Colonists[1];
    hurt.Hp = 30;
    for (int t = 0; t < 30 * Simulation.TickRate && hurt.Patient < 0; t++) t2.Tick();
    Check(hurt.Patient == inf.Id, "a hurt colonist takes a cot");
    float hp0 = hurt.Hp;
    int t2ticks = 0;
    for (; t2ticks < 120 * Simulation.TickRate && hurt.Patient >= 0; t2ticks++) t2.Tick();
    Console.WriteLine($"  infirmary: net {inf.Network} power {inf.PowerSatisfaction:0.00} water want {inf.WaterWant:0.000} sat {inf.WaterSat:0.00} status {inf.Status}; care {t2.InfirmaryCare(inf):0.00}, healed {hp0:0} -> {hurt.Hp:0} in {t2ticks / (float)Simulation.TickRate:0} s");
    Check(hurt.Hp >= 99f && hurt.Patient < 0 && t2ticks < 90 * Simulation.TickRate, "the infirmary heals far faster than a bunk and lets them go");

    // Irrigation: a farm over a watered pipe yields more.
    t2.GrantTech(Techs.Irrigation);
    int fx0 = -1, fy0 = -1;
    for (int i = 0; i < t2.Map.Count && fx0 < 0; i++)
    {
        int x = i % t2.Map.W, y = i / t2.Map.W;
        if (Math.Abs(x - inf.X) > 25 || Math.Abs(y - inf.Y) > 25) continue;
        bool ok = true;
        for (int k = 0; k < 9 && ok; k++) ok = t2.CanFarmTile(x + k % 3, y + k / 3, out _);
        if (ok) { fx0 = x; fy0 = y; }
    }
    if (fx0 >= 0)
    {
        t2.FreeBuild = true;
        var tiles = new System.Collections.Generic.List<int>();
        for (int k = 0; k < 9; k++) tiles.Add(t2.Map.Idx(fx0 + k % 3, fy0 + k / 3));
        var t2field = t2.PlaceFarm(tiles, Crop.Grain);
        t2.Tick();
        // A pipe from under the t2field out to a water t2tank.
        var pipeIn = t2.Place(BType.Pipe, fx0, fy0 + 1);
        Building ftank = null;
        for (int d = 1; d < 6 && ftank == null; d++)
        {
            if (t2.CanPlace(BType.WaterTank, fx0 - 1 - d - 1, fy0 + 1, out _))
            {
                for (int k = 1; k <= d; k++) t2.Place(BType.Pipe, fx0 - k, fy0 + 1);
                ftank = t2.Place(BType.WaterTank, fx0 - 1 - d - 1, fy0 + 1);
            }
        }
        t2.Tick(); t2.Tick();
        t2.FreeBuild = false;
        Check(t2field != null && t2field.FluidNetwork >= 0 && ftank != null && t2field.FluidNetwork == ftank.FluidNetwork, "a pipe under a field joins it to the water network");
        ftank.Store.Add(Res.Water, 450);
        t2field.FarmStage = FarmStage.Growing;
        t2field.Progress = 0;
        t2field.StaffSum = t2field.StaffTime = t2field.WaterSum = 0;
        t2field.Input.Add(Res.Resin, 50);
        for (int t = 0; t < 30 * Simulation.TickRate; t++) t2.Tick();
        Console.WriteLine($"  irrigation: want {t2field.WaterWant:0.0000}/tick, supplied {t2field.WaterSat:0.00}, bonus x{t2.IrrigationBonus(t2field):0.00}, tank {ftank.Store[Res.Water]:0}");
        Check(t2field.WaterSat > 0.9f && t2.IrrigationBonus(t2field) > 1.4f, "an irrigated field gets its water and up to +50% yield");
        Check(ftank.Store[Res.Water] < 450, "irrigation drains the tank");
    }
    else Check(false, "found room for a test t2field");

    // Save/load keeps rifles, cots, mines and irrigation; research carries over to the next Biosphere.
    byte[] Bytes(Simulation sim0)
    {
        using var ms = new System.IO.MemoryStream();
        using (var w = new System.IO.BinaryWriter(ms, System.Text.Encoding.UTF8, true)) sim0.WriteState(w);
        return ms.ToArray();
    }
    byte[] savedT2 = Bytes(t2);
    Simulation t2Loaded;
    using (var t2ms = new System.IO.MemoryStream(savedT2)) t2Loaded = Simulation.ReadState(new System.IO.BinaryReader(t2ms));
    Check(savedT2.AsSpan().SequenceEqual(Bytes(t2Loaded)), "save/load tier 2: loaded game saves back byte for byte");
    Check(t2Loaded.ArmedColonists == t2.ArmedColonists && t2Loaded.MinesDetonated == t2.MinesDetonated, "save/load keeps rifles and mine counts");
    for (int t = 0; t < 20 * Simulation.TickRate; t++) { t2.Tick(); t2.PendingShots.Clear(); t2Loaded.Tick(); t2Loaded.PendingShots.Clear(); }
    Check(Bytes(t2).AsSpan().SequenceEqual(Bytes(t2Loaded)), "save/load tier 2: 20 s later both games are identical");
    var next = Simulation.NextBiosphere(new MapSettings { Seed = "next" }, t2.Run);
    Check(next.Run.Biosphere == 2 && next.IsResearched(Techs.Radar) && next.IsResearched(Techs.Armory) && next.ResearchedCount == t2.ResearchedCount, "research carries over to the next Biosphere");
    Check(!next.Buildings.Any(b => b != null && b.Type == BType.RadarTower) && !next.HasRadar, "the next Biosphere needs its own Radar Tower");
}

// ---- Earth: quotas, the launch pad, reputation, offers, punishment.
{
    var e = Colony(new MapSettings { Seed = "suits", StartingCrew = 16 });
    Check(e.CurrentQuota == null && e.Reputation == EarthRules.StartReputation && e.Standing == "Friendly", "Earth starts friendly, with no quota on day 1");
    Check(Colony(new MapSettings { Seed = "crew", Difficulty = Difficulty.Deathworld }).Population == 12 && !MapSettings.SliderDefs.Any(d => d.Key == "crew"), "every game starts with 12 colonists; no crew slider");
    e.Day.TimeOfDay = 0.999f;
    for (int t = 0; t < 2 * Simulation.TickRate && e.CurrentQuota == null; t++) e.Tick();
    var q = e.CurrentQuota;
    Check(q != null && e.Day.Day == 2 && q.Lines.Count >= 1 && q.Reward == QuotaReward.None, $"the first quota arrives at dawn on day 2 ({(q == null ? "none" : Simulation.LinesText(q.Lines))})");
    Check(q != null && q.RewardColonists == 3 && q.RewardSupplies.Total() is > 120 and < 180, $"the payout choice: {q?.RewardColonists} colonists or a crate of {q?.RewardSupplies.Total():0}");
    float dueDays = (q.DueTime - e.Time) / e.Day.DayLengthSeconds;
    Check(Math.Abs(dueDays - EarthRules.FirstQuotaDays) < 0.05f, $"the quota runs dawn to dawn ({dueDays:0.00} days)");
    e.ChooseQuotaReward(QuotaReward.Supplies);
    Check(e.LaunchPad == null && !e.Lander.Def.IsPad && e.Lander.MaxWorkers == 0, "the lander is not a launch pad and has no launch crew");
    // Nothing can be added to the lander: it's take-only storage.
    Check(e.SpaceFor(e.Lander, Res.Stone) == 0, "the lander takes no new items");
    e.FreeBuild = true;
    Building pad = null;
    for (float r = 6; r < 25 && pad == null; r += 0.5f)
    for (float a = 0; a < MathF.Tau && pad == null; a += 0.2f)
    {
        int x = (int)(e.Lander.CenterX + MathF.Cos(a) * r), y = (int)(e.Lander.CenterY + MathF.Sin(a) * r);
        if (e.CanPlace(BType.LaunchPad, x, y, out _)) pad = e.Place(BType.LaunchPad, x, y);
    }
    e.SandboxFinishSites();
    e.FreeBuild = false;
    Check(pad != null && e.LaunchPad == pad && pad.MaxWorkers > 0, "a Launch Pad can be built, with a launch crew");
    // Hold cargo: the pad loads and launches nothing.
    e.SetPaused(pad, true);
    foreach (var l in q.Lines) e.Lander.Store.Add(l.Res, l.Amount);
    for (int t = 0; t < 60 * Simulation.TickRate; t++) e.Tick();
    Check(pad.Input.Total() < 1 && e.QuotasMet == 0 && !e.CanLaunch(pad, out _), "Hold cargo keeps the resources back");
    e.SetPaused(pad, false);
    double refIron0 = e.Lander.Store[Res.RefIron];
    for (int t = 0; t < 400 * Simulation.TickRate && e.QuotasMet == 0; t++) e.Tick();
    Check(e.QuotasMet == 1 && e.Reputation > EarthRules.StartReputation, $"the launch crew loaded the rocket from the lander's supplies, it launched and the quota was met (reputation {e.Reputation:0})");
    Check(e.Lander.Store[Res.RefIron] > refIron0 && pad.Unload.Total() < 1, $"the supply crate lands straight in the lander ({refIron0:0} -> {e.Lander.Store[Res.RefIron]:0} refined iron)");
    // The pad takes only what Earth wants.
    var notWanted = e.ShippingNeeds()[Res.Copper] < 1 ? Res.Copper : Res.Xeno;
    Check(!e.InputTargetsFor(pad).Any(c => c.Res == notWanted), "the pad only asks for what the quota needs");
    Check(e.CurrentQuota == null, "a breather before the next quota");
    e.Day.TimeOfDay = 0.999f;
    for (int t = 0; t < 2 * Simulation.TickRate && e.CurrentQuota == null; t++) e.Tick();
    Check(e.CurrentQuota is { Number: 2 } && e.Day.Phase == DayPhase.Dawn, "the next quota arrives at the next dawn");
    // Colonists as the payout; good standing sweetens it.
    e.DebugSetReputation(90);
    var q2 = e.CurrentQuota;
    e.ChooseQuotaReward(QuotaReward.Colonists);
    int popQ = e.Population;
    foreach (var l in q2.Lines) e.Lander.Store.Add(l.Res, l.Amount);
    for (int t = 0; t < 400 * Simulation.TickRate && e.QuotasMet == 1; t++) e.Tick();
    var newest = e.Colonists[^1];
    Check(e.QuotasMet == 2 && e.Population == popQ + q2.RewardColonists, $"picking colonists brings {q2.RewardColonists} colonists ({popQ} -> {e.Population})");
    Check(MathF.Abs(newest.X - e.Lander.CenterX) < 6 && MathF.Abs(newest.Y - e.Lander.CenterY) < 6, "new colonists step off at the lander");
    e.Day.TimeOfDay = 0.999f;
    for (int t = 0; t < 2 * Simulation.TickRate && e.CurrentQuota == null; t++) e.Tick();
    Check(e.CurrentQuota != null && e.CurrentQuota.RewardColonists == 4 && e.CurrentQuota.RewardSupplies.Total() > q.RewardSupplies.Total(), "Favored standing offers more colonists and a bigger crate");
    e.CurrentQuota.Lines.Clear(); // keep the launch crew on the offer below

    // Offer: colonist transfer.
    var offer = e.MakeOffer(0);
    e.Offers.Add(offer);
    e.AcceptOffer(offer, true);
    e.Lander.Store.Add(Res.RefIron, 60);
    int pop0 = e.Population;
    for (int t = 0; t < 400 * Simulation.TickRate && e.Offers.Contains(offer); t++) e.Tick();
    Check(e.Population == pop0 + 3, $"an accepted colonist-transfer offer brings 3 colonists ({pop0} -> {e.Population})");

    // Missed quota at low reputation: aid suspended and the shield goes dark for a night.
    var m = Colony(new MapSettings { Seed = "suits", StartingCrew = 16 });
    m.DebugSetReputation(20);
    m.DebugIssueQuota();
    m.CurrentQuota.DueTime = m.Time + 0.5f;
    for (int t = 0; t < 2 * Simulation.TickRate; t++) m.Tick();
    Check(m.QuotasMissed == 1 && m.Reputation < 20 && m.AidSuspended, $"a missed quota costs reputation and suspends aid ({m.Reputation:0})");
    Check(m.ShutoffScheduled && m.CurrentQuota == null, "Earth schedules a shield shutoff; the next quota waits for dawn");
    m.Day.TimeOfDay = m.Day.NightStart - 0.001f;
    for (int t = 0; t < 3 * Simulation.TickRate; t++) m.Tick();
    int solid = Enumerable.Range(0, m.Map.Count).First(i => m.Map.Ring[i] == WorldMap.RingSolid && m.Map.Walkable(i));
    Check(m.ShieldDown && m.Flow.Passable(solid, m.ShieldOpen, m.ShieldDown), "during the shutoff the whole dome edge is open");
    m.Day.TimeOfDay = 0.999f;
    for (int t = 0; t < 10 * Simulation.TickRate && m.Day.Phase != DayPhase.Dawn; t++) m.Tick();
    for (int t = 0; t < 2 * Simulation.TickRate; t++) m.Tick();
    Check(!m.ShieldDown, "shield power comes back at dawn");
    Check(m.CurrentQuota is { Number: 2 }, "the next quota arrives at dawn after a miss");
}

// ---- Stress test: 200 colonists, 600 aliens.
var stress = Colony(new MapSettings { Seed = "stress", StartingCrew = 200, Difficulty = Difficulty.Deathworld });
for (int i = 0; i < 40; i++)
{
    int x = (int)stress.Map.CenterX - 30 + (i % 10) * 6, y = (int)stress.Map.CenterY + 8 + (i / 10) * 5;
    stress.Place(BType.Wall, x, y);
}
stress.Day.TimeOfDay = 0.69f;
for (int t = 0; t < 2 * Simulation.TickRate; t++) stress.Tick(); // into the night, shield open
for (int i = 0; i < 600; i++)
{
    var h = stress.Map.Hives[i % stress.Map.Hives.Count];
    stress.SpawnAlien(AlienKind.Skitter, h.X + 0.5f, h.Y + 0.5f);
}
sw.Restart();
for (int t = 0; t < 600; t++) { stress.Tick(); stress.PendingShots.Clear(); }
Console.WriteLine($"Stress (200 colonists, 600 aliens, night): {sw.Elapsed.TotalMilliseconds / 600:0.000} ms/tick, {stress.Aliens.Count} aliens left, {stress.Population} colonists left");
Check(sw.Elapsed.TotalMilliseconds / 600 < 5, "stress tick under 5 ms");

// ---- Mechs: bays, parts carriers, worker jobs, battle shifts, upgrades, refits, rebuilds.
Simulation mechSim;
{
    var mk = Colony(new MapSettings { Seed = "suits", StartingCrew = 16 });
    mechSim = mk;
    Building Near(BType t, float minR, float maxR = 30)
    {
        for (float rad = minR; rad < maxR; rad += 0.5f)
        for (float a = 0; a < MathF.Tau; a += 0.15f)
        {
            int x = (int)(mk.Lander.CenterX + MathF.Cos(a) * rad), y = (int)(mk.Lander.CenterY + MathF.Sin(a) * rad);
            if (mk.CanPlace(t, x, y, out _)) return Stocked(mk, mk.Place(t, x, y));
        }
        return null;
    }
    void Wire(Building b)
    {
        float lx = mk.Lander.CenterX, ly = mk.Lander.CenterY;
        int steps = (int)MathF.Ceiling(MathF.Sqrt((b.CenterX - lx) * (b.CenterX - lx) + (b.CenterY - ly) * (b.CenterY - ly)) / 6f);
        for (int s = 1; s <= steps; s++)
        {
            float f = s / (float)steps;
            int px = (int)(lx + (b.CenterX - lx) * f), py = (int)(ly + (b.CenterY - ly) * f);
            for (int d = 0; d < 9; d++) if (mk.Place(BType.PowerPole, px + d % 3 - 1, py + d / 3 - 1) != null) break;
        }
    }
    void Run(float seconds, Func<bool> until = null)
    {
        for (int t = 0; t < seconds * Simulation.TickRate; t++)
        {
            mk.Tick();
            mk.PendingShots.Clear();
            if (until != null && until()) return;
        }
    }
    Check(!mk.CanPlace(BType.WorkerBay, (int)mk.Map.CenterX + 8, (int)mk.Map.CenterY + 8, out var lockWhy) && lockWhy.StartsWith("Needs research"), "mech bays are locked behind research");
    mk.GrantTech(Techs.WorkerMechs);
    mk.GrantTech(Techs.BattleMechs);
    var s0 = mk.Lander.Store;
    s0.Add(Res.RefIron, 400); s0.Add(Res.RefCopper, 200); s0.Add(Res.Resin, 200); s0.Add(Res.RefStone, 100); s0.Add(Res.Food, 200);
    var store = Near(BType.Warehouse, 4);
    var wbay = Near(BType.WorkerBay, 10);
    var bbay = Near(BType.BattleBay, 10);
    var burner = Near(BType.BiomassBurner, 4);
    Check(store != null && wbay != null && bbay != null && burner != null, "place a warehouse, a worker bay, a battle bay and a burner");
    Wire(wbay); Wire(bbay); Wire(burner);
    mk.Day.TimeOfDay = mk.Day.DayStart + 0.02f; // morning
    Run(240, () => mk.Mechs.Count == 2);
    Check(mk.Mechs.Count == 2, "finished bays each get a mech");
    var worker = mk.MechOf(wbay);
    var battle = mk.MechOf(bbay);
    Check(worker?.Kind == MechKind.Worker && battle?.Kind == MechKind.Battle && !Simulation.NeedsPilot(worker) && !Simulation.NeedsPilot(battle), "mechs run themselves from level 1");

    // Day: the worker mech goes out on its own; each bay's colonist carries its spare parts.
    Run(90, () => !worker.Docked);
    Console.WriteLine($"  worker mech: {worker.Activity} / bay {wbay.Status}, power {wbay.PowerSatisfaction:0.00}, parts {wbay.Input[Res.RefIron]:0}");
    Check(!worker.Docked && worker.PilotId < 0, "the worker mech heads out by day with nobody on board");
    Check(battle.Docked, "the battle mech stays in its bay by day");
    Check(mk.WorkersAssigned(wbay) == 1 && wbay.Input[Res.RefIron] >= Simulation.MechServiceParts, "a colonist assigned to the bay stocks its spare parts");

    // A manual harvest zone run by the worker mech: loads of up to 100 at drill speed.
    Building zone = null;
    for (float rad = 4; rad < 40 && zone == null; rad += 1)
    for (float a = 0; a < MathF.Tau && zone == null; a += 0.1f)
    {
        int x = (int)(mk.Map.CenterX + MathF.Cos(a) * rad), y = (int)(mk.Map.CenterY + MathF.Sin(a) * rad);
        if (!mk.Map.InBounds(x, y) || mk.Map.Deposit[mk.Map.Idx(x, y)] != Deposit.Stone || !mk.CanHarvestTile(x, y)) continue;
        zone = mk.OrderHarvest(x - 1, y - 1, x + 1, y + 1);
    }
    Check(zone != null, "order a stone harvest zone");
    mk.SetDesiredWorkers(zone, 0);
    mk.Day.TimeOfDay = mk.Day.DayStart + 0.02f;
    Check(mk.AssignMech(worker, zone), "assign the worker mech to the harvest zone");
    int maxCarry = 0;
    int delivered = 0, lastCarry = 0;
    Run(330, () =>
    {
        maxCarry = Math.Max(maxCarry, worker.CarryAmount);
        if (worker.CarryAmount == 0 && lastCarry > 0 && !mk.Buildings.Any(p => p != null && p.Alive && p.Def.IsPile)) delivered += lastCarry;
        lastCarry = worker.CarryAmount;
        return false;
    });
    Console.WriteLine($"  mech harvest: carried up to {maxCarry}, delivered {delivered}");
    Check(maxCarry > Simulation.HandCarry && maxCarry <= Simulation.MechCarry, "the worker mech carries more than a colonist (up to 100)");
    Check(delivered >= 50, "the worker mech's harvest reaches a warehouse");

    // Running a building: stands in for 10 colonists, and fetches its own inputs.
    s0.Add(Res.Iron, 200);
    var msmelt = Near(BType.Smelter, 4, 40);
    Check(msmelt != null, "place a smelter for the mech");
    Wire(msmelt);
    Run(120, () => msmelt.Operational);
    mk.Day.TimeOfDay = mk.Day.DayStart + 0.02f;
    mk.AssignMech(worker, msmelt);
    Run(60, () => msmelt.MechsPresent == 1 && msmelt.Store.Total() > 0);
    Console.WriteLine($"  mech at smelter: {worker.Activity}, workers present {msmelt.WorkersPresent}, colonists assigned {mk.WorkersAssigned(msmelt)}, status {msmelt.Status}, made {msmelt.Store.Total():0}");
    Check(msmelt.MechsPresent == 1 && msmelt.WorkersPresent >= Simulation.MechWorkEquivalent, "a worker mech at a smelter counts as 10 workers");
    Check(msmelt.Store.Total() > 0, "the mech fetched ore itself and the smelter made something");
    Check(mk.WorkersAssigned(msmelt) == 0, "colonists aren't assigned where a worker mech already works");
    Check(!Simulation.CanMechWorkAt(mk.Lander) && !mk.AssignMech(worker, mk.Lander), "worker mechs can't be assigned to storage");
    mk.AssignMech(worker, null);

    // Dusk: worker home, battle mech out on its own.
    mk.Day.TimeOfDay = mk.Day.DuskStart + 0.005f;
    Run(60, () => worker.Docked && !battle.Docked);
    Check(worker.Docked && !battle.Docked && battle.PilotId < 0, "at dusk the worker mech docks and the battle mech heads out alone");
    int kills0 = mk.AliensKilled;
    for (int i = 0; i < 6; i++) mk.SpawnAlien(AlienKind.Skitter, battle.X + 5 + i * 0.3f, battle.Y + 1);
    Run(20);
    Check(mk.AliensKilled >= kills0 + 4, $"the battle mech shoots aliens on its own ({mk.AliensKilled - kills0} killed)");
    float hp0 = battle.Hp;
    mk.DamageMech(battle, 200);
    // Guard post outside the shield: mechs can cross it.
    int ox = -1, oy = -1;
    for (int rad = 2; rad < 80 && ox < 0; rad++)
    for (float a = 0; a < MathF.Tau && ox < 0; a += 0.05f)
    {
        int x = (int)(mk.Map.CenterX + MathF.Cos(a) * (mk.Map.DomeRadius + rad)), y = (int)(mk.Map.CenterY + MathF.Sin(a) * (mk.Map.DomeRadius + rad));
        if (mk.Map.InBounds(x, y) && !mk.Map.InDome[mk.Map.Idx(x, y)] && mk.MechPassable(mk.Map.Idx(x, y))) { ox = x; oy = y; }
    }
    mk.OrderMechMove(battle, ox + 0.5f, oy + 0.5f);
    bool crossed = false;
    Run(90, () => { int t = mk.TileOf(battle.X, battle.Y); crossed |= t >= 0 && !mk.Map.InDome[t]; return crossed; });
    Check(crossed, "a battle mech can cross the shield to its guard post");

    // Dawn: the battle mech docks, its pilot gets out and sleeps by day; the bay repairs it with spare parts.
    mk.Day.TimeOfDay = 0.999f;
    double parts0 = bbay.Input[Res.RefIron];
    Run(120, () => battle.Docked);
    Check(battle.Docked, "at dawn the battle mech returns to its bay");
    float hpDocked = battle.Hp;
    Run(20);
    Check(battle.Hp > hpDocked && battle.Hp <= battle.MaxHp, $"the bay repairs the docked mech ({hpDocked:0} -> {battle.Hp:0} of {battle.MaxHp:0})");

    // Upgraded Hull: health doubles, and level 2 takes the weapon picked for it.
    float maxBefore = battle.MaxHp;
    mk.GrantTech(Techs.MechAutonomy);
    Run(1);
    Check(Math.Abs(battle.MaxHp - maxBefore * 2) < 0.5f, $"Upgraded Hull doubles mech health ({maxBefore:0} -> {battle.MaxHp:0})");
    mk.SetUpgradeLoadout(bbay, MechWeapon.Rockets);
    mk.SetUpgradeLoadout(bbay, MechWeapon.Laser); // not allowed yet: ignored
    Check(bbay.UpgradeWeapon == MechWeapon.Rockets, "a level 2 bay can't pick the laser");
    mk.RequestUpgrade(bbay);
    Run(240, () => bbay.Level == 2);
    Check(bbay.Level == 2 && battle.Level == 2 && battle.Weapon == MechWeapon.Rockets, "upgrading the bay upgrades its battle mech with the picked weapon");
    Check(bbay.MaxWorkers == 1, "the bay keeps its parts carrier after the upgrade");
    Check(!mk.RequestRefit(bbay, MechWeapon.Laser), "no laser refit before level 3");
    Check(mk.RequestRefit(bbay, MechWeapon.MachineGun), "order a refit");
    Run(120, () => bbay.BayTask == BayTask.None);
    Check(battle.Weapon == MechWeapon.MachineGun, "the refit swaps the weapon after parts and time");

    // Destroyed: the bay builds a replacement from parts.
    mk.Day.TimeOfDay = mk.Day.DuskStart + 0.005f;
    Run(30, () => !battle.Docked);
    mk.DamageMech(battle, 1e6f);
    Check(!battle.Alive && bbay.BayTask == BayTask.Rebuild, "a destroyed mech is rebuilt by its bay");
    mk.Day.TimeOfDay = mk.Day.DayStart + 0.02f; // haulers bring the parts by day
    Run(240, () => mk.MechOf(bbay) != null);
    var rebuilt = mk.MechOf(bbay);
    Console.WriteLine($"  rebuild: bay task {bbay.BayTask}, materials {bbay.Materials.Total():0}, status {bbay.Status}");
    Check(rebuilt != null && rebuilt.Level == 2 && rebuilt.Weapon == MechWeapon.MachineGun, "the replacement keeps the bay's level and weapon");

    // No power: the mech powers down.
    foreach (var pole in mk.Buildings.Where(b => b != null && b.Alive && b.Type == BType.PowerPole).ToList()) mk.Deconstruct(pole);
    Run(3);
    Check(rebuilt.Down != null && rebuilt.Down.StartsWith("Powered down"), "a mech powers down when its bay loses power");
    Wire(wbay); Wire(bbay); Wire(burner);
    mk.Day.TimeOfDay = mk.Day.DayStart + 0.02f;
    Run(60);
}

// ---- Conveyors: unloaders, belts, merging, splitters, filters, buildings fed by belts.
Simulation beltSim;
{
    Simulation MakeBeltBase(bool filter, out (Building S, Building A, Building B, Building smelter, Building outWh, Building firstBelt) parts)
    {
        var cv = Colony(new MapSettings { Seed = "suits", StartingCrew = 16 });
        parts = default;
        Check(!cv.CanPlace(BType.Belt, (int)cv.Map.CenterX + 8, (int)cv.Map.CenterY + 8, out var lockWhy) && lockWhy.StartsWith("Needs research"), "belts are locked behind the Conveyors research");
        cv.GrantTech(Techs.Conveyors);
        // A clear 14 x 10 patch of land near the lander.
        int ox = -1, oy = -1;
        for (float rad = 8; rad < 50 && ox < 0; rad += 1f)
        for (float a = 0; a < MathF.Tau && ox < 0; a += 0.2f)
        {
            int x0 = (int)(cv.Map.CenterX + MathF.Cos(a) * rad), y0 = (int)(cv.Map.CenterY + MathF.Sin(a) * rad);
            bool clear = true;
            for (int y = y0 - 1; y < y0 + 11 && clear; y++)
            for (int x = x0 - 1; x < x0 + 15 && clear; x++)
                clear = cv.CanPlace(BType.Belt, x, y, out _);
            if (clear) { ox = x0; oy = y0; }
        }
        Building Put(BType t, int x, int y, int dir = 0)
        {
            var b = cv.Place(t, ox + x, oy + y, false, dir);
            if (b == null) { Console.WriteLine($"  could not place {t} at +{x},+{y}"); return null; }
            b.UnderConstruction = false; b.Hp = b.Def.MaxHp; b.Status = BuildingStatus.Ok;
            cv.BuildingsVersion++;
            return Stocked(cv, b);
        }
        const int E = 0, S = 1, N = 3;
        var src = Put(BType.Warehouse, 0, 0);
        src.Store.Add(Res.Iron, 300);
        src.Store.Add(Res.Copper, 300);
        var u1 = Put(BType.Loader, 3, 0, E); cv.SetFilter(u1, Res.Iron);
        var u2 = Put(BType.Loader, 3, 2, E); cv.SetFilter(u2, Res.Copper);
        var first = Put(BType.Belt, 4, 0, E);
        Put(BType.Belt, 5, 0, E);
        Put(BType.Belt, 4, 2, E); Put(BType.Belt, 5, 2, E); Put(BType.Belt, 6, 2, N); Put(BType.Belt, 6, 1, N);
        Put(BType.Merger, 6, 0, E);                                 // iron in the back, copper in the right side
        var split = Put(filter ? BType.SmartSplitter : BType.Splitter, 7, 0, E);
        if (filter) { cv.SetRule(split, 0, SplitRules.None); cv.SetRule(split, 1, (int)Res.Copper); cv.SetRule(split, 2, SplitRules.Rest); }
        Put(BType.Belt, 8, 0, E); Put(BType.Loader, 9, 0, E);
        var whA = Put(BType.Warehouse, 10, 0);
        Put(BType.Belt, 7, 1, S); Put(BType.Belt, 7, 2, S); Put(BType.Loader, 7, 3, S);
        var whB = Put(BType.Warehouse, 6, 4);
        Put(BType.PowerPole, 3, 3); Put(BType.SolarPanel, 3, 4); Put(BType.PowerPole, 3, 6);
        // Iron loaded into a smelter; its refined iron unloaded onto a belt into warehouse B.
        var u3 = Put(BType.Loader, 1, 3, S); cv.SetFilter(u3, Res.Iron);
        Put(BType.Belt, 1, 4, S); Put(BType.Belt, 1, 5, S); Put(BType.Loader, 1, 6, S);
        var sm = Put(BType.Smelter, 1, 7);
        Put(BType.Loader, 3, 8, E);
        Put(BType.Belt, 4, 8, E); Put(BType.Belt, 5, 8, E); Put(BType.Belt, 6, 8, N); Put(BType.Loader, 6, 7, N);
        cv.Day.TimeOfDay = cv.Day.DayStart + 0.05f;
        parts = (src, whA, whB, sm, whB, first);
        return cv;
    }

    var cv1 = MakeBeltBase(true, out var p1);
    Check(p1.firstBelt != null && p1.firstBelt.IsFloor && cv1.ColonistPassable(cv1.Map.Idx(p1.firstBelt.X, p1.firstBelt.Y)), "belts are floors: colonists walk over them, aliens ignore them");
    for (int t = 0; t < 60 * Simulation.TickRate; t++) cv1.Tick();
    Console.WriteLine($"  conveyors (filter): A iron {p1.A.Store[Res.Iron]} copper {p1.A.Store[Res.Copper]}, B iron {p1.B.Store[Res.Iron]} copper {p1.B.Store[Res.Copper]} ref.iron {p1.B.Store[Res.RefIron]}, smelter in {p1.smelter.Input[Res.Iron]} {p1.smelter.Status}, on belts {cv1.OnBelts.Total()}");
    Check(p1.A.Store[Res.Copper] > 10 && p1.A.Store[Res.Iron] == 0, "the smart splitter sends copper out its copper output");
    Check(p1.B.Store[Res.Iron] > 10 && p1.B.Store[Res.Copper] == 0, "everything else goes out the Everything-else output");
    double through = p1.A.Store[Res.Copper] + p1.B.Store[Res.Iron];
    Check(through > 60 && through < 155, $"two belts merged and split again move 2 to 2.5 items a second ({through / 60:0.1}/s)");
    Check(Math.Abs(p1.A.Store[Res.Copper] - p1.B.Store[Res.Iron]) < 0.25 * through, $"the merger takes from both full inputs in turn ({p1.A.Store[Res.Copper]} copper, {p1.B.Store[Res.Iron]} iron)");
    Check(p1.smelter.Input[Res.Iron] > 0 && p1.smelter.Input[Res.Iron] <= 6 + 1e-6, $"a loader feeds the smelter only what it needs ({p1.smelter.Input[Res.Iron]})");
    Check(p1.B.Store[Res.RefIron] > 0, "a loader unloads the smelter's output onto a belt into a warehouse");
    Check(cv1.OnBelts.Total() > 0, "items on belts are counted separately from storage");

    // A belt pointing straight at a building does nothing without a loader.
    {
        var lone = cv1.Buildings.First(b => b != null && b.Type == BType.Loader && b.X == p1.A.X - 1);
        double a0 = p1.A.Store[Res.Copper];
        cv1.Deconstruct(lone);
        var straight = cv1.Place(BType.Belt, p1.A.X - 1, p1.A.Y, false, 0);
        straight.UnderConstruction = false; straight.Hp = straight.Def.MaxHp; straight.Status = BuildingStatus.Ok; cv1.BuildingsVersion++;
        for (int t = 0; t < 10 * Simulation.TickRate; t++) cv1.Tick();
        Check(p1.A.Store[Res.Copper] <= a0 + 1, "belts only connect to buildings through loaders");
    }

    // Warehouse limits stop a belt: it backs up instead.
    cv1.SetLimit(p1.B, Res.Iron, (int)p1.B.Store[Res.Iron] + 3);
    for (int t = 0; t < 20 * Simulation.TickRate; t++) cv1.Tick();
    int limitA = cv1.Buildings.Where(b => b != null && b.Type == BType.Belt).Count(b => b.BeltItems.Count == Simulation.BeltSlots);
    Check(p1.B.Store[Res.Iron] <= p1.B.Limit[(int)Res.Iron] && limitA > 0, $"a warehouse at its item limit refuses belt items and the line backs up ({limitA} full tiles)");

    // Removing a belt puts its items in storage.
    var fullBelt = cv1.Buildings.First(b => b != null && b.Type == BType.Belt && b.BeltItems.Count > 0);
    double held = cv1.Stock.Total() + cv1.OnBelts.Total();
    cv1.Deconstruct(fullBelt);
    cv1.Tick();
    Check(cv1.OnBelts.Total() < held && Math.Abs(cv1.Stock.Total() + cv1.OnBelts.Total() - held) < 4, "deconstructing a belt stores the items on it");

    // A plain splitter shares items between every belt leading away.
    var cv2 = MakeBeltBase(false, out var p2);
    for (int t = 0; t < 40 * Simulation.TickRate; t++) cv2.Tick();
    Console.WriteLine($"  conveyors (splitter): A {p2.A.Store.Total()} B {p2.B.Store.Total() - p2.B.Store[Res.RefIron]}");
    double a2 = p2.A.Store[Res.Iron] + p2.A.Store[Res.Copper], b2 = p2.B.Store[Res.Iron] + p2.B.Store[Res.Copper];
    Check(a2 > 10 && b2 > 10 && Math.Abs(a2 - b2) < 0.3 * (a2 + b2), "a splitter shares items between its outputs (its left output is open ground, so skipped)");

    // Rotating a belt the wrong way stops the line.
    var rot = cv2.Buildings.First(b => b != null && b.Type == BType.Belt && b.Dir == 0);
    cv2.Rotate(rot, 2);
    Check(rot.Dir == 2, "R turns a placed belt");

    // ---- Copy an area and paste it elsewhere; the Layout Book keeps layouts on disk.
    {
        var src = MakeBeltBase(true, out var sp);
        int sx = sp.S.X, sy = sp.S.Y;
        var pipe = src.Place(BType.Pipe, sx + 4, sy + 1);
        var layout = src.CopyLayout(sx, sy, sx + 13, sy + 9);
        int Count(Layout l, BType t) => l.Parts.Count(q => q.Type == t);
        Console.WriteLine($"  copied layout {layout.W}x{layout.H}: {layout.Summary()}");
        Check(Count(layout, BType.Belt) >= 10 && Count(layout, BType.Warehouse) == 3 && Count(layout, BType.PowerPole) == 2 && Count(layout, BType.Smelter) == 1,
            "copying an area takes its buildings, belts and power poles");
        Check(pipe != null && Count(layout, BType.Pipe) == 1, "copying an area takes the pipes under it");
        var ss = layout.Parts.First(q => q.Type == BType.SmartSplitter);
        Check(ss.Rules[1] == (int)Res.Copper && ss.Rules[2] == SplitRules.Rest && ss.Rules[0] == SplitRules.None, "a copied smart splitter keeps its rules");
        Check(layout.Parts.Count(q => q.Type == BType.Loader && q.Filter == Res.Iron) == 2, "copied loaders keep their filters");
        var one = src.CopyLayout(sp.smelter.X, sp.smelter.Y, sp.smelter.X, sp.smelter.Y, pipes: false);
        Check(one.Parts.Count == 1 && one.Parts[0].Type == BType.Smelter && one.W == 2 && one.H == 2, "a one-tile box over a building copies that building");

        // Turning: four quarter turns give back the same layout; one turn turns belts too.
        string Sig(Layout l) => string.Join(";", l.Parts.Select(q => $"{q.Type},{q.Dx},{q.Dy},{q.Dir}").OrderBy(x => x));
        var r1 = layout.RotatedClockwise();
        Check(Sig(r1.RotatedClockwise().RotatedClockwise().RotatedClockwise()) == Sig(layout) && r1.W == layout.H && r1.H == layout.W, "four quarter turns give the same layout");
        Check(r1.Parts.Count(q => q.Type == BType.Belt && q.Dir == 1) == layout.Parts.Count(q => q.Type == BType.Belt && q.Dir == 0), "a turned layout turns its belts");
        bool overlap = false;
        var cells = new System.Collections.Generic.HashSet<(int, int, bool)>();
        foreach (var q in r1.Parts)
            for (int y = 0; y < q.H; y++) for (int x = 0; x < q.W; x++)
                if (!cells.Add((q.Dx + x, q.Dy + y, q.Type == BType.Pipe))) overlap = true;
        Check(!overlap && r1.Parts.All(q => q.Dx >= 0 && q.Dy >= 0 && q.Dx + q.W <= r1.W && q.Dy + q.H <= r1.H), "a turned layout has nothing overlapping or outside its box");

        (int x, int y) Clear(Simulation s, int w, int h, int minRad)
        {
            for (float rad = minRad; rad < 60; rad += 1f)
            for (float ang = 0; ang < MathF.Tau; ang += 0.15f)
            {
                int x0 = (int)(s.Map.CenterX + MathF.Cos(ang) * rad), y0 = (int)(s.Map.CenterY + MathF.Sin(ang) * rad);
                bool clear = true;
                for (int y = y0 - 1; y < y0 + h + 1 && clear; y++)
                for (int x = x0 - 1; x < x0 + w + 1 && clear; x++)
                    clear = s.CanPlace(BType.Wall, x, y, out _) && s.PipeAtTile(x, y) == null;
                if (clear) return (x0, y0);
            }
            return (-1, -1);
        }

        // Without the Conveyors research, belt parts are skipped and everything else is placed.
        var locked = Colony(new MapSettings { Seed = "suits", StartingCrew = 16 });
        var (lx, ly) = Clear(locked, layout.W, layout.H, 8);
        Check(locked.CopyLayout(lx, ly, lx + 3, ly + 3).IsEmpty, "copying empty ground gives nothing");
        var (lp, lsk) = locked.PasteLayout(layout, lx, ly, plan: false);
        Check(lsk >= Count(layout, BType.Belt) && lp == Count(layout, BType.Warehouse) + Count(layout, BType.PowerPole) + Count(layout, BType.Smelter) + Count(layout, BType.SolarPanel) + Count(layout, BType.Pipe),
            $"pasting respects research: conveyor parts are skipped until researched ({lp} placed, {lsk} skipped)");
        Check(locked.Buildings.Where(b => b != null && b.Alive && b.Type == BType.Smelter).All(b => b.UnderConstruction && b.Materials.IsEmpty), "pasted buildings are construction sites that still need their materials");

        // Plan mode pastes plans.
        var planSim = Colony(new MapSettings { Seed = "suits", StartingCrew = 16 });
        planSim.GrantTech(Techs.Conveyors);
        var (px, py) = Clear(planSim, layout.W, layout.H, 8);
        var (pp, psk) = planSim.PasteLayout(layout, px, py, plan: true);
        Check(pp == layout.Parts.Count && psk == 0 && planSim.Buildings.Count(b => b != null && b.Alive && b.Planned) == pp, "pasting in plan mode leaves plans");
        var (_, again) = planSim.PasteLayout(layout, px, py, plan: true);
        Check(again == layout.Parts.Count, "pasting on top of the same spot places nothing");

        // Sandbox free build: everything finished at once, wires come back, and the copy works.
        var dst = Colony(new MapSettings { Seed = "suits", StartingCrew = 16 }); dst.FreeBuild = true;
        var (dx, dy) = Clear(dst, layout.W, layout.H, 8);
        var (dp, dsk) = dst.PasteLayout(layout, dx, dy, plan: false);
        var pasted = dst.Buildings.Where(b => b != null && b.Alive && b.X >= dx && b.Y >= dy && b.X < dx + layout.W && b.Y < dy + layout.H && Simulation.Copyable(b)).ToList();
        Check(dp == layout.Parts.Count && dsk == 0 && pasted.All(b => !b.UnderConstruction), $"free build pastes the whole layout finished ({dp} of {layout.Parts.Count})");
        var dss = pasted.First(b => b.Type == BType.SmartSplitter);
        Check(dss.Rules[1] == (int)Res.Copper && dss.Rules[2] == SplitRules.Rest && pasted.Count(b => b.Type == BType.Loader && b.Filter == Res.Iron) == 2, "pasted loaders and smart splitters keep their settings");
        bool dirsMatch = layout.Parts.Where(q => BuildingDefs.Get(q.Type).Rotates).All(q => pasted.Any(b => b.Type == q.Type && b.X == dx + q.Dx && b.Y == dy + q.Dy && b.Dir == q.Dir));
        Check(dirsMatch, "pasted belts face the way they were copied");
        dst.Tick();
        var dsm = pasted.First(b => b.Type == BType.Smelter);
        int poleWires = dst.Power.Wires.Count(w => pasted.Contains(w.a) && pasted.Contains(w.b));
        Check(poleWires >= 1 && dsm.Network >= 0, $"pasted power poles wire themselves up ({poleWires} wires, smelter on grid {dsm.Network})");
        var whCopy = pasted.First(b => b.Type == BType.Warehouse);
        Check(whCopy.Limit.Sum() > 0 && whCopy.Limit.Sum() <= whCopy.Capacity, $"a pasted warehouse keeps its storage shares, within its space ({whCopy.Limit.Sum()}/{whCopy.Capacity})");
        foreach (var pw in pasted) if (pw.Type == BType.Warehouse) Stocked(dst, pw);
        var dsrc = pasted.First(b => b.Type == BType.Warehouse && b.X == dx && b.Y == dy);
        dsrc.Store.Add(Res.Iron, 300); dsrc.Store.Add(Res.Copper, 300);
        dst.FreeBuild = false;
        dst.Day.TimeOfDay = dst.Day.DayStart + 0.05f;
        for (int t = 0; t < 40 * Simulation.TickRate; t++) dst.Tick();
        var dA = pasted.First(b => b.Type == BType.Warehouse && b.X == dx + 10);
        Check(dA.Store[Res.Copper] > 5 && dA.Store[Res.Iron] == 0, $"a pasted conveyor line runs like the original ({dA.Store[Res.Copper]} copper sorted)");

        // A farm keeps its shape and crop.
        var farmSim = Colony(new MapSettings { Seed = "suits", StartingCrew = 16 });
        int fx0 = -1, fy0 = -1;
        for (int y = 2; y < farmSim.Map.H - 4 && fx0 < 0; y++)
        for (int x = 2; x < farmSim.Map.W - 4 && fx0 < 0; x++)
            if (farmSim.CanFarmTile(x, y, out _) && farmSim.CanFarmTile(x + 1, y, out _) && farmSim.CanFarmTile(x, y + 1, out _)) { fx0 = x; fy0 = y; }
        var lfarm = farmSim.PlaceFarm(new[] { farmSim.Map.Idx(fx0, fy0), farmSim.Map.Idx(fx0 + 1, fy0), farmSim.Map.Idx(fx0, fy0 + 1) }, Crop.Fruit);
        var fl = farmSim.CopyLayout(fx0, fy0, fx0 + 1, fy0 + 1);
        Check(fl.Parts.Count == 1 && fl.Parts[0].Mask.Count(m => m) == 3 && fl.Parts[0].Crop == Crop.Fruit, "a copied farm keeps its shape and crop");
        Check(fl.RotatedClockwise().Parts[0].Mask.Count(m => m) == 3, "a turned farm keeps its tiles");

        // The Layout Book: starts empty, keeps layouts on disk, names stay unique, rename and delete.
        string dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "biosphere-layouts-" + Guid.NewGuid().ToString("N"));
        string file = System.IO.Path.Combine(dir, "layout_book.json");
        var book = LayoutBook.Load(file);
        Check(book.Layouts.Count == 0 && book.LoadError == null, "the Layout Book starts empty");
        var kept = book.Add(layout, "  Sorting line  ");
        book.Add(fl, "Sorting line");
        Check(kept.Name == "Sorting line" && book.Layouts[1].Name == "Sorting line 2", "Layout Book names are trimmed and kept unique");
        var reread = LayoutBook.Load(file);
        Check(reread.Layouts.Count == 2 && Sig(reread.Layouts[0]) == Sig(layout) && reread.Layouts[0].W == layout.W && reread.Layouts[0].H == layout.H, "saved layouts load back the same");
        var rss = reread.Layouts[0].Parts.First(q => q.Type == BType.SmartSplitter);
        Check(rss.Rules[1] == (int)Res.Copper && rss.Rules[2] == SplitRules.Rest && reread.Layouts[0].Parts.Count(q => q.Type == BType.Loader && q.Filter == Res.Iron) == 2, "saved layouts keep loader and splitter settings");
        Check(reread.Layouts[1].Parts[0].Mask.Count(m => m) == 3 && reread.Layouts[1].Parts[0].Crop == Crop.Fruit, "saved farms keep their shape and crop");
        Check(System.IO.File.ReadAllText(file).Contains("\"SmartSplitter\"") && System.IO.File.ReadAllText(file).Contains("\"Copper\""), "the book stores building and item names, not numbers");
        reread.Rename(reread.Layouts[1], "Fruit patch");
        reread.Delete(reread.Layouts[0]);
        var third = LayoutBook.Load(file);
        Check(third.Layouts.Count == 1 && third.Layouts[0].Name == "Fruit patch", "renaming and deleting layouts is saved");
        System.IO.File.WriteAllText(file, "{ not json");
        var broken = LayoutBook.Load(file);
        Check(broken.Layouts.Count == 0 && broken.LoadError != null, "a damaged Layout Book loads empty with an error");
        System.IO.Directory.Delete(dir, true);
    }

    // Underground belts cross another line; junction pause; Clear Belt order.
    {
        var ug = Colony(new MapSettings { Seed = "suits", StartingCrew = 16 });
        ug.GrantTech(Techs.Conveyors);
        int ox = -1, oy = -1;
        for (float rad = 8; rad < 50 && ox < 0; rad += 1f)
        for (float ang = 0; ang < MathF.Tau && ox < 0; ang += 0.2f)
        {
            int x0 = (int)(ug.Map.CenterX + MathF.Cos(ang) * rad), y0 = (int)(ug.Map.CenterY + MathF.Sin(ang) * rad);
            bool clear = true;
            for (int y = y0 - 1; y < y0 + 10 && clear; y++)
            for (int x = x0 - 1; x < x0 + 12 && clear; x++)
                clear = ug.CanPlace(BType.Belt, x, y, out _);
            if (clear) { ox = x0; oy = y0; }
        }
        Building P(BType t, int x, int y, int dir = 0)
        {
            var b = ug.Place(t, ox + x, oy + y, false, dir);
            b.UnderConstruction = false; b.Hp = b.Def.MaxHp; b.Status = BuildingStatus.Ok;
            ug.BuildingsVersion++;
            return Stocked(ug, b);
        }
        // Iron runs east along row 3 and dives under a copper line running south down column 5.
        var wi = P(BType.Warehouse, 0, 2); wi.Store.Add(Res.Iron, 200);
        ug.SetFilter(P(BType.Loader, 3, 3, 0), Res.Iron);
        P(BType.Tunnel, 4, 3, 0); P(BType.Tunnel, 6, 3, 0);
        P(BType.Belt, 7, 3, 0); P(BType.Loader, 8, 3, 0);
        var wiOut = P(BType.Warehouse, 9, 2);
        var wc = P(BType.Warehouse, 4, -1 + 0); // just above column 5? (4..6, -1..1)
        wc.Store.Add(Res.Copper, 200);
        ug.SetFilter(P(BType.Loader, 5, 2, 1), Res.Copper);
        P(BType.Belt, 5, 3, 1); P(BType.Belt, 5, 4, 1);
        var merger = P(BType.Merger, 5, 5, 1);
        P(BType.Loader, 5, 6, 1);
        var wcOut = P(BType.Warehouse, 4, 7);
        for (int t = 0; t < 30 * Simulation.TickRate; t++) ug.Tick();
        Console.WriteLine($"  underground: iron out {wiOut.Store[Res.Iron]} copper {wiOut.Store[Res.Copper]}, copper out {wcOut.Store[Res.Copper]} iron {wcOut.Store[Res.Iron]}");
        Check(wiOut.Store[Res.Iron] > 20 && wiOut.Store[Res.Copper] == 0 && wcOut.Store[Res.Copper] > 20 && wcOut.Store[Res.Iron] == 0, "an underground belt carries iron under a copper line without mixing them");

        ug.SetBeltPaused(merger, true);
        for (int t = 0; t < 3 * Simulation.TickRate; t++) ug.Tick();
        double c0 = wcOut.Store[Res.Copper];
        for (int t = 0; t < 10 * Simulation.TickRate; t++) ug.Tick();
        Check(wcOut.Store[Res.Copper] <= c0 + 1, "a paused merger stops its line");
        var plain = ug.Buildings.First(b => b != null && b.Type == BType.Belt);
        ug.SetBeltPaused(plain, true);
        Check(!plain.Paused, "plain belts can't be paused, only junctions");

        double onBelts = ug.OnBelts.Total();
        int cleared = ug.ClearBelts(ox + 5, oy + 2, ox + 5, oy + 5);
        ug.Tick();
        Check(cleared > 0 && ug.Buildings.Any(b => b != null && b.Alive && b.Def.IsPile), $"Clear Belt dumps {cleared} items on the ground for haulers");
        ug.SetBeltPaused(merger, false);
        for (int t = 0; t < 120 * Simulation.TickRate; t++) ug.Tick();
        Check(!ug.Buildings.Any(b => b != null && b.Alive && b.Def.IsPile && b.Store.Total() > 0.5), "haulers put the cleared items away");
    }
    // Corners: a belt fed only from one side (nothing behind) turns into a curve, like Factorio's.
    {
        var cs = Colony(new MapSettings { Seed = "suits", StartingCrew = 16 });
        cs.GrantTech(Techs.Conveyors);
        int ox = -1, oy = -1;
        for (float rad = 8; rad < 50 && ox < 0; rad += 1f)
        for (float ang = 0; ang < MathF.Tau && ox < 0; ang += 0.2f)
        {
            int x0 = (int)(cs.Map.CenterX + MathF.Cos(ang) * rad), y0 = (int)(cs.Map.CenterY + MathF.Sin(ang) * rad);
            bool clear = true;
            for (int y = y0 - 1; y < y0 + 8 && clear; y++)
            for (int x = x0 - 1; x < x0 + 9 && clear; x++)
                clear = cs.CanPlace(BType.Belt, x, y, out _);
            if (clear) { ox = x0; oy = y0; }
        }
        Building P(BType t, int x, int y, int dir = 0)
        {
            var b = cs.Place(t, ox + x, oy + y, false, dir);
            b.UnderConstruction = false; b.Hp = b.Def.MaxHp; b.Status = BuildingStatus.Ok;
            cs.BuildingsVersion++;
            return Stocked(cs, b);
        }
        var src = P(BType.Warehouse, 0, 0); src.Store.Add(Res.Iron, 200);
        cs.SetFilter(P(BType.Loader, 3, 1, 0), Res.Iron);
        P(BType.Belt, 4, 1, 0);
        var corner = P(BType.Belt, 5, 1, 1);
        var after = P(BType.Belt, 5, 2, 1);
        P(BType.Loader, 5, 3, 1);
        var dst = P(BType.Warehouse, 4, 4);
        Check(cs.CurveOf(corner) == 2 && cs.CurveOf(after) == -1, "a belt fed only from its side becomes a corner; one fed from behind stays straight");
        var other = P(BType.Belt, 6, 1, 2);
        Check(cs.CurveOf(corner) == -1, "a belt fed from both sides stays straight (both side-load)");
        cs.Deconstruct(other);
        cs.Tick();
        Check(cs.CurveOf(corner) == 2, "removing the second side input turns it back into a corner");
        for (int t = 0; t < 30 * Simulation.TickRate; t++) cs.Tick();
        Console.WriteLine($"  corner: {dst.Store[Res.Iron]} iron round the corner in 30 s");
        Check(dst.Store[Res.Iron] >= 45, "items ride round a corner at full belt speed");
    }
    beltSim = cv1;
}

// ---- Fine-tune round: workers fetch their own inputs, drills, roads, rates.
{
    var w = Colony(new MapSettings { Seed = "suits", StartingCrew = 16 });
    void RunW(float seconds, Func<bool> until = null)
    {
        for (int t = 0; t < seconds * Simulation.TickRate; t++) { w.Tick(); w.PendingShots.Clear(); if (until != null && until()) return; }
    }
    (int x, int y) Free(BType t, float minR)
    {
        for (float rad = minR; rad < 50; rad += 1f)
        for (float a = 0; a < MathF.Tau; a += 0.1f)
        {
            int x = (int)(w.Lander.CenterX + MathF.Cos(a) * rad), y = (int)(w.Lander.CenterY + MathF.Sin(a) * rad);
            if (w.CanPlace(t, x, y, out _)) return (x, y);
        }
        return (-1, -1);
    }
    w.FreeBuild = true;
    w.GrantTech(Techs.Drills);
    // The lander's crew would load quota cargo; keep this about production.
    w.SetDesiredWorkers(w.Lander, 0);
    var (sx, sy) = Free(BType.Smelter, 3);
    var wsm = w.Place(BType.Smelter, sx, sy);
    w.SandboxFinishSites();
    w.FreeBuild = false;
    // Power: a pole chain from the lander.
    float lx = w.Lander.CenterX, ly = w.Lander.CenterY;
    int steps = (int)MathF.Ceiling(MathF.Sqrt((wsm.CenterX - lx) * (wsm.CenterX - lx) + (wsm.CenterY - ly) * (wsm.CenterY - ly)) / 5f);
    w.FreeBuild = true;
    for (int k = 1; k <= steps; k++)
    {
        float f = k / (float)steps;
        int px = (int)(lx + (wsm.CenterX - lx) * f), py = (int)(ly + (wsm.CenterY - ly) * f);
        for (int d = 0; d < 9; d++) if (w.Place(BType.PowerPole, px + d % 3 - 1, py + d / 3 - 1) != null) break;
    }
    w.SandboxFinishSites();
    w.FreeBuild = false;
    w.Day.TimeOfDay = w.Day.DayStart + 0.02f;
    double iron0 = w.Stock[Res.Iron];
    RunW(90, () => wsm.Store.Total() >= 3);
    Console.WriteLine($"  smelter: {w.WorkersAssigned(wsm)} workers, input {wsm.Input[Res.Iron]:0}, out {wsm.Store.Total():0}, status {wsm.Status}, stock iron {iron0:0} -> {w.Stock[Res.Iron]:0}");
    Check(w.WorkersAssigned(wsm) > 0 && wsm.Store.Total() >= 3, "smelter workers fetch their own ore from storage and smelt it");
    Check(!w.Colonists.Any(c => c.Workplace == wsm.Id && c.Job is { Gather: true }), "smelter workers never haul its output to storage");
    var (rin, rout) = w.Rates(wsm);
    Check(rin.Count == 1 && rout.Count == 1 && Math.Abs(rout[0].best - 0.25f) < 0.001f && Math.Abs(rin[0].best - 0.5f) < 0.001f, $"the smelter shows its rates per second (in {rin.FirstOrDefault().best:0.##}/s, out {rout.FirstOrDefault().best:0.##}/s)");

    // A full output bin: the workers stop and wait.
    wsm.Store.Add(Res.RefIron, wsm.Capacity);
    RunW(3);
    var crew = w.Colonists.Where(c => c.Workplace == wsm.Id).ToList();
    Check(wsm.Status == BuildingStatus.OutputFull && crew.Count > 0 && crew.All(c => c.Job == null && c.CarryAmount == 0), "with the output bin full, its workers idle instead of hauling");
    wsm.Store.Clear();

    // Drill: no workers, just power, 1 item a second into a 100-item bin.
    var drillDef = BuildingDefs.Get(BType.Mine);
    Check(drillDef.Workers == 0 && drillDef.StorageCapacity == 100 && drillDef.PowerUse > 0 && drillDef.NeedsDeposit.Contains(Deposit.Resin), "the Drill is automatic, powered, holds 100 and drills bio-resin too");
    Building drill = null;
    w.FreeBuild = true;
    for (float rad = 2; rad < 6 && drill == null; rad += 1)
    for (float a = 0; a < MathF.Tau && drill == null; a += 0.2f)
    {
        int x = (int)(lx + MathF.Cos(a) * rad), y = (int)(ly + MathF.Sin(a) * rad);
        if (!w.Map.InBounds(x, y)) continue;
        w.Map.Deposit[w.Map.Idx(x, y)] = Deposit.Iron; w.Map.Amount[w.Map.Idx(x, y)] = 500;
        if (w.CanPlace(BType.Mine, x, y, out _)) drill = w.Place(BType.Mine, x, y);
    }
    w.SandboxFinishSites();
    w.FreeBuild = false;
    Check(drill != null && drill.Network >= 0 || drill != null, "place a drill near the lander");
    w.SetPaused(wsm, true); // the lander's 40 kW can't run the turret, the smelter and the drill at once
    RunW(1);
    double d0 = drill.Store.Total();
    RunW(20);
    Console.WriteLine($"  drill: {drill.Store.Total() - d0:0} items in 20 s, status {drill.Status}, workers {w.WorkersAssigned(drill)}");
    Check(drill.Store.Total() - d0 >= 18 && drill.Store.Total() - d0 <= 21 && w.WorkersAssigned(drill) == 0, "a powered drill makes about 1 item a second with nobody working it");

    // Inputs come from whichever is closer: a warehouse or another building's output bin.
    w.SetPaused(wsm, false);
    w.SetPaused(drill, true);
    w.Lander.Store[Res.Iron] = 0;
    drill.Store.Add(Res.Iron, 30);
    wsm.Input.Clear();
    RunW(40, () => wsm.Input[Res.Iron] > 0 || wsm.Progress > 0);
    Check(wsm.Input[Res.Iron] > 0 || wsm.Progress > 0, "with no ore in storage, smelter workers fetch it from the drill's bin");

    // Roads: 25% faster, and paths prefer them.
    w.FreeBuild = true;
    var (rx, ry) = Free(BType.Road, 6);
    var newRoad = w.Place(BType.Road, rx, ry);
    w.SandboxFinishSites();
    w.FreeBuild = false;
    Check(newRoad != null && w.IsRoadTile(w.Map.Idx(rx, ry)), "place a road");
    var pf = new Pathfinder(9, 3, _ => true, i => i / 9 == 0 || i % 9 == 0 || i % 9 == 8);
    var path = new System.Collections.Generic.List<int>();
    pf.Find(0, 1, 8, 1, 1, 1, 0, path);
    Check(path.Count > 0 && path.Any(i => i / 9 == 0 && i % 9 > 0 && i % 9 < 8), "paths take a road detour when it is quicker");
    var plain = new Pathfinder(9, 3, _ => true);
    var path2 = new System.Collections.Generic.List<int>();
    plain.Find(0, 1, 8, 1, 1, 1, 0, path2);
    Check(path2.All(i => i / 9 == 1), "without roads the path goes straight");
}

// ---- Dev sandbox: free build, unlock all research, fill storage, skip to night, raids.
{
    var sb = Colony(new MapSettings { Seed = "suits" });
    // Keep the launch crew from loading quota cargo out of storage while stock is compared.
    sb.SetDesiredWorkers(sb.Lander, 0);
    sb.Tick();
    (int x, int y) Spot(BType t)
    {
        int cx = (int)sb.Map.CenterX, cy = (int)sb.Map.CenterY;
        for (int r = 6; r < 60; r++)
        for (int dy = -r; dy <= r; dy++)
        for (int dx = -r; dx <= r; dx++)
            if (Math.Max(Math.Abs(dx), Math.Abs(dy)) == r && sb.CanPlace(t, cx + dx, cy + dy, out _)) return (cx + dx, cy + dy);
        return (-1, -1);
    }
    Check(Spot(BType.Stable).x < 0, "without the sandbox the stable needs research");
    double stock0 = sb.Stock.Total();
    sb.FreeBuild = true;
    var (sx, sy) = Spot(BType.Stable);
    var sbStable = sx >= 0 ? sb.Place(BType.Stable, sx, sy) : null;
    var (mx, my) = Spot(BType.Smelter);
    var sbSmelter = mx >= 0 ? sb.Place(BType.Smelter, mx, my) : null;
    Check(sbStable != null && sbSmelter != null, "free build places a locked building (stable) without research");
    sb.SandboxFinishSites();
    Check(sbStable.Operational && sbSmelter.Operational && sbStable.Hp >= sbStable.Def.MaxHp, "free build finishes construction at once");
    sb.RequestUpgrade(sbSmelter);
    sb.Tick();
    Check(sbSmelter.Level == 2 && !sbSmelter.UpgradePending, "free build upgrades at once, research or not");
    Check(Math.Abs(sb.Stock.Total() - stock0) < 1e-6, "free build spends no materials");
    sbSmelter.Hp = sbSmelter.Def.MaxHp * 0.5f;
    sb.SetRepairOrder(sbSmelter, true);
    sb.Tick();
    Check(sbSmelter.Hp >= sbSmelter.Def.MaxHp - 0.01f && !sbSmelter.RepairOrdered, "free build repairs an ordered repair at once");
    var sbPlan = sb.Place(BType.Habitat, Spot(BType.Habitat).x, Spot(BType.Habitat).y, plan: true);
    sb.Tick();
    Check(sbPlan != null && sbPlan.Planned && sbPlan.UnderConstruction, "free build leaves plans as plans");
    sb.StartAllPlans();
    sb.Tick();
    Check(sbPlan.Operational, "a started plan finishes at once in free build");

    sb.FreeBuild = false;
    int unlocked = sb.SandboxUnlockAllResearch();
    Check(unlocked == Techs.All.Count && sb.TierUnlocked(Techs.TierCount) && sb.IsUnlocked(BType.Stable), $"unlock all research opens every tier ({unlocked} techs)");

    double before = sb.Stock.Total();
    long added = sb.SandboxFillWarehouses();
    sb.Tick();
    bool within = sb.Buildings.Where(b => b != null && b.Operational && b.Def.IsWarehouse).All(w => w.Store.Total() <= w.Capacity + 1e-6);
    Check(added > 0 && sb.Stock.Total() > before + added * 0.99 - 1 && within, $"fill warehouses adds {added:N0} items and stays within capacity");
    Check(sb.Stock[Res.RefIron] > 0 && sb.Stock[Res.Bread] > 0 && sb.Stock[Res.Blueprints] > 0, "fill warehouses covers raw, refined, food and research items");

    sb.SandboxRaid(25);
    Check(sb.Day.Phase == DayPhase.Dusk, "raid by day skips to late dusk");
    for (int t = 0; t < 5 * Simulation.TickRate && sb.Day.Phase != DayPhase.Night; t++) { sb.Tick(); sb.PendingShots.Clear(); }
    Check(sb.Day.Phase == DayPhase.Night && sb.NextRaidSize == 25 && sb.Aliens.Count + sb.RaidLeftToSpawn == 25, $"tonight's raid is the sandbox size ({sb.Aliens.Count} out, {sb.RaidLeftToSpawn} to come)");
    int out0 = sb.Aliens.Count + sb.RaidLeftToSpawn;
    sb.SandboxRaid(10);
    Check(sb.Aliens.Count + sb.RaidLeftToSpawn == out0 + 10, "raid at night adds aliens on top");
    int dayNum = sb.Day.Day;
    sb.SandboxSkipToDawn();
    for (int t = 0; t < 5 * Simulation.TickRate && sb.Day.Phase == DayPhase.Night; t++) { sb.Tick(); sb.PendingShots.Clear(); }
    Check(sb.Day.Phase == DayPhase.Dawn && sb.Day.Day == dayNum + 1 && !sb.ShieldOpen, "end the night jumps to dawn and seals the shield");
    sb.SandboxSkipToNight();
    for (int t = 0; t < 5 * Simulation.TickRate && sb.Day.Phase != DayPhase.Night; t++) { sb.Tick(); sb.PendingShots.Clear(); }
    Check(sb.Day.Phase == DayPhase.Night && sb.Day.Day == dayNum + 1, "skip to night reaches nightfall the same day");

    sb.FreeBuild = true;
    using var sbStream = new System.IO.MemoryStream();
    using (var w = new System.IO.BinaryWriter(sbStream, System.Text.Encoding.UTF8, true)) sb.WriteState(w);
    sbStream.Position = 0;
    var sbLoaded = Simulation.ReadState(new System.IO.BinaryReader(sbStream));
    Check(!sbLoaded.FreeBuild && sbLoaded.ResearchedCount == sb.ResearchedCount, "saves keep unlocked research but not the free build switch");
}

// ---- Save games: a loaded game carries on exactly like the original.
{
    byte[] Bytes(Simulation s)
    {
        using var ms = new System.IO.MemoryStream();
        using (var w = new System.IO.BinaryWriter(ms, System.Text.Encoding.UTF8, true)) s.WriteState(w);
        return ms.ToArray();
    }
    Simulation FromBytes(byte[] b)
    {
        using var ms = new System.IO.MemoryStream(b);
        using var r = new System.IO.BinaryReader(ms);
        return Simulation.ReadState(r);
    }
    void RoundTrip(Simulation a, string label, int ticks)
    {
        var saved = Bytes(a);
        var b = FromBytes(saved);
        Check(saved.AsSpan().SequenceEqual(Bytes(b)), $"save/load {label}: loaded game saves back byte for byte ({saved.Length / 1024} KB raw)");
        for (int t = 0; t < ticks; t++) { a.Tick(); a.PendingShots.Clear(); b.Tick(); b.PendingShots.Clear(); }
        var ea = Bytes(a); var eb = Bytes(b);
        int diff = -1;
        for (int i = 0; i < Math.Min(ea.Length, eb.Length); i++) if (ea[i] != eb[i]) { diff = i; break; }
        Check(ea.Length == eb.Length && diff < 0, $"save/load {label}: {ticks / Simulation.TickRate} s later both games are identical" + (diff >= 0 ? $" (first difference at byte {diff})" : ""));
        Check(a.Population == b.Population && a.Buildings.Count == b.Buildings.Count && a.Day.Day == b.Day.Day, $"save/load {label}: same colonists, buildings and day");
    }

    RoundTrip(sim, "scripted base", 60 * Simulation.TickRate);
    RoundTrip(stress, "night raid (200 colonists)", 20 * Simulation.TickRate);

    // Research and Earth state survive a save.
    var rs = Colony(new MapSettings { Seed = "suits", StartingCrew = 16 });
    rs.GrantTech(Techs.Husbandry);
    rs.SetResearch(Techs.Smelting2);
    rs.DebugSetReputation(33);
    rs.Offers.Add(rs.MakeOffer(1));
    rs.SetForbidden(Res.Meat, true);
    rs.PaintPriority((int)rs.Map.CenterX - 3, (int)rs.Map.CenterY + 6, (int)rs.Map.CenterX + 3, (int)rs.Map.CenterY + 8, 9);
    for (int t = 0; t < 30 * Simulation.TickRate; t++) rs.Tick();
    var rl = FromBytes(Bytes(rs));
    Check(rl.IsResearched(Techs.Husbandry) && rl.CurrentResearch == Techs.Smelting2, "save/load keeps research done and in progress");
    Check(Math.Abs(rl.Reputation - rs.Reputation) < 1e-4 && rl.CurrentQuota?.Number == rs.CurrentQuota?.Number && rl.Offers.Count == rs.Offers.Count, "save/load keeps Earth reputation, quota and offers");
    Check(rl.IsForbidden(Res.Meat) && rl.Priority.AsSpan().SequenceEqual(rs.Priority), "save/load keeps colony rules and painted priorities");
    Check(rl.Map.Amount.AsSpan().SequenceEqual(rs.Map.Amount) && rl.Settings.ToExchangeString() == rs.Settings.ToExchangeString(), "save/load keeps the map and its settings");
    RoundTrip(rs, "research + Earth", 30 * Simulation.TickRate);
    RoundTrip(mechSim, "mechs", 30 * Simulation.TickRate);
    RoundTrip(beltSim, "conveyors", 30 * Simulation.TickRate);
    // Needs state mid-night: sleep counters, drinks, a drafted soldier, morale reasons from the first morning.
    var needSim = Colony(new MapSettings { Seed = "suits", StartingCrew = 5, HiveDensity = 0f });
    while (needSim.Day.Phase != DayPhase.Dusk) needSim.Tick();
    needSim.SetDrafted(new[] { needSim.Colonists[0] }, true);
    int needDay = needSim.Day.Day;
    while (needSim.Day.Day == needDay || needSim.Day.Phase != DayPhase.Day) needSim.Tick();
    RoundTrip(needSim, "colonist needs", 30 * Simulation.TickRate);
    var nl = FromBytes(Bytes(needSim));
    Check(nl.Colonists.Zip(needSim.Colonists).All(p => p.First.MoraleScore == p.Second.MoraleScore && p.First.Exhausted == p.Second.Exhausted && p.First.MoraleReasons.SequenceEqual(p.Second.MoraleReasons) && p.First.DrinksToday == p.Second.DrinksToday),
        "save/load keeps morale, its reasons, exhaustion and today's drinks");
    var bl = FromBytes(Bytes(beltSim));
    Check(bl.OnBelts.Total() == beltSim.OnBelts.Total() && bl.Buildings.Where(b => b != null && b.Def.Rotates).Select(b => b.Dir).SequenceEqual(beltSim.Buildings.Where(b => b != null && b.Def.Rotates).Select(b => b.Dir)),
        "save/load keeps belt directions and the items on them");
    var ml = FromBytes(Bytes(mechSim));
    Check(ml.Mechs.Count == mechSim.Mechs.Count && ml.Mechs.Zip(mechSim.Mechs).All(p => p.First.Kind == p.Second.Kind && p.First.Bay == p.Second.Bay && p.First.Weapon == p.Second.Weapon && p.First.Docked == p.Second.Docked),
        $"save/load keeps the mechs ({ml.Mechs.Count})");

    // Save slots on disk: list, newest first, continue, delete, damaged files, autosave rotation.
    string dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "biosave-check-" + Environment.ProcessId);
    if (System.IO.Directory.Exists(dir)) System.IO.Directory.Delete(dir, true);
    var slots = new SaveGames(dir);
    Check(slots.List().Count == 0 && slots.Latest() == null, "no saves yet: nothing to continue");
    var first = slots.Save(rs, "Before the raid");
    System.Threading.Thread.Sleep(20);
    var second = slots.Save(sim, "Big base: day 3?", 100, 120, 1.5f);
    var listed = slots.List();
    Check(listed.Count == 2 && listed[0].Name == "Big base: day 3?" && slots.Latest().Path == second.Path, "save list is newest first and Continue picks the newest");
    Check(System.IO.Path.GetFileName(second.Path) == "Big base_ day 3_.biosave", "save names become safe file names");
    var (loaded, info) = slots.Load(second.Path);
    Check(info.Day == sim.Day.Day && info.Population == sim.Population && Math.Abs(info.CameraX - 100) < 1e-3 && Math.Abs(info.Zoom - 1.5f) < 1e-3, "save header has day, colonists and camera");
    Check(Bytes(loaded).AsSpan().SequenceEqual(Bytes(sim)), "a save loaded from disk matches the game");
    Console.WriteLine($"  save file size: {new System.IO.FileInfo(second.Path).Length / 1024} KB (gzipped)");
    System.IO.File.WriteAllBytes(System.IO.Path.Combine(dir, "Broken" + SaveGames.Extension), new byte[] { 1, 2, 3 });
    var withBroken = slots.List();
    Check(withBroken.Count == 3 && withBroken.Exists(s => s.Error != null) && slots.Latest()?.Path == second.Path, "a damaged save is listed with an error and skipped by Continue");
    bool threw = false;
    try { slots.Load(System.IO.Path.Combine(dir, "Broken" + SaveGames.Extension)); } catch (Exception) { threw = true; }
    Check(threw, "loading a damaged save fails cleanly");
    slots.Delete(first.Path);
    Check(!System.IO.File.Exists(first.Path) && slots.List().Count == 2, "deleting a save removes it");
    for (int i = 0; i < 5; i++) { slots.Autosave(rs); System.Threading.Thread.Sleep(20); }
    Check(slots.List().FindAll(s => s.Autosave).Count == SaveGames.AutosaveSlots, "autosaves rotate through 3 slots");
    System.IO.Directory.Delete(dir, true);
}

// ---- Needs rework: one meal a day, two drinks, sleep, morning morale, fishing and farm rates.
{
    // No hives = no raids, so only hunger, thirst and sleep matter here.
    MapSettings Calm(int crew) => new MapSettings { Seed = "suits", StartingCrew = crew, HiveDensity = 0f };

    // Fed and watered colony: everyone eats once and drinks twice a day, morale comes with reasons.
    var nd = Colony(Calm(6));
    nd.Lander.Store.Add(Res.Water, 200);
    nd.Tick();
    int crew = nd.Population;
    double food0 = ResInfo.TotalEdible(nd.Lander.Store), water0 = nd.Lander.Store[Res.Water];
    Check(Math.Abs(nd.DaysOfFood - food0 / crew) < 0.01 && Math.Abs(nd.DaysOfWater - water0 / (2.0 * crew)) < 0.01, $"top bar days: food {nd.DaysOfFood:0.0} d, water {nd.DaysOfWater:0.0} d");
    int startDay = nd.Day.Day, meals = 0, drinks = 0;
    var ateBefore = nd.Colonists.Select(c => c.AteToday).ToArray();
    var drankBefore = nd.Colonists.Select(c => c.DrinksToday).ToArray();
    // From landing to just before the third dawn: the first evening, then one whole day.
    while (!(nd.Day.Day == startDay + 1 && nd.Day.TimeOfDay > 0.995f))
    {
        int dayBefore = nd.Day.Day;
        nd.Tick();
        bool newDay = nd.Day.Day != dayBefore; // counts reset at dawn; breakfast can land in that same tick
        for (int i = 0; i < crew; i++)
        {
            var c = nd.Colonists[i];
            if (c.AteToday && (newDay || !ateBefore[i])) meals++;
            drinks += newDay ? c.DrinksToday : c.DrinksToday - drankBefore[i];
            ateBefore[i] = c.AteToday; drankBefore[i] = c.DrinksToday;
        }
    }
    Console.WriteLine($"  needs: {crew} colonists, first evening + 1 day: {meals} meals, {drinks} drinks; morale {string.Join(",", nd.Colonists.Select(c => c.MoraleScore))}");
    Console.WriteLine($"  reasons for {nd.Colonists[0].Name}: {string.Join("; ", nd.Colonists[0].MoraleReasons.Select(m => $"{m.Value:+0;-0;0} {m.Text}"))}");
    Check(meals == crew, "each colonist eats one meal a day");
    Check(drinks == crew * 3, "each colonist drinks twice a day (plus the first evening)");
    while (nd.Day.Day == startDay + 1) nd.Tick(); // to the morning: morale from the full day
    Check(nd.Colonists.All(c => c.MoraleReasons.Any(m => m.Text.StartsWith("Plain meal"))), "morale is worked out each morning with reasons");
    Check(nd.Colonists.All(c => c.DaysHungry == 0 && c.MissedDrinks == 0 && !c.Exhausted), "fed, watered, slept colonists have no penalties");

    // Nothing to eat: Hungry after a day, Starving after two, dead around day 4.
    var h = Colony(Calm(4));
    h.Lander.Store.Add(Res.Water, 400);
    foreach (var r in ResInfo.Edible) h.SetForbidden(r, true);
    int d0 = h.Day.Day, hungryOn = -1, starvingOn = -1, diedOn = -1;
    while (h.Day.Day < d0 + 7 && diedOn < 0)
    {
        h.Tick();
        if (hungryOn < 0 && h.Colonists.Any(Simulation.IsHungry)) hungryOn = h.Day.Day;
        if (starvingOn < 0 && h.Colonists.Any(Simulation.IsStarving)) starvingOn = h.Day.Day;
        if (h.Population < 4 || h.Colonists.Any(c => !c.Alive)) diedOn = h.Day.Day;
    }
    // Landing day counts as fed (they ate before landing), so day 2 is the first day without a meal.
    Console.WriteLine($"  no food from day 2: Hungry on day {hungryOn}, Starving on day {starvingOn}, first death on day {diedOn}");
    Check(hungryOn == d0 + 2 && starvingOn == d0 + 3, "no food: Hungry after one missed day, Starving after two");
    Check(diedOn - (d0 + 1) >= 3 && diedOn - (d0 + 1) <= 5 && h.Events.Any(e => e.Text.EndsWith("starved.")), "no food: death around day 4 without a meal");

    // Nothing to drink: dead around day 2.
    var th = Colony(Calm(4));
    th.SetForbidden(Res.Water, true);
    d0 = th.Day.Day; diedOn = -1;
    float firstMiss = -1, death = -1;
    while (th.Day.Day < d0 + 5 && death < 0)
    {
        th.Tick();
        if (firstMiss < 0 && th.Colonists.Any(c => c.MissedDrinks > 0)) firstMiss = th.Time;
        if (th.Population < 4) death = th.Time;
    }
    float daysDry = (death - firstMiss) / th.Day.DayLengthSeconds;
    Console.WriteLine($"  no water: first death {daysDry:0.0} days after the first missed drink");
    Check(daysDry > 1.5f && daysDry < 2.6f, "no water: death around day 2");
    Check(th.Events.Any(e => e.Text.Contains("died of thirst")), "they die of thirst");

    // Sleep: drafted all night means Exhausted next day (75% speed and a morale hit).
    var sl = Colony(Calm(4));
    sl.Lander.Store.Add(Res.Water, 100);
    var guard = sl.Colonists[0];
    while (sl.Day.Phase != DayPhase.Dusk) sl.Tick();
    sl.SetDrafted(new[] { guard }, true);
    d0 = sl.Day.Day;
    while (sl.Day.Day == d0) sl.Tick();
    Check(guard.Exhausted && Math.Abs(Simulation.ColonistWorkFactor(guard) - Simulation.ExhaustedSpeed * Simulation.MoraleFactor(guard)) < 1e-4, "a soldier up all night is Exhausted the next day (75% speed)");
    Check(guard.MoraleReasons.Any(m => m.Value == Simulation.MoraleValues.Exhausted), "exhaustion costs morale");
    Check(sl.Colonists.Skip(1).All(c => !c.Exhausted && c.MoraleReasons.Any(m => m.Text.StartsWith("Slept on the ground"))), "a whole night on the ground is enough sleep (no beds yet)");
    var sulky = sl.Colonists[1];
    sulky.MoraleScore = 20;
    sl.SetDrafted(new[] { sulky }, true);
    Check(!sulky.Drafted && sl.Events.Any(e => e.Text.Contains("refused to be drafted")), "below 30 morale refuses drafting");
    Check(Math.Abs(Simulation.MoraleFactor(new Colonist { MoraleScore = 100 }) - 1.15f) < 1e-4 && Math.Abs(Simulation.MoraleFactor(new Colonist { MoraleScore = 50 }) - 1f) < 1e-4, "morale 100 works 15% faster, 30-70 normal");

    // Fishing: one fish per in-game hour per worker. Farms: 1 food per tile per day, harvested weekly.
    Check(Math.Abs(sl.FishSeconds - 30f) < 1e-3, "a fish takes one in-game hour (30 s)");
    Check(Crops.GrowDays == 7 && Crops.Batch(Crop.Grain, 10) == 70, "farms: 7 per tile per weekly harvest");
    Check(Simulation.ColonistBuildSlowdown == 3f && Simulation.MechBuildPower == 3f, "colonists build 3x slower than before; worker mechs keep their speed");
    Check(Math.Abs(Crops.UpkeepPerCrop(10) - 70f) < 1e-3, "farm upkeep: 1 bio-resin per food grown (70 for a 10-tile crop)");
}

Console.WriteLine(failures == 0 ? "ALL CHECKS PASSED" : $"{failures} CHECK(S) FAILED");
return failures == 0 ? 0 : 1;
