using System;
using System.Collections.Generic;
using System.Linq;
using FluentAssertions;
using MTShared.Types;
using MTTextClient.Commands;
using MTTextClient.Core;
using MTTextClient.MCP;
using MTTextClient.Tests.Infrastructure;
using Newtonsoft.Json.Linq;
using Xunit;

namespace MTTextClient.Tests.Unit;

/// <summary>
/// A value that cannot be read must be refused, never replaced by a default.
/// Every case goes through the real MCP mapping and the real command, with no
/// profile connected: a value that slips through answers "Not connected".
/// </summary>
[Trait("Category", TraitCategories.Unit)]
public sealed class RefuseBadValuesUnitTests : IDisposable
{
    private readonly ConnectionManager _manager = new();

    public void Dispose() => _manager.Dispose();

    private CommandResult Call(string tool, string json)
    {
        string? line = McpServer.MapToolToCommand(tool, JObject.Parse(json));
        line.Should().NotBeNull();
        string[] parts = CommandRegistry.ParseCommandLine(line!);
        ICommand command = parts[0] == "orders" ? new OrdersCommand(_manager) : new ReportsCommand(_manager, new ReportStore());
        return command.Execute(parts.Skip(1).ToArray());
    }

    private static string Order(string extra)
        => "{\"symbol\":\"BTCUSDT\",\"side\":\"BUY\",\"qty\":\"1\",\"confirm\":true," + extra + "}";

    [Theory]
    [InlineData("\"price\":\"-5\"", "invalid_price")]
    [InlineData("\"price\":\"abc\"", "invalid_price")]
    [InlineData("\"price\":\"50000,5\"", "invalid_price")]
    [InlineData("\"price\":\"--confirm\"", "invalid_price")]
    [InlineData("\"type\":\"LIMIT\"", "invalid_price")]
    [InlineData("\"type\":\"LIMIT\",\"price\":\"0\"", "invalid_price")]
    [InlineData("\"tp_percent\":\"abc\"", "invalid_tp_percent")]
    [InlineData("\"tp_percent\":\"-3\"", "invalid_tp_percent")]
    [InlineData("\"tp_percent\":\"3,5\"", "invalid_tp_percent")]
    [InlineData("\"tp_percent\":\"3 5\"", "invalid_tp_percent")]
    [InlineData("\"tp_percent\":\"3%\"", "invalid_tp_percent")]
    [InlineData("\"sl_percent\":\"abc\"", "invalid_sl_percent")]
    [InlineData("\"sl_percent\":\"-2\"", "invalid_sl_percent")]
    [InlineData("\"sl_percent\":\"100\"", "invalid_sl_percent")]
    [InlineData("\"side\":\"SELL\",\"tp_percent\":\"100\"", "invalid_tp_percent")]
    [InlineData("\"tp_percent\":\"3\",\"tp_type\":\"LIMITT\"", "invalid_order_type")]
    [InlineData("\"sl_percent\":\"3\",\"sl_type\":\"LIQUIDATION\"", "invalid_order_type")]
    [InlineData("\"sl_percent\":\"3\",\"trailing_stop\":true,\"trailing_spread\":\"abc\"", "invalid_trailing_spread")]
    [InlineData("\"market\":\"SPOTT\"", "invalid_market")]
    [InlineData("\"market\":\"UNKNOWN\"", "invalid_market")]
    [InlineData("\"client_order_id\":\"my id\"", "invalid_client_order_id")]
    public void Place_refuses(string extra, string code)
    {
        // A later duplicate key wins, so a case can override the side.
        CommandResult r = Call("mt_orders_place", Order(extra));

        r.Success.Should().BeFalse();
        r.Code.Should().Be(code);
        r.Message.Should().StartWith(code + ":").And.NotContain("Not connected");
    }

    [Theory]
    [InlineData("\"tp_percent\":\"3.5\",\"tp_type\":\"limit\",\"sl_percent\":\"2\",\"sl_type\":\"MARKET\"")]
    [InlineData("\"tp_percent\":\"0\",\"sl_percent\":\"0\"")]
    [InlineData("\"tp_percent\":\"150\"")]
    [InlineData("\"side\":\"SELL\",\"sl_percent\":\"150\"")]
    [InlineData("\"sl_percent\":\"2\",\"trailing_stop\":true,\"trailing_spread\":\"0.012\"")]
    [InlineData("\"price\":\"0\"")]
    [InlineData("\"price\":\"50000.5\",\"type\":\"LIMIT\",\"market\":\"futures\"")]
    [InlineData("\"client_order_id\":\"abc-1_2.3\"")]
    public void Place_still_accepts(string extra)
    {
        CommandResult r = Call("mt_orders_place", Order(extra));

        r.Code.Should().BeNull();
        r.Message.Should().Contain("Not connected");
    }

    [Theory]
    [InlineData("abc")]
    [InlineData("50%")]
    [InlineData("50,5")]
    [InlineData("50 5")]
    [InlineData("NaN")]
    [InlineData("0")]
    [InlineData("-5")]
    [InlineData("150")]
    [InlineData(" ")]
    [InlineData("--confirm")]
    public void Close_refuses_a_bad_percentage_instead_of_closing_everything(string percentage)
    {
        CommandResult r = Call("mt_orders_close",
            new JObject { ["symbol"] = "BTCUSDT", ["percentage"] = percentage, ["confirm"] = true }.ToString());

        r.Success.Should().BeFalse();
        r.Code.Should().Be("invalid_percentage");
    }

