using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using MTShared.Network;
using MTShared.Structs;
using MTShared.Triggers.ActionInfo;
using Newtonsoft.Json;

namespace MTTextClient.Core;

/// <summary>One push received on the triggers subscription (kind and record count, not the payload).</summary>
public sealed class TriggerEntry
{
    public string ProfileName { get; }
    public string EventType { get; }
    public int RecordCount { get; }
    public DateTime ReceivedAtUtc { get; }

    public TriggerEntry(string profileName, string eventType, int recordCount)
    {
        ProfileName = profileName;
        EventType = eventType;
        RecordCount = recordCount;
        ReceivedAtUtc = DateTime.UtcNow;
    }
}

/// <summary>
/// The triggers saved on the core. Every push on the triggers subscription is a
/// <see cref="TriggerRequestData"/> whose <c>dataJson</c> holds one COMPLETE list, told
/// apart by its action type exactly as the native client does: GROUP_SOURCE = folders,
/// TRIGGER_SOURCE = trigger keys, anything else = the saved triggers. The store used to
/// keep only the class name of the push, so no trigger id was ever visible.
/// </summary>
public sealed class TriggerStore
{
    private const int MAX_ENTRIES = 200;

    private readonly object _gate = new object();
    private readonly ConcurrentQueue<TriggerEntry> _entries = new ConcurrentQueue<TriggerEntry>();
    private List<TriggerActionRecord> _records = new List<TriggerActionRecord>();
    private List<TriggerActionGroupRecord> _groups = new List<TriggerActionGroupRecord>();
    private List<TriggerSourceKey> _sources = new List<TriggerSourceKey>();

    public IReadOnlyList<TriggerActionRecord> Records
    {
        get { lock (_gate) { return _records.OrderBy(r => r.id).ToList(); } }
    }

    public IReadOnlyList<TriggerActionGroupRecord> Groups
    {
        get { lock (_gate) { return _groups.OrderBy(g => g.id).ToList(); } }
    }

    public IReadOnlyList<TriggerSourceKey> Sources
    {
        get { lock (_gate) { return _sources.ToList(); } }
    }

    /// <summary>
    /// Apply one push. Returns the kind that was applied, or null when the payload is not a
    /// readable list (the previous list is kept; an unreadable push must not look like "no triggers").
    /// </summary>
    public string? Apply(TriggerRequestData? data)
    {
        if (data == null)
        {
            return null;
        }

        try
        {
            switch (data.actionType)
            {
                case TriggerRequestData.ActionType.GROUP_SOURCE:
                {
                    List<TriggerActionGroupRecord> groups = ReadList<TriggerActionGroupRecord>(data.dataJson);
                    lock (_gate) { _groups = groups; }
                    return KIND_GROUPS;
                }
                case TriggerRequestData.ActionType.TRIGGER_SOURCE:
                {
                    List<TriggerSourceKey> sources = ReadList<TriggerSourceKey>(data.dataJson);
                    lock (_gate) { _sources = sources; }
                    return KIND_SOURCES;
                }
                default:
                {
                    List<TriggerActionRecord> records = ReadList<TriggerActionRecord>(data.dataJson);
                    lock (_gate) { _records = records; }
                    return KIND_TRIGGERS;
                }
            }
        }
        catch (Exception ex) when (ex is JsonException || ex is NotImplementedException)
        {
            return null;
        }
    }

    public const string KIND_TRIGGERS = "TRIGGERS";
    public const string KIND_GROUPS = "GROUPS";
    public const string KIND_SOURCES = "SOURCES";

    public int CountOf(string kind)
    {
        lock (_gate)
        {
            return kind switch
            {
                KIND_TRIGGERS => _records.Count,
                KIND_GROUPS => _groups.Count,
                KIND_SOURCES => _sources.Count,
                _ => 0,
            };
        }
    }

    public void Add(TriggerEntry entry)
    {
        _entries.Enqueue(entry);
        while (_entries.Count > MAX_ENTRIES)
        {
            _entries.TryDequeue(out _);
        }
    }

    public IReadOnlyList<TriggerEntry> GetRecent(int count)
    {
        TriggerEntry[] all = _entries.ToArray();
        return all.Skip(Math.Max(0, all.Length - count)).ToArray();
    }

    public void Clear()
    {
        while (_entries.TryDequeue(out _)) { }
        lock (_gate)
        {
            _records = new List<TriggerActionRecord>();
            _groups = new List<TriggerActionGroupRecord>();
            _sources = new List<TriggerSourceKey>();
        }
    }

    public int Count => _entries.Count;

    private static List<T> ReadList<T>(string? json)
    {
        return JsonConvert.DeserializeObject<List<T>>(json ?? string.Empty) ?? new List<T>();
    }
}
