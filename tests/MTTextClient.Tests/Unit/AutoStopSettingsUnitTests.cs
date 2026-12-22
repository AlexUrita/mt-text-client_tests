using System.Collections.Generic;
using System.IO;
using FluentAssertions;
using MTShared.Network;
using MTShared.Types;
using MTTextClient.Commands;
using MTTextClient.Core;
using MTTextClient.MCP;
using MTTextClient.Tests.Infrastructure;
using Newtonsoft.Json.Linq;
using Xunit;

namespace MTTextClient.Tests.Unit;

/// <summary>Auto-stop options: every one reaches the wire record, and nothing is dropped or guessed.</summary>
[Trait("Category", TraitCategories.Unit)]
public sealed class AutoStopSettingsUnitTests
{
    /// <summary>The same way as a tool call: MCP arguments, command line, split, flags.</summary>
    private static Dictionary<string, string> Flags(string json)
    {
        string line = McpServer.MapToolToCommand("mt_autostops_add", JObject.Parse(json))!;
        Dictionary<string, string> flags = AutoStopsCommand.ParseFlags(CommandRegistry.ParseCommandLine(line).ToList());
        flags.Remove("--kind");
        return flags;
    }

    private static AutoStopSettings? Add(string kind, string json, out string? error) =>
        AutoStopSettings.New(kind).With(Flags(json), out error);

    [Fact]
    public void Every_balance_option_reaches_the_record()
    {
        AutoStopSettings? s = Add("balance", """
            {"name":"my stop = 50% @x","max_loss":"10","target_profit":"-20.5","market":"spot","asset":"TOTAL(USDT)","stop":false,
             "pause_seconds":90,"pause_keywords":"a b, c","exclude_pause_keywords":true,"panic_sell":true,
             "panic_whitelist":"BTCUSDT, ethusdt","panic_whitelist_market":"FUTURES"}
            """, out string? error);

        error.Should().BeNull();
        AutoStopOnBalanceData d = s!.ToData().Should().BeOfType<AutoStopOnBalanceData>().Subject;
        d.name.Should().Be("my stop = 50% @x");
        d.maxLossThreshold.Should().Be(new ToggleDoubleValueData(true, -10));
        d.targetProfitThreshold.Should().Be(new ToggleDoubleValueData(true, 20.5));
        d.marketType.Should().Be(MarketType.SPOT);
        d.quoteAsset.Should().Be("total(usdt)");
        d.stopEnabled.Should().BeFalse();
        d.pauseEnabled.Should().BeTrue();
        d.pauseDuration.Should().Be(90_000);
        d.pauseKeywords.Should().Be("a b,c");
        d.excludePauseKeywords.Should().BeTrue();
        d.panicSellEnabled.Should().BeTrue();
        d.panicSellWhitelistEnabled.Should().BeTrue();
        d.panicSellWhitelistMarketType.Should().Be(MarketType.FUTURES);
        d.panicSellWhitelistSymbols.Should().Be("btcusdt,ethusdt");
        d.isRunning.Should().BeFalse();
    }

    [Fact]
    public void Every_report_option_reaches_the_record()
    {
        AutoStopSettings? s = Add("reports", """
            {"max_loss":"5","markets":"FUTURES,spot","lookback":"d7","symbols":"BTC","exclude_symbols":true,"opened_by":"Manual",
             "exclude_opened_by":true,"exclude_emulated":true,"liquidation_loss":"3","liquidation_count":"2"}
            """, out string? error);

        error.Should().BeNull();
        AutoStopOnReportsData d = s!.ToData().Should().BeOfType<AutoStopOnReportsData>().Subject;
        d.marketTypes.Should().Equal(MarketType.SPOT, MarketType.FUTURES);
        d.lookbackPeriod.Should().Be(AutoStopsTimeFrame.D7);
        d.symbols.Should().Be("btc");
        d.excludeSymbols.Should().BeTrue();
        d.openedBy.Should().Be("Manual");
        d.excludeOpenedBy.Should().BeTrue();
        d.excludeEmulatedTrades.Should().BeTrue();
        d.liquidationLossThreshold.Should().Be(new ToggleDoubleValueData(true, -3));
        d.liquidationCountThreshold.toggle.Should().BeTrue();
        d.liquidationCountThreshold.value.Should().Be(2);
        AutoStopSettings.From(d).Should().Be(s);
    }

    [Fact]
    public void The_old_minimal_add_is_unchanged()
    {
        AutoStopOnBalanceData d = (AutoStopOnBalanceData)Add("balance", "{\"max_loss\":\"-6\"}", out _)!.ToData();

        d.marketType.Should().Be(MarketType.FUTURES);
        d.quoteAsset.Should().Be("usdt");
        d.stopEnabled.Should().BeTrue();
        d.pauseEnabled.Should().BeFalse();
        d.panicSellEnabled.Should().BeFalse();
        d.maxLossThreshold.value.Should().Be(-6);
    }

