using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Jondo.Unity.Launcher;
using Jondo.Unity.Protocol.Game.Wire;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Ascendia;
using Jondo.Unity.Server.Network;
using Xunit;

namespace Jondo.Unity.Tests.Ascendia;

/// <summary>One account at a time per address, however its connections come and go.</summary>
[Collection("server rates")]
public sealed class MonoAccountTests : IDisposable
{
    private const long First = 8_900_000_401, Second = 8_900_000_402;
    private const string Home = "203.0.113.7", Elsewhere = "203.0.113.8";

    private readonly ServerSettings _before = ServerSettings.Current;
    private readonly List<GameSession> _sessions = [];

    public MonoAccountTests()
    {
        ServerSettings.UseForTests(new ServerSettings { AccountsPerAddress = 1 });
        ClientLaunchRegistry.ForgetEverything();
    }

    public void Dispose()
    {
        foreach (var session in _sessions) SessionRegistry.Unregister(session);
        ClientLaunchRegistry.ForgetEverything();
        ServerSettings.UseForTests(_before);
    }

    private GameSession Connected(string address = Home)
    {
        var session = new GameSession(new GameCodec(), _ => Task.CompletedTask);
        session.State.ClientIp = address;
        Assert.True(SessionRegistry.Register(session));
        _sessions.Add(session);
        return session;
    }

    private static bool Enter(GameSession session, long account)
        => SessionRegistry.TryBindAccount(session, SessionRegistry.Issue(account, 290, "en"));

    [Fact]
    public void A_second_account_of_the_address_is_refused_until_the_first_leaves()
    {
        var first = Connected();
        Assert.True(Enter(first, First));
        var second = Connected();
        Assert.False(Enter(second, Second));
        Assert.False(second.IsAuthenticated);

        SessionRegistry.Unregister(first);
        Assert.True(Enter(Connected(), Second));
    }

    [Fact]
    public void The_same_account_may_come_back_and_another_address_is_not_affected()
    {
        Assert.True(Enter(Connected(), First));
        Assert.True(Enter(Connected(), First));
        Assert.True(Enter(Connected(Elsewhere), Second));
    }

    [Fact]
    public void Of_many_accounts_arriving_together_exactly_one_gets_in()
    {
        for (int round = 0; round < 25; round++)
        {
            var arriving = Enumerable.Range(0, 8).Select(_ => Connected()).ToList();
            int entered = 0;
            using var gate = new Barrier(arriving.Count);
            var threads = arriving.Select((session, i) => new Thread(() =>
            {
                gate.SignalAndWait();
                if (Enter(session, First + i)) Interlocked.Increment(ref entered);
            })).ToList();
            threads.ForEach(t => t.Start());
            threads.ForEach(t => t.Join());
            Assert.Equal(1, entered);
            arriving.ForEach(session => SessionRegistry.Unregister(session));
        }
    }

    [Fact]
    public void Without_the_setting_there_is_no_limit()
    {
        ServerSettings.UseForTests(new ServerSettings());
        Assert.True(Enter(Connected(), First));
        Assert.True(Enter(Connected(), Second));
    }

    [Fact]
    public void The_launcher_is_told_why_while_the_other_client_opens_and_not_once_it_is_gone()
    {
        ClientLaunchRegistry.Register(First, "", Hash(), "en", Home);
        var refusal = Assert.Throws<InvalidOperationException>(() => ClientLaunchRegistry.Register(Second, "", Hash(), "en", Home));
        Assert.Equal(Contract.ReasonOtherAccountAtAddress, refusal.Message);

        ClientLaunchRegistry.Register(Second, "", Hash(), "en", Elsewhere);
        ClientLaunchRegistry.ForgetEverything();
        ClientLaunchRegistry.Register(Second, "", Hash(), "en", Home);

        static string Hash() => Guid.NewGuid().ToString("N");
    }

    /// <summary>The server refuses to start when these fail, so they have to hold with the limit on.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(20)]
    public void The_server_s_own_startup_checks_hold_under_any_limit(int limit)
    {
        ServerSettings.UseForTests(new ServerSettings { AccountsPerAddress = limit });
        ClientLaunchRegistry.AssertTwoClientsAreIsolated();
        ClientLaunchRegistry.AssertEightClientLimit();
    }

    [Theory]
    [InlineData("192.0.2.5", "::ffff:192.0.2.5", true)]
    [InlineData("127.0.0.1", "::1", true)]
    [InlineData("2001:db8:1:2:aaaa::1", "2001:db8:1:2:bbbb::9", true)]
    [InlineData("2001:db8:1:2::1", "2001:db8:1:3::1", false)]
    [InlineData("192.0.2.5", "192.0.2.6", false)]
    [InlineData("127.0.0.1", "127.0.0.2", false)]
    public void One_home_has_one_address_however_it_is_written(string one, string other, bool same)
        => Assert.Equal(same, MonoAccount.Normalize(one) == MonoAccount.Normalize(other));
}
