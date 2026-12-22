using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using MTShared.Network;
using MTShared.Triggers.ActionInfo;
using MTShared.Triggers.Info;
using MTShared.Types;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace MTTextClient.Commands;

/// <summary>
/// Trigger arguments and requests. The native client sends SAVE / DELETE / START / STOP as a
/// JSON LIST of full <see cref="TriggerActionRecord"/>s, with the trigger's name when there is
/// one record and <c>isSelectedList</c> when there are several; this client used to forward the
/// caller's text unchanged with neither.
/// <para>Public only because the test project has no InternalsVisibleTo.</para>
/// </summary>
public static class TriggerRecords
{
    /// <summary>Reads one trigger or a list of triggers for SAVE; null with <paramref name="error"/> set when refused.</summary>
    public static List<TriggerActionRecord>? ParseForSave(string? json, out string? error)
    {
        error = null;
        JToken root;
        try
        {
            root = JToken.Parse(json ?? string.Empty);
        }
        catch (JsonException ex)
        {
            error = $"not valid JSON: {ex.Message}";
            return null;
        }

        List<JToken> items = root is JArray array ? array.ToList() : new List<JToken> { root };
        if (items.Count == 0)
        {
            error = "no trigger given";
            return null;
        }

        List<TriggerActionRecord> records = new List<TriggerActionRecord>();
        foreach (JToken item in items)
        {
            if (item is not JObject obj)
            {
                error = "each trigger must be a JSON object";
                return null;
            }

            error = NormalizeTypes(obj, "filters", nameof(TriggerInfoFilter.TriggerType), typeof(TriggerType))
                ?? NormalizeTypes(obj, "actions", nameof(TriggerActionInfo.TriggerActionType), typeof(TriggerActionType));
            if (error != null)
            {
                return null;
            }

            TriggerActionRecord? record;
            try
            {
                record = obj.ToObject<TriggerActionRecord>();
            }
            catch (Exception ex) when (ex is JsonException || ex is ArgumentException || ex is FormatException || ex is OverflowException)
            {
                error = ex.Message;
                return null;
            }
            if (record == null || string.IsNullOrWhiteSpace(record.name))
            {
                error = "a trigger needs a name";
                return null;
            }
            records.Add(record);
        }
        return records;
    }

    /// <summary>
    /// The vendor converters pick the filter / action class from a NUMERIC type field and turn a
    /// missing one into an empty UNKNOWN record. Accept the enum name too, refuse a missing or unknown type.
    /// </summary>
    private static string? NormalizeTypes(JObject record, string listName, string typeField, Type enumType)
    {
        JToken? list = record.GetValue(listName, StringComparison.OrdinalIgnoreCase);
        if (list is not JArray array || array.Count == 0)
        {
            return $"a trigger needs at least one entry in '{listName}'";
        }
        foreach (JToken entry in array)
        {
            if (entry is not JObject obj)
            {
                return $"each entry in '{listName}' must be a JSON object";
            }
            string text = obj[typeField]?.ToString() ?? string.Empty;
            bool known = Enum.TryParse(enumType, text, true, out object? value)
                && Enum.IsDefined(enumType, value!) && Convert.ToInt32(value, CultureInfo.InvariantCulture) != 0;
            if (!known)
            {
                string names = string.Join(", ", Enum.GetNames(enumType).Skip(1));
                return $"'{listName}' entry has {typeField} '{text}'; expected one of {names}";
            }
            obj[typeField] = Convert.ToInt32(value, CultureInfo.InvariantCulture);
        }
        return null;
    }

    /// <summary>
    /// Trigger ids from "12", "12,34", [12,34], {"id":12} or a list of such objects.
    /// Empty when the text holds anything that is not a positive id: a partly understood
    /// list must not act on the part that parsed.
    /// </summary>
    public static List<long> ParseIds(string? text)
    {
        string trimmed = (text ?? string.Empty).Trim();
        if (trimmed.StartsWith('{') || trimmed.StartsWith('['))
        {
            JToken root;
            try
            {
                root = JToken.Parse(trimmed);
            }
            catch (JsonException)
            {
                return new List<long>();
            }
            IEnumerable<JToken> items = root is JArray array ? array : new[] { root };
            return ParseAll(items.Select(i => i is JObject o ? o["id"]?.ToString() : i.ToString()));
        }
        return ParseAll(trimmed.Split(',').Select(p => p.Trim()));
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

    /// <summary>The request the native client sends for these records (none = a start-all / stop-all).</summary>
    public static TriggerRequestData BuildRequest(TriggerRequestData.ActionType action, IReadOnlyList<TriggerActionRecord> records)
    {
        return new TriggerRequestData
        {
            actionType = action,
            dataJson = records.Count == 0 ? string.Empty : JsonConvert.SerializeObject(records),
            triggerName = records.Count == 1 ? records[0].name : null,
            isSelectedList = records.Count > 1,
        };
    }

    /// <summary>
    /// The core's ids for the saved records: an updated record keeps its id, a new one is the
    /// entry with the same name that was not there before. Null until every record is there.
    /// </summary>
    public static List<long>? FindSaved(IReadOnlyCollection<long> beforeIds, IReadOnlyList<TriggerActionRecord> after,
        IReadOnlyList<TriggerActionRecord> saved)
    {
        List<long> ids = new List<long>();
        foreach (TriggerActionRecord record in saved)
        {
            TriggerActionRecord? match = after.FirstOrDefault(a => a.name == record.name
                && a.isEnabled == record.isEnabled && !ids.Contains(a.id)
                && (record.id != 0 ? a.id == record.id : !beforeIds.Contains(a.id)));
            if (match == null)
            {
                return null;
            }
            ids.Add(match.id);
        }
        return ids;
    }
}
