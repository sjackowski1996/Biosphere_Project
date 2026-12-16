namespace Biosphere.Sim;

/// <summary>Numbers that change with the starting difficulty preset.</summary>
public sealed record DifficultyRules(
    int WeakSpots,
    int GraceDays,
    float RaidBase,
    float RaidGrowthPerDay,
    float AlienHealthMult,
    bool Raids)
{
    public static DifficultyRules For(Difficulty d) => d switch
    {
        Difficulty.Peaceful => new(2, 999, 0, 0, 1f, false),
        Difficulty.Homestead => new(2, 3, 3, 1.5f, 0.8f, true),
        Difficulty.Frontier => new(4, 1, 6, 3f, 1.15f, true),
        Difficulty.Deathworld => new(5, 1, 10, 5f, 1.4f, true),
        _ => new(3, 2, 4, 2.2f, 1f, true),
    };
}
