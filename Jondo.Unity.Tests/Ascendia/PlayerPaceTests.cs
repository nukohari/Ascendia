using JondoFix;
using Xunit;

namespace Jondo.Unity.Tests.Ascendia;

public class PlayerPaceTests
{
    /// <summary>The client moves an actor at (1 + adjust / 10) times the usual pace.</summary>
    [Theory]
    [InlineData(0f, 1.5f)] // What the server says of every player: once the usual pace.
    [InlineData(10f, 3f)] // Were it to say twice.
    public void Players_go_half_as_fast_again(float adjust, float times)
        => Assert.Equal(times, 1f + PlayerPace.Faster(adjust) / 10f, 4);
}
