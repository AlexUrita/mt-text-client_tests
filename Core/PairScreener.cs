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
    public int Limit { get; init; } = 10;
}

/// <summary>Live metrics the screen needs for one symbol (from LiveMarketMetrics).</summary>
public readonly record struct PairLiveMetrics(double Qav24h, double MarkPrice);

/// <summary>One pair that passed the screen, with the smallest order quantity it accepts.</summary>
public sealed record PairScreenCandidate
{
    public string Symbol { get; init; } = "";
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

            double qty = MinOrderQty(p.MinQty, p.StepSize, p.MinNotional, m.MarkPrice, criteria.NotionalBufferPct);
            result.Add(new PairScreenCandidate
            {
                Symbol = p.Symbol.ToUpperInvariant(),
                MarketType = p.MarketType.ToString(),
                Category = category,
                Qav24h = m.Qav24h,
                MarkPrice = m.MarkPrice,
                MinQty = p.MinQty,
                StepSize = p.StepSize,
                MinNotional = p.MinNotional,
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

    public static string NormalizeCategory(string? category)
    {
        return (category ?? "").Trim().ToLowerInvariant();
    }
}
