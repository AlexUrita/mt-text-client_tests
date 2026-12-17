using System.IO;
using System.Text.RegularExpressions;
using FluentAssertions;
using MTShared;
using MTShared.Network;
using MTShared.Types;
using MTTextClient.Core;
using MTTextClient.Tests.Infrastructure;
using Xunit;

namespace MTTextClient.Tests.Unit;

/// <summary>
/// Coverage-v25 review P8: a disconnect / liveness reconnect left the market-data
/// callbacks (trade / depth / mark / kline closures) and the MarketDataStore behind, and the
/// ticker callback built a new key string per symbol per update.
/// </summary>
[Trait("Category", TraitCategories.Unit)]
public sealed class MarketDataCleanupUnitTests
{
    private static string Source() =>
        File.ReadAllText(Path.Combine(RepoPaths.Root, "Core", "CoreConnection.cs"));

    private static string MethodBody(string src, string signature)
    {
        int start = src.IndexOf(signature, System.StringComparison.Ordinal);
        start.Should().BeGreaterThan(0, $"{signature} must exist");
        int open = src.IndexOf('{', start);
        int depth = 0;
        for (int i = open; i < src.Length; i++)
        {
            if (src[i] == '{') { depth++; }
            else if (src[i] == '}') { depth--; if (depth == 0) { return src.Substring(open, i - open + 1); } }
        }
        return string.Empty;
    }

    [Fact]
    public void The_ticker_key_prefix_matches_the_cache_key_format()
    {
        CoreConnection.TickerKeyPrefix(ExchangeType.BINANCE, MarketType.FUTURES).Should().Be("BINANCE:FUTURES:");
    }

    [Fact]
    public void Unsubscribe_and_Cleanup_release_the_market_data_callbacks_and_cache()
    {
        string src = Source();
        MethodBody(src, "private void Unsubscribe()").Should().Contain("_marketDataCallbacks.Clear();");
        string cleanup = MethodBody(src, "private void Cleanup()");
        cleanup.Should().Contain("MarketDataStore.ClearAll();");
        cleanup.Should().Contain("_marketDataCallbacks.Clear();");
    }

    [Fact]
    public void The_ticker_callback_does_not_format_a_key_per_symbol()
    {
        string body = MethodBody(Source(), "public void SubscribeTicker(");
        body.Should().Contain("string keyPrefix = TickerKeyPrefix(exchange, marketType);");
        Regex.IsMatch(body, @"foreach[\s\S]*\$""\{exchange\}").Should().BeFalse("the key is prefix + symbol, built outside the loop");
    }
}
