namespace Jondo.Unity.World.Fights
{
    /// <summary>A line of damage added to a spell: its element, as the catalogue numbers them, and its die.</summary>
    public sealed record AddedDamageLine(int Element, int Min, int Max);
}
