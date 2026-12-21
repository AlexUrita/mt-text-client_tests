using System.Collections.Generic;
using FluentAssertions;
using MTShared.Network;
using MTShared.Types;
using MTTextClient.Core;
using MTTextClient.Tests.Infrastructure;
using Xunit;

namespace MTTextClient.Tests.Unit;

/// <summary>
/// Live 2026-12-21 (binance / bybit / okx servers): transient UDS reads waited out the
/// whole grace window (~720–1,000 ms) even though account info sends one drop per market
/// within ~60 ms and open orders arrive in one small drop per market. The read now ends
/// as soon as every expected market replied; a full 100-order page keeps it waiting.
/// </summary>
[Trait("Category", TraitCategories.Unit)]
public sealed class SnapshotCompletionUnitTests
{
    private static Dictionary<MarketType, int> Seen(params (MarketType Market, int Count)[] drops)
    {
        var map = new Dictionary<MarketType, int>();
        foreach ((MarketType market, int count) in drops)
        {
            map[market] = count;
        }
        return map;
    }

    [Theory]
    [InlineData(ExchangeType.BINANCE, 3)]
    [InlineData(ExchangeType.BYBIT, 2)]
    [InlineData(ExchangeType.OKX, 2)]
    public void Account_info_expects_each_measured_market(ExchangeType exchange, int markets)
        => SnapshotCompletion.ExpectedMarkets(exchange, NetworkMessageType.UDS_ACCOUNT_INFO_RESULT)!.Count.Should().Be(markets);

    [Theory]
    [InlineData(ExchangeType.BINANCE)]
    [InlineData(ExchangeType.BYBIT)]
    [InlineData(ExchangeType.OKX)]
    public void Orders_expect_spot_and_futures_only(ExchangeType exchange)
        => SnapshotCompletion.ExpectedMarkets(exchange, NetworkMessageType.UDS_ORDER_LIST_RESULT)
            .Should().BeEquivalentTo(new[] { MarketType.SPOT, MarketType.FUTURES });

    [Fact]
    public void Unknown_exchange_or_type_keeps_the_full_grace()
    {
        SnapshotCompletion.ExpectedMarkets(ExchangeType.HYPERLIQUID, NetworkMessageType.UDS_ORDER_LIST_RESULT).Should().BeNull();
        SnapshotCompletion.ExpectedMarkets(ExchangeType.BINANCE, NetworkMessageType.UDS_BALANCE_LIST_RESULT).Should().BeNull();
        SnapshotCompletion.IsComplete(null, Seen((MarketType.SPOT, 1)), 0).Should().BeFalse();
    }

    [Fact]
    public void Account_info_completes_once_every_market_replied()
    {
        IReadOnlyCollection<MarketType> expected = SnapshotCompletion.ExpectedMarkets(ExchangeType.BINANCE, NetworkMessageType.UDS_ACCOUNT_INFO_RESULT)!;
        SnapshotCompletion.IsComplete(expected, Seen((MarketType.SPOT, 1), (MarketType.FUTURES, 1)), 0).Should().BeFalse();
        SnapshotCompletion.IsComplete(expected, Seen((MarketType.SPOT, 1), (MarketType.FUTURES, 1), (MarketType.DELIVERY, 1)), 0).Should().BeTrue();
    }

    [Fact]
    public void Missing_market_keeps_waiting()
        => SnapshotCompletion.IsComplete(new[] { MarketType.SPOT, MarketType.FUTURES }, Seen((MarketType.FUTURES, 1)), 100).Should().BeFalse();

    [Fact]
    public void Small_order_drops_complete()
        => SnapshotCompletion.IsComplete(new[] { MarketType.SPOT, MarketType.FUTURES }, Seen((MarketType.SPOT, 13), (MarketType.FUTURES, 1)), 100).Should().BeTrue();

    [Theory]
    [InlineData(100)]
    [InlineData(142)]
    public void A_full_order_page_keeps_waiting(int lastFuturesCount)
        => SnapshotCompletion.IsComplete(new[] { MarketType.SPOT, MarketType.FUTURES }, Seen((MarketType.SPOT, 7), (MarketType.FUTURES, lastFuturesCount)), 100).Should().BeFalse();

    [Fact]
    public void Short_last_page_completes()
        => SnapshotCompletion.IsComplete(new[] { MarketType.SPOT, MarketType.FUTURES }, Seen((MarketType.SPOT, 7), (MarketType.FUTURES, 21)), 100).Should().BeTrue();

    [Fact]
    public void Page_size_applies_to_orders_only()
    {
        SnapshotCompletion.PageSize(NetworkMessageType.UDS_ORDER_LIST_RESULT).Should().Be(100);
        SnapshotCompletion.PageSize(NetworkMessageType.UDS_ACCOUNT_INFO_RESULT).Should().Be(0);
    }

    [Fact]
    public void Describe_reads_market_and_count()
    {
        var list = new OrderListData(MarketType.FUTURES);
        list.orders["a"] = new OrderData();
        list.orders["b"] = new OrderData();
        SnapshotCompletion.TryDescribe(list, out MarketType market, out int count).Should().BeTrue();
        market.Should().Be(MarketType.FUTURES);
        count.Should().Be(2);

        SnapshotCompletion.TryDescribe(new BalanceListData(MarketType.SPOT), out _, out _).Should().BeFalse();
    }
}
