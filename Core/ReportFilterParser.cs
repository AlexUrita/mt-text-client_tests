using System;
using System.Collections.Generic;
using System.Linq;
using MTShared.Types;

namespace MTTextClient.Core;

/// <summary>The enum filters of one reports request. Null means "no filter".</summary>
public sealed record ReportFilters(
    List<ReportClosedByType>? ClosedBy,
    List<MarketType>? Markets,
    List<OrderSideType>? Sides,
    TradeModeType Mode);

/// <summary>
/// The single parser for the reports filters (closed_by, market, side, mode),
/// shared by the CLI, export/store and MCP query paths.
///
/// <para>A name that is not recognised is refused. Both paths used to skip it,
/// so a typo returned every trade as if it had matched the filter.</para>
/// </summary>
public static class ReportFilterParser
{
    private static readonly Dictionary<string, ReportClosedByType> CLOSED_BY_SHORT_NAMES =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["TP"] = ReportClosedByType.TAKE_PROFIT,
            ["SL"] = ReportClosedByType.STOP_LOSS,
            ["TS"] = ReportClosedByType.TRAILING_STOP,
            ["LIQ"] = ReportClosedByType.LIQUIDATION,
            ["PANIC"] = ReportClosedByType.PANIC_SELL,
            ["AUTO"] = ReportClosedByType.AUTO_STOP,
            ["FUNDING"] = ReportClosedByType.FUNDING_FEE,
            ["LICENSE"] = ReportClosedByType.LICENSE_AUTO_STOP,
        };

    private static readonly Dictionary<string, TradeModeType> MODE_SHORT_NAMES =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["EMU"] = TradeModeType.EMULATED,
        };

    public static bool TryParse(
        string? closedBy,
        string? market,
        string? side,
        string? mode,
        out ReportFilters filters,
        out string? errorCode,
        out string? error)
    {
        filters = new ReportFilters(null, null, null, TradeModeType.UNKNOWN);

        if (!TryParseList(closedBy, "closed_by", CLOSED_BY_SHORT_NAMES, out List<ReportClosedByType>? reasons, out errorCode, out error)
            || !TryParseList(market, "market", null, out List<MarketType>? markets, out errorCode, out error)
            || !TryParseList(side, "side", null, out List<OrderSideType>? sides, out errorCode, out error)
            || !TryParseList(mode, "mode", MODE_SHORT_NAMES, out List<TradeModeType>? modes, out errorCode, out error))
        {
            return false;
        }

        if (modes != null && modes.Distinct().Count() > 1)
        {
            errorCode = "invalid_mode";
            error = $"invalid_mode: '{mode}' names more than one mode. Omit mode for both.";
            return false;
        }

        filters = new ReportFilters(reasons, markets, sides, modes == null ? TradeModeType.UNKNOWN : modes[0]);
        return true;
    }

    private static bool TryParseList<T>(
        string? raw,
        string filterName,
        Dictionary<string, T>? shortNames,
        out List<T>? values,
        out string? errorCode,
        out string? error)
        where T : struct, Enum
    {
        values = null;
        errorCode = null;
        error = null;

        if (string.IsNullOrWhiteSpace(raw))
        {
            return true;
        }

        string[] names = Enum.GetNames<T>().Where(n => n != "UNKNOWN").ToArray();
        var result = new List<T>();
        foreach (string part in raw.Split(','))
        {
            string token = part.Trim();
            if (token.Length == 0)
            {
                continue;
            }

            if (shortNames != null && shortNames.TryGetValue(token, out T aliased))
            {
                result.Add(aliased);
                continue;
            }

            // By name only: Enum.TryParse would also take a bare number.
            string? name = names.FirstOrDefault(n => string.Equals(n, token, StringComparison.OrdinalIgnoreCase));
            if (name == null)
            {
                errorCode = $"invalid_{filterName}";
                error = $"{errorCode}: '{token}' is not a known {filterName} filter. Allowed: " +
                        string.Join("|", (shortNames?.Keys ?? Enumerable.Empty<string>()).Concat(names)) + ".";
                return false;
            }

            result.Add(Enum.Parse<T>(name));
        }

        if (result.Count == 0)
        {
            errorCode = $"invalid_{filterName}";
            error = $"{errorCode}: '{raw}' names no {filterName} filter.";
            return false;
        }

        values = result;
        return true;
    }
}
