using FluentAssertions;
using MTTextClient.Core;
using MTTextClient.Tests.Infrastructure;
using Xunit;

namespace MTTextClient.Tests.Unit;

/// <summary>
/// Wire rules for market-data subscriptions, proven live 2026-12-16 (core 0.7.26893,
/// binance-server): `btcusdt` streamed trades where `BTCUSDT` streamed nothing, and passing
/// requestID 0 (instead of -1) made every subscription of a kind share id 0.
/// </summary>
[Trait("Category", TraitCategories.Unit)]
public sealed class MarketDataSubscriptionWireUnitTests
{
    [Theory]
    [InlineData("BTCUSDT", "btcusdt")]
    [InlineData("btcusdt", "btcusdt")]
    [InlineData("BTC-USDT-SWAP", "btc-usdt-swap")]
    [InlineData("", "")]
    public void The_symbol_goes_on_the_wire_lowercase(string symbol, string expected)
    {
        CoreConnection.WireSymbol(symbol).Should().Be(expected);
    }

    [Fact]
    public void A_null_symbol_is_sent_as_empty()
    {
        CoreConnection.WireSymbol(null!).Should().BeEmpty();
    }

    [Theory]
    [InlineData(0, -1)]   // no subscription yet: let the SDK allocate an id
    [InlineData(-1, -1)]  // a failed send returned -1
    [InlineData(7, 7)]    // re-subscribe reuses the live id
    public void A_new_subscription_asks_the_sdk_to_allocate_an_id(int existingId, int expected)
    {
        CoreConnection.SubscribeRequestId(existingId).Should().Be(expected);
    }
}
