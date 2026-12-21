using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using MTShared.Network;

namespace MTTextClient.Commands;

/// <summary>
/// Index parsing and read-back checks for balance auto-stop writes.
///
/// Live 2026-12-21 (all 3 servers): the MCP lowering turned a non-numeric index into 0
/// for edit / delete and into "every auto-stop" for start / stop, and every write
/// reported success after a refresh without comparing anything. The native client also
/// sends these requests without a reply and updates only on the core's pushed
/// added / updated / removed events, so a fresh list is the confirmation.
/// </summary>
public static class AutoStopWriteCheck
{
    /// <summary>A list index: digits only (no sign, no spaces), parsed invariantly.</summary>
    public static bool TryParseIndex(string? text, out int index)
    {
        index = -1;
        return !string.IsNullOrEmpty(text)
            && int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out index);
    }

    /// <summary>True when <paramref name="actual"/> carries every setting the write asked for.</summary>
    public static bool SameSettings(AutoStopOnBalanceData expected, AutoStopOnBalanceData actual)
    {
        return expected.id == actual.id
            && SameText(expected.name, actual.name)
            && expected.marketType == actual.marketType
            && string.Equals(expected.quoteAsset ?? "", actual.quoteAsset ?? "", StringComparison.OrdinalIgnoreCase)
            && SameText(expected.stopKeywords, actual.stopKeywords)
            && expected.excludeStopKeywords == actual.excludeStopKeywords
            && expected.panicSellEnabled == actual.panicSellEnabled
            && expected.isRunning == actual.isRunning
            && SameThreshold(expected.maxLossThreshold, actual.maxLossThreshold);
    }

    /// <summary>The id of an entry that was not there before and matches the added settings, or null.</summary>
    public static long? FindAdded(IReadOnlyCollection<long> beforeIds, IEnumerable<AutoStopOnBalanceData> after,
        AutoStopOnBalanceData expected)
    {
        foreach (AutoStopOnBalanceData a in after)
        {
            if (beforeIds.Contains(a.id))
            {
                continue;
            }
            AutoStopOnBalanceData probe = new AutoStopOnBalanceData(expected) { id = a.id };
            if (SameSettings(probe, a))
            {
                return a.id;
            }
        }
        return null;
    }

    /// <summary>True when every id in <paramref name="ids"/> is present with isRunning == <paramref name="running"/>.</summary>
    public static bool AllInState(IEnumerable<AutoStopOnBalanceData> after, IReadOnlyCollection<long> ids, bool running)
    {
        Dictionary<long, AutoStopOnBalanceData> byId = after.ToDictionary(a => a.id);
        return ids.All(id => byId.TryGetValue(id, out AutoStopOnBalanceData? a) && a.isRunning == running);
    }

    private static bool SameText(string? a, string? b) => string.Equals(a ?? "", b ?? "", StringComparison.Ordinal);

    private static bool SameThreshold(ToggleDoubleValueData a, ToggleDoubleValueData b)
    {
        return a.toggle == b.toggle && Math.Abs(a.value - b.value) < 1e-9;
    }
}
