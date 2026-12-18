using System.Reflection;
using FluentAssertions;
using MTShared.Types;
using MTTextClient.Commands;
using MTTextClient.MCP;
using MTTextClient.Tests.Infrastructure;
using Newtonsoft.Json.Linq;
using Xunit;

namespace MTTextClient.Tests.Unit;

/// <summary>
/// Coverage v26 security review (2026-12-18), S4: mt_orders_set_leverage_buysell
/// interpolates asset / buy / sell / market space-separated, so a space in the asset
/// shifted the later arguments; 0 / negative leverage reached the core; a misspelt
/// market silently became (MarketType)0 (the Enum.TryParse result was ignored).
/// </summary>
[Trait("Category", TraitCategories.Unit)]
public sealed class LeverageBuySellArgsUnitTests
{
    private static readonly MethodInfo VALIDATE =
        typeof(McpServer).GetMethod("ValidateArguments", BindingFlags.Static | BindingFlags.NonPublic)!;

    private static string? Validate(JObject args)
        => (string?)VALIDATE.Invoke(null, new object[] { "mt_orders_set_leverage_buysell", args });

    [Theory]
    [InlineData("asset", "BTCUSDT 50")]
    [InlineData("buy_leverage", "10 20")]
    [InlineData("sell_leverage", "5 SPOT")]
    [InlineData("market", "FUTURES bybit-server")]
    public void Whitespace_in_a_positional_argument_is_refused(string field, string bad)
    {
        var args = new JObject
        {
            ["asset"] = "BTCUSDT", ["buy_leverage"] = "10", ["sell_leverage"] = "5",
            ["market"] = "FUTURES", ["confirm"] = true, ["profile"] = "bybit-server",
        };
        args[field] = bad;

        Validate(args).Should().Contain($"'{field}' contains whitespace");
    }

    [Fact]
    public void Well_formed_arguments_pass_the_gateway()
    {
        var args = new JObject
        {
            ["asset"] = "BTCUSDT", ["buy_leverage"] = "10", ["sell_leverage"] = "5",
            ["market"] = "FUTURES", ["confirm"] = true, ["profile"] = "bybit-server",
        };

        Validate(args).Should().BeNull();
    }

    [Fact]
    public void Valid_arguments_parse()
    {
        OrdersCommand.TryParseBuySellArgs(new[] { "btcusdt", "10", "5", "futures" },
            out string asset, out short buy, out short sell, out MarketType market, out string? error).Should().BeTrue();

        asset.Should().Be("BTCUSDT");
        buy.Should().Be(10);
        sell.Should().Be(5);
        market.Should().Be(MarketType.FUTURES);
        error.Should().BeNull();
    }

    [Fact]
    public void Market_defaults_to_futures()
    {
        OrdersCommand.TryParseBuySellArgs(new[] { "BTCUSDT", "10", "5" },
            out _, out _, out _, out MarketType market, out _).Should().BeTrue();

        market.Should().Be(MarketType.FUTURES);
    }

    [Theory]
    [InlineData("FUTRUES")]
    [InlineData("7")]
    [InlineData("99")]
    public void Unknown_market_is_refused(string market)
    {
        OrdersCommand.TryParseBuySellArgs(new[] { "BTCUSDT", "10", "5", market },
            out _, out _, out _, out _, out string? error).Should().BeFalse();

        error.Should().Contain("Unknown market");
    }

    [Theory]
    [InlineData("0", "5")]
    [InlineData("10", "-3")]
    public void Leverage_below_one_is_refused(string buy, string sell)
    {
        OrdersCommand.TryParseBuySellArgs(new[] { "BTCUSDT", buy, sell },
            out _, out _, out _, out _, out string? error).Should().BeFalse();

        error.Should().Contain("at least 1");
    }

    [Fact]
    public void Shifted_arguments_are_refused()
    {
        // what asset "BTCUSDT 50" used to produce on the REPL line
        OrdersCommand.TryParseBuySellArgs(new[] { "BTCUSDT", "50", "10", "5", "FUTURES" },
            out _, out _, out _, out _, out string? error).Should().BeFalse();

        error.Should().Contain("one word");
    }
}
