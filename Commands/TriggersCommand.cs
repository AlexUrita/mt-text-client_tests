using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading;
using MTShared.Network;
using MTShared.Triggers.ActionInfo;
using MTTextClient.Core;

namespace MTTextClient.Commands;

/// <summary>
/// Triggers saved on the core: list, save, start, stop, delete.
/// Every write is judged by the core's success flag AND a fresh list from the core; the reply
/// text is often empty.
/// </summary>
public sealed class TriggersCommand : ICommand
{
    private const int READBACK_MS = 5_000;
    private const int READBACK_POLL_MS = 250;
    private const int DEFAULT_EVENT_COUNT = 20;

    private readonly ConnectionManager _manager;

    public string Name => "triggers";
    public string Description => "Manage conditional triggers (list, save, start, stop, delete)";
    public string Usage => "triggers <list|subscribe|unsubscribe|save|delete|start|stop|start-all|stop-all> [json|ids] [--confirm] [@profile]";

    public TriggersCommand(ConnectionManager manager)
    {
        _manager = manager;
    }

    public CommandResult Execute(string[] args)
    {
        string? targetProfile = null;
        bool confirmed = false;
        List<string> cleanArgs = new List<string>();
        foreach (string arg in args)
        {
            if (arg.StartsWith('@'))
            {
                targetProfile = arg[1..];
            }
            else if (arg == "--confirm")
            {
                confirmed = true;
            }
            else
            {
                cleanArgs.Add(arg);
            }
        }

        if (cleanArgs.Count < 1)
        {
            return CommandResult.Fail("Usage: " + Usage);
        }

        string sub = cleanArgs[0].ToLowerInvariant();
        string payload = string.Join(" ", cleanArgs.Skip(1));

        // Arguments are refused before a connection is looked up: nothing is sent for a bad call.
        switch (sub)
        {
            case "list":
                return WithConnection(targetProfile, conn => ListTriggers(conn, cleanArgs));
            case "subscribe":
                return WithConnection(targetProfile, Subscribe);
            case "unsubscribe":
                return WithConnection(targetProfile, Unsubscribe);
            case "save":
                return Save(payload, targetProfile);
            case "delete":
                return ById(TriggerRequestData.ActionType.DELETE_ACTION, payload, targetProfile);
            case "start":
                return ById(TriggerRequestData.ActionType.START_ACTION, payload, targetProfile);
            case "stop":
                return ById(TriggerRequestData.ActionType.STOP_ACTION, payload, targetProfile);
            case "start-all":
                return All(TriggerRequestData.ActionType.START_ALL_ACTIONS, confirmed, targetProfile);
            case "stop-all":
                return All(TriggerRequestData.ActionType.STOP_ALL_ACTIONS, confirmed, targetProfile);
            default:
                return CommandResult.Fail($"Unknown subcommand: {sub}");
        }
    }

    private CommandResult WithConnection(string? targetProfile, Func<CoreConnection, CommandResult> run)
    {
        CoreConnection? conn = _manager.Resolve(targetProfile);
        if (conn == null)
        {
            return CommandResult.Fail("No connection. Use 'connect' first.");
        }
        return run(conn);
    }

    private static CommandResult ListTriggers(CoreConnection conn, List<string> args)
    {
        if (!conn.ForceRefreshTriggers())
        {
            return CommandResult.Fail(
                $"[{conn.Name}] Triggers: the core sent no trigger list in time; the list is unknown, not empty.", "unconfirmed");
        }

        IReadOnlyList<TriggerActionRecord> records = conn.TriggerStore.Records;
        IReadOnlyList<TriggerActionGroupRecord> groups = conn.TriggerStore.Groups;
        IReadOnlyList<TriggerEntry> events = conn.TriggerStore.GetRecent(EventCount(args));
        int running = records.Count(r => r.isEnabled);

        StringBuilder sb = new StringBuilder();
        sb.Append($"[{conn.Name}] Triggers: {records.Count} saved ({running} running)");
        foreach (TriggerActionRecord r in records)
        {
            sb.AppendLine();
            sb.Append($"  {(r.isEnabled ? "RUNNING" : "stopped")} id={r.id} name=\"{r.name}\" " +
                $"when={string.Join("|", r.filters.Select(f => f.TriggerType))} do={string.Join("+", r.actions.Select(a => a.TriggerActionType))}");
        }

        return CommandResult.Ok(sb.ToString(), new
        {
            Server = conn.Name,
            Count = records.Count,
            RunningCount = running,
            Triggers = records.Select(r => new
            {
                r.id,
                r.name,
                r.isEnabled,
                r.groupId,
                When = r.filters.Select(f => f.TriggerType.ToString()).ToList(),
                Do = r.actions.Select(a => a.TriggerActionType.ToString()).ToList(),
                r.filters,
                r.actions,
            }).ToList(),
            Groups = groups.Select(g => new { g.id, g.name }).ToList(),
            SourceCount = conn.TriggerStore.Sources.Count,
            Events = events.Select(e => new { e.ReceivedAtUtc, e.EventType, e.RecordCount }).ToList(),
        });
    }

