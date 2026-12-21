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
        hits[0].SymbolLower.Should().Be("goldusdt");
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Screen_uses_fallback_min_notional_when_exchange_reports_none_and_honours_target_notional()
    {
        TradePairSnapshot[] pairs = { Pair("xrpusdt", minQty: 0.1, step: 0.1, minNotional: 0) };
        Dictionary<string, PairLiveMetrics> m = new Dictionary<string, PairLiveMetrics>
        {
            ["xrpusdt"] = new PairLiveMetrics(100_000_000, 0.78),
        };

        PairScreenCandidate fallback = PairScreener.Screen(pairs, m, Window).Single();
        fallback.MinNotional.Should().Be(5);
        fallback.MinOrderQty.Should().Be(7.1); // 5 * 1.1 / 0.78 = 7.05 → 7.1
        fallback.MinOrderNotional.Should().BeGreaterThanOrEqualTo(5);

        PairScreenCriteria target = new PairScreenCriteria
        {
            MinQav24h = 50_000_000, MaxQav24h = 300_000_000, MaxMarkPrice = 5, TargetNotional = 20,
        };
        PairScreenCandidate sized = PairScreener.Screen(pairs, m, target).Single();
        sized.MinOrderQty.Should().Be(25.7); // 20 / 0.78 = 25.64 → 25.7
    }

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData("dogeusdt-01jan27", true)]
    [InlineData("BTC-USDT-261226", true)]
    [InlineData("dogeusdt", false)]
    [InlineData("DOGE-USDT-SWAP", false)]
    [InlineData("1000pepeusdt", false)]
    public void IsDatedContract_detects_bybit_and_okx_delivery_suffixes(string symbol, bool dated)
    {
        PairScreener.IsDatedContract(symbol).Should().Be(dated);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Screen_skips_dated_contracts_unless_perpetual_only_is_off()
    {
        TradePairSnapshot[] pairs = { Pair("dogeusdt-01jan27"), Pair("dogeusdt") };
        Dictionary<string, PairLiveMetrics> m = new Dictionary<string, PairLiveMetrics>
        {
            ["dogeusdt-01jan27"] = new PairLiveMetrics(200_000_000, 0.05),
            ["dogeusdt"] = new PairLiveMetrics(100_000_000, 0.05),
        };

        PairScreener.Screen(pairs, m, Window).Select(h => h.Symbol).Should().Equal("DOGEUSDT");
        PairScreenCriteria all = new PairScreenCriteria
        {
            MinQav24h = 50_000_000, MaxQav24h = 300_000_000, MaxMarkPrice = 5, PerpetualOnly = false,
        };
        PairScreener.Screen(pairs, m, all).Select(h => h.Symbol).Should().Equal("DOGEUSDT-01JAN27", "DOGEUSDT");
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

    // Live 2026-12-21 (okx-server): the Depth Shots emulated 1 USDT order is rounded DOWN to the
    // step, so INIT-USDT-SWAP (step 10, mark 0.228) got 0 and nothing was placed; WLD (step 1) placed.

    [Fact]
    [Trait("Category", "Unit")]
    public void Screen_max_lot_notional_drops_pairs_whose_smallest_lot_costs_more()
    {
        TradePairSnapshot[] pairs =
        {
            Pair("init-usdt-swap", minQty: 10, step: 10),
            Pair("wld-usdt-swap", minQty: 1, step: 1),
            Pair("pepe-usdt-swap", minQty: 1_000_000, step: 1_000_000),
        };
        Dictionary<string, PairLiveMetrics> m = new Dictionary<string, PairLiveMetrics>
        {
            ["init-usdt-swap"] = new PairLiveMetrics(65_000_000, 0.22838),
            ["wld-usdt-swap"] = new PairLiveMetrics(67_000_000, 0.2356),
            ["pepe-usdt-swap"] = new PairLiveMetrics(97_000_000, 0.0000039111),
        };
        PairScreenCriteria criteria = new PairScreenCriteria
        {
            MinQav24h = 50_000_000, MaxQav24h = 300_000_000, MaxMarkPrice = 1, MaxLotNotional = 1,
        };

        IReadOnlyList<PairScreenCandidate> hits = PairScreener.Screen(pairs, m, criteria);

        hits.Select(h => h.SymbolLower).Should().Equal("wld-usdt-swap");
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Screen_without_max_lot_notional_keeps_every_lot_size()
    {
        TradePairSnapshot[] pairs = { Pair("init-usdt-swap", minQty: 10, step: 10), Pair("wld-usdt-swap") };
        Dictionary<string, PairLiveMetrics> m = new Dictionary<string, PairLiveMetrics>
        {
            ["init-usdt-swap"] = new PairLiveMetrics(65_000_000, 0.22838),
            ["wld-usdt-swap"] = new PairLiveMetrics(67_000_000, 0.2356),
        };

        PairScreener.Screen(pairs, m, Window).Should().HaveCount(2);
    }

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData(10, 10, 0.22838, 2.2838)]
    [InlineData(1, 1, 0.2356, 0.2356)]
    [InlineData(0.1, 1, 2.0, 2.0)]
    [InlineData(1, 0.1, 2.0, 2.0)]
    public void LotNotional_uses_the_larger_of_min_qty_and_step(double minQty, double step, double mark, double expected)
        => PairScreener.LotNotional(minQty, step, mark).Should().BeApproximately(expected, 1e-9);

    [Fact]
    [Trait("Category", "Unit")]
    public void BuildExchangeScreenCommand_lowers_max_lot_notional()
    {
        JObject args = JObject.Parse("{\"max_mark_price\":1,\"max_lot_notional\":1}");

        McpServer.BuildExchangeScreenCommand(args, " @okx-server")
            .Should().Be("exchange screen max_mark_price=1 max_lot_notional=1 @okx-server");
    }
}
