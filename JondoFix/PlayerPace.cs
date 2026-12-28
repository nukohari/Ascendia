namespace JondoFix
{
    /// <summary>How fast players, and what follows them, walk, run and ride on the maps. Fights, monsters and NPCs keep the client's pace.</summary>
    /// <remarks>
    /// The server can only say a whole number of times the usual pace (the speed multiplier of an actor), and only the client
    /// moves the characters: the half is added here, for every player this client draws.
    /// </remarks>
    internal static class PlayerPace
    {
        /// <summary>How many times the usual pace.</summary>
        internal const float Times = 1.5f;

        /// <summary>The client's own figure for an actor's pace: 0 is the usual one, each 10 adds it once more.</summary>
        internal static float Faster(float adjust) => ((1f + adjust / 10f) * Times - 1f) * 10f;
    }
}
