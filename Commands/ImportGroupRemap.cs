using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using MTShared.Network;
using MTShared.Types;

namespace MTTextClient.Commands;

/// <summary>
/// Finds the server-assigned id of an imported folder. The core gives a new folder
/// its own id (GetNextID in AddFolder) and only announces it in the next algorithm
/// list push, which on a remote core arrives ~650 ms after the request. The import
/// used to look once after a fixed 300 ms, missed it, and still saved that folder's
/// algorithms with the client-side id: algorithms in a folder that does not exist,
/// reported as "complete" (PR #69 review point 3).
/// <para>Public only because the test project has no InternalsVisibleTo.</para>
/// </summary>
public static class ImportGroupRemap
{
    public const int LOOKUP_TIMEOUT_MS = 3_000;
    public const int LOOKUP_POLL_MS = 100;

    /// <summary>The id of the folder named <paramref name="name"/> of <paramref name="type"/>, or null.</summary>
    public static long? FindGroupId(IEnumerable<AlgorithmGroupData> groups, string name, AlgorithmGroupType type)
    {
        foreach (AlgorithmGroupData g in groups)
        {
            if (g.name == name && g.groupType == type)
            {
                return g.id;
            }
        }
        return null;
    }

    /// <summary>Polls <paramref name="readGroups"/> until the folder appears or <paramref name="timeoutMs"/> passes.</summary>
    public static long? AwaitGroupId(Func<IReadOnlyList<AlgorithmGroupData>> readGroups, string name, AlgorithmGroupType type,
        int timeoutMs = LOOKUP_TIMEOUT_MS, int pollMs = LOOKUP_POLL_MS)
    {
        Stopwatch sw = Stopwatch.StartNew();
        while (true)
        {
            long? id = FindGroupId(readGroups(), name, type);
            if (id.HasValue || sw.ElapsedMilliseconds >= timeoutMs)
            {
                return id;
            }
            Thread.Sleep(pollMs);
        }
    }
}
