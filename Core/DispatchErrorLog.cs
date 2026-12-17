using System;
using System.Collections.Concurrent;

namespace MTTextClient.Core;

/// <summary>
/// Rate limiter for errors thrown while the SDK dispatches incoming events. The pump must
/// keep running, so these are caught — but they used to be swallowed silently. Each
/// distinct error is reported on its first occurrence and then every
/// <see cref="REPEAT_EVERY"/>th, so a hot loop cannot flood stderr.
/// <para>
/// An error is identified by its type + throw site (top stack frame), not its message:
/// messages often carry changing data (a missing key, a symbol, an id), which made every
/// occurrence a "new" error — logged each time and kept forever. Never-thrown exceptions
/// (no stack) fall back to type + message. At most <see cref="MAX_KEYS"/> distinct errors
/// are tracked; any further ones share one overflow bucket.
/// </para>
/// </summary>
public sealed class DispatchErrorLog
{
    public const int REPEAT_EVERY = 100;
    public const int MAX_KEYS = 256;
    public const string OVERFLOW_KEY = "(other dispatch errors)";
    private const int MAX_KEY_LENGTH = 200;

    private readonly ConcurrentDictionary<string, Int64> _seen = new ConcurrentDictionary<string, Int64>();

    /// <summary>Record one occurrence; returns its per-key count when it should be logged, else 0.</summary>
    public Int64 Record(Exception ex)
    {
        string key = RateKey(ex);
        if (!_seen.ContainsKey(key) && _seen.Count >= MAX_KEYS)
        {
            key = OVERFLOW_KEY;
        }
        Int64 count = _seen.AddOrUpdate(key, 1, (_, n) => n + 1);
        return count == 1 || count % REPEAT_EVERY == 0 ? count : 0;
    }

    /// <summary>Number of distinct errors tracked (bounded by <see cref="MAX_KEYS"/> + 1).</summary>
    public int DistinctCount => _seen.Count;

    /// <summary>Identity used for rate limiting: type + throw site, else type + message.</summary>
    public static string RateKey(Exception ex)
    {
        string frame = TopFrame(ex);
        if (frame.Length == 0)
        {
            return Key(ex);
        }
        string key = $"{ex.GetType().Name} @ {frame}";
        return key.Length > MAX_KEY_LENGTH ? key.Substring(0, MAX_KEY_LENGTH) : key;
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
