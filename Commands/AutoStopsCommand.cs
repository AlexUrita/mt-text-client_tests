using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using MTShared.Network;
using MTShared.Types;
using MTTextClient.Core;
namespace MTTextClient.Commands;

/// <summary>
/// AutoStops commands — view and manage balance auto-stops on Core.
///
/// MTCore 0.7.24554 replaced the pre-24554 settings-blob model
/// (AutoStopAlgorithm.Balance.Filters / AutoStopAlgorithmData) with a live
/// AUTO_STOP request/event subsystem. These commands subscribe for the current
/// snapshot (AutoStopStore) and drive Add/Update/Run/Stop/Remove requests over
/// the wire; the index arguments below are positions in the snapshot the
/// preceding 'list' shows, resolved to the core-assigned auto-stop id.
///
/// Subcommands:
///   autostops list              — list balance + report auto-stops with status
///   autostops baseline          — show core-pushed balance baselines (0.7.26721+)
///   autostops reports [ids]     — get report data for specific auto-stop IDs
///   autostops add ...           — create a new balance auto-stop (disabled)
///   autostops edit &lt;idx&gt; ...    — mutate a balance auto-stop by list index
///   autostops start [&lt;idx&gt;]     — enable one balance auto-stop (or all)
///   autostops stop  [&lt;idx&gt;]     — disable one balance auto-stop (or all)
///   autostops delete &lt;idx&gt;      — remove a balance auto-stop by list index
///
/// Supports @profile targeting.
/// </summary>
public sealed class AutoStopsCommand : ICommand
{
    private readonly ConnectionManager _manager;

    public string Name => "autostops";
    public string Description => "View and manage balance auto-stops (risk management)";
    public string Usage => "autostops <list|baseline|reports|add|edit|start|stop|delete> [args] [@profile]";

    public AutoStopsCommand(ConnectionManager manager)
    {
        _manager = manager;
    }

