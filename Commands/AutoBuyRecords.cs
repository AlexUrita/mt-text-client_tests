using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using MTShared.Network;
using MTShared.Types;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace MTTextClient.Commands;

/// <summary>
/// AutoBuy arguments and read-back checks.
/// <para>Public only because the test project has no InternalsVisibleTo.</para>
/// </summary>
public static class AutoBuyRecords
{
    /// <summary>Reads one AutoBuy, a list, or { "autoBuys": [...] } for SAVE; null with <paramref name="error"/> set when refused.</summary>
    public static List<AutoBuyInfoData>? ParseForSave(string? json, out string? error)
    {
        error = null;
        List<AutoBuyInfoData> records;
        try
        {
            JToken root = JToken.Parse(json ?? string.Empty);
            JToken source = root is JObject wrapper && wrapper["autoBuys"] != null ? wrapper["autoBuys"]! : root;
            if (source is JArray array)
            {
                records = array.Select(ToRecord).ToList();
            }
            else
            {
                records = new List<AutoBuyInfoData> { ToRecord(source) };
            }
        }
        catch (Exception ex) when (ex is JsonException || ex is ArgumentException || ex is FormatException || ex is OverflowException)
        {
            error = ex.Message;
            return null;
        }

        if (records.Count == 0)
        {
            error = "no AutoBuy given";
            return null;
        }
        error = records.Select(Validate).FirstOrDefault(e => e != null);
        return error == null ? records : null;
    }

    private static AutoBuyInfoData ToRecord(JToken token)
    {
        if (token is not JObject obj)
        {
            throw new JsonException("each AutoBuy must be a JSON object");
        }
        // CopyFrom lower-cases the assets, as the native client does before sending.
        return new AutoBuyInfoData(obj.ToObject<AutoBuyInfoData>()!);
    }

    private static string? Validate(AutoBuyInfoData a)
    {
        if (string.IsNullOrWhiteSpace(a.name))
        {
            return "an AutoBuy needs a name";
        }
        if (a.marketType == MarketType.UNKNOWN || !Enum.IsDefined(typeof(MarketType), a.marketType))
        {
            return "an AutoBuy needs a marketType (e.g. SPOT)";
        }
        if (string.IsNullOrWhiteSpace(a.buyAsset) || string.IsNullOrWhiteSpace(a.paymentAsset))
        {
            return "an AutoBuy needs buyAsset and paymentAsset";
        }
        if (a.buyAmount <= 0)
        {
            return "buyAmount must be greater than 0";
        }
        if (a.checkIntervalMs < AutoBuyInfoData.MIN_CHECK_INTERVAL_MS)
        {
            return $"checkIntervalMs must be at least {AutoBuyInfoData.MIN_CHECK_INTERVAL_MS}";
        }
        return null;
    }

    /// <summary>
    /// AutoBuy ids from "12", "12,34", [12,34], {"id":12} or {"autoBuyIds":[12]}. Empty when the
    /// text holds anything that is not a positive id: a partly understood list must not act on
    /// the part that parsed. <paramref name="applyToAll"/> reports the vendor's account-wide flag.
    /// </summary>
    public static List<long> ParseIds(string? text, out bool applyToAll)
    {
        applyToAll = false;
        string trimmed = (text ?? string.Empty).Trim();
        if (!trimmed.StartsWith('{') && !trimmed.StartsWith('['))
        {
            return ParseAll(trimmed.Split(',').Select(p => p.Trim()));
        }

        JToken root;
        try
        {
            root = JToken.Parse(trimmed);
        }
        catch (JsonException)
        {
            return new List<long>();
        }
        if (root is JObject obj)
        {
            JToken? all = obj.GetValue("applyToAll", StringComparison.OrdinalIgnoreCase);
            applyToAll = all != null && all.Type != JTokenType.Null
                && !string.Equals(all.ToString(), "false", StringComparison.OrdinalIgnoreCase);
            root = obj["autoBuyIds"] ?? new JArray(obj);
        }
        IEnumerable<JToken> items = root is JArray array ? array : new[] { root };
        return ParseAll(items.Select(i => i is JObject o ? o["id"]?.ToString() : i.ToString()));
    }

    private static List<long> ParseAll(IEnumerable<string?> parts)
    {
        List<long> ids = new List<long>();
        foreach (string? part in parts)
        {
            if (!long.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out long id) || id <= 0)
            {
                return new List<long>();
            }
            if (!ids.Contains(id))
            {
                ids.Add(id);
            }
        }
        return ids;
    }

    /// <summary>
    /// The core's ids for the saved records: an updated record keeps its id, a new one gets an id
    /// from the core (a supplied one is ignored) and is matched by its settings. Null until all are there.
    /// </summary>
    public static List<long>? FindSaved(IReadOnlyCollection<long> beforeIds, IReadOnlyList<AutoBuyInfoData> after,
        IReadOnlyList<AutoBuyInfoData> saved)
    {
        List<long> ids = new List<long>();
        foreach (AutoBuyInfoData record in saved)
        {
            bool isUpdate = beforeIds.Contains(record.id);
            AutoBuyInfoData? match = after.FirstOrDefault(a => !ids.Contains(a.id) && SameSettings(a, record)
                && (isUpdate ? a.id == record.id : !beforeIds.Contains(a.id)));
            if (match == null)
            {
                return null;
            }
            ids.Add(match.id);
        }
        return ids;
    }

    private static bool SameSettings(AutoBuyInfoData a, AutoBuyInfoData b)
    {
        return a.name == b.name && a.marketType == b.marketType
            && string.Equals(a.buyAsset, b.buyAsset, StringComparison.OrdinalIgnoreCase)
            && string.Equals(a.paymentAsset, b.paymentAsset, StringComparison.OrdinalIgnoreCase)
            && a.buyAmount == b.buyAmount && a.minimumBalance == b.minimumBalance
            && a.checkIntervalMs == b.checkIntervalMs && a.isRunning == b.isRunning;
    }

    /// <summary>True when a fresh list shows what the action asked for on every id.</summary>
    public static bool InState(AutoBuyRequestData.RequestActionType action, IReadOnlyList<AutoBuyInfoData> list, IReadOnlyCollection<long> ids)
    {
        if (action == AutoBuyRequestData.RequestActionType.DELETE)
        {
            return list.All(a => !ids.Contains(a.id));
        }
        bool running = action == AutoBuyRequestData.RequestActionType.START;
        return ids.All(id => list.Any(a => a.id == id && a.isRunning == running));
    }
}
