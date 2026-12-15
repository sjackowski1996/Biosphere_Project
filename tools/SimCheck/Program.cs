using System;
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
Check(MapGenerator.CountDepositsInDome(m1).Count == 5, "all five deposit kinds inside the dome");

var parsed = MapSettings.TryParseExchangeString(settings.ToExchangeString(), out var round);
Check(parsed && round.ToExchangeString() == settings.ToExchangeString(), "exchange string round-trips");

foreach (int size in new[] { 128, 512 })
{
    sw.Restart();
    var big = MapGenerator.Generate(new MapSettings { Seed = "x", MapSize = size });
    Console.WriteLine($"  {size}x{size} generated in {sw.ElapsedMilliseconds} ms");
}

// ---- Run the simulation with a small scripted base.
var sim = new Simulation(new MapSettings { Seed = "suits", DayLengthMinutes = 4 });
bool PlaceNear(BType t, float r0 = 4)
{
    var def = BuildingDefs.Get(t);
    for (float r = r0; r < 40; r += 1)
    for (float a = 0; a < MathF.Tau; a += 0.15f)
    {
        int x = (int)(sim.Map.CenterX + MathF.Cos(a) * r), y = (int)(sim.Map.CenterY + MathF.Sin(a) * r);
        if (sim.CanPlace(t, x, y, out _)) { sim.Place(t, x, y); return true; }
    }
    return false;
}
Check(PlaceNear(BType.Farm, 6), "place farm");
Check(PlaceNear(BType.Well, 6), "place well");
Check(PlaceNear(BType.Habitat, 6), "place habitat");
Check(PlaceNear(BType.Mine, 5), "place mine on ore");
Check(PlaceNear(BType.GunTurret, 3), "place turret");
Check(PlaceNear(BType.BiomassBurner, 3), "place burner");
Check(PlaceNear(BType.Smelter, 3), "place smelter");

sw.Restart();
int ticks = Simulation.TickRate * 60 * 4 * 3; // three 4-minute days
int maxAliens = 0;
for (int t = 0; t < ticks && !sim.IsGameOver; t++)
{
    sim.Tick();
    maxAliens = Math.Max(maxAliens, sim.Aliens.Count);
    if (sim.PendingShots.Count > 1000) sim.PendingShots.Clear();
}
double ms = sw.Elapsed.TotalMilliseconds;
Console.WriteLine($"Simulated {ticks} ticks in {ms:0} ms ({ms / ticks:0.000} ms/tick). Day {sim.Day.Day}, pop {sim.Population}, max aliens {maxAliens}, killed {sim.AliensKilled}, pollution {sim.Pollution:0.0}");
Console.WriteLine($"Food {sim.Inv.Whole(Res.Food)}, water {sim.Inv.Whole(Res.Water)}, refined iron {sim.Inv.Whole(Res.RefIron)}");
int built = sim.Buildings.Count(b => b != null && !b.UnderConstruction);
Console.WriteLine($"Buildings finished: {built}/{sim.Buildings.Count(b => b != null)}");
foreach (var e in sim.Events.TakeLast(12)) Console.WriteLine($"  [{e.Level}] {e.Text}");
Check(built >= 6, "colonists finished construction");
Check(maxAliens > 0, "a raid spawned");

// ---- Stress test: 200 colonists, 600 aliens.
var stress = new Simulation(new MapSettings { Seed = "stress", StartingCrew = 200, Difficulty = Difficulty.Deathworld });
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

Console.WriteLine(failures == 0 ? "ALL CHECKS PASSED" : $"{failures} CHECK(S) FAILED");
return failures == 0 ? 0 : 1;