    public CommandResult Execute(string[] args)
    {
        if (args.Length == 0)
        {
            return CommandResult.Fail(
                "Usage: autostops <subcommand>\n" +
                "  list       — list balance + report auto-stops with status\n" +
                "  baseline   — show core-pushed balance baselines\n" +
                "  reports    — get report data for auto-stop IDs\n" +
                "  add        — create a new balance auto-stop\n" +
                "  edit       — mutate a balance auto-stop by list index\n" +
                "  start      — enable a balance auto-stop (or all)\n" +
                "  stop       — disable a balance auto-stop (or all)\n" +
                "  delete     — remove a balance auto-stop by list index");
        }

        string? targetProfile = null;
        bool confirmFlag = false;
        var cleanArgs = new List<string>();
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i].StartsWith('@'))
            {
                targetProfile = args[i][1..];
            }
            else if (args[i] == "--confirm")
            {
                confirmFlag = true;
            }
            else
            {
                cleanArgs.Add(args[i]);
            }
        }

        if (cleanArgs.Count == 0)
        {
            return CommandResult.Fail("Missing subcommand. Use: list, baseline, reports, add, edit, start, stop, delete");
        }

        string subcommand = cleanArgs[0].ToLowerInvariant();
        var rest = cleanArgs.GetRange(1, cleanArgs.Count - 1);

        return subcommand switch
        {
            "list" => HandleList(targetProfile),
            "baseline" => HandleBaseline(targetProfile),
            "reports" => HandleReports(cleanArgs, targetProfile),
            "add" => HandleAdd(rest, targetProfile, confirmFlag),
            "edit" => HandleEdit(rest, targetProfile, confirmFlag),
            "start" => HandleSetEnabled(rest, targetProfile, confirmFlag, enabled: true, verb: "start"),
            "stop" => HandleSetEnabled(rest, targetProfile, confirmFlag, enabled: false, verb: "stop"),
            "delete" => HandleDelete(rest, targetProfile, confirmFlag),
            _ => CommandResult.Fail($"Unknown subcommand: {subcommand}. Use: list, baseline, reports, add, edit, start, stop, delete")
        };
    }

    private CoreConnection? ResolveConnection(string? targetProfile, out CommandResult? error)
    {
        error = null;
        CoreConnection? conn = _manager.Resolve(targetProfile);
        if (conn == null)
        {
            error = targetProfile != null
                ? CommandResult.Fail($"No connection '{targetProfile}'. Use 'status' to see connections.")
                : CommandResult.Fail("Not connected. Use 'connect <profile>' first.");
            return null;
        }
        if (!conn.IsConnected)
        {
            error = CommandResult.Fail($"[{conn.Name}] Not connected.");
            return null;
        }
        return conn;
    }

    private CommandResult HandleList(string? targetProfile)
    {
        CoreConnection? conn = ResolveConnection(targetProfile, out CommandResult? error);
        if (conn == null) return error!;

        conn.ForceRefreshAutoStops();
        IReadOnlyList<AutoStopOnBalanceData> balance = conn.AutoStopStore.Balance;
        IReadOnlyList<AutoStopOnReportsData> reports = conn.AutoStopStore.Reports;

        AutoStopProfileSummary summary = AutoStopSummaries.From(conn.Name, conn.AutoStopStore);
        var sb = new StringBuilder();
        sb.AppendLine($"[{conn.Name}] Auto-stops — {summary.Detail} (kind={summary.FilterKind}" +
                      $"{(summary.FreshnessUtc is null ? "" : $", last update {summary.FreshnessUtc:HH:mm:ss}Z")})");
        sb.AppendLine();
        sb.AppendLine($"Balance auto-stops ({balance.Count}):");
        for (int i = 0; i < balance.Count; i++)
        {
            AutoStopOnBalanceData a = balance[i];
            AutoStopBalanceDynamicValueData? values = conn.AutoStopStore.FindBalanceValues(a.id);
            string en = a.isRunning ? "RUNNING" : "stopped";
            sb.AppendLine($"  [{i}] {en}  id={a.id} name=\"{a.name ?? ""}\" market={MarketName((int)a.marketType)} " +
                $"maxLoss={ThresholdText(a.maxLossThreshold)} targetProfit={ThresholdText(a.targetProfitThreshold)} " +
                $"asset=\"{a.quoteAsset ?? ""}\" actions={ActionsText(a.stopEnabled, a.pauseEnabled, a.pauseDuration, a.panicSellEnabled)} " +
                $"keywords=\"{a.stopKeywords ?? ""}\"{(a.excludeStopKeywords ? " (excl)" : "")} " +
                $"baseLine={(values != null ? values.lossBaseLine.ToString(CultureInfo.InvariantCulture) : "n/a")}");
        }
        sb.AppendLine();
        sb.AppendLine($"Report auto-stops ({reports.Count}):");
        for (int i = 0; i < reports.Count; i++)
        {
            AutoStopOnReportsData r = reports[i];
            sb.AppendLine($"  [{i}] {(r.isRunning ? "RUNNING" : "stopped")} id={r.id} name=\"{r.name ?? ""}\" " +
                $"maxLoss={ThresholdText(r.maxLossThreshold)} tf={r.lookbackPeriod} symbols=\"{r.symbols ?? ""}\"");
        }

        // MTCore 0.7.26721 restructured AutoStopOnBalanceData: maxLoss → maxLossThreshold
        // (toggle+value), asset → quoteAsset, keywords → stopKeywords, panicSellIfTriggered →
        // panicSellEnabled, and the live figures (baseLine) moved to AutoStopOnBalanceValuesEvent.
        // The legacy JSON keys are kept (derived from the new fields) so existing consumers keep
        // working; algorithmCount/currentBalance no longer exist on the wire and are dropped.
        return CommandResult.Ok(sb.ToString(),
            new
            {
                Server = conn.Name,
                Summary = summary,
                BalanceCount = balance.Count,
                Balance = balance.Select((a, i) =>
                {
                    AutoStopBalanceDynamicValueData? values = conn.AutoStopStore.FindBalanceValues(a.id);
                    return new
                    {
                        Index = i,
                        a.id,
                        a.name,
                        MarketType = MarketName((int)a.marketType),
                        maxLoss = a.maxLossThreshold.toggle ? (double?)a.maxLossThreshold.value : null,
                        MaxLossEnabled = a.maxLossThreshold.toggle,
                        TargetProfit = a.targetProfitThreshold.toggle ? (double?)a.targetProfitThreshold.value : null,
                        asset = a.quoteAsset,
                        keywords = a.stopKeywords,
                        excludeKeywords = a.excludeStopKeywords,
                        panicSellIfTriggered = a.panicSellEnabled,
                        a.stopEnabled,
                        a.pauseEnabled,
                        a.pauseKeywords,
                        a.excludePauseKeywords,
                        a.pauseDuration,
                        a.isRunning,
                        baseLine = values?.lossBaseLine,
                        ProfitBaseLine = values?.profitBaseLine,
                    };
                }).ToList(),
                ReportCount = reports.Count,
                Reports = reports.Select((r, i) =>
                {
                    AutoStopReportDynamicValueData? values = conn.AutoStopStore.FindReportValues(r.id);
                    return new
                    {
                        Index = i,
                        r.id,
                        r.name,
                        maxLoss = r.maxLossThreshold.toggle ? (double?)r.maxLossThreshold.value : null,
                        TimeFrame = r.lookbackPeriod.ToString(),
                        r.symbols,
                        r.isRunning,
                        ReportTotal = values?.reportTotal,
                        OrderCount = values?.orderCount,
                    };
                }).ToList(),
            });
    }

    private CommandResult HandleBaseline(string? targetProfile)
    {
        CoreConnection? conn = ResolveConnection(targetProfile, out CommandResult? error);
        if (conn == null) return error!;

        // MTCore 0.7.26721 removed the explicit baseline-recalculation request
        // (UDPClient.SendAutoStopsBaselineRequest + AUTOSTOP_BASELINE_UPDATE). The core
        // now pushes baselines itself as AutoStopOnBalanceValuesEvent on the AUTO_STOP
        // subscription, so this reports the latest pushed baselines instead.
        conn.ForceRefreshAutoStops();
        IReadOnlyList<AutoStopOnBalanceData> balance = conn.AutoStopStore.Balance;
        var sb = new StringBuilder();
        sb.AppendLine($"[{conn.Name}] AutoStops baselines (core-pushed; explicit recalculation request removed in MTCore 0.7.26721):");
        for (int i = 0; i < balance.Count; i++)
        {
            AutoStopBalanceDynamicValueData? values = conn.AutoStopStore.FindBalanceValues(balance[i].id);
            sb.AppendLine(values != null
                ? $"  [{i}] id={balance[i].id} lossBaseLine={values.lossBaseLine.ToString(CultureInfo.InvariantCulture)} profitBaseLine={values.profitBaseLine.ToString(CultureInfo.InvariantCulture)}"
                : $"  [{i}] id={balance[i].id} (no baseline pushed yet)");
        }
        return CommandResult.Ok(sb.ToString(),
            new
            {
                Server = conn.Name,
                Baselines = balance.Select((a, i) =>
                {
                    AutoStopBalanceDynamicValueData? values = conn.AutoStopStore.FindBalanceValues(a.id);
                    return new
                    {
                        Index = i,
                        a.id,
                        LossBaseLine = values?.lossBaseLine,
                        ProfitBaseLine = values?.profitBaseLine,
                    };
                }).ToList(),
            });
    }

    private static string ThresholdText(ToggleDoubleValueData threshold)
    {
        if (!threshold.toggle)
        {
            return "off";
        }
        return threshold.value.ToString(CultureInfo.InvariantCulture);
    }

    private static string ActionsText(bool stop, bool pause, Int32 pauseDurationMs, bool panicSell)
    {
        var parts = new List<string>();
        if (stop)
        {
            parts.Add("stop");
        }
        if (pause)
        {
            parts.Add($"pause({pauseDurationMs}ms)");
        }
        if (panicSell)
        {
            parts.Add("panicSell");
        }
        return parts.Count == 0 ? "none" : string.Join("+", parts);
    }

    /// <summary>Build the 0.7.26721 max-loss threshold the way the native BotClient
    /// does: enabled, value stored as a negative loss (-|x|).</summary>
    public static ToggleDoubleValueData LossThreshold(double maxLoss)
    {
        return new ToggleDoubleValueData(true, -Math.Abs(maxLoss));
    }

    private CommandResult HandleReports(List<string> cleanArgs, string? targetProfile)
    {
        CoreConnection? conn = ResolveConnection(targetProfile, out CommandResult? error);
        if (conn == null) return error!;

        var algoIds = new List<long>();
        if (cleanArgs.Count > 1)
        {
            string[] idParts = cleanArgs[1].Split(',', StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < idParts.Length; i++)
            {
                if (long.TryParse(idParts[i].Trim(), out long id)) algoIds.Add(id);
            }
        }

        ReportListData? result = conn.RequestAutoStopsReports(algoIds);
        if (result == null)
        {
            return CommandResult.Ok(
                $"[{conn.Name}] AutoStops Report Data: (empty)",
                new { Server = conn.Name, Total = 0.0, OrderCount = 0, Reports = new List<object>() });
        }
        var sb = new StringBuilder();
        sb.AppendLine($"[{conn.Name}] AutoStops Report Data:");
        sb.AppendLine($"  Total: {result.total:F4}");
        sb.AppendLine($"  Order Count: {result.orderCount}");
        sb.AppendLine($"  Reports: {(result.reports != null ? result.reports.Count : 0)} entries");
        if (result.reports != null)
        {
            for (int i = 0; i < result.reports.Count; i++)
                sb.AppendLine($"  [{i}] {result.reports[i]}");
        }
        return CommandResult.Ok(sb.ToString(),
            new
            {
                Server = conn.Name,
                Total = result.total,
                OrderCount = result.orderCount,
                Reports = result.reports ?? new List<ReportData>()
            });
    }

    private CommandResult HandleAdd(List<string> args, string? targetProfile, bool confirmed)
    {
        if (!confirmed) return CommandResult.Fail("autostops add requires --confirm.");
        CoreConnection? conn = ResolveConnection(targetProfile, out CommandResult? error);
        if (conn == null) return error!;

        var flags = ParseFlags(args);
        if (!flags.TryGetValue("--max-loss", out string? maxLossStr) ||
            !double.TryParse(maxLossStr, NumberStyles.Float, CultureInfo.InvariantCulture, out double maxLoss))
        {
            return CommandResult.Fail("autostops add --max-loss <value> is required (e.g. -0.1 or 5.0).");
        }

        // MTCore 0.7.26721 schema: the loss trigger is a toggle+value threshold and the
        // triggered actions are explicit flags. Mirrors the native BotClient
        // (CommandAddAutoStopOnBalance): maxLossThreshold = {toggle=true, value=-|x|},
        // stopEnabled=true for the STOP action (the pre-26721 implicit behaviour),
        // panicSellEnabled for the PANIC_SELL action.
        var autostop = new AutoStopOnBalanceData
        {
            id = 0, // core assigns the id on add
            name = flags.GetValueOrDefault("--name") ?? "",
            marketType = (MarketType)ResolveMarket(flags.GetValueOrDefault("--market") ?? "FUTURES"),
            quoteAsset = flags.GetValueOrDefault("--asset") ?? "usdt",
            maxLossThreshold = LossThreshold(maxLoss),
            stopEnabled = true,
            stopKeywords = flags.GetValueOrDefault("--keywords") ?? "",
            excludeStopKeywords = flags.ContainsKey("--exclude-keywords"),
            pauseKeywords = "",
            panicSellEnabled = flags.ContainsKey("--panic-sell"),
            panicSellWhitelistSymbols = "",
            isRunning = false,
        };

        conn.ForceRefreshAutoStops();
        HashSet<long> beforeIds = conn.AutoStopStore.Balance.Select(a => a.id).ToHashSet();
        conn.SendAutoStopBalanceRequest(new AutoStopOnBalanceAddRequestData { AutoStop = autostop });

        long? newId = null;
        bool added = AwaitFreshBalance(conn, list => (newId = AutoStopWriteCheck.FindAdded(beforeIds, list, autostop)) != null);
        int count = conn.AutoStopStore.Balance.Count;
        if (!added)
        {
            return CommandResult.Fail(
                $"[{conn.Name}] Balance auto-stop add sent, but a fresh auto-stop list does not show it — unconfirmed; " +
                "re-check with `autostops list` before retrying.",
                "unconfirmed", new { Server = conn.Name, BalanceCount = count });
        }
        return CommandResult.Ok(
            $"[{conn.Name}] Balance auto-stop id={newId} created (disabled — use 'autostops start' to activate). " +
            $"Now {count} balance auto-stop(s).",
            new { Server = conn.Name, Id = newId, BalanceCount = count });
    }

    /// <summary>
    /// Refresh the auto-stop list until <paramref name="applied"/> holds on a FRESH list
    /// (a failed refresh never counts) or the read-back window ends. The core applies
    /// these requests without a reply; the fresh list is the only confirmation.
    /// </summary>
    private static bool AwaitFreshBalance(CoreConnection conn, Func<IReadOnlyList<AutoStopOnBalanceData>, bool> applied)
    {
        System.Diagnostics.Stopwatch sw = System.Diagnostics.Stopwatch.StartNew();
        while (true)
        {
            if (conn.ForceRefreshAutoStops(2_000) && applied(conn.AutoStopStore.Balance))
            {
                return true;
            }
            if (sw.ElapsedMilliseconds >= WRITE_READBACK_MS)
            {
                return false;
            }
            System.Threading.Thread.Sleep(WRITE_READBACK_POLL_MS);
        }
    }

    private const int WRITE_READBACK_MS = 3_000;
    private const int WRITE_READBACK_POLL_MS = 250;

    private CommandResult HandleEdit(List<string> args, string? targetProfile, bool confirmed)
    {
        if (!confirmed) return CommandResult.Fail("autostops edit requires --confirm.");
        CoreConnection? conn = ResolveConnection(targetProfile, out CommandResult? error);
        if (conn == null) return error!;
        if (args.Count == 0 || !AutoStopWriteCheck.TryParseIndex(args[0], out int idx))
            return CommandResult.Fail("Usage: autostops edit <index> [flags] --confirm (index: a non-negative integer)");

        conn.ForceRefreshAutoStops();
        IReadOnlyList<AutoStopOnBalanceData> balance = conn.AutoStopStore.Balance;
        if (idx < 0 || idx >= balance.Count)
            return CommandResult.Fail($"Index {idx} out of range (have {balance.Count} balance auto-stop(s)).");
        // Edit a copy: the stored entry must stay as the core last reported it, so the
        // read-back below compares against a fresh list rather than our own change.
        AutoStopOnBalanceData a = new AutoStopOnBalanceData(balance[idx]);

        var flags = ParseFlags(args.GetRange(1, args.Count - 1));
        if (flags.TryGetValue("--max-loss", out string? mls) && double.TryParse(mls, NumberStyles.Float, CultureInfo.InvariantCulture, out double ml))
            a.maxLossThreshold = LossThreshold(ml);
        if (flags.TryGetValue("--name", out string? name)) a.name = name;
        if (flags.TryGetValue("--market", out string? mk)) a.marketType = (MarketType)ResolveMarket(mk);
        if (flags.TryGetValue("--asset", out string? asset)) a.quoteAsset = asset;
        if (flags.TryGetValue("--keywords", out string? kw)) a.stopKeywords = kw;
        if (flags.ContainsKey("--exclude-keywords")) a.excludeStopKeywords = true;
        if (flags.ContainsKey("--include-keywords")) a.excludeStopKeywords = false;
        if (flags.ContainsKey("--panic-sell")) a.panicSellEnabled = true;
        if (flags.ContainsKey("--no-panic-sell")) a.panicSellEnabled = false;
        if (flags.TryGetValue("--enabled", out string? en))
            a.isRunning = en.Equals("true", StringComparison.OrdinalIgnoreCase) || en == "1";

        conn.SendAutoStopBalanceRequest(new AutoStopOnBalanceUpdateRequestData { AutoStop = a });
        bool applied = AwaitFreshBalance(conn, list => list.Any(x => AutoStopWriteCheck.SameSettings(a, x)));
        if (!applied)
        {
            return CommandResult.Fail(
                $"[{conn.Name}] Balance auto-stop id={a.id} update sent, but a fresh auto-stop list does not show the new " +
                "settings — unconfirmed; re-check with `autostops list` before retrying.",
                "unconfirmed", new { Server = conn.Name, Index = idx, a.id });
        }
        return CommandResult.Ok(
            $"[{conn.Name}] Balance auto-stop id={a.id} updated.",
            new { Server = conn.Name, Index = idx, a.id });
    }

    private CommandResult HandleSetEnabled(List<string> args, string? targetProfile, bool confirmed, bool enabled, string verb)
    {
        if (!confirmed) return CommandResult.Fail($"autostops {verb} requires --confirm.");
        CoreConnection? conn = ResolveConnection(targetProfile, out CommandResult? error);
        if (conn == null) return error!;

        conn.ForceRefreshAutoStops();
        IReadOnlyList<AutoStopOnBalanceData> balance = conn.AutoStopStore.Balance;

        // No index = every balance auto-stop (documented). A token that is not an index is
        // refused: it used to fall through to "every auto-stop".
        int? idx = null;
        if (args.Count > 0)
        {
            if (!AutoStopWriteCheck.TryParseIndex(args[0], out int parsedIndex))
                return CommandResult.Fail($"Usage: autostops {verb} [index] --confirm (index: a non-negative integer; got '{args[0]}')");
            idx = parsedIndex;
        }

        IEnumerable<AutoStopOnBalanceData> targets;
        if (idx == null)
        {
            targets = balance;
        }
        else
        {
            if (idx.Value < 0 || idx.Value >= balance.Count)
                return CommandResult.Fail($"Index {idx} out of range (have {balance.Count} balance auto-stop(s)).");
            targets = new[] { balance[idx.Value] };
        }

        int count = 0;
        List<long> ids = new List<long>();
        foreach (AutoStopOnBalanceData a in targets)
        {
            AutoStopRequestData req = enabled
                ? new AutoStopOnBalanceRunRequestData { AutoStop = a }
                : new AutoStopOnBalanceStopRequestData { AutoStop = a };
            conn.SendAutoStopBalanceRequest(req);
            ids.Add(a.id);
            count++;
        }
        string state = enabled ? "STARTED" : "STOPPED";
        if (count > 0 && !AwaitFreshBalance(conn, list => AutoStopWriteCheck.AllInState(list, ids, enabled)))
        {
            return CommandResult.Fail(
                $"[{conn.Name}] {count} balance auto-stop(s) {verb} sent, but a fresh auto-stop list does not show them " +
                $"{state} — unconfirmed; re-check with `autostops list` before retrying.",
                "unconfirmed", new { Server = conn.Name, Enabled = enabled, Count = count, Ids = ids });
        }
        return CommandResult.Ok(
            $"[{conn.Name}] {count} balance auto-stop(s) {state}.",
            new { Server = conn.Name, Enabled = enabled, Count = count, Ids = ids });
    }

    private CommandResult HandleDelete(List<string> args, string? targetProfile, bool confirmed)
    {
        if (!confirmed) return CommandResult.Fail("autostops delete requires --confirm.");
        CoreConnection? conn = ResolveConnection(targetProfile, out CommandResult? error);
        if (conn == null) return error!;
        if (args.Count == 0 || !AutoStopWriteCheck.TryParseIndex(args[0], out int idx))
            return CommandResult.Fail("Usage: autostops delete <index> --confirm (index: a non-negative integer)");

        conn.ForceRefreshAutoStops();
        IReadOnlyList<AutoStopOnBalanceData> balance = conn.AutoStopStore.Balance;
        if (idx < 0 || idx >= balance.Count)
            return CommandResult.Fail($"Index {idx} out of range (have {balance.Count} balance auto-stop(s)).");
        AutoStopOnBalanceData a = balance[idx];

        conn.SendAutoStopBalanceRequest(new AutoStopOnBalanceRemoveRequestData { AutoStop = a });
        if (!AwaitFreshBalance(conn, list => list.All(x => x.id != a.id)))
        {
            return CommandResult.Fail(
                $"[{conn.Name}] Balance auto-stop id={a.id} delete sent, but it is still in a fresh auto-stop list — " +
                "unconfirmed; re-check with `autostops list` before retrying.",
                "unconfirmed", new { Server = conn.Name, a.id, BalanceCount = conn.AutoStopStore.Balance.Count });
        }
        return CommandResult.Ok(
            $"[{conn.Name}] Balance auto-stop id={a.id} deleted (remaining: {conn.AutoStopStore.Balance.Count}).",
            new { Server = conn.Name, RemovedId = a.id, BalanceCount = conn.AutoStopStore.Balance.Count });
    }

    // ── helpers ─────────────────────────────────────────────────────────────

    private static Dictionary<string, string> ParseFlags(List<string> args)
    {
        var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < args.Count; i++)
        {
            if (!args[i].StartsWith("--")) continue;
            if (i + 1 < args.Count && !args[i + 1].StartsWith("--"))
            {
                d[args[i]] = args[i + 1];
                i++;
            }
            else
            {
                d[args[i]] = "true";
            }
        }
        return d;
    }

    private static int ResolveMarket(string s)
    {
        if (Enum.TryParse<MarketType>(s, ignoreCase: true, out var mt) && Enum.IsDefined(typeof(MarketType), mt))
            return (int)mt;
        return (int)MarketType.FUTURES;
    }

    private static string MarketName(int v)
        => v switch
        {
            0 => "UNKNOWN", 1 => "SPOT", 2 => "MARGIN", 3 => "FUTURES", 4 => "DELIVERY",
            _ => $"({v})",
        };
}