    [Theory]
    [InlineData("{\"symbol\":\"BTCUSDT\",\"confirm\":true}")]
    [InlineData("{\"symbol\":\"BTCUSDT\",\"percentage\":\"\",\"confirm\":true}")]
    [InlineData("{\"symbol\":\"BTCUSDT\",\"percentage\":\"50\",\"confirm\":true}")]
    [InlineData("{\"symbol\":\"BTCUSDT\",\"percentage\":\"100\",\"confirm\":true}")]
    [InlineData("{\"symbol\":\"BTCUSDT\",\"percentage\":0.5,\"confirm\":true}")]
    public void Close_still_accepts(string json)
        => Call("mt_orders_close", json).Message.Should().Contain("Not connected");

    [Theory]
    [InlineData("\"take_profit_percent\":\"abc\",\"stop_loss_percent\":\"2\"", "invalid_tp_percent")]
    [InlineData("\"take_profit_percent\":\"3\",\"stop_loss_percent\":\"2,5\"", "invalid_sl_percent")]
    [InlineData("\"stop_loss_percent\":\"2\",\"trailing_spread\":\"abc\"", "invalid_trailing_spread")]
    [InlineData("\"stop_loss_percent\":\"2\",\"market\":\"SPOTT\"", "invalid_market")]
    [InlineData("\"stop_loss_percent\":\"2\",\"position_side\":\"UP\"", "invalid_position_side")]
    [InlineData("\"stop_loss_percent\":\"2\",\"client_order_id\":\"a b\"", "invalid_client_order_id")]
    [InlineData("\"stop_loss_percent\":\"2\"", null)]
    public void Update_tpsl_never_switches_a_leg_off_by_accident(string extra, string? code)
    {
        CommandResult r = Call("mt_orders_update_tpsl",
            "{\"symbol\":\"BTCUSDT\",\"side\":\"BUY\",\"confirm\":true," + extra + "}");

        r.Success.Should().BeFalse();
        r.Code.Should().Be(code);
    }

    [Theory]
    [InlineData("\"count\":\"abc\"", "invalid_count")]
    [InlineData("\"count\":\"1\"", "invalid_count")]
    [InlineData("\"percentage\":\"abc\"", "invalid_percentage")]
    [InlineData("\"market\":\"SPOTT\"", "invalid_market")]
    [InlineData("\"count\":\"3\",\"percentage\":\"2\",\"market\":\"FUTURES\"", null)]
    public void Split_refuses(string extra, string? code)
        => Call("mt_orders_split", "{\"client_order_id\":\"x\"," + extra + "}").Code.Should().Be(code);

    [Theory]
    [InlineData("{\"period\":\"5y\"}", "invalid_period")]
    [InlineData("{\"period\":\"7d 5y\"}", "invalid_period")]
    public void Report_export_refuses_an_unknown_period(string json, string text)
        => Call("mt_reports_fleet_export", json).Message.Should().StartWith(text);

    [Theory]
    [InlineData("BUYY", null, null, null, "invalid_side")]
    [InlineData("1", null, null, null, "invalid_side")]
    [InlineData("BUY,SEL", null, null, null, "invalid_side")]
    [InlineData(null, "MOON", null, null, "invalid_market")]
    [InlineData(null, null, "PAPER", null, "invalid_mode")]
    [InlineData(null, null, "REAL,EMULATED", null, "invalid_mode")]
    [InlineData(null, null, null, "ZZZ", "invalid_closed_by")]
    [InlineData(null, null, null, ",", "invalid_closed_by")]
    public void Report_filters_refuse_unknown_names(string? side, string? market, string? mode, string? closedBy, string code)
    {
        ReportFilterParser.TryParse(closedBy, market, side, mode, out _, out string? errorCode, out string? error)
            .Should().BeFalse();
        errorCode.Should().Be(code);
        error.Should().StartWith(code + ":");
    }

    [Fact]
    public void Report_filters_accept_short_and_full_names_in_any_case()
    {
        ReportFilterParser.TryParse("tp, SL,PANIC,liquidation", "futures,SPOT", "buy", "real",
            out ReportFilters f, out _, out _).Should().BeTrue();

        f.ClosedBy.Should().Equal(ReportClosedByType.TAKE_PROFIT, ReportClosedByType.STOP_LOSS,
            ReportClosedByType.PANIC_SELL, ReportClosedByType.LIQUIDATION);
        f.Markets.Should().Equal(MarketType.FUTURES, MarketType.SPOT);
        f.Sides.Should().Equal(OrderSideType.BUY);
        f.Mode.Should().Be(TradeModeType.REAL);
    }

    [Fact]
    public void Every_documented_short_close_reason_is_known()
        => ReportFilterParser.TryParse("TP,SL,TS,LIQ,PANIC,AUTO,MARKET,LIMIT,FUNDING,LICENSE", null, null, null,
            out _, out _, out _).Should().BeTrue();

    [Fact]
    public void No_filters_means_no_filters()
    {
        ReportFilterParser.TryParse(null, "", " ", null, out ReportFilters f, out _, out _).Should().BeTrue();
        f.Should().Be(new ReportFilters(null, null, null, TradeModeType.UNKNOWN));
    }

    [Fact]
    public void A_time_in_a_report_date_is_kept_and_lists_stay_one_token()
    {
        string? line = McpServer.MapToolToCommand("mt_reports_trades",
            JObject.Parse("{\"from\":\"2026-12-01 10:30\",\"to\":\"2026-12-02 11:00:30\",\"closed_by\":\"TP, SL\"}"));

        line.Should().Contain("--from 2026-12-01T10:30").And.Contain("--to 2026-12-02T11:00:30")
            .And.Contain("--closed-by TP,SL");
    }

    [Fact]
    public void An_end_date_without_a_start_date_is_refused()
    {
        ReportDateRangeResolver.TryResolve("24h", null, "2026-12-01", DateTime.UtcNow, out _, out string? error)
            .Should().BeFalse();
        error.Should().StartWith("invalid_from:");
    }
}