    /// <summary>Both spellings: the MCP server sends "--count 5", the console documented "--count=5".</summary>
    private static int EventCount(List<string> args)
    {
        for (int i = 1; i < args.Count; i++)
        {
            string? text = null;
            if (args[i].StartsWith("--count="))
            {
                text = args[i]["--count=".Length..];
            }
            else if (args[i] == "--count" && i + 1 < args.Count)
            {
                text = args[i + 1];
            }
            if (int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int count))
            {
                return count;
            }
        }
        return DEFAULT_EVENT_COUNT;
    }

    private static CommandResult Subscribe(CoreConnection conn)
    {
        if (!conn.SubscribeTriggers())
        {
            return CommandResult.Fail($"[{conn.Name}] Trigger subscription could not be sent (not connected).", "not_sent");
        }
        return CommandResult.Ok("Subscribed to triggers");
    }

    private static CommandResult Unsubscribe(CoreConnection conn)
    {
        conn.UnsubscribeTriggers();
        return CommandResult.Ok("Unsubscribed from triggers");
    }

    private CommandResult Save(string payload, string? targetProfile)
    {
        List<TriggerActionRecord>? records = TriggerRecords.ParseForSave(payload, out string? error);
        if (records == null)
        {
            return CommandResult.Fail($"triggers save: {error}. Nothing was sent.", "invalid_request");
        }

        return WithConnection(targetProfile, conn =>
        {
            if (!conn.ForceRefreshTriggers())
            {
                return NoList(conn, "save");
            }
            HashSet<long> before = conn.TriggerStore.Records.Select(r => r.id).ToHashSet();
            List<long> missing = records.Where(r => r.id != 0 && !before.Contains(r.id)).Select(r => r.id).ToList();
            if (missing.Count > 0)
            {
                return CommandResult.Fail($"[{conn.Name}] triggers save: no trigger with id {string.Join(", ", missing)} " +
                    "(leave id out to create one). Nothing was sent.", "not_found");
            }

            List<long>? ids = null;
            return Send(conn, TriggerRequestData.ActionType.SAVE_ACTION, records,
                list => (ids = TriggerRecords.FindSaved(before, list, records)) != null, () => ids);
        });
    }

    private CommandResult ById(TriggerRequestData.ActionType action, string payload, string? targetProfile)
    {
        string verb = Verb(action);
        List<long> ids = TriggerRecords.ParseIds(payload);
        if (ids.Count == 0)
        {
            return CommandResult.Fail($"triggers {verb}: give the trigger id(s) from `triggers list`, e.g. 123 or 123,456. Nothing was sent.",
                "invalid_request");
        }

        return WithConnection(targetProfile, conn =>
        {
            if (!conn.ForceRefreshTriggers())
            {
                return NoList(conn, verb);
            }
            List<TriggerActionRecord> targets = conn.TriggerStore.Records.Where(r => ids.Contains(r.id)).ToList();
            List<long> missing = ids.Except(targets.Select(r => r.id)).ToList();
            if (missing.Count > 0)
            {
                return CommandResult.Fail($"[{conn.Name}] triggers {verb}: no trigger with id {string.Join(", ", missing)}. Nothing was sent.",
                    "not_found");
            }
            return Send(conn, action, targets, list => InState(action, list, ids), () => ids);
        });
    }

    private CommandResult All(TriggerRequestData.ActionType action, bool confirmed, string? targetProfile)
    {
        string verb = Verb(action);
        if (!confirmed)
        {
            return CommandResult.Fail($"triggers {verb} acts on every trigger on the account and requires --confirm.");
        }
        return WithConnection(targetProfile, conn =>
        {
            if (!conn.ForceRefreshTriggers())
            {
                return NoList(conn, verb);
            }
            List<long> ids = conn.TriggerStore.Records.Select(r => r.id).ToList();
            return Send(conn, action, Array.Empty<TriggerActionRecord>(), list => InState(action, list, ids), () => ids);
        });
    }

    /// <summary>True when a fresh list shows what the action asked for on every id.</summary>
    public static bool InState(TriggerRequestData.ActionType action, IReadOnlyList<TriggerActionRecord> list, IReadOnlyCollection<long> ids)
    {
        if (action == TriggerRequestData.ActionType.DELETE_ACTION)
        {
            return list.All(r => !ids.Contains(r.id));
        }
        bool running = action == TriggerRequestData.ActionType.START_ACTION || action == TriggerRequestData.ActionType.START_ALL_ACTIONS;
        return ids.All(id => list.Any(r => r.id == id && r.isEnabled == running));
    }

    private static CommandResult Send(CoreConnection conn, TriggerRequestData.ActionType action, IReadOnlyList<TriggerActionRecord> records,
        Func<IReadOnlyList<TriggerActionRecord>, bool> applied, Func<IReadOnlyList<long>?> idsOf)
    {
        NotificationMessageData? reply = conn.SendTriggerRequest(TriggerRecords.BuildRequest(action, records));
        string text = (reply?.msgString ?? string.Empty).Trim();
        string head = $"[{conn.Name}] triggers {Verb(action)}";
        if (reply != null && reply.notificationCode != NotificationCode.OK)
        {
            return CommandResult.Fail($"{head}: FAILED — {(text.Length == 0 ? "(empty reply)" : text)}", "rejected",
                BuildData(conn, action, false, text, null));
        }

        // The list check of an update compares name and state only, so without the core's reply
        // a changed condition or action would be reported as saved without proof.
        bool needsReply = action == TriggerRequestData.ActionType.SAVE_ACTION && records.Any(r => r.id != 0);
        bool seen = AwaitList(conn, applied) && (reply != null || !needsReply);
        object data = BuildData(conn, action, seen, text, idsOf());
        if (!seen)
        {
            return CommandResult.Fail($"{head}: {(reply == null ? "sent, no reply" : "accepted by the core")}, but a fresh trigger list does not " +
                "show it — unconfirmed; re-check with `triggers list` before retrying.", "unconfirmed", data);
        }
        IReadOnlyList<long> ids = idsOf() ?? Array.Empty<long>();
        return CommandResult.Ok($"{head}: OK ✓ ({ids.Count} trigger(s){(ids.Count == 0 ? "" : ": " + string.Join(", ", ids))})", data);
    }

    private static bool AwaitList(CoreConnection conn, Func<IReadOnlyList<TriggerActionRecord>, bool> applied)
    {
        Stopwatch sw = Stopwatch.StartNew();
        while (true)
        {
            if (conn.ForceRefreshTriggers() && applied(conn.TriggerStore.Records))
            {
                return true;
            }
            if (sw.ElapsedMilliseconds >= READBACK_MS)
            {
                return false;
            }
            Thread.Sleep(READBACK_POLL_MS);
        }
    }

    private static object BuildData(CoreConnection conn, TriggerRequestData.ActionType action, bool success, string message, IReadOnlyList<long>? ids)
    {
        return new
        {
            Server = conn.Name,
            Action = action.ToString(),
            Success = success,
            Message = message,
            Ids = ids ?? Array.Empty<long>(),
            Count = conn.TriggerStore.Records.Count,
        };
    }

    private static CommandResult NoList(CoreConnection conn, string verb)
    {
        return CommandResult.Fail($"[{conn.Name}] triggers {verb}: the core sent no trigger list in time. Nothing was sent.", "not_sent");
    }

    private static string Verb(TriggerRequestData.ActionType action)
    {
        return action switch
        {
            TriggerRequestData.ActionType.SAVE_ACTION => "save",
            TriggerRequestData.ActionType.DELETE_ACTION => "delete",
            TriggerRequestData.ActionType.START_ACTION => "start",
            TriggerRequestData.ActionType.STOP_ACTION => "stop",
            TriggerRequestData.ActionType.START_ALL_ACTIONS => "start-all",
            _ => "stop-all",
        };
    }
}
