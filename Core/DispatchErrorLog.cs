using System;
using System.Collections.Concurrent;

namespace MTTextClient.Core;

/// <summary>
/// Rate limiter for errors thrown while the SDK dispatches incoming events. The pump must
/// keep running, so these are caught — but they used to be swallowed silently. Each
/// distinct error (type + message) is reported on its first occurrence and then every
/// <see cref="REPEAT_EVERY"/>th, so a hot loop cannot flood stderr.
/// </summary>
public sealed class DispatchErrorLog
{
    public const int REPEAT_EVERY = 100;
    private const int MAX_KEY_LENGTH = 200;

    private readonly ConcurrentDictionary<string, Int64> _seen = new ConcurrentDictionary<string, Int64>();

    /// <summary>Record one occurrence; returns its per-key count when it should be logged, else 0.</summary>
    public Int64 Record(Exception ex)
    {
        string key = Key(ex);
        Int64 count = _seen.AddOrUpdate(key, 1, (_, n) => n + 1);
        return count == 1 || count % REPEAT_EVERY == 0 ? count : 0;
    }

    public static string Key(Exception ex)
    {
        string key = $"{ex.GetType().Name}: {ex.Message}";
        return key.Length > MAX_KEY_LENGTH ? key.Substring(0, MAX_KEY_LENGTH) : key;
    }

    /// <summary>The first stack frame, so a log line points at the throwing handler.</summary>
    public static string TopFrame(Exception ex)
    {
        string? trace = ex.StackTrace;
        if (string.IsNullOrEmpty(trace))
        {
            return string.Empty;
        }
        int newline = trace.IndexOf('\n');
        return (newline < 0 ? trace : trace.Substring(0, newline)).Trim();
    }
}
