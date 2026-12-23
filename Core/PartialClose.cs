using System;
using MTShared.Types;

namespace MTTextClient.Core;

/// <summary>Size and side of the order that closes part of a position.</summary>
public static class PartialClose
{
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
