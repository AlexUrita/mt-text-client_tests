using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using MTShared.Network;

namespace MTTextClient.Commands;

/// <summary>
/// Index parsing and read-back checks for auto-stop writes.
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
    public static bool SameSettings(AutoStopBaseData expected, AutoStopBaseData actual)
    {
        return AutoStopSettings.From(expected) == AutoStopSettings.From(actual);
    }

    /// <summary>The id of an entry that was not there before and matches the added settings, or null.</summary>
    public static long? FindAdded(IReadOnlyCollection<long> beforeIds, IEnumerable<AutoStopBaseData> after,
        AutoStopBaseData expected)
    {
        AutoStopSettings asked = AutoStopSettings.From(expected);
        foreach (AutoStopBaseData a in after)
        {
            if (!beforeIds.Contains(a.id) && AutoStopSettings.From(a) == asked with { Id = a.id })
            {
                return a.id;
            }
        }
        return null;
    }

    /// <summary>True when every id in <paramref name="ids"/> is present with isRunning == <paramref name="running"/>.</summary>
    public static bool AllInState(IEnumerable<AutoStopBaseData> after, IReadOnlyCollection<long> ids, bool running)
    {
        Dictionary<long, AutoStopBaseData> byId = after.ToDictionary(a => a.id);
        return ids.All(id => byId.TryGetValue(id, out AutoStopBaseData? a) && a.isRunning == running);
    }
}
