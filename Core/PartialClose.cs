using System;
using System.Collections.Generic;
using System.Linq;
using MTShared.Types;

namespace MTTextClient.Core;

/// <summary>Size and side of the order that closes part of a position.</summary>
public static class PartialClose
{
    /// <summary>
    /// Price distance between the two parts of a split TP/SL. The core moves the second
    /// part's TP and SL this far away (at 50 its stop loss sat about 60% below the price),
    /// so it is kept at about one tick.
    /// </summary>
    public const float SPLIT_OFFSET_PERCENT = 0.01f;

    /// <summary>
    /// The part of a split TP/SL to close: the smaller one, and of two equal ones the
    /// newer, which carries the shifted prices. Null when it is larger than
    /// <paramref name="maxQty"/>: never close more than was asked.
    /// </summary>
    public static long? PickPart(IEnumerable<(long Id, decimal Qty)> parts, decimal maxQty)
    {
        (long Id, decimal Qty) part = parts.OrderBy(p => p.Qty).ThenByDescending(p => p.Id).FirstOrDefault();
        return part.Qty > 0m && part.Qty <= maxQty ? part.Id : null;
    }

    /// <summary>
    /// <paramref name="percentage"/> of the position, rounded down to the pair's size
    /// step. Refused when that is below the smallest order the exchange takes.
    /// </summary>
    public static bool TryGetQuantity(
        decimal positionAmount, decimal percentage, decimal stepSize, decimal minQty,
        out decimal qty, out string? errorCode, out string? error)
    {
        errorCode = null;
        error = null;
        decimal wanted = Math.Abs(positionAmount) * percentage / 100m;
        qty = stepSize > 0m ? Math.Floor(wanted / stepSize) * stepSize : wanted;
        decimal smallest = Math.Max(minQty, stepSize);
        if (qty > 0m && qty >= smallest)
        {
            return true;
        }

        qty = 0m;
        errorCode = "close_size_too_small";
        error = FormattableString.Invariant(
            $"close_size_too_small: {percentage}% of {Math.Abs(positionAmount)} is {wanted}, below the smallest order size {smallest}.");
        return false;
    }

    /// <summary>A long is closed by a SELL, a short by a BUY. One-way accounts
    /// report BOTH, with a negative amount for a short.</summary>
    public static OrderSideType ClosingSide(PositionSide positionSide, decimal positionAmount)
    {
        if (positionSide == PositionSide.LONG)
        {
            return OrderSideType.SELL;
        }

        if (positionSide == PositionSide.SHORT)
        {
            return OrderSideType.BUY;
        }

        return positionAmount < 0m ? OrderSideType.BUY : OrderSideType.SELL;
    }
}
