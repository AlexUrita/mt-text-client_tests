using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading;
using MTShared.Network;
using MTTextClient.Core;

namespace MTTextClient.Commands;

/// <summary>
/// AutoBuys saved on the core: list, save, start, stop, delete, refresh asset pairs.
/// Writes are judged by the core's success flag AND a fresh list from the core.
/// </summary>
public sealed class AutoBuyCommand : ICommand
{
    private const int READBACK_MS = 5_000;
    private const int READBACK_POLL_MS = 250;
    private const int DEFAULT_EVENT_COUNT = 20;

    private readonly ConnectionManager _manager;

    public string Name => "autobuy";
    public string Description => "AutoBuy (DCA/recurring buy) management";
    public string Usage => "autobuy <list|subscribe|unsubscribe|save|delete|start|stop|refresh-pairs> [json|ids] [@profile]";

    public AutoBuyCommand(ConnectionManager manager)
    {
        _manager = manager;
    }

    public CommandResult Execute(string[] args)
    {
        string? targetProfile = null;
        List<string> cleanArgs = new List<string>();
        foreach (string arg in args)
        {
            if (arg.StartsWith('@'))
            {
                targetProfile = arg[1..];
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
                return WithConnection(targetProfile, conn => ListAutoBuys(conn, cleanArgs));
            case "subscribe":
                return WithConnection(targetProfile, Subscribe);
            case "unsubscribe":
                return WithConnection(targetProfile, Unsubscribe);
            case "save":
                return Save(payload, targetProfile);
            case "delete":
                return ById(AutoBuyRequestData.RequestActionType.DELETE, payload, targetProfile);
            case "start":
                return ById(AutoBuyRequestData.RequestActionType.START, payload, targetProfile);
            case "stop":
                return ById(AutoBuyRequestData.RequestActionType.STOP, payload, targetProfile);
            case "refresh-pairs":
                return WithConnection(targetProfile, RefreshPairs);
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

    private static CommandResult ListAutoBuys(CoreConnection conn, List<string> args)
    {
        if (!conn.ForceRefreshAutoBuys())
        {
            return CommandResult.Fail(
                $"[{conn.Name}] AutoBuys: the core sent no AutoBuy list in time; the list is unknown, not empty.", "unconfirmed");
        }

        IReadOnlyList<AutoBuyInfoData> records = conn.AutoBuyStore.Records;
        IReadOnlyList<AutoBuyEntry> events = conn.AutoBuyStore.GetRecent(EventCount(args));
        int running = records.Count(a => a.isRunning);

        StringBuilder sb = new StringBuilder();
        sb.Append($"[{conn.Name}] AutoBuys: {records.Count} saved ({running} running)");
        foreach (AutoBuyInfoData a in records)
        {
            sb.AppendLine();
            sb.Append(CultureInfo.InvariantCulture, $"  {(a.isRunning ? "RUNNING" : "stopped")} id={a.id} name=\"{a.name}\" {a.marketType} " +
                $"buyAmount={a.buyAmount} buy={a.buyAsset} pay={a.paymentAsset} min {a.buyAsset} balance={a.minimumBalance}, every {a.CheckIntervalSec}s");
        }

        return CommandResult.Ok(sb.ToString(), new
        {
            Server = conn.Name,
            Count = records.Count,
            RunningCount = running,
            AutoBuys = records.Select(a => new
            {
                a.id,
                a.name,
                MarketType = a.marketType.ToString(),
                a.buyAsset,
                a.buyAmount,
                a.minimumBalance,
                a.paymentAsset,
                a.checkIntervalMs,
                a.isRunning,
                a.lastBuyTime,
            }).ToList(),
            AssetPairs = conn.AutoBuyStore.PairCounts.Select(p => new { MarketType = p.Key.ToString(), Count = p.Value }).ToList(),
            Events = events.Select(e => new { e.ReceivedAtUtc, e.ActionType, e.AutoBuyId }).ToList(),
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
        if (!conn.SubscribeAutoBuy())
        {
            return CommandResult.Fail($"[{conn.Name}] AutoBuy subscription could not be sent (not connected).", "not_sent");
        }
        return CommandResult.Ok("Subscribed to AutoBuy events");
    }

    private static CommandResult Unsubscribe(CoreConnection conn)
    {
        conn.UnsubscribeAutoBuy();
        return CommandResult.Ok("Unsubscribed from AutoBuy");
    }

    private static CommandResult RefreshPairs(CoreConnection conn)
    {
        // Keep the core's success flag: REFRESH_ASSET_PAIRS replies success=true
        // with an empty message, which the text alone can't prove.
        NotificationMessageData? reply = conn.SendAutoBuyRequest(new AutoBuyRequestRefreshAssetPairsData());
        return AutoBuyReply.ToResult(conn.Name, "REFRESH_ASSET_PAIRS", reply, null);
    }

    private CommandResult Save(string payload, string? targetProfile)
    {
        List<AutoBuyInfoData>? records = AutoBuyRecords.ParseForSave(payload, out string? error);
        if (records == null)
        {
            return CommandResult.Fail($"autobuy save: {error}. Nothing was sent.", "invalid_request");
        }

        return WithConnection(targetProfile, conn =>
        {
            if (!conn.ForceRefreshAutoBuys())
            {
                return NoList(conn, "save");
            }
            HashSet<long> before = conn.AutoBuyStore.Records.Select(a => a.id).ToHashSet();
            List<long> missing = records.Where(a => a.id != 0 && !before.Contains(a.id)).Select(a => a.id).ToList();
            if (missing.Count > 0)
            {
                return CommandResult.Fail($"[{conn.Name}] autobuy save: no AutoBuy with id {string.Join(", ", missing)} " +
                    "(leave id out to create one). Nothing was sent.", "not_found");
            }

            List<long>? ids = null;
            return Send(conn, new AutoBuyRequestSaveData { autoBuys = records },
                list => (ids = AutoBuyRecords.FindSaved(before, list, records)) != null, () => ids);
        });
    }

    private CommandResult ById(AutoBuyRequestData.RequestActionType action, string payload, string? targetProfile)
    {
        string verb = action.ToString().ToLowerInvariant();
        List<long> ids = AutoBuyRecords.ParseIds(payload, out bool applyToAll);
        if (applyToAll)
        {
            return CommandResult.Fail($"autobuy {verb}: applyToAll would act on every AutoBuy on the account and is not accepted; " +
                "name the ids. Nothing was sent.", "invalid_request");
        }
        if (ids.Count == 0)
        {
            return CommandResult.Fail($"autobuy {verb}: give the AutoBuy id(s) from `autobuy list`, e.g. 123 or 123,456. Nothing was sent.",
                "invalid_request");
        }

        return WithConnection(targetProfile, conn =>
        {
            if (!conn.ForceRefreshAutoBuys())
            {
                return NoList(conn, verb);
            }
            List<long> missing = ids.Except(conn.AutoBuyStore.Records.Select(a => a.id)).ToList();
            if (missing.Count > 0)
            {
                return CommandResult.Fail($"[{conn.Name}] autobuy {verb}: no AutoBuy with id {string.Join(", ", missing)}. Nothing was sent.",
                    "not_found");
            }
            AutoBuyRequestData request = action switch
            {
                AutoBuyRequestData.RequestActionType.START => new AutoBuyRequestStartData { autoBuyIds = ids },
                AutoBuyRequestData.RequestActionType.STOP => new AutoBuyRequestStopData { autoBuyIds = ids },
                _ => new AutoBuyRequestDeleteData { autoBuyIds = ids },
            };
            return Send(conn, request, list => AutoBuyRecords.InState(action, list, ids), () => ids);
        });
    }

    private static CommandResult Send(CoreConnection conn, AutoBuyRequestData request,
        Func<IReadOnlyList<AutoBuyInfoData>, bool> applied, Func<IReadOnlyList<long>?> idsOf)
    {
        string action = request.ActionType.ToString();
        NotificationMessageData? reply = conn.SendAutoBuyRequest(request);
        if (reply != null && reply.notificationCode != NotificationCode.OK)
        {
            return AutoBuyReply.ToResult(conn.Name, action, reply, null);
        }

        bool seen = AwaitList(conn, applied);
        IReadOnlyList<long> ids = idsOf() ?? Array.Empty<long>();
        object data = new
        {
            Server = conn.Name,
            Action = action,
            Success = seen,
            Message = (reply?.msgString ?? string.Empty).Trim(),
            Ids = ids,
            Count = conn.AutoBuyStore.Records.Count,
        };
        string head = $"[{conn.Name}] autobuy {action}";
        if (!seen)
        {
            return CommandResult.Fail($"{head}: {(reply == null ? "sent, no reply" : "accepted by the core")}, but a fresh AutoBuy list does not " +
                "show it — unconfirmed; re-check with `autobuy list` before retrying.", "unconfirmed", data);
        }
        return CommandResult.Ok($"{head}: OK ✓ ({ids.Count} AutoBuy(s): {string.Join(", ", ids)})", data);
    }

    private static bool AwaitList(CoreConnection conn, Func<IReadOnlyList<AutoBuyInfoData>, bool> applied)
    {
        Stopwatch sw = Stopwatch.StartNew();
        while (true)
        {
            if (conn.ForceRefreshAutoBuys() && applied(conn.AutoBuyStore.Records))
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

    private static CommandResult NoList(CoreConnection conn, string verb)
    {
        return CommandResult.Fail($"[{conn.Name}] autobuy {verb}: the core sent no AutoBuy list in time. Nothing was sent.", "not_sent");
    }
}