    [Theory]
    [InlineData("balance", "{}", "at least one condition")]
    [InlineData("balance", "{\"max_loss\":\"abc\"}", "max_loss must be a number")]
    [InlineData("balance", "{\"max_loss\":\"0\"}", "other than 0")]
    [InlineData("balance", "{\"max_loss\":\"NaN\"}", "max_loss must be a number")]
    [InlineData("balance", "{\"max_loss\":\"5\",\"market\":\"SWAP\"}", "market must be SPOT")]
    [InlineData("balance", "{\"max_loss\":\"5\",\"market\":\"SPOT,MARGIN\"}", "market must be SPOT")]
    [InlineData("balance", "{\"max_loss\":\"5\",\"asset\":\"\"}", "needs a market and an asset")]
    [InlineData("balance", "{\"max_loss\":\"5\",\"stop\":false}", "at least one action")]
    [InlineData("balance", "{\"max_loss\":\"5\",\"stop\":\"maybe\"}", "stop must be true or false")]
    [InlineData("balance", "{\"max_loss\":\"5\",\"pause_seconds\":\"0\"}", "pause_seconds must be")]
    [InlineData("balance", "{\"max_loss\":\"5\",\"pause_seconds\":\"99999999\"}", "pause_seconds must be")]
    [InlineData("balance", "{\"max_loss\":\"5\",\"panic_whitelist\":\"btcusdt\"}", "needs panic_sell")]
    [InlineData("balance", "{\"max_loss\":\"5\",\"panic_sell\":true,\"panic_whitelist\":\"\"}", "at least one symbol")]
    [InlineData("balance", "{\"max_loss\":\"5\",\"lookback\":\"H1\"}", "does not apply to an auto-stop on balance")]
    [InlineData("balance", "{\"max_loss\":\"5\",\"typo\":\"1\"}", "unknown option --typo")]
    [InlineData("reports", "{\"max_loss\":\"5\"}", "needs markets")]
    [InlineData("reports", "{\"max_loss\":\"5\",\"market\":\"FUTURES\"}", "use markets")]
    [InlineData("reports", "{\"max_loss\":\"5\",\"markets\":\"FUTURES\",\"lookback\":\"H4\"}", "lookback must be one of")]
    [InlineData("reports", "{\"liquidation_count\":\"0\",\"markets\":\"FUTURES\"}", "liquidation_count must be")]
    [InlineData("reports", "{\"max_loss\":\"5\",\"markets\":\"FUTURES\",\"panic_sell\":true,\"panic_whitelist\":\"btcusdt\"}", "needs panic_whitelist_market")]
    public void A_bad_or_incomplete_option_is_refused(string kind, string json, string reason)
    {
        Add(kind, json, out string? error).Should().BeNull();
        error.Should().Contain(reason);
    }

    [Fact]
    public void An_edit_changes_only_what_was_given()
    {
        AutoStopSettings before = Add("balance",
            "{\"name\":\"n\",\"max_loss\":\"5\",\"target_profit\":\"7\",\"keywords\":\"k\",\"exclude_keywords\":true,\"panic_sell\":true,\"pause\":true}", out _)!;

        AutoStopSettings after = before.With(Flags("{\"target_profit\":\"off\",\"keywords\":\"\",\"panic_sell\":false}"), out string? error)!;

        error.Should().BeNull();
        after.TargetProfit.Should().BeNull();
        after.StopKeywords.Should().BeEmpty();
        after.PanicSell.Should().BeFalse();
        after.MaxLoss.Should().Be(-5);
        after.Name.Should().Be("n");
        after.ExcludeStopKeywords.Should().BeTrue();
        after.PauseMs.Should().Be(60_000);
        before.TargetProfit.Should().Be(7, "the stored entry must stay as the core reported it");
        after.With(Flags("{\"max_loss\":\"off\"}"), out string? none).Should().BeNull();
        none.Should().Contain("at least one condition");
    }

    [Fact]
    public void The_read_back_sees_a_difference_in_any_new_field()
    {
        AutoStopBaseData asked = Add("balance", "{\"max_loss\":\"5\",\"pause_seconds\":\"30\"}", out _)!.ToData();
        AutoStopBaseData other = Add("balance", "{\"max_loss\":\"5\",\"pause_seconds\":\"31\"}", out _)!.ToData();

        AutoStopWriteCheck.SameSettings(asked, asked).Should().BeTrue();
        AutoStopWriteCheck.SameSettings(asked, other).Should().BeFalse();
    }

    [Theory]
    [InlineData("add", "--kind", "other")]
    [InlineData("add", "--max-loss", "5", "--enabled", "true")]
    [InlineData("edit", "0")]
    [InlineData("stop", "0", "--max-loss", "5")]
    [InlineData("delete", "0", "--kind", "report")]
    public void A_bad_call_is_refused_before_a_connection_is_needed(params string[] args)
    {
        List<string> all = new List<string>(args) { "--confirm" };
        CommandResult result = new AutoStopsCommand(new ConnectionManager()).Execute(all.ToArray());

        result.Success.Should().BeFalse();
        result.Code.Should().Be("invalid_request");
        result.Message.Should().Contain("Nothing was sent.");
    }
}
