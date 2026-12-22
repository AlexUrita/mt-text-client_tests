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
///   autostops add ...           — create a new auto-stop (disabled)
///   autostops edit &lt;idx&gt; ...    — change an auto-stop by list index
///   autostops start [&lt;idx&gt;]     — enable one auto-stop (or all of the kind)
///   autostops stop  [&lt;idx&gt;]     — disable one auto-stop (or all of the kind)
///   autostops delete &lt;idx&gt;      — remove an auto-stop by list index
/// add / edit / start / stop / delete act on balance auto-stops, or on report
/// auto-stops with --kind reports. Each kind has its own index.
///
/// Supports @profile targeting.
/// </summary>
public sealed class AutoStopsCommand : ICommand
{
    private readonly ConnectionManager _manager;

    public string Name => "autostops";
    public string Description => "View and manage auto-stops on balance and on reports (risk management)";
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
                "  add        — create a new auto-stop\n" +
                "  edit       — mutate an auto-stop by list index\n" +
                "  start      — enable an auto-stop (or all)\n" +
                "  stop       — disable an auto-stop (or all)\n" +
                "  delete     — remove an auto-stop by list index");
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

        if (!conn.ForceRefreshAutoStops())
        {
            return NoList(conn);
        }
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
                $"maxLoss={ThresholdText(r.maxLossThreshold)} targetProfit={ThresholdText(r.targetProfitThreshold)} " +
                $"tf={r.lookbackPeriod} markets={AutoStopSettings.From(r).Markets} symbols=\"{r.symbols ?? ""}\" " +
                $"actions={ActionsText(r.stopEnabled, r.pauseEnabled, r.pauseDuration, r.panicSellEnabled)}");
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
                        PanicWhitelist = PanicWhitelistOf(a),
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
                        TargetProfit = r.targetProfitThreshold.toggle ? (double?)r.targetProfitThreshold.value : null,
                        LiquidationLoss = r.liquidationLossThreshold.toggle ? (double?)r.liquidationLossThreshold.value : null,
                        LiquidationCount = r.liquidationCountThreshold.toggle ? (Int32?)r.liquidationCountThreshold.value : null,
                        TimeFrame = r.lookbackPeriod.ToString(),
                        Markets = AutoStopSettings.From(r).Markets,
                        r.symbols,
                        r.excludeSymbols,
                        r.openedBy,
                        r.excludeOpenedBy,
                        r.excludeEmulatedTrades,
                        r.stopEnabled,
                        keywords = r.stopKeywords,
                        excludeKeywords = r.excludeStopKeywords,
                        r.pauseEnabled,
                        r.pauseKeywords,
                        r.excludePauseKeywords,
                        r.pauseDuration,
                        panicSellIfTriggered = r.panicSellEnabled,
                        PanicWhitelist = PanicWhitelistOf(r),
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
        if (!conn.ForceRefreshAutoStops())
        {
            return NoList(conn);
        }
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

    /// <summary>The panic-sell whitelist as "MARKET:symbols", or null when it is off.</summary>
    private static string? PanicWhitelistOf(AutoStopBaseData data)
    {
        AutoStopSettings s = AutoStopSettings.From(data);
        return s.PanicWhitelist ? $"{s.PanicWhitelistMarket}:{s.PanicWhitelistSymbols}" : null;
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
        if (!confirmed)
        {
            return CommandResult.Fail("autostops add requires --confirm.");
        }
        Dictionary<string, string> flags = ParseFlags(args);
        if (!TakeKind(flags, out string kind, out CommandResult? kindError))
        {
            return kindError!;
        }
        AutoStopSettings? settings = AutoStopSettings.New(kind).With(flags, out string? problem);
        if (settings == null)
        {
            return Refuse("add", problem!);
        }
        if (settings.IsRunning)
        {
            return Refuse("add", "a new auto-stop is always created stopped; use start afterwards.");
        }
        CoreConnection? conn = ResolveConnection(targetProfile, out CommandResult? error);
        if (conn == null)
        {
            return error!;
        }
        if (!conn.ForceRefreshAutoStops())
        {
            return NoList(conn);
        }

        AutoStopBaseData asked = settings.ToData();
        HashSet<long> beforeIds = Entries(conn, kind).Select(a => a.id).ToHashSet();
        conn.SendAutoStopRequest(asked is AutoStopOnReportsData reports
            ? new AutoStopOnReportsAddRequestData { AutoStop = reports }
            : new AutoStopOnBalanceAddRequestData { AutoStop = (AutoStopOnBalanceData)asked });

        long? newId = null;
        bool added = AwaitFresh(conn, kind, list => (newId = AutoStopWriteCheck.FindAdded(beforeIds, list, asked)) != null);
        int balanceCount = conn.AutoStopStore.Balance.Count;
        int reportCount = conn.AutoStopStore.Reports.Count;
        if (!added)
        {
            return CommandResult.Fail(
                $"[{conn.Name}] {Label(kind)} auto-stop add sent, but a fresh auto-stop list does not show it — unconfirmed; " +
                "re-check with `autostops list` before retrying.",
                "unconfirmed", new { Server = conn.Name, Kind = kind, BalanceCount = balanceCount, ReportCount = reportCount });
        }
        return CommandResult.Ok(
            $"[{conn.Name}] {Label(kind)} auto-stop id={newId} created (disabled — use 'autostops start' to activate). " +
            $"Now {(kind == AutoStopSettings.KIND_REPORTS ? reportCount : balanceCount)} {kind} auto-stop(s).",
            new
            {
                Server = conn.Name,
                Kind = kind,
                Id = newId,
                Index = IndexOf(conn, kind, newId!.Value),
                BalanceCount = balanceCount,
                ReportCount = reportCount,
            });
    }

    /// <summary>
    /// Refresh the auto-stop list until <paramref name="applied"/> holds on a FRESH list
    /// (a failed refresh never counts) or the read-back window ends. The core applies
    /// these requests without a reply; the fresh list is the only confirmation.
    /// </summary>
    private static bool AwaitFresh(CoreConnection conn, string kind, Func<IReadOnlyList<AutoStopBaseData>, bool> applied)
    {
        System.Diagnostics.Stopwatch sw = System.Diagnostics.Stopwatch.StartNew();
        while (true)
        {
            if (conn.ForceRefreshAutoStops(2_000) && applied(Entries(conn, kind)))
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
        if (!confirmed)
        {
            return CommandResult.Fail("autostops edit requires --confirm.");
        }
        if (args.Count == 0 || !AutoStopWriteCheck.TryParseIndex(args[0], out int idx))
        {
            return CommandResult.Fail("Usage: autostops edit <index> [flags] --confirm (index: a non-negative integer)");
        }
        Dictionary<string, string> flags = ParseFlags(args.GetRange(1, args.Count - 1));
        if (!TakeKind(flags, out string kind, out CommandResult? kindError))
        {
            return kindError!;
        }
        if (flags.Count == 0)
        {
            return Refuse("edit", "no setting to change was given.");
        }
        AutoStopBaseData? current = FindByIndex(idx, kind, targetProfile, out CoreConnection? conn, out CommandResult? error);
        if (current == null)
        {
            return error!;
        }

        AutoStopSettings? settings = AutoStopSettings.From(current).With(flags, out string? problem);
        if (settings == null)
        {
            return Refuse("edit", problem!);
        }
        AutoStopBaseData asked = settings.ToData();
        conn!.SendAutoStopRequest(asked is AutoStopOnReportsData reports
            ? new AutoStopOnReportsUpdateRequestData { AutoStop = reports }
            : new AutoStopOnBalanceUpdateRequestData { AutoStop = (AutoStopOnBalanceData)asked });
        if (!AwaitFresh(conn, kind, list => list.Any(x => AutoStopWriteCheck.SameSettings(asked, x))))
        {
            return CommandResult.Fail(
                $"[{conn.Name}] {Label(kind)} auto-stop id={asked.id} update sent, but a fresh auto-stop list does not show the new " +
                "settings — unconfirmed; re-check with `autostops list` before retrying.",
                "unconfirmed", new { Server = conn.Name, Kind = kind, Index = idx, asked.id });
        }
        return CommandResult.Ok(
            $"[{conn.Name}] {Label(kind)} auto-stop id={asked.id} updated.",
            new { Server = conn.Name, Kind = kind, Index = idx, asked.id });
    }

    private CommandResult HandleSetEnabled(List<string> args, string? targetProfile, bool confirmed, bool enabled, string verb)
    {
        if (!confirmed)
        {
            return CommandResult.Fail($"autostops {verb} requires --confirm.");
        }

        // No index = every auto-stop of the kind (documented). A token that is not an index is
        // refused: it used to fall through to "every auto-stop".
        int? idx = null;
        List<string> rest = args;
        if (args.Count > 0 && !args[0].StartsWith("--", StringComparison.Ordinal))
        {
            if (!AutoStopWriteCheck.TryParseIndex(args[0], out int parsedIndex))
            {
                return CommandResult.Fail($"Usage: autostops {verb} [index] --confirm (index: a non-negative integer; got '{args[0]}')");
            }
            idx = parsedIndex;
            rest = args.GetRange(1, args.Count - 1);
        }
        if (!TakeOnlyKind(verb, rest, out string kind, out CommandResult? kindError))
        {
            return kindError!;
        }

        CoreConnection? conn;
        IReadOnlyList<AutoStopBaseData> targets;
        if (idx == null)
        {
            conn = ResolveConnection(targetProfile, out CommandResult? error);
            if (conn == null)
            {
                return error!;
            }
            if (!conn.ForceRefreshAutoStops())
            {
                return NoList(conn);
            }
            targets = Entries(conn, kind);
        }
        else
        {
            AutoStopBaseData? one = FindByIndex(idx.Value, kind, targetProfile, out conn, out CommandResult? error);
            if (one == null)
            {
                return error!;
            }
            targets = new[] { one };
        }

        List<long> ids = targets.Select(a => a.id).ToList();
        foreach (AutoStopBaseData a in targets)
        {
            conn!.SendAutoStopRequest(ToggleRequest(a, enabled));
        }
        string state = enabled ? "STARTED" : "STOPPED";
        if (ids.Count > 0 && !AwaitFresh(conn!, kind, list => AutoStopWriteCheck.AllInState(list, ids, enabled)))
        {
            return CommandResult.Fail(
                $"[{conn!.Name}] {ids.Count} {kind} auto-stop(s) {verb} sent, but a fresh auto-stop list does not show them " +
                $"{state} — unconfirmed; re-check with `autostops list` before retrying.",
                "unconfirmed", new { Server = conn.Name, Kind = kind, Enabled = enabled, ids.Count, Ids = ids });
        }
        return CommandResult.Ok(
            $"[{conn!.Name}] {ids.Count} {kind} auto-stop(s) {state}.",
            new { Server = conn.Name, Kind = kind, Enabled = enabled, ids.Count, Ids = ids });
    }

    private static AutoStopRequestData ToggleRequest(AutoStopBaseData a, bool enabled)
    {
        if (a is AutoStopOnReportsData reports)
        {
            return enabled
                ? new AutoStopOnReportsRunRequestData { AutoStop = reports }
                : new AutoStopOnReportsStopRequestData { AutoStop = reports };
        }
        AutoStopOnBalanceData balance = (AutoStopOnBalanceData)a;
        return enabled
            ? new AutoStopOnBalanceRunRequestData { AutoStop = balance }
            : new AutoStopOnBalanceStopRequestData { AutoStop = balance };
    }

    private CommandResult HandleDelete(List<string> args, string? targetProfile, bool confirmed)
    {
        if (!confirmed)
        {
            return CommandResult.Fail("autostops delete requires --confirm.");
        }
        if (args.Count == 0 || !AutoStopWriteCheck.TryParseIndex(args[0], out int idx))
        {
            return CommandResult.Fail("Usage: autostops delete <index> --confirm (index: a non-negative integer)");
        }
        if (!TakeOnlyKind("delete", args.GetRange(1, args.Count - 1), out string kind, out CommandResult? kindError))
        {
            return kindError!;
        }
        AutoStopBaseData? a = FindByIndex(idx, kind, targetProfile, out CoreConnection? conn, out CommandResult? error);
        if (a == null)
        {
            return error!;
        }

        conn!.SendAutoStopRequest(a is AutoStopOnReportsData reports
            ? new AutoStopOnReportsRemoveRequestData { AutoStop = reports }
            : new AutoStopOnBalanceRemoveRequestData { AutoStop = (AutoStopOnBalanceData)a });
        bool gone = AwaitFresh(conn, kind, list => list.All(x => x.id != a.id));
        int balanceCount = conn.AutoStopStore.Balance.Count;
        int reportCount = conn.AutoStopStore.Reports.Count;
        if (!gone)
        {
            return CommandResult.Fail(
                $"[{conn.Name}] {Label(kind)} auto-stop id={a.id} delete sent, but it is still in a fresh auto-stop list — " +
                "unconfirmed; re-check with `autostops list` before retrying.",
                "unconfirmed", new { Server = conn.Name, Kind = kind, a.id, BalanceCount = balanceCount, ReportCount = reportCount });
        }
        return CommandResult.Ok(
            $"[{conn.Name}] {Label(kind)} auto-stop id={a.id} deleted " +
            $"(remaining: {(kind == AutoStopSettings.KIND_REPORTS ? reportCount : balanceCount)}).",
            new { Server = conn.Name, Kind = kind, RemovedId = a.id, BalanceCount = balanceCount, ReportCount = reportCount });
    }

    // ── helpers ─────────────────────────────────────────────────────────────

    private static IReadOnlyList<AutoStopBaseData> Entries(CoreConnection conn, string kind)
    {
        return kind == AutoStopSettings.KIND_REPORTS ? conn.AutoStopStore.Reports : conn.AutoStopStore.Balance;
    }

    private static int IndexOf(CoreConnection conn, string kind, long id)
    {
        return Entries(conn, kind).ToList().FindIndex(a => a.id == id);
    }

    private static string Label(string kind) => kind == AutoStopSettings.KIND_REPORTS ? "Report" : "Balance";

    private static CommandResult Refuse(string verb, string problem)
    {
        return CommandResult.Fail($"autostops {verb}: {problem} Nothing was sent.", "invalid_request");
    }

    /// <summary>An index is a position in the list, so without a fresh list it could name another auto-stop.</summary>
    private static CommandResult NoList(CoreConnection conn)
    {
        return CommandResult.Fail(
            $"[{conn.Name}] The core did not send its auto-stop list in time — the auto-stops are unknown. Nothing was sent; try again.",
            "unconfirmed", new { Server = conn.Name });
    }

    private AutoStopBaseData? FindByIndex(int idx, string kind, string? targetProfile, out CoreConnection? conn, out CommandResult? error)
    {
        conn = ResolveConnection(targetProfile, out error);
        if (conn == null)
        {
            return null;
        }
        if (!conn.ForceRefreshAutoStops())
        {
            error = NoList(conn);
            return null;
        }
        IReadOnlyList<AutoStopBaseData> entries = Entries(conn, kind);
        if (idx >= entries.Count)
        {
            error = CommandResult.Fail($"Index {idx} out of range (have {entries.Count} {kind} auto-stop(s)).");
            return null;
        }
        return entries[idx];
    }

    private static bool TakeKind(Dictionary<string, string> flags, out string kind, out CommandResult? error)
    {
        error = null;
        kind = AutoStopSettings.KIND_BALANCE;
        if (!flags.Remove("--kind", out string? text))
        {
            return true;
        }
        kind = text.Trim().ToLowerInvariant();
        if (kind is AutoStopSettings.KIND_BALANCE or AutoStopSettings.KIND_REPORTS)
        {
            return true;
        }
        error = CommandResult.Fail($"autostops: kind must be 'balance' or 'reports' (got '{text}'). Nothing was sent.", "invalid_request");
        return false;
    }

    /// <summary>start / stop / delete take a kind and nothing else.</summary>
    private static bool TakeOnlyKind(string verb, List<string> args, out string kind, out CommandResult? error)
    {
        Dictionary<string, string> flags = ParseFlags(args);
        if (!TakeKind(flags, out kind, out error))
        {
            return false;
        }
        if (flags.Count > 0)
        {
            error = Refuse(verb, $"unknown option {flags.Keys.First()}.");
            return false;
        }
        return true;
    }

    /// <summary>
    /// "--flag value", "--flag" (true) or "--flag=value". The MCP server sends the last form with
    /// <see cref="EscapeValue"/>, so a value with spaces or an empty one arrives whole.
    /// </summary>
    public static Dictionary<string, string> ParseFlags(List<string> args)
    {
        Dictionary<string, string> d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < args.Count; i++)
        {
            if (!args[i].StartsWith("--", StringComparison.Ordinal))
            {
                continue;
            }
            int eq = args[i].IndexOf('=');
            if (eq > 0)
            {
                d[args[i][..eq]] = Uri.UnescapeDataString(args[i][(eq + 1)..]);
            }
            else if (i + 1 < args.Count && !args[i + 1].StartsWith("--", StringComparison.Ordinal))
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

    /// <summary>Percent-encode what the command-line splitter would break on; plain values stay readable.</summary>
    public static string EscapeValue(string value)
    {
        return value.All(c => char.IsAsciiLetterOrDigit(c) || "-_.,:()<>".Contains(c)) ? value : Uri.EscapeDataString(value);
    }

    private static string MarketName(int v)
        => v switch
        {
            0 => "UNKNOWN", 1 => "SPOT", 2 => "MARGIN", 3 => "FUTURES", 4 => "DELIVERY",
            _ => $"({v})",
        };
}
