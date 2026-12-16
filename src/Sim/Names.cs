namespace Biosphere.Sim;

/// <summary>Placeholder name and one-line backstory pools for colonists.</summary>
public static class Names
{
    private static readonly string[] First =
    {
        "Ada", "Bo", "Cal", "Dee", "Eli", "Fay", "Gus", "Hal", "Ines", "Jo", "Kit", "Lou", "Mae", "Ned", "Oona",
        "Pat", "Quin", "Rey", "Sal", "Tam", "Uma", "Vic", "Wes", "Xan", "Yara", "Zed", "Abe", "Bea", "Cy", "Dot",
        "Ezra", "Flo", "Gil", "Hana", "Ike", "June", "Kai", "Lena", "Mo", "Nia", "Otis", "Pia", "Rosa", "Sam",
    };

    private static readonly string[] Last =
    {
        "Archer", "Banks", "Carver", "Doyle", "Ellis", "Ford", "Grady", "Hale", "Irons", "Jensen", "Kowal",
        "Lund", "Mercer", "Nash", "Ortega", "Price", "Quarry", "Reyes", "Stone", "Tully", "Underwood", "Vance",
        "Walsh", "Yates", "Zielinski", "Okafor", "Novak", "Brandt", "Castillo", "Moreau", "Haddad", "Kim",
    };

    private static readonly string[] Backstories =
    {
        "Ex-miner from the Pittsburgh stacks. Still coughs in the mornings.",
        "Farmer's kid. Signed the contract to pay off the family plot.",
        "Washed-out cargo pilot. Says the sky here looks wrong.",
        "Welder. Talks to machines more kindly than to people.",
        "Former line cook. Keeps a jar of real Earth salt hidden.",
        "Ran a repair shop until the Charter bought the street.",
        "Volunteered to get out of a prison sentence. Won't say what for.",
        "Third-generation contractor. Never seen a sunrise without a dome.",
        "Nurse. Patched up half the crew on the trip out.",
        "Quiet surveyor. Draws maps of places nobody asked about.",
        "Ex-soldier who swore never to pick up a rifle again.",
        "Union rep back home. Keeps a list of every broken promise.",
        "Grew up on a hydro-farm barge. Good with pumps.",
        "Signed on with a sibling who didn't make the landing.",
        "Electrician. Hums while stringing power lines.",
        "Teenage runaway with forged papers and quick hands.",
    };

    public static string RandomName(Rng rng) => $"{rng.Pick(First)} {rng.Pick(Last)}";
    public static string RandomBackstory(Rng rng) => rng.Pick(Backstories);
}
