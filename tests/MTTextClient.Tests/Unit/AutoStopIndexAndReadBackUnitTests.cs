using System.Collections.Generic;
using FluentAssertions;
using MTShared.Network;
using MTShared.Types;
using MTTextClient.Commands;
using MTTextClient.MCP;
using MTTextClient.Tests.Infrastructure;
using Newtonsoft.Json.Linq;
using Xunit;

namespace MTTextClient.Tests.Unit;

/// <summary>
/// Live 2026-12-21 (binance / bybit / okx servers): `index="abc"` made mt_autostops_edit /
/// delete act on auto-stop #0 and mt_autostops_start / stop act on EVERY auto-stop, and
/// auto-stop writes reported success after a refresh without comparing anything.
/// </summary>
[Trait("Category", TraitCategories.Unit)]
public sealed class AutoStopIndexAndReadBackUnitTests
{
    private static AutoStopOnBalanceData Stop(long id, string name = "a", bool running = false, double maxLoss = -5) =>
        new AutoStopOnBalanceData
        {
            id = id,
            name = name,
            marketType = MarketType.FUTURES,
            quoteAsset = "usdt",
            maxLossThreshold = AutoStopsCommand.LossThreshold(maxLoss),
            stopEnabled = true,
            stopKeywords = "",
            pauseKeywords = "",
            panicSellWhitelistSymbols = "",
            isRunning = running,
        };

    [Theory]
    [InlineData("0", true, 0)]
    [InlineData("12", true, 12)]
    [InlineData("abc", false, -1)]
    [InlineData("-1", false, -1)]
    [InlineData("+1", false, -1)]
    [InlineData("1 2", false, -1)]
    [InlineData("", false, -1)]
    [InlineData(null, false, -1)]
    public void Index_is_digits_only(string? text, bool ok, int expected)
    {
        AutoStopWriteCheck.TryParseIndex(text, out int idx).Should().Be(ok);
        if (ok) { idx.Should().Be(expected); }
    }

    [Theory]
    [InlineData("mt_autostops_edit")]
    [InlineData("mt_autostops_delete")]
    [InlineData("mt_autostops_start")]
    [InlineData("mt_autostops_stop")]
    public void A_non_numeric_index_is_refused_not_turned_into_0_or_all(string tool)
    {
        McpServer.ValidateAutoStopIndex(JObject.Parse("{\"index\":\"abc\"}")).Should().Contain("must be a non-negative integer");
        McpServer.MapToolToCommand(tool, JObject.Parse("{\"index\":\"abc\",\"confirm\":true}")).Should().BeNull();
    }

    [Fact]
    public void An_omitted_index_still_means_all_for_start_and_stop()
    {
        McpServer.ValidateAutoStopIndex(new JObject()).Should().BeNull();
        McpServer.MapToolToCommand("mt_autostops_stop", JObject.Parse("{\"confirm\":true}"))
            .Should().StartWith("autostops stop").And.NotContain("autostops stop 0");
    }

    [Fact]
    public void A_valid_index_passes_through()
    {
        McpServer.ValidateAutoStopIndex(JObject.Parse("{\"index\":\"2\"}")).Should().BeNull();
        McpServer.ValidateAutoStopIndex(JObject.Parse("{\"index\":2}")).Should().BeNull();
        McpServer.MapToolToCommand("mt_autostops_delete", JObject.Parse("{\"index\":\"2\",\"confirm\":true}"))
            .Should().StartWith("autostops delete 2");
    }

    [Fact]
    public void An_edit_is_confirmed_only_when_the_fresh_entry_has_the_new_settings()
    {
        AutoStopOnBalanceData asked = Stop(7, name: "new", maxLoss: -9);
        AutoStopWriteCheck.SameSettings(asked, Stop(7, name: "new", maxLoss: -9)).Should().BeTrue();
        AutoStopWriteCheck.SameSettings(asked, Stop(7, name: "old", maxLoss: -9)).Should().BeFalse();
        AutoStopWriteCheck.SameSettings(asked, Stop(7, name: "new", maxLoss: -5)).Should().BeFalse();
        AutoStopWriteCheck.SameSettings(asked, Stop(8, name: "new", maxLoss: -9)).Should().BeFalse();
    }

    [Fact]
    public void An_add_is_confirmed_by_a_new_id_with_the_added_settings()
    {
        AutoStopOnBalanceData asked = Stop(0, name: "zzz");
        var before = new HashSet<long> { 1 };
        AutoStopWriteCheck.FindAdded(before, new[] { Stop(1, name: "zzz") }, asked).Should().BeNull("id 1 was already there");
        AutoStopWriteCheck.FindAdded(before, new[] { Stop(1), Stop(5, name: "other") }, asked).Should().BeNull();
        AutoStopWriteCheck.FindAdded(before, new[] { Stop(1), Stop(5, name: "zzz") }, asked).Should().Be(5);
    }

    [Fact]
    public void Start_and_stop_are_confirmed_only_when_every_target_is_in_the_new_state()
    {
        var list = new[] { Stop(1, running: true), Stop(2, running: false) };
        AutoStopWriteCheck.AllInState(list, new[] { 1L }, running: true).Should().BeTrue();
        AutoStopWriteCheck.AllInState(list, new[] { 1L, 2L }, running: true).Should().BeFalse();
        AutoStopWriteCheck.AllInState(list, new[] { 3L }, running: false).Should().BeFalse("a missing entry is not confirmed");
    }
}
