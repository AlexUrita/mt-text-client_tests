using System;
using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.CompilerServices;
using FluentAssertions;
using MTShared;
using MTShared.Types;
using MTTextClient.Commands;
using MTTextClient.Core;
using MTTextClient.Tests.Infrastructure;
using Xunit;

namespace MTTextClient.Tests.Unit;

/// <summary>
/// `monitor &lt;sub&gt; @profile` must answer for THAT profile. Live 2026-12-16 (fork b3f73db):
/// with okx-server active, `mt_monitor_status profile=binance-server` answered
/// "[okx-server] …", and an unknown profile was not even rejected.
/// </summary>
[Trait("Category", TraitCategories.Unit)]
public sealed class MonitorCommandRoutingUnitTests : IDisposable
{
    private const BindingFlags PRIVATE = BindingFlags.Instance | BindingFlags.NonPublic;

    private readonly ConnectionManager _manager = new ConnectionManager();
    private readonly MonitorCommand _command;

    public MonitorCommandRoutingUnitTests()
    {
        ConcurrentDictionary<string, CoreConnection> connections = (ConcurrentDictionary<string, CoreConnection>)
            typeof(ConnectionManager).GetField("_connections", PRIVATE)!.GetValue(_manager)!;
        connections["okx-server"] = FakeConnection("okx-server", ExchangeType.OKX, connected: true);
        connections["binance-server"] = FakeConnection("binance-server", ExchangeType.BINANCE, connected: true);
        connections["bybit-server"] = FakeConnection("bybit-server", ExchangeType.BYBIT, connected: false);
        _manager.ActiveConnectionName = "okx-server";
        _command = new MonitorCommand(_manager);
    }

    public void Dispose()
    {
        _manager.Dispose();
    }

    /// <summary>A connection that reports connected without opening a socket: the
    /// monitor status path never calls the UDP client.</summary>
    private static CoreConnection FakeConnection(string name, ExchangeType exchange, bool connected)
    {
        CoreConnection conn = new CoreConnection(new ServerProfile
        {
            Name = name,
            Address = "127.0.0.1",
            Port = 1,
            ClientToken = "routing-test-token",
            Exchange = exchange,
        });
        if (connected)
        {
            object client = RuntimeHelpers.GetUninitializedObject(typeof(UDPClient));
            typeof(CoreConnection).GetField("_udpClient", PRIVATE)!.SetValue(conn, client);
            typeof(CoreConnection).GetField("_isConnected", PRIVATE)!.SetValue(conn, true);
        }
        return conn;
    }

    [Fact]
    public void An_explicit_profile_is_answered_by_that_profile_not_the_active_one()
    {
        CommandResult result = _command.Execute(new[] { "status", "@binance-server" });

        result.Success.Should().BeTrue();
        result.Message.Should().StartWith("[binance-server] Monitor:");
    }

    [Fact]
    public void The_profile_token_may_come_first()
    {
        CommandResult result = _command.Execute(new[] { "@binance-server", "status" });

        result.Message.Should().StartWith("[binance-server] Monitor:");
    }

    [Fact]
    public void No_profile_falls_back_to_the_active_connection()
    {
        CommandResult result = _command.Execute(new[] { "status" });

        result.Message.Should().StartWith("[okx-server] Monitor:");
    }

    [Fact]
    public void An_unknown_profile_is_rejected()
    {
        CommandResult result = _command.Execute(new[] { "status", "@no-such-profile" });

        result.Success.Should().BeFalse();
        result.Message.Should().Contain("No connection 'no-such-profile'");
    }

    [Fact]
    public void A_known_but_disconnected_profile_is_reported_as_such()
    {
        CommandResult result = _command.Execute(new[] { "health", "@bybit-server" });

        result.Success.Should().BeFalse();
        result.Message.Should().Be("[bybit-server] Not connected.");
    }

    [Fact]
    public void Performance_count_is_still_read_after_the_profile_token_is_removed()
    {
        CommandResult result = _command.Execute(new[] { "performance", "5", "@binance-server" });

        result.Message.Should().NotContain("okx-server");
    }
}
