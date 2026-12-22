using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using MTShared.Network;
using MTShared.Types;

namespace MTTextClient.Core;

/// <summary>One event received on the AutoBuy subscription.</summary>
public sealed class AutoBuyEntry
{
    public string ProfileName { get; }
    public string ActionType { get; }
    /// <summary>The AutoBuy the event is about; null for list and asset-pair events.</summary>
    public long? AutoBuyId { get; }
    public DateTime ReceivedAtUtc { get; }

    public AutoBuyEntry(string profileName, string actionType, long? autoBuyId)
    {
        ProfileName = profileName;
        ActionType = actionType;
        AutoBuyId = autoBuyId;
        ReceivedAtUtc = DateTime.UtcNow;
    }
}

/// <summary>
/// The AutoBuys saved on the core, keyed by the core's id: a complete list on subscribe
/// (SUBSCRIBED), then ADDED / UPDATED / DELETED events. The store used to keep only the class
/// name of each event, so no id was visible and start / stop / delete could not name a record.
/// </summary>
public sealed class AutoBuyStore
{
    private const int MAX_ENTRIES = 200;

    private readonly object _gate = new object();
    private readonly ConcurrentQueue<AutoBuyEntry> _entries = new ConcurrentQueue<AutoBuyEntry>();
    private readonly Dictionary<long, AutoBuyInfoData> _records = new Dictionary<long, AutoBuyInfoData>();
    private Dictionary<MarketType, int> _pairCounts = new Dictionary<MarketType, int>();

    public IReadOnlyList<AutoBuyInfoData> Records
    {
        get { lock (_gate) { return _records.Values.OrderBy(a => a.id).ToList(); } }
    }

    /// <summary>Number of asset pairs the core offers, per market.</summary>
    public IReadOnlyDictionary<MarketType, int> PairCounts
    {
        get { lock (_gate) { return new Dictionary<MarketType, int>(_pairCounts); } }
    }

    /// <summary>Apply one event to the list; returns the id it is about, or null for list and asset-pair events.</summary>
    public long? Apply(AutoBuyResultData? data)
    {
        lock (_gate)
        {
            switch (data)
            {
                case AutoBuyResultSubscribedData list:
                    _records.Clear();
                    if (list.autoBuyInfoList?.autoBuys != null)
                    {
                        foreach (AutoBuyInfoData info in list.autoBuyInfoList.autoBuys.Values)
                        {
                            _records[info.id] = info;
                        }
                    }
                    SetPairs(list.autoBuyAssetPairLists?.Values);
                    return null;

                case AutoBuyResultAddedData added when added.autoBuyInfo != null:
                    _records[added.autoBuyInfo.id] = added.autoBuyInfo;
                    return added.autoBuyInfo.id;

                case AutoBuyResultUpdatedData updated when updated.autoBuyInfo != null:
                    _records[updated.autoBuyInfo.id] = updated.autoBuyInfo;
                    return updated.autoBuyInfo.id;

                case AutoBuyResultDeletedData deleted:
                    _records.Remove(deleted.autoBuyId);
                    return deleted.autoBuyId;

                case AutoBuyResultAssetPairsData pairs:
                    SetPairs(pairs.autoBuyAssetPairLists?.Values);
                    return null;

                default:
                    return null;
            }
        }
    }

    private void SetPairs(IEnumerable<AutoBuyAssetPairListData>? lists)
    {
        if (lists == null)
        {
            return;
        }
        Dictionary<MarketType, int> counts = new Dictionary<MarketType, int>();
        foreach (AutoBuyAssetPairListData list in lists)
        {
            counts[list.MarketType] = list.autoBuys?.Count ?? 0;
        }
        _pairCounts = counts;
    }

    public void Add(AutoBuyEntry entry)
    {
        _entries.Enqueue(entry);
        while (_entries.Count > MAX_ENTRIES)
        {
            _entries.TryDequeue(out _);
        }
    }

    public IReadOnlyList<AutoBuyEntry> GetRecent(int count)
    {
        AutoBuyEntry[] all = _entries.ToArray();
        return all.Skip(Math.Max(0, all.Length - count)).ToArray();
    }

    public void Clear()
    {
        while (_entries.TryDequeue(out _)) { }
        lock (_gate)
        {
            _records.Clear();
            _pairCounts = new Dictionary<MarketType, int>();
        }
    }

    public int Count => _entries.Count;
}
