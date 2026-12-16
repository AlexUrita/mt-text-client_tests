using System;
using System.Collections.Concurrent;
using System.Linq;
using System.Reflection;
using FluentAssertions;
using MTShared.Types;
using MTTextClient.Commands;
using MTTextClient.Core;
using MTTextClient.Tests.Infrastructure;
using Newtonsoft.Json.Linq;
using Xunit;

namespace MTTextClient.Tests.Unit;

/// <summary>
/// `core dashboard` rows: the active connection was marked by appending " *" to the
/// Server value, which leaked into the JSON (`"okx-server *"`) and broke
/// `data[Server=okx-server]` lookups. Server is now the plain name plus an Active flag.
/// </summary>
[Trait("Category", TraitCategories.Unit)]
public sealed class CoreDashboardRowUnitTests : IDisposable
{
    private const BindingFlags PRIVATE = BindingFlags.Instance | BindingFlags.NonPublic;

    private readonly ConnectionManager _manager = new ConnectionManager();

    public CoreDashboardRowUnitTests()
    {
        ConcurrentDictionary<string, CoreConnection> connections = (ConcurrentDictionary<string, CoreConnection>)
            typeof(ConnectionManager).GetField("_connections", PRIVATE)!.GetValue(_manager)!;
        connections["okx-server"] = Connection("okx-server", ExchangeType.OKX);
        connections["bybit-server"] = Connection("bybit-server", ExchangeType.BYBIT);
        _manager.ActiveConnectionName = "okx-server";
    }

    public void Dispose()
    {
        _manager.Dispose();
    }

    private static CoreConnection Connection(string name, ExchangeType exchange)
    {
        return new CoreConnection(new ServerProfile
        {
            Name = name,
            Address = "127.0.0.1",
            Port = 1,
            ClientToken = "dashboard-test-token",
            Exchange = exchange,
        });
    }

    private JArray Rows()
    {
        CommandResult result = new CoreStatusCommand(_manager).Execute(new[] { "dashboard" });
        result.Success.Should().BeTrue();
        return JArray.FromObject(result.Data!);
    }

    [Fact]
    public void Server_is_the_plain_profile_name()
    {
        JArray rows = Rows();

        rows.Select(r => (string?)r["Server"]).Should().BeEquivalentTo(new[] { "okx-server", "bybit-server" });
        rows.Select(r => (string?)r["Server"]).Should().NotContain(s => s != null && s.Contains('*'));
    }

    [Fact]
    public void Only_the_active_connection_is_flagged_active()
    {
        JArray rows = Rows();

        rows.Single(r => (string?)r["Server"] == "okx-server")["Active"]!.Value<bool>().Should().BeTrue();
        rows.Single(r => (string?)r["Server"] == "bybit-server")["Active"]!.Value<bool>().Should().BeFalse();
    }
}
