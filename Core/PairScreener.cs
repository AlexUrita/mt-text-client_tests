namespace MTTextClient.Core;

using System;
using System.Collections.Generic;
using System.Linq;
using MTShared.Types;

/// <summary>
/// Filter rules for <see cref="PairScreener.Screen"/>. Defaults match the live-test
/// pre-filter: every symbol category except equity, USDT quote, a 24h quote volume
/// window, and a mark-price ceiling.
/// </summary>
public sealed class PairScreenCriteria
{
    public string QuoteAsset { get; init; } = "usdt";
    public double MinQav24h { get; init; } = 0;
    public double MaxQav24h { get; init; } = double.MaxValue;
    public double MaxMarkPrice { get; init; } = double.MaxValue;
    public IReadOnlyCollection<string> ExcludeCategories { get; init; } = new[] { "equity" };
    public double NotionalBufferPct { get; init; } = 10;
    /// <summary>Min notional used when the exchange reports none (bybit/okx report 0 but Bybit rejects &lt; 5 usdt).</summary>
    public double FallbackMinNotional { get; init; } = 5;
    /// <summary>Size the order to at least this notional (e.g. a test that splits it into parts).</summary>
    public double TargetNotional { get; init; } = 0;
    /// <summary>Skip pairs whose smallest tradable lot (max of MinQty and StepSize, times the mark
    /// price) costs more than this, in quote units. A Depth Shots emulated 1 USDT order is rounded
    /// DOWN to the step by the core, so on okx INIT-USDT-SWAP (step 10, mark 0.23) it became 0 and
    /// nothing was placed (live 2026-12-21).</summary>
    public double MaxLotNotional { get; init; } = double.MaxValue;
    /// <summary>Skip dated (delivery) contracts listed under FUTURES, e.g. bybit "dogeusdt-01jan27", okx "BTC-USDT-261226".</summary>
    public bool PerpetualOnly { get; init; } = true;
    public int Limit { get; init; } = 10;
}

/// <summary>Live metrics the screen needs for one symbol (from LiveMarketMetrics).</summary>
public readonly record struct PairLiveMetrics(double Qav24h, double MarkPrice);

/// <summary>One pair that passed the screen, with the smallest order quantity it accepts.</summary>
public sealed record PairScreenCandidate
{
    public string Symbol { get; init; } = "";
    /// <summary>Lower-case symbol, as positions and the core key it (e.g. "nilusdt").</summary>
    public string SymbolLower { get; init; } = "";
    public string MarketType { get; init; } = "";
    public string Category { get; init; } = "";
    public double Qav24h { get; init; }
    public double MarkPrice { get; init; }
    public double MinQty { get; init; }
    public double StepSize { get; init; }
    public double MinNotional { get; init; }
    public double MinOrderQty { get; init; }
    public double MinOrderNotional { get; init; }
}

