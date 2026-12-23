using System.Net;
using Jondo.Unity.Server.Network;
using Xunit;

namespace Jondo.Unity.Server.Tests;

public class ServerBindingTests
{
    [Theory]
    [InlineData("127.0.0.1", true)]
    [InlineData("::1", true)]
    [InlineData("::ffff:127.0.0.1", true)]
    [InlineData("192.168.1.20", false)]
    [InlineData("::ffff:192.168.1.20", false)]
    [InlineData("fe80::1", false)]
    public void Only_this_computer_is_answered_unless_opened(string caller, bool local)
    {
        Assert.Equal(local, ServerBinding.Admits(IPAddress.Parse(caller), open: false));
        Assert.True(ServerBinding.Admits(IPAddress.Parse(caller), open: true));
    }

    [Fact]
    public void An_unknown_caller_is_refused() => Assert.False(ServerBinding.Admits(null, open: false));
}
