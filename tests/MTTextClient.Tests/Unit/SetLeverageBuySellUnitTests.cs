using FluentAssertions;
using MTShared.Types;
using MTTextClient.Commands;
using MTTextClient.Tests.Infrastructure;
using Xunit;

namespace MTTextClient.Tests.Unit;

/// <summary>
/// mt_orders_set_leverage_buysell, live 2026-12-17 (core 0.7.26899): Bybit applies split
/// buy/sell leverage; on BINANCE / OKX the core receives the request but never answers
/// (10 s timeout, nothing changed) — the native client sends it only from its Bybit tool.
/// </summary>
[Trait("Category", TraitCategories.Unit)]
public sealed class SetLeverageBuySellUnitTests
{
    [Theory]
    [InlineData(ExchangeType.BYBIT, true)]
    [InlineData(ExchangeType.BINANCE, false)]
    [InlineData(ExchangeType.OKX, false)]
    public void Only_bybit_supports_split_buy_sell_leverage(ExchangeType exchange, bool expected)
    {
        OrdersCommand.SupportsBuySellLeverage(exchange).Should().Be(expected);
    }

    [Fact]
    public void A_core_success_reports_the_values_with_structured_data()
    {
        CommandResult r = OrdersCommand.BuySellLeverageResult("bybit-server", ExchangeType.BYBIT, "BTCUSDT", 5, 3, true, "");

        r.Success.Should().BeTrue();
        r.Message.Should().Be("[bybit-server] BTCUSDT leverage set to buy=5x sell=3x ✓");
        string json = Newtonsoft.Json.JsonConvert.SerializeObject(r.Data);
        json.Should().Contain("\"BuyLeverage\":5").And.Contain("\"SellLeverage\":3")
            .And.Contain("\"Action\":\"SET_LEVERAGE_BUYSELL\"").And.Contain("\"AlreadySet\":false");
    }

    [Theory]
    [InlineData("cannot set leverage [50000] gt maxLeverage [15000] by risk limit")]
    [InlineData("params error: symbol invalid NOTASYMBOLUSDT")]
    public void A_core_error_is_a_failure_carrying_the_core_message(string coreMessage)
    {
        CommandResult r = OrdersCommand.BuySellLeverageResult("bybit-server", ExchangeType.BYBIT, "BTCUSDT", 500, 500, false, coreMessage);

        r.Success.Should().BeFalse();
        r.Message.Should().StartWith("[bybit-server] Set buy/sell leverage FAILED for BTCUSDT (buy=500x sell=500x) — ");
        r.Message.Should().EndWith(coreMessage);
    }

    [Fact]
    public void Bybit_leverage_not_modified_is_a_no_op_success()
    {
        CommandResult r = OrdersCommand.BuySellLeverageResult("bybit-server", ExchangeType.BYBIT, "BTCUSDT", 20, 20, false, "leverage not modified");

        r.Success.Should().BeTrue();
        r.Message.Should().Be("[bybit-server] BTCUSDT leverage set to buy=20x sell=20x ✓ (already buy=20x sell=20x, exchange reported no change)");
        Newtonsoft.Json.JsonConvert.SerializeObject(r.Data).Should().Contain("\"AlreadySet\":true");
    }

    [Fact]
    public void The_refusal_names_the_profile_and_points_at_set_leverage()
    {
        string msg = OrdersCommand.BuySellNotSupportedMessage("binance-server", ExchangeType.BINANCE);

        msg.Should().StartWith("[binance-server] Split buy/sell leverage is Bybit-only; BINANCE");
        msg.Should().Contain("mt_orders_set_leverage");
    }
}
