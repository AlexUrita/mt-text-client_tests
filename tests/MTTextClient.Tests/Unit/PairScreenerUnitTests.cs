using System.Collections.Generic;
using System.Linq;
using FluentAssertions;
using MTShared.Types;
using MTTextClient.Core;
using MTTextClient.MCP;
using Newtonsoft.Json.Linq;
using Xunit;

namespace MTTextClient.Tests.Unit;

/// <summary>
/// Unit coverage for the pre-trade pair screen (<see cref="PairScreener"/>) and its
/// MCP lowering (<see cref="McpServer.BuildExchangeScreenCommand"/>).
/// </summary>
public sealed class PairScreenerUnitTests
{
    private static TradePairSnapshot Pair(string symbol, string category = "crypto", double minQty = 1, double step = 1,
        double minNotional = 5, string quote = "usdt", bool tradable = true) =>
        new TradePairSnapshot
        {
            Symbol = symbol,
            MarketType = MarketType.FUTURES,
            QuoteAsset = quote,
            SymbolCategory = category,
            Status = tradable ? SymbolStatusType.TRADING : SymbolStatusType.BREAK,
            IsTradable = tradable,
            MinQty = minQty,
            StepSize = step,
            MinNotional = minNotional,
        };

    private static readonly PairScreenCriteria Window = new PairScreenCriteria
    {
        MinQav24h = 50_000_000,
        MaxQav24h = 300_000_000,
        MaxMarkPrice = 5,
    };

    [Fact]
    [Trait("Category", "Unit")]
    public void Screen_keeps_only_pairs_inside_the_volume_and_mark_price_window_highest_volume_first()
    {
        TradePairSnapshot[] pairs =
        {
            Pair("lowvolusdt"), Pair("highvolusdt"), Pair("priceyusdt"), Pair("okausdt"), Pair("okbusdt"),
        };
        Dictionary<string, PairLiveMetrics> m = new Dictionary<string, PairLiveMetrics>
        {
            ["lowvolusdt"] = new PairLiveMetrics(49_999_999, 1),
            ["highvolusdt"] = new PairLiveMetrics(300_000_001, 1),
            ["priceyusdt"] = new PairLiveMetrics(100_000_000, 5.01),
            ["okausdt"] = new PairLiveMetrics(60_000_000, 5),
            ["okbusdt"] = new PairLiveMetrics(250_000_000, 0.2),
        };

        IReadOnlyList<PairScreenCandidate> hits = PairScreener.Screen(pairs, m, Window);

        hits.Select(h => h.Symbol).Should().Equal("OKBUSDT", "OKAUSDT");
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Screen_excludes_equity_category_untradable_other_quote_and_pairs_without_metrics()
    {
        TradePairSnapshot[] pairs =
        {
            Pair("tslausdt", category: "Equity"),
            Pair("tsmusdt", category: "tw_equity"),
            Pair("goldusdt", category: "commodity"),
            Pair("deadusdt", tradable: false),
            Pair("fooUSDC", quote: "usdc"),
            Pair("nometricsusdt"),
        };
        Dictionary<string, PairLiveMetrics> m = new Dictionary<string, PairLiveMetrics>
        {
            ["tslausdt"] = new PairLiveMetrics(100_000_000, 1),
            ["tsmusdt"] = new PairLiveMetrics(100_000_000, 1),
            ["goldusdt"] = new PairLiveMetrics(100_000_000, 1),
            ["deadusdt"] = new PairLiveMetrics(100_000_000, 1),
            ["foousdc"] = new PairLiveMetrics(100_000_000, 1),
        };

        IReadOnlyList<PairScreenCandidate> hits = PairScreener.Screen(pairs, m, Window);

        hits.Select(h => h.Symbol).Should().Equal("GOLDUSDT");
        hits[0].Category.Should().Be("commodity");
    }

    [Theory]
    [Trait("Category", "Unit")]
    // min notional dominates: 5 * 1.1 / 0.0397 = 138.5 → step 0.1 → 138.6
    [InlineData(0.1, 0.1, 5, 0.0397, 10, 138.6)]
    // lot-size minimum dominates (no min notional)
    [InlineData(3, 1, 0, 0.5, 10, 3)]
    // rounds UP to an integer step: 5 * 1.1 / 2.585 = 2.13 → 3
    [InlineData(1, 1, 5, 2.585, 10, 3)]
    // no buffer: exactly on the notional → stays
    [InlineData(1, 1, 5, 0.5, 0, 10)]
    public void MinOrderQty_satisfies_lot_size_and_min_notional_rounded_up_to_step(
        double minQty, double step, double minNotional, double mark, double bufferPct, double expected)
    {
        double qty = PairScreener.MinOrderQty(minQty, step, minNotional, mark, bufferPct);

        qty.Should().Be(expected);
        if (minNotional > 0)
        {
            (qty * mark).Should().BeGreaterThanOrEqualTo(minNotional);
        }
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void BuildExchangeScreenCommand_lowers_known_keys_and_strips_injection_characters()
    {
        JObject args = JObject.Parse(
            "{\"market\":\"FUTURES\",\"min_qav\":50000000,\"max_qav\":\"300000000\",\"max_mark_price\":5.5," +
            "\"exclude_categories\":\"equity, index @evil\",\"unknown\":\"x\"}");

        string cmd = McpServer.BuildExchangeScreenCommand(args, " @binance-server");

        cmd.Should().Be("exchange screen market=FUTURES min_qav=50000000 max_qav=300000000 max_mark_price=5.5 " +
            "exclude_categories=equity,indexevil @binance-server");
    }
}
