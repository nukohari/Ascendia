using System.Collections.Generic;

namespace Jondo.Unity.World.Fights
{
    /// <summary>An Ascended Monster in a fight: what it is, and what its modifiers have done so far.</summary>
    /// <param name="Rarity">The id of its rarity.</param>
    /// <param name="Life">What the rarity multiplies its life by, on top of the difficulty.</param>
    /// <param name="Damage">What the rarity multiplies its blows by, on top of the difficulty.</param>
    /// <param name="Modifiers">The ids of its modifiers.</param>
    public sealed record AscendedState(string Rarity, double Life, double Damage, IReadOnlyList<string> Modifiers)
    {
        /// <summary>How many of its turns have started.</summary>
        public int Turns { get; set; }

        /// <summary>What the damage it dealt has healed it since its last turn started.</summary>
        public int Healed { get; set; }

        /// <summary>It has exploded. Once is all: an explosion never sets off the one it came from.</summary>
        public bool Exploded { get; set; }
    }
}