/// <summary>
/// Pure pair screen: joins the exchange-info pair list with the live market metrics
/// (24h quote volume, mark price) and returns the tradable pairs inside the window,
/// highest volume first, each with the minimum order quantity the exchange accepts.
/// </summary>
public static class PairScreener
{
    public static IReadOnlyList<PairScreenCandidate> Screen(
        IEnumerable<TradePairSnapshot> pairs,
        IReadOnlyDictionary<string, PairLiveMetrics> metricsBySymbol,
        PairScreenCriteria criteria)
    {
        HashSet<string> excluded = new HashSet<string>(
            criteria.ExcludeCategories.Select(NormalizeCategory).Where(c => c.Length > 0),
            StringComparer.Ordinal);
        string quote = (criteria.QuoteAsset ?? "").Trim().ToLowerInvariant();

        List<PairScreenCandidate> result = new List<PairScreenCandidate>();
        foreach (TradePairSnapshot p in pairs)
        {
            if (!p.IsTradable || p.Status != SymbolStatusType.TRADING)
            {
                continue;
            }
            if (quote.Length > 0 && !string.Equals(p.QuoteAsset, quote, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            if (criteria.PerpetualOnly && IsDatedContract(p.Symbol))
            {
                continue;
            }
            string category = NormalizeCategory(p.SymbolCategory);
            if (IsExcluded(category, excluded))
            {
                continue;
            }
            if (!metricsBySymbol.TryGetValue(p.Symbol.ToLowerInvariant(), out PairLiveMetrics m))
            {
                continue;
            }
            if (m.MarkPrice <= 0 || m.MarkPrice > criteria.MaxMarkPrice)
            {
                continue;
            }
            if (m.Qav24h < criteria.MinQav24h || m.Qav24h > criteria.MaxQav24h)
            {
                continue;
            }
            if (LotNotional(p.MinQty, p.StepSize, m.MarkPrice) > criteria.MaxLotNotional)
            {
                continue;
            }

            double minNotional = p.MinNotional > 0 ? p.MinNotional : criteria.FallbackMinNotional;
            double qty = MinOrderQty(p.MinQty, p.StepSize, minNotional, m.MarkPrice, criteria.NotionalBufferPct);
            if (criteria.TargetNotional > 0)
            {
                // Target notional is a floor on its own (no extra buffer on top).
                qty = Math.Max(qty, MinOrderQty(p.MinQty, p.StepSize, criteria.TargetNotional, m.MarkPrice, 0));
            }
            result.Add(new PairScreenCandidate
            {
                Symbol = p.Symbol.ToUpperInvariant(),
                SymbolLower = p.Symbol.ToLowerInvariant(),
                MarketType = p.MarketType.ToString(),
                Category = category,
                Qav24h = m.Qav24h,
                MarkPrice = m.MarkPrice,
                MinQty = p.MinQty,
                StepSize = p.StepSize,
                MinNotional = minNotional,
                MinOrderQty = qty,
                MinOrderNotional = Math.Round(qty * m.MarkPrice, 4),
            });
        }

        return result
            .OrderByDescending(c => c.Qav24h)
            .ThenBy(c => c.Symbol, StringComparer.Ordinal)
            .Take(Math.Max(1, criteria.Limit))
            .ToList();
    }

    /// <summary>
    /// Smallest quantity that satisfies both the lot-size minimum and the min-notional
    /// filter at <paramref name="markPrice"/>, padded by <paramref name="bufferPct"/>
    /// so a small price move between the screen and the order doesn't push it under,
    /// rounded UP to the step size.
    /// </summary>
    public static double MinOrderQty(double minQty, double stepSize, double minNotional, double markPrice, double bufferPct)
    {
        decimal qty = (decimal)Math.Max(minQty, 0);
        if (minNotional > 0 && markPrice > 0)
        {
            decimal byNotional = (decimal)minNotional * (1m + (decimal)Math.Max(bufferPct, 0) / 100m) / (decimal)markPrice;
            qty = Math.Max(qty, byNotional);
        }
        if (stepSize > 0)
        {
            decimal step = (decimal)stepSize;
            qty = Math.Ceiling(qty / step) * step;
        }
        return (double)qty;
    }

    /// <summary>Cost of the smallest quantity the exchange accepts (the larger of MinQty and
    /// StepSize) at <paramref name="markPrice"/>.</summary>
    public static double LotNotional(double minQty, double stepSize, double markPrice)
    {
        return Math.Max(Math.Max(minQty, 0), Math.Max(stepSize, 0)) * Math.Max(markPrice, 0);
    }

    /// <summary>
    /// A category is excluded when it equals an excluded name or is a regional variant
    /// of it: "equity" also covers Binance's "cn_equity", "hk_equity", "kr_equity", "tw_equity".
    /// </summary>
    public static bool IsExcluded(string category, IReadOnlyCollection<string> excluded)
    {
        foreach (string e in excluded)
        {
            if (category == e || category.EndsWith("_" + e, StringComparison.Ordinal))
            {
                return true;
            }
        }
        return false;
    }

    private static readonly System.Text.RegularExpressions.Regex DatedSuffix = new System.Text.RegularExpressions.Regex(
        @"-(\d{2}[a-z]{3}\d{2}|\d{6})$",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    /// <summary>True for a dated delivery contract: "-01jan27" (bybit) or "-261226" (okx).</summary>
    public static bool IsDatedContract(string symbol)
    {
        return DatedSuffix.IsMatch(symbol ?? "");
    }

    public static string NormalizeCategory(string? category)
    {
        return (category ?? "").Trim().ToLowerInvariant();
    }
}
