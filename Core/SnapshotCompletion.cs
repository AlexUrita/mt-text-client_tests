using System;
using System.Collections.Generic;
using MTShared.Network;
using MTShared.Types;

namespace MTTextClient.Core;

/// <summary>
/// Decides when a transient UDS read (orders / account info) has everything it needs,
/// so the post-first-drop grace window can end early instead of always sleeping it out.
///
/// Measured live (2026-12-21, binance/bybit/okx servers):
///   - AccountInfoData: exactly one drop per market (binance SPOT+FUTURES+DELIVERY,
///     bybit/okx SPOT+FUTURES), normally within 15–60 ms of the first.
///   - OrderListData: open orders arrive in one small drop per market in the first wave.
///     Pages of 100 closed orders (CANCELED/REMOVED/TRIGGERED, plus a FILLED list) may
///     follow in a second wave; a full page means more are coming. Binance never sent
///     DELIVERY order lists, and the native bot client skips DELIVERY too.
/// A market that never replies leaves the read on the old full grace window.
/// </summary>
public static class SnapshotCompletion
{
    public const Int32 ORDER_PAGE_SIZE = 100;

    private static readonly MarketType[] SPOT_FUTURES = { MarketType.SPOT, MarketType.FUTURES };
    private static readonly MarketType[] SPOT_FUTURES_DELIVERY = { MarketType.SPOT, MarketType.FUTURES, MarketType.DELIVERY };

    /// <summary>Markets that must each have replied before the read may end early, or
    /// null when this exchange / message type has no known set (keep the full grace).</summary>
    public static IReadOnlyCollection<MarketType>? ExpectedMarkets(ExchangeType exchange, NetworkMessageType msgType)
    {
        if (msgType == NetworkMessageType.UDS_ACCOUNT_INFO_RESULT)
        {
            switch (exchange)
            {
                case ExchangeType.BINANCE:
                    return SPOT_FUTURES_DELIVERY;
                case ExchangeType.BYBIT:
                case ExchangeType.OKX:
                    return SPOT_FUTURES;
                default:
                    return null;
            }
        }

        if (msgType == NetworkMessageType.UDS_ORDER_LIST_RESULT)
        {
            switch (exchange)
            {
                case ExchangeType.BINANCE:
                case ExchangeType.BYBIT:
                case ExchangeType.OKX:
                    return SPOT_FUTURES;
                default:
                    return null;
            }
        }

        return null;
    }

    /// <summary>Page size that signals "more pages follow" for this message type, or 0
    /// when the type is not paged.</summary>
    public static Int32 PageSize(NetworkMessageType msgType)
    {
        return msgType == NetworkMessageType.UDS_ORDER_LIST_RESULT ? ORDER_PAGE_SIZE : 0;
    }

    /// <summary>True when every expected market has replied and, for a paged type, the
    /// latest drop of each expected market is not a full page.</summary>
    public static bool IsComplete(IReadOnlyCollection<MarketType>? expected,
        IReadOnlyDictionary<MarketType, Int32> lastCountByMarket, Int32 pageSize)
    {
        if (expected == null || expected.Count == 0)
        {
            return false;
        }

        foreach (MarketType market in expected)
        {
            if (!lastCountByMarket.TryGetValue(market, out Int32 lastCount))
            {
                return false;
            }
            if (pageSize > 0 && lastCount >= pageSize)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Market and item count of a drop, when the type carries them.</summary>
    public static bool TryDescribe(NetworkData data, out MarketType market, out Int32 count)
    {
        switch (data)
        {
            case OrderListData orders:
                market = orders.marketType;
                count = orders.orders?.Count ?? 0;
                return true;
            case AccountInfoData info:
                market = info.marketType;
                count = 1;
                return true;
            default:
                market = MarketType.UNKNOWN;
                count = 0;
                return false;
        }
    }
}
