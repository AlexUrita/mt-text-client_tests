using System;
using System.Collections.Generic;
using System.Linq;
using System.Globalization;
using MTShared;
using MTShared.Network;
using MTShared.Structs;
using MTShared.Types;
using MTTextClient.Core;
namespace MTTextClient.Commands;

/// <summary>
/// Order & Position management commands.
///
/// orders list                                — list active orders (from AccountStore)
/// orders cancel <clientOrderId>              — cancel a specific order (--confirm)
/// orders cancel-all [symbol]                 — cancel all orders (--confirm)
/// orders close <symbol> [pct]                — close position, 100% by default (--confirm)
/// orders close-all                           — close all open positions (--confirm)
/// orders positions                           — list open positions with PnL
/// orders place <symbol> <side> <qty> [price] — place an order (--confirm)
/// orders move <clientOrderId> <newPrice>     — move/modify an existing order (--confirm)
/// orders set-leverage <symbol> <leverage>    — modify leverage (--confirm)
/// orders set-margin-type <symbol> <type>     — CROSS/ISOLATED (--confirm)
/// orders set-position-mode <symbol> <mode>   — HEDGE/ONE_WAY (--confirm)
/// orders get-position-mode <symbol>          — query position mode
/// orders panic-sell <symbol>                 — emergency close all (--confirm)
/// orders change-margin <symbol> <side> <amount> [add|reduce] — adjust isolated margin (--confirm)
/// orders transfer <asset> <amount> <from> <to> — transfer between SPOT/FUTURES (--confirm)
/// </summary>
public sealed class OrdersCommand : ICommand
{
    private readonly ConnectionManager _manager;

    public OrdersCommand(ConnectionManager manager)
    {
        _manager = manager;
    }

    public string Name => "orders";
    public string Description => "Order & position management (place, cancel, close, leverage, margin, transfer)";
    public string Usage => @"orders list|cancel|cancel-all|close|close-all|positions|place|move|set-leverage|set-margin-type|set-position-mode|get-position-mode|get-position-mode-account|panic-sell|change-margin|transfer";

    public CommandResult Execute(string[] args)
    {
        if (args.Length == 0)
        {
            return CommandResult.Fail(Usage);
        }

        string? targetProfile = null;
        bool confirmFlag = false;
        var cleanArgs = new List<string>();
        foreach (string arg in args)
        {
            if (arg.StartsWith('@'))
            {
                targetProfile = arg[1..];
            }
            else if (arg.Equals("--confirm", StringComparison.OrdinalIgnoreCase) ||
                     arg.Equals("-y", StringComparison.OrdinalIgnoreCase))
            {
                confirmFlag = true;
            }
            else
            {
                cleanArgs.Add(arg);
            }
        }

        string? subCmd = cleanArgs[0].ToLowerInvariant();
        string[]? subArgs = cleanArgs.Count > 1 ? cleanArgs.GetRange(1, cleanArgs.Count - 1).ToArray() : Array.Empty<string>();

        return subCmd switch
        {
            "list" or "ls" => ListOrders(targetProfile),
            "positions" or "pos" => ListPositions(targetProfile),
            "cancel" => CancelOrder(subArgs, targetProfile, confirmFlag),
            "cancel-all" => CancelAllOrders(subArgs, targetProfile, confirmFlag),
            "close" => ClosePosition(subArgs, targetProfile, confirmFlag),
            "close-all" => CloseAllPositions(targetProfile, confirmFlag),
            "place" => PlaceOrder(subArgs, targetProfile, confirmFlag),
            "move" => MoveOrder(subArgs, targetProfile, confirmFlag),
            "set-leverage" => SetLeverage(subArgs, targetProfile, confirmFlag),
            "set-margin-type" => SetMarginType(subArgs, targetProfile, confirmFlag),
            "set-position-mode" => SetPositionMode(subArgs, targetProfile, confirmFlag),
            "get-position-mode" => GetPositionMode(subArgs, targetProfile),
            "get-position-mode-account" => GetPositionModeAccount(targetProfile),
            "panic-sell" => PanicSell(subArgs, targetProfile, confirmFlag),
            "change-margin" => ChangeMargin(subArgs, targetProfile, confirmFlag),
            "transfer" => TransferFunds(subArgs, targetProfile, confirmFlag),
            "set-leverage-buysell" => SetLeverageBuySell(subArgs, targetProfile, confirmFlag),
            "get-multiasset" => GetMultiAssetMode(subArgs, targetProfile),
            "set-multiasset" => SetMultiAssetMode(subArgs, targetProfile, confirmFlag),
            "move-batch" => MoveBatchOrders(subArgs, targetProfile, confirmFlag),
            "join" => JoinOrder(subArgs, targetProfile),
            "split" => SplitOrder(subArgs, targetProfile),
            "fund-transfer" => TransferAccountFunds(subArgs, targetProfile, confirmFlag),
            "close-by-tpsl" => ClosePositionByTPSL(subArgs, targetProfile, confirmFlag),
            "reset-tpsl" => ResetPositionTPSL(subArgs, targetProfile, confirmFlag),
            // Active-order TP/SL/TS update (wires SendOrderTPSLUpdateRequest).
            "update-tpsl" => UpdateOrderTpsl(subArgs, targetProfile, confirmFlag),
            _ => CommandResult.Fail($"Unknown subcommand: {subCmd}. {Usage}")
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

    private CommandResult ListOrders(string? targetProfile)
    {
        CoreConnection? conn = ResolveConnection(targetProfile, out CommandResult? error);
        if (conn == null)
        {
            return error!;
        }

        bool gotFreshOrders = conn.ForceRefreshOrders();
        IReadOnlyList<OrderSnapshot>? orders = conn.AccountStore.GetOrders(activeOnly: true);
        if (orders.Count == 0)
        {
            string msg = gotFreshOrders
                ? $"[{conn.Name}] No active orders."
                : $"[{conn.Name}] No fresh order data received; local active-order cache is empty.";
            return CommandResult.Ok(msg);
        }

        var data = new List<object>(orders.Count);
        foreach (OrderSnapshot o in orders)
        {
            data.Add(new
            {
                o.ClientOrderId,
                o.Symbol,
                Side = o.Side.ToString(),
                Status = o.Status.ToString(),
                o.Price,
                Qty = o.Quantity,
                Filled = $"{o.FilledPercent}%",
                Type = o.OrderType.ToString(),
                TIF = o.TimeInForce.ToString(),
                TP = o.IsTakeProfit ? "TP" : "",
                SL = o.IsStopLoss ? "SL" : "",
                Source = o.OrderSource,
                Algo = o.IsManualOrder ? "Manual" : o.AlgoSignature,
                Emulated = o.IsEmulated
            });
        }

        return CommandResult.Ok($"[{conn.Name}] {orders.Count} active order(s).", data);
    }

    private CommandResult ListPositions(string? targetProfile)
    {
        CoreConnection? conn = ResolveConnection(targetProfile, out CommandResult? error);
        if (conn == null)
        {
            return error!;
        }

        IReadOnlyList<PositionSnapshot>? positions = conn.AccountStore.GetPositions(openOnly: true);
        if (positions.Count == 0)
        {
            return CommandResult.Ok($"[{conn.Name}] No open positions.");
        }

        var data = new List<object>(positions.Count);
        foreach (PositionSnapshot p in positions)
        {
            data.Add(new
            {
                p.Symbol,
                Side = p.PositionSide.ToString(),
                Amount = p.Amount,
                Entry = p.EntryPrice,
                PnL = $"{p.UnrealizedPnl:F2}",
                PnlPct = $"{p.PnlPercent:F2}%",
                Leverage = $"{p.Leverage}x",
                Margin = p.Margin,
                MarginType = p.MarginType.ToString(),
                LiqPrice = $"{p.LiquidationPrice:F2}",
                Notional = p.NotionalValue
            });
        }

        return CommandResult.Ok($"[{conn.Name}] {positions.Count} open position(s).", data);
    }

    /// <summary>
    /// Live 2026-12-18: the bybit core answers OK to a cancel of an order that is already
    /// cancelled (binance / okx answer "Couldn't cancel order of [CANCELED] status"), so a
    /// cancel by a stale id — e.g. the old id after a move replaced the order — printed
    /// "CANCELLED ✓" while the live replacement stayed open. When a fresh order-book read
    /// did not contain the id, an OK reply cancelled nothing: report that instead. Returns
    /// null when the normal result applies (book read failed, the order was active, or the
    /// core refused).
    /// </summary>
    public static string? CancelNotActiveMessage(string server, string? clientOrderId, bool coreOk, bool freshBook, bool wasActive)
    {
        if (!coreOk || !freshBook || wasActive)
        {
            return null;
        }
        return $"[{server}] Order {clientOrderId} is not active (already cancelled, filled or replaced) — " +
               "the core acknowledged the cancel, but there was nothing to cancel. " +
               "If the order was moved, cancel its new id (see `orders list`).";
    }

    private CommandResult CancelOrder(string[] args, string? targetProfile, bool confirmed)
    {
        CoreConnection? conn = ResolveConnection(targetProfile, out CommandResult? error);
        if (conn == null)
        {
            return error!;
        }

        if (args.Length < 1)
        {
            return CommandResult.Fail("Usage: orders cancel <clientOrderId> --confirm");
        }

        string? clientOrderId = args[0];

        // Find the order in AccountStore
        bool freshBook = conn.ForceRefreshOrders();
        IReadOnlyList<OrderSnapshot>? orders = conn.AccountStore.GetOrders(activeOnly: true);
        OrderSnapshot? order = null;
        foreach (OrderSnapshot o in orders)
        {
            if (o.ClientOrderId == clientOrderId)
            {
                order = o;
                break;
            }
        }

        if (!confirmed)
        {
            string? info = order != null ? $" ({order.Symbol} {order.Side} @ {order.Price})" : "";
            return CommandResult.Fail(
                $"[{conn.Name}] ⚠ Cancel order {clientOrderId}{info}?\n" +
                $"  Re-run with --confirm flag:\n" +
                $"  orders cancel {clientOrderId} --confirm");
        }

        string? symbol = order?.Symbol ?? "";
        MarketType marketType = order?.MarketType ?? MarketType.FUTURES;

        NotificationMessageData? notification = conn.CancelOrder(
            conn.Profile.Exchange, marketType, symbol, clientOrderId);

        if (notification == null)
        {
            return VendorReply.Unconfirmed($"[{conn.Name}] Cancel order {clientOrderId}");
        }

        string? notActive = CancelNotActiveMessage(conn.Name, clientOrderId, notification.IsOk, freshBook, order != null);
        if (notActive != null)
        {
            return CommandResult.Fail(notActive, "not_active",
                new { Server = conn.Name, ClientOrderId = clientOrderId, Action = "CANCEL", Acknowledged = true, WasActive = false });
        }

        return notification.IsOk
            ? CommandResult.Ok($"[{conn.Name}] Order {clientOrderId}: CANCELLED ✓",
                new { Server = conn.Name, ClientOrderId = clientOrderId, Action = "CANCEL" })
            : CommandResult.Fail($"[{conn.Name}] Cancel FAILED — {notification.notificationCode}: {notification}");
    }

    private CommandResult CancelAllOrders(string[] args, string? targetProfile, bool confirmed)
    {
        CoreConnection? conn = ResolveConnection(targetProfile, out CommandResult? error);
        if (conn == null)
        {
            return error!;
        }

        string? symbol = args.Length > 0 ? args[0] : null;
        if (!conn.ForceRefreshOrders(5_000))
        {
            return CommandResult.Fail(
                $"[{conn.Name}] orders cancel-all read_failed: no order list arrived within the read " +
                "window; no request was sent. A failed read is not an empty book.",
                "read_failed");
        }
        IReadOnlyList<OrderSnapshot>? activeOrders = conn.AccountStore.GetOrders(activeOnly: true);
        if (symbol != null)
        {
            activeOrders = activeOrders
                .Where(o => o.Symbol.Equals(symbol, StringComparison.OrdinalIgnoreCase))
                .ToList();
        }
        int orderCount = activeOrders.Count;

        if (!confirmed)
        {
            string? scope = symbol != null ? $"all orders for {symbol}" : "ALL orders";
            return CommandResult.Fail(
                $"[{conn.Name}] ⚠ Cancel {scope}? ({orderCount} active)\n" +
                $"  Re-run with --confirm flag:\n" +
                $"  orders cancel-all{(symbol != null ? $" {symbol}" : "")} --confirm");
        }

        // If there are no active orders, nothing to cancel
        if (orderCount == 0)
        {
            return CommandResult.Ok(
                $"[{conn.Name}] No active orders to cancel{(symbol != null ? $" for {symbol}" : "")}.",
                new { Server = conn.Name, Symbol = symbol ?? "ALL", Action = "CANCEL_ALL", OrderCount = 0 });
        }

        // Determine market types from active orders (don't hardcode FUTURES)
        var marketTypeSet = new HashSet<MarketType>();
        foreach (OrderSnapshot o in activeOrders)
        {
            marketTypeSet.Add(o.MarketType);
        }

        var marketTypes = new List<MarketType>(marketTypeSet);

        // Cancel for each market type that has active orders
        var results = new List<string>();
        int applied = 0;
        int timedOut = 0;
        int rejected = 0;
        foreach (MarketType mt in marketTypes)
        {
            NotificationMessageData? notification = conn.CancelAllOrders(
                conn.Profile.Exchange, mt, symbol);

            // One pair: the reply alone is no proof (binance / okx answered OK for a
            // request that matched nothing), so look at the order book again.
            int stillActive = symbol != null && (notification == null || notification.IsOk)
                ? WaitForOrdersGone(conn, activeOrders.Where(o => o.MarketType == mt).ToList(), 5_000)
                : 0;

            if (stillActive > 0)
            {
                rejected++;
                results.Add($"  {mt}: FAILED — {stillActive} order(s) for {symbol} are still active");
            }
            else if (stillActive < 0)
            {
                timedOut++;
                results.Add($"  {mt}: sent, but the order list could not be read back");
            }
            else if (notification == null && symbol == null)
            {
                timedOut++;
                results.Add($"  {mt}: sent (timed out)");
            }
            else if (notification == null || notification.IsOk)
            {
                applied++;
                results.Add($"  {mt}: CANCELLED ✓");
            }
            else
            {
                rejected++;
                results.Add($"  {mt}: FAILED — {notification}");
            }
        }

        BulkWriteSummary summary = BulkWriteSummary.Create(
            requested: marketTypes.Count,
            applied: applied,
            unconfirmed: timedOut,
            rejected: rejected,
            unchanged: 0);
        return summary.ToResult(
            $"[{conn.Name}] Cancel-all results:\n{string.Join("\n", results)}",
            new
            {
                Server = conn.Name,
                Symbol = symbol ?? "ALL",
                Action = "CANCEL_ALL",
                MarketTypes = MarketTypesToStrings(marketTypes),
            });
    }

    /// <summary>
    /// How many of <paramref name="targets"/> are still active, waiting up to
    /// <paramref name="timeoutMs"/> for them to go; -1 when no order list arrived.
    /// TP/SL orders are not counted: the core keeps them until their TPSL is cancelled.
    /// </summary>
    private static int WaitForOrdersGone(CoreConnection conn, IReadOnlyList<OrderSnapshot> targets, int timeoutMs)
    {
        var ids = new HashSet<string>(targets
            .Where(o => !o.IsTakeProfit && !o.IsStopLoss)
            .Select(o => o.ClientOrderId));
        int left = -1;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (true)
        {
            if (conn.ForceRefreshOrders(1_500))
            {
                left = conn.AccountStore.GetOrders(activeOnly: true).Count(o => ids.Contains(o.ClientOrderId));
            }
            if (left == 0 || sw.ElapsedMilliseconds >= timeoutMs)
            {
                return left;
            }
            System.Threading.Thread.Sleep(250);
        }
    }

    private CommandResult ClosePosition(string[] args, string? targetProfile, bool confirmed)
    {
        if (args.Length < 1)
        {
            return CommandResult.Fail("Usage: orders close <symbol> [percentage] --confirm\n  percentage: 0-100, default 100");
        }

        string? symbol = args[0].ToUpperInvariant();
        double percentage = 100.0;
        if (args.Length >= 2)
        {
            // A percentage that cannot be read used to close the whole position.
            if (!OrderArgParser.TryParseSharePercent(args[1], out decimal pct,
                    out string? pctCode, out string? pctError))
            {
                return CommandResult.Fail(OrderArgParser.FormatError(pctCode, pctError), pctCode);
            }
            percentage = (double)pct;
        }

        CoreConnection? conn = ResolveConnection(targetProfile, out CommandResult? error);
        if (conn == null)
        {
            return error!;
        }

        // Find position from AccountStore
        IReadOnlyList<PositionSnapshot>? positions = conn.AccountStore.GetPositions(openOnly: true);
        PositionSnapshot? position = null;
        foreach (PositionSnapshot p in positions)
        {
            if (p.Symbol.Equals(symbol, StringComparison.OrdinalIgnoreCase))
            {
                position = p;
                break;
            }
        }

        if (position == null)
        {
            return CommandResult.Fail($"[{conn.Name}] No open position for {symbol}.");
        }

        if (!confirmed)
        {
            return CommandResult.Fail(
                $"[{conn.Name}] ⚠ Close {percentage}% of {symbol} position?\n" +
                $"  Amount: {position.Amount}, Entry: {position.EntryPrice}, PnL: {position.UnrealizedPnl:F2}\n" +
                $"  Side: {position.PositionSide}, Leverage: {position.Leverage}x, Margin: {position.MarginType}\n" +
                $"  Re-run with --confirm flag:\n" +
                $"  orders close {symbol} {percentage} --confirm");
        }

        if (percentage < 100.0)
        {
            return ClosePartOfPosition(conn, position, symbol, (decimal)percentage);
        }

        // Build PositionData from our snapshot — set ALL available fields
        var posData = new PositionData
        {
            marketType = position.MarketType,
            symbol = position.Symbol,
            positionAmount = position.Amount,
            entryPrice = position.EntryPrice,
            positionSide = position.PositionSide,
            leverage = position.Leverage,
            margin = position.Margin,
            marginType = position.MarginType,
            unrealizedPNL = position.UnrealizedPnl,
            liquidationPrice = position.LiquidationPrice,
            positionStatus = position.PositionStatus,
            creationTime = position.CreationTime
        };

        NotificationMessageData? notification = conn.ClosePosition(
            conn.Profile.Exchange, posData, OrderType.MARKET, percentage / 100.0);

        if (notification == null)
        {
            return VendorReply.Unconfirmed($"[{conn.Name}] Close {symbol} ({percentage}%)");
        }

        return notification.IsOk
            ? CommandResult.Ok($"[{conn.Name}] {symbol} position: CLOSED {percentage}% ✓",
                new { Server = conn.Name, Symbol = symbol, Percentage = percentage, Action = "CLOSE" })
            : CommandResult.Fail($"[{conn.Name}] Close {symbol} FAILED — {notification.notificationCode}: {notification}");
    }

    /// <summary>
    /// Close part of a position with a reduce-only market order. The core's own
    /// close request carries a percentage but ignores it and always closes the
    /// whole position (live 2026-12-23 on binance, bybit and okx).
    /// </summary>
    private static CommandResult ClosePartOfPosition(
        CoreConnection conn, PositionSnapshot position, string symbol, decimal percentage)
    {
        TradePairSnapshot? pair = conn.ExchangeInfoStore.GetTradePair(symbol, position.MarketType);
        if (pair == null)
        {
            return CommandResult.Fail(
                $"[{conn.Name}] pair_info_unavailable: no size step known for {symbol} ({position.MarketType}), " +
                "so part of the position cannot be sized; nothing was sent.",
                "pair_info_unavailable");
        }

        if (!PartialClose.TryGetQuantity(position.Amount, percentage, (decimal)pair.StepSize, (decimal)pair.MinQty,
                out decimal qty, out string? code, out string? sizeError))
        {
            return CommandResult.Fail($"[{conn.Name}] {sizeError} Nothing was sent.", code);
        }

        OrderSideType side = PartialClose.ClosingSide(position.PositionSide, position.Amount);
        // Half of a position with one TP/SL: split the TP/SL and close one part, so
        // the half that stays keeps a TP/SL of its own size.
        long? partId = null;
        if (percentage == 50m && (!pair.UseMinNotional || (double)(qty * position.EntryPrice) >= pair.MinNotional))
        {
            partId = SplitTpslInHalf(conn, position, symbol, side, ref qty, out CommandResult? stop);
            if (stop != null)
            {
                return stop;
            }
        }

        NotificationMessageData? notification = partId.HasValue
            ? conn.PanicSellTpsl(partId.Value, timeoutMs: 4_000)
            : conn.PlaceOrder(BuildOrderRequest(
                conn.Profile.Exchange, position.MarketType, symbol, side, qty, price: 0,
                position.PositionSide, reduceOnly: true, OrderType.MARKET, emulated: false, iceberg: false));

        if (!partId.HasValue && notification != null && !notification.IsOk)
        {
            return CommandResult.Fail($"[{conn.Name}] Close {symbol} FAILED — {notification.notificationCode}: {notification}");
        }

        // The position itself is the proof, not the reply.
        decimal before = Math.Abs(position.Amount);
        decimal remaining = before;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (true)
        {
            if (conn.ForceRefreshAccount(1_500))
            {
                PositionSnapshot? now = conn.AccountStore.GetPositions(openOnly: true).FirstOrDefault(p =>
                    p.Symbol.Equals(symbol, StringComparison.OrdinalIgnoreCase)
                    && p.MarketType == position.MarketType
                    && p.PositionSide == position.PositionSide);
                remaining = now == null ? 0m : Math.Abs(now.Amount);
            }
            if (remaining <= before - qty || sw.ElapsedMilliseconds >= (partId.HasValue ? 10_000 : 6_000))
            {
                break;
            }
            System.Threading.Thread.Sleep(250);
        }

        // The core does not shrink the TP/SL with the position (live 2026-12-23, all three
        // venues; binance even drops the TP order), so say so instead of reporting a clean close.
        List<TPSLPositionSnapshot>? tpsls = ReadTpsls(conn, position.MarketType, symbol, side);
        decimal? tpslQty = tpsls?.Sum(t => (decimal)t.Qty);
        string? warning = tpslQty == null
            ? "the TP/SL list could not be read; check that it matches the size left (`tpsl list`)"
            : tpslQty > remaining
                ? $"the TP/SL still covers {tpslQty}, not the {remaining} left, and the exchange may have dropped or may refuse it; " +
                  "check `orders list` and `tpsl list`, or close the rest"
                : null;

        var data = new
        {
            Server = conn.Name,
            Symbol = symbol,
            Percentage = percentage,
            Quantity = qty,
            Remaining = remaining,
            TpslQuantity = tpslQty,
            Warning = warning,
            Method = partId.HasValue ? "TPSL_SPLIT" : "REDUCE_ONLY",
            Action = "CLOSE"
        };
        if (remaining > before - qty)
        {
            if (partId.HasValue)
            {
                return CommandResult.Fail(
                    $"[{conn.Name}] Close {percentage}% of {symbol}: the TP/SL was split and closing part {partId} ({qty}) was sent " +
                    $"(core reply: {notification?.ToString() ?? "none"}), but the position still shows {remaining} — unconfirmed. " +
                    "The core can take up to a minute; read the position back before retrying.",
                    "unconfirmed", data);
            }
            return CommandResult.Fail(
                $"[{conn.Name}] Close {percentage}% of {symbol}: a reduce-only order for {qty} was sent, but the position " +
                $"still shows {remaining} after 6 s — unconfirmed; read it back before retrying.",
                "unconfirmed", data);
        }

        return CommandResult.Ok(
            $"[{conn.Name}] {symbol} position: closed {qty} of {before} ({percentage}%), {remaining} left ✓" +
            (warning == null ? string.Empty : $" WARNING: {warning}."), data);
    }

    /// <summary>
    /// Split the position's only TP/SL into two and return the id of the part to close;
    /// <paramref name="qty"/> becomes that part's size. Null: not possible or not applied,
    /// nothing changed, close with a reduce-only order instead. <paramref name="stop"/> is
    /// set when the split may have happened, but no part can be closed safely.
    /// </summary>
    private static long? SplitTpslInHalf(
        CoreConnection conn, PositionSnapshot position, string symbol, OrderSideType side,
        ref decimal qty, out CommandResult? stop)
    {
        stop = null;
        List<TPSLPositionSnapshot>? before = ReadTpsls(conn, position.MarketType, symbol, side);
        if (before == null || before.Count != 1 || before[0].IsEmulated
            || (decimal)before[0].Qty != Math.Abs(position.Amount)
            || !conn.ForceRefreshOrders(2_000))
        {
            return null;
        }

        OrderSnapshot? leg = conn.AccountStore.GetOrders(activeOnly: true)
            .Where(o => o.MarketType == position.MarketType && o.Side == side
                && (o.IsTakeProfit || o.IsStopLoss)
                && o.Symbol.Equals(symbol, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(o => o.IsTakeProfit)
            .FirstOrDefault();
        if (leg == null)
        {
            return null;
        }

        // The reply is not used: the core answers "could not find tpsl" for splits it applied.
        conn.SplitOrder(position.MarketType, leg.ClientOrderId, 2, PartialClose.SPLIT_OFFSET_PERCENT);
        List<TPSLPositionSnapshot>? after = null;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < 6_000)
        {
            after = ReadTpsls(conn, position.MarketType, symbol, side) ?? after;
            if (after != null && after.Count == 2
                && after.Sum(t => (decimal)t.Qty) == Math.Abs(position.Amount))
            {
                break;
            }
            System.Threading.Thread.Sleep(250);
        }

        if (after != null && after.Count == 1 && after[0].Id == before[0].Id && after[0].Qty == before[0].Qty)
        {
            return null;
        }

        long? id = after != null && after.Count == 2
            ? PartialClose.PickPart(after.Select(t => (t.Id, (decimal)t.Qty)), qty)
            : null;
        if (id == null)
        {
            stop = CommandResult.Fail(
                $"[{conn.Name}] Close 50% of {symbol}: a split of its TP/SL was sent, but the list does not show two usable halves. " +
                "Nothing was closed; check `tpsl list` before retrying.",
                "unconfirmed");
            return null;
        }

        qty = (decimal)after!.First(t => t.Id == id.Value).Qty;
        return id;
    }

    /// <summary>The running TP/SLs that close this side of the pair, or null when no list arrived.</summary>
    private static List<TPSLPositionSnapshot>? ReadTpsls(
        CoreConnection conn, MarketType marketType, string symbol, OrderSideType side)
    {
        if (!TpslBookRead.TryRead(conn, 3_000) || conn.TPSLStore == null)
        {
            return null;
        }

        return conn.TPSLStore.GetAll()
            .Where(t => t.MarketType == marketType && t.Side == side
                && t.Symbol.Equals(symbol, StringComparison.OrdinalIgnoreCase))
            .ToList();
    }

    private CommandResult CloseAllPositions(string? targetProfile, bool confirmed)
    {
        CoreConnection? conn = ResolveConnection(targetProfile, out CommandResult? error);
        if (conn == null)
        {
            return error!;
        }

        if (!conn.ForceRefreshAccount(5_000))
        {
            return CommandResult.Fail(
                $"[{conn.Name}] orders close-all read_failed: no account snapshot arrived within the " +
                "read window; no request was sent. A failed read is not an empty position book.",
                "read_failed");
        }
        IReadOnlyList<PositionSnapshot>? positions = conn.AccountStore.GetPositions(openOnly: true);
        if (positions.Count == 0)
        {
            return CommandResult.Ok($"[{conn.Name}] No open positions.");
        }

        if (!confirmed)
        {
            var symbolList = new List<string>(positions.Count);
            foreach (PositionSnapshot p in positions)
            {
                symbolList.Add(p.Symbol);
            }

            string? symbols = string.Join(", ", symbolList);
            return CommandResult.Fail(
                $"[{conn.Name}] ⚠ Close ALL {positions.Count} open position(s)?\n" +
                $"  Symbols: {symbols}\n" +
                $"  Re-run with --confirm flag:\n" +
                $"  orders close-all --confirm");
        }

        var results = new List<string>();
        int applied = 0;
        int timedOut = 0;
        int rejected = 0;
        foreach (PositionSnapshot position in positions)
        {
            var posData = new PositionData
            {
                marketType = position.MarketType,
                symbol = position.Symbol,
                positionAmount = position.Amount,
                entryPrice = position.EntryPrice,
                positionSide = position.PositionSide,
                leverage = position.Leverage,
                margin = position.Margin,
                marginType = position.MarginType,
                unrealizedPNL = position.UnrealizedPnl,
                liquidationPrice = position.LiquidationPrice,
                positionStatus = position.PositionStatus,
                creationTime = position.CreationTime
            };

            NotificationMessageData? notification = conn.ClosePosition(
                conn.Profile.Exchange, posData, OrderType.MARKET, 1.0);

            if (notification == null)
            {
                timedOut++;
                results.Add($"  {position.Symbol}: sent (timed out)");
            }
            else if (notification.IsOk)
            {
                applied++;
                results.Add($"  {position.Symbol}: CLOSED ✓");
            }
            else
            {
                rejected++;
                results.Add($"  {position.Symbol}: FAILED — {notification}");
            }
        }

        BulkWriteSummary summary = BulkWriteSummary.Create(
            requested: positions.Count,
            applied: applied,
            unconfirmed: timedOut,
            rejected: rejected,
            unchanged: 0);
        return summary.ToResult(
            $"[{conn.Name}] Close-all results:\n{string.Join("\n", results)}",
            new { Server = conn.Name, Action = "CLOSE_ALL" });
    }

    #region New Order Operations

    /// <summary>
    /// Builds the <see cref="OrderRequestData"/> that <c>orders place</c> sends. Extracted so a
    /// unit test can drive the client's own builder and round-trip its output through the pinned
    /// vendor serializer instead of hand-constructing a request the client never sends.
    /// <para>
    /// <c>openTradesLimitSettings</c> is deliberately left unset: the client sends the default
    /// struct (<c>isOn=false</c>, <c>scope=0</c>, <c>maxOpenTrades=0</c>), which is not the same
    /// value as the vendor's named <c>OpenTradesLimitSettings.OFF</c> (<c>maxOpenTrades=1</c>).
    /// The block is still written on the wire because the serializer writes it unconditionally.
    /// </para>
    /// </summary>
    public static OrderRequestData BuildOrderRequest(
        ExchangeType exchangeType,
        MarketType marketType,
        string symbol,
        OrderSideType side,
        decimal qty,
        decimal price,
        PositionSide positionSide,
        bool reduceOnly,
        OrderType orderType,
        bool emulated,
        bool iceberg)
    {
        return new OrderRequestData
        {
            exchangeType = exchangeType,
            marketType = marketType,
            symbol = symbol,
            orderSideType = side,
            qty = qty,
            price = price,
            positionSide = positionSide,
            useReduceOnly = reduceOnly,
            orderSettings = new OrderSettings
            {
                clientOrderType = orderType == OrderType.MARKET
                    ? ClientOrderType.MARKET
                    : ClientOrderType.LIMIT,
                isEmulationOn = emulated,
                isIceberg = iceberg,
            }
        };
    }

    private CommandResult PlaceOrder(string[] args, string? targetProfile, bool confirmed)
    {
        // Argument validation runs BEFORE connection resolution on purpose:
        // an invalid order type must fail as invalid_order_type even when no
        // profile is connected, and must never reach the wire.
        // orders place <symbol> <side> <qty> [price] [--type LIMIT|MARKET] [--tif GTC|IOC|FOK]
        if (args.Length < 3)
        {
            return CommandResult.Fail(
                "Usage: orders place <symbol> <BUY|SELL> <qty> [price] [--type LIMIT|MARKET] [--tif GTC|IOC|FOK] [--reduce-only] [--position-side BOTH|LONG|SHORT] --confirm\n" +
                "Usage: orders place <symbol> <BUY|SELL> <qty> [price] [--type LIMIT|MARKET] [--tif GTC|IOC|FOK] [--reduce-only] [--emulated] [--iceberg] --confirm\n" +
                "  If price is omitted or 0, places a MARKET order.\n" +
                "  Examples:\n" +
                "    orders place BTCUSDT BUY 0.001 --confirm              (market buy)\n" +
                "    orders place BTCUSDT SELL 0.001 50000 --confirm       (limit sell at 50000)\n" +
                "    orders place ETHUSDT BUY 0.1 3000 --tif IOC --confirm (IOC limit buy)");
        }

        string? symbol = args[0].ToUpperInvariant();

        if (!OrderArgParser.TryParseOrderSide(args[1], out OrderSideType side,
                out string? sideCode, out string? sideError))
        {
            return CommandResult.Fail(OrderArgParser.FormatError(sideCode, sideError), sideCode);
        }

        if (!decimal.TryParse(args[2], System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.InvariantCulture, out decimal qty) || qty <= 0)
        {
            return CommandResult.Fail($"invalid_quantity: '{args[2]}' is not a positive number.", "invalid_quantity");
        }

        decimal price = 0;
        int nextArg = 3;
        if (args.Length > 3 && !args[3].StartsWith("--", StringComparison.Ordinal))
        {
            if (!decimal.TryParse(args[3], System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out decimal parsedPrice))
            {
                // Previously an unparseable price fell through to price=0, which
                // silently downgraded a limit order to a MARKET order at the
                // venue. Reject it instead.
                return CommandResult.Fail(
                    $"invalid_price: '{args[3]}' is not a number. Omit the price for a MARKET order, " +
                    "or pass a decimal limit price.",
                    "invalid_price");
            }
            if (parsedPrice < 0)
            {
                // A negative price used to read as "no price", i.e. a MARKET order.
                return CommandResult.Fail(
                    $"invalid_price: '{args[3]}' is negative. Omit the price for a MARKET order.",
                    "invalid_price");
            }
            price = parsedPrice;
            nextArg = 4;
        }

        // Parse optional flags from remaining args
        OrderType orderType = price > 0 ? OrderType.LIMIT : OrderType.MARKET;
        TimeInForce tif = TimeInForce.GTC;
        bool reduceOnly = false;
        PositionSide positionSideOverride = PositionSide.BOTH;
        bool hasPositionSideOverride = false;
        bool emulated = false;
        bool iceberg = false;
        MarketType marketOverride = MarketType.FUTURES;
        bool hasMarketOverride = false;
        string? clientOrderIdOverride = null;
        // TPSL inline-placement params. When tpPercent / slPercent are set,
        // OrderRequestData.{takeProfitSettings,stopLossSettings} are populated
        // so MTCore tracks the trade through TPSL bookkeeping (the only path
        // that reaches the reports Firebird DB on close).
        float tpPercent = 0f;
        OrderType tpType = OrderType.LIMIT;
        float slPercent = 0f;
        OrderType slType = OrderType.MARKET;
        bool trailingStop = false;
        float trailingSpread = 0f;

        for (int i = nextArg; i < args.Length; i++)
        {
            if (args[i].Equals("--type", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
            {
                if (!OrderArgParser.TryParsePlaceOrderType(args[++i], out OrderType ot,
                        out string? typeCode, out string? typeError))
                {
                    return CommandResult.Fail(OrderArgParser.FormatError(typeCode, typeError), typeCode);
                }
                orderType = ot;
            }
            else if (args[i].Equals("--tif", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
            {
                if (!OrderArgParser.TryParseTimeInForce(args[++i], out TimeInForce t,
                        out string? tifCode, out string? tifError))
                {
                    return CommandResult.Fail(OrderArgParser.FormatError(tifCode, tifError), tifCode);
                }
                tif = t;
            }
            else if (args[i].Equals("--reduce-only", StringComparison.OrdinalIgnoreCase))
            {
                reduceOnly = true;
            }
            else if (args[i].Equals("--position-side", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
            {
                if (!OrderArgParser.TryParsePositionSide(args[++i], out PositionSide ps,
                        out string? psCode, out string? psError))
                {
                    return CommandResult.Fail(OrderArgParser.FormatError(psCode, psError), psCode);
                }
                positionSideOverride = ps;
                hasPositionSideOverride = true;
            }
            else if (args[i].Equals("--emulated", StringComparison.OrdinalIgnoreCase))
            {
                emulated = true;
            }
            else if (args[i].Equals("--iceberg", StringComparison.OrdinalIgnoreCase))
            {
                iceberg = true;
            }
            else if (args[i].Equals("--market", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
            {
                if (!OrderArgParser.TryParseMarketType(args[++i], out MarketType mt,
                        out string? mtCode, out string? mtError))
                {
                    return CommandResult.Fail(OrderArgParser.FormatError(mtCode, mtError), mtCode);
                }
                marketOverride = mt;
                hasMarketOverride = true;
            }
            else if (args[i].Equals("--client-order-id", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
            {
                clientOrderIdOverride = args[++i];
                if (!OrderArgParser.IsValidClientOrderId(clientOrderIdOverride))
                {
                    return CommandResult.Fail(
                        OrderArgParser.DescribeInvalidClientOrderId(clientOrderIdOverride),
                        "invalid_client_order_id");
                }
            }
            else if (args[i].Equals("--tp-percent", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
            {
                if (!OrderArgParser.TryParseDistancePercent(args[++i], "invalid_tp_percent", side == OrderSideType.SELL,
                        out decimal tpPctValue, out string? tpPctCode, out string? tpPctError))
                {
                    return CommandResult.Fail(OrderArgParser.FormatError(tpPctCode, tpPctError), tpPctCode);
                }
                tpPercent = (float)tpPctValue;
            }
            else if (args[i].Equals("--tp-type", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
            {
                if (!OrderArgParser.TryParseTpslOrderType(args[++i], "--tp-type", out tpType,
                        out string? tpCode, out string? tpError))
                {
                    return CommandResult.Fail(OrderArgParser.FormatError(tpCode, tpError), tpCode);
                }
            }
            else if (args[i].Equals("--sl-percent", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
            {
                if (!OrderArgParser.TryParseDistancePercent(args[++i], "invalid_sl_percent", side == OrderSideType.BUY,
                        out decimal slPctValue, out string? slPctCode, out string? slPctError))
                {
                    return CommandResult.Fail(OrderArgParser.FormatError(slPctCode, slPctError), slPctCode);
                }
                slPercent = (float)slPctValue;
            }
            else if (args[i].Equals("--sl-type", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
            {
                if (!OrderArgParser.TryParseTpslOrderType(args[++i], "--sl-type", out slType,
                        out string? slCode, out string? slError))
                {
                    return CommandResult.Fail(OrderArgParser.FormatError(slCode, slError), slCode);
                }
            }
            else if (args[i].Equals("--trailing-stop", StringComparison.OrdinalIgnoreCase))
            {
                trailingStop = true;
            }
            else if (args[i].Equals("--trailing-spread", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
            {
                if (!OrderArgParser.TryParseDistancePercent(args[++i], "invalid_trailing_spread", true,
                        out decimal spreadValue, out string? spreadCode, out string? spreadError))
                {
                    return CommandResult.Fail(OrderArgParser.FormatError(spreadCode, spreadError), spreadCode);
                }
                trailingSpread = (float)spreadValue;
            }
            else if (args[i].StartsWith("--", StringComparison.Ordinal))
            {
                // A flag with a missing value used to fall through silently
                // (e.g. a trailing "--type" left orderType at its default).
                return CommandResult.Fail(
                    $"invalid_argument: unknown or incomplete flag '{args[i]}' for orders place. " +
                    "Known: --type --tif --reduce-only --position-side --emulated --iceberg --market " +
                    "--client-order-id --tp-percent --tp-type --sl-percent --sl-type --trailing-stop --trailing-spread",
                    "invalid_argument");
            }
        }

        if (orderType == OrderType.LIMIT && price <= 0)
        {
            return CommandResult.Fail(
                "invalid_price: a LIMIT order needs a price above 0.", "invalid_price");
        }

        // All argument validation passed — now it is safe to touch a connection.
        CoreConnection? conn = ResolveConnection(targetProfile, out CommandResult? error);
        if (conn == null)
        {
            return error!;
        }
        // Determine market type.  Explicit --market wins outright; otherwise fall back
        // to the cached pair-info, with FUTURES as the default when the symbol isn't
        // in the exchange-info store yet.
        MarketType marketType;
        if (hasMarketOverride)
        {
            marketType = marketOverride;
        }
        else
        {
            marketType = MarketType.FUTURES;
            TradePairSnapshot? pairInfo = conn.ExchangeInfoStore.GetTradePair(symbol);
            if (pairInfo != null)
            {
                marketType = pairInfo.MarketType;
            }
        }

        // Determine position side: explicit override > auto-derive (FUTURES + HEDGE only).
        // SPOT / MARGIN orders always use BOTH on Bybit even if the account is
        // flagged HEDGE — the hedge flag only governs derivatives.
        //
        // The auto-derive path used to default to BOTH when AccountStore was cold
        // (no AccountInfoData yet on a fresh connect), which is silently WRONG on
        // a HEDGE-mode account: BYBIT rejects with "position idx not match position
        // mode" (retCode 10001). Prime the cache via ForceRefreshAccount on the
        // first auto-derive miss so the second read returns the real mode, and
        // surface a clear error if the prime still doesn't yield a snapshot.
        PositionSide positionSide;
        if (hasPositionSideOverride)
        {
            positionSide = positionSideOverride;
        }
        else if (marketType != MarketType.FUTURES)
        {
            // Spot / margin: position mode does not apply.
            positionSide = PositionSide.BOTH;
        }
        else
        {
            // Auto-derive priority:
            //   1. An open position for this symbol — match its positionSide
            //      (the venue's own state of truth; survives mismatches between
            //      MTCore's reported PositionMode and the per-symbol mode that
            //      BYBIT may have overridden).
            //   2. The per-market AccountInfo.PositionMode snapshot.
            //
            // BYBIT sends one AccountInfoData drop per market; the SPOT drop's
            // positionModeType is meaningless and defaults to HEDGE=0. Use the
            // per-market accessor so we read FUTURES positionMode, not whichever
            // market happened to land last in the long-lived store.
            PositionSnapshot? openForSymbol = null;
            foreach (var p in conn.AccountStore.GetPositions(openOnly: true))
            {
                if (p.Symbol.Equals(symbol, StringComparison.OrdinalIgnoreCase) && p.MarketType == marketType)
                {
                    openForSymbol = p;
                    break;
                }
            }
            if (openForSymbol != null)
            {
                positionSide = openForSymbol.PositionSide;
            }
            else
            {
                AccountInfoSnapshot? accountInfo = conn.AccountStore.GetAccountInfo(marketType);
                if (accountInfo == null)
                {
                    conn.ForceRefreshAccount();
                    accountInfo = conn.AccountStore.GetAccountInfo(marketType);
                }

                if (accountInfo == null)
                {
                    return CommandResult.Fail(
                        $"[{conn.Name}] Cannot auto-derive position_side for {marketType}: " +
                        "AccountInfo cache is empty for that market and the force-refresh " +
                        "transient subscribe yielded no AccountInfoData. Pass --position-side " +
                        "BOTH|LONG|SHORT explicitly, or retry once the connection has settled.");
                }

                positionSide = accountInfo.PositionMode switch
                {
                    PositionModeType.HEDGE   => (side == OrderSideType.BUY ? PositionSide.LONG : PositionSide.SHORT),
                    PositionModeType.ONE_WAY => PositionSide.BOTH,
                    _                        => PositionSide.BOTH,
                };
            }
        }

        if (!confirmed)
        {
            string? typeStr = orderType == OrderType.MARKET ? "MARKET" : $"LIMIT @ {price}";
            return CommandResult.Fail(
                $"[{conn.Name}] ⚠ Place {side} {qty} {symbol} ({typeStr}, TIF={tif}, ReduceOnly={reduceOnly}, Emulated={emulated})?\n" +
                $"  Market: {marketType}, PositionSide: {positionSide}\n" +
                $"  Re-run with --confirm flag.");
        }

        // MTCore 0.7.26721+ added OrderRequestData.maxOrderBufferType/maxOrderBuffer
        // (serialized after orderAutoAdjustment). BuildOrderRequest leaves them at their
        // defaults ((byte)0 / 0f) to match the native manual-order paths (BotClient
        // CommandAddOrder, MoonTrader OrderFormVE), which never set them; the buffer only
        // applies alongside orderAutoAdjustment, which we also leave off.
        var orderRequest = BuildOrderRequest(
            conn.Profile.Exchange, marketType, symbol, side, qty, price,
            positionSide, reduceOnly, orderType, emulated, iceberg);

        // Attach TPSL settings inline when the caller asked for them. Setting
        // takeProfitSettings.isOn / stopLossSettings.isOn = true is what
        // routes MTCore through its TPSL bookkeeping path on close — the
        // only path that writes a row into the reports Firebird DB.
        // See docs/TPSL_SAFETY_GUIDE.md for the full pattern.
        if (tpPercent > 0f)
        {
            orderRequest.takeProfitSettings = new TakeProfitSettings
            {
                isOn = true,
                percentage = tpPercent,
                orderType = tpType,
            };
        }
        if (slPercent > 0f)
        {
            var sl = new StopLossSettings
            {
                isOn = true,
                percentage = slPercent,
                orderType = slType,
            };
            if (trailingStop)
            {
                sl.tralingIsOn = true;
                if (trailingSpread > 0f) { sl.trailingSpread = trailingSpread; }
            }
            orderRequest.stopLossSettings = sl;
        }
        if (!string.IsNullOrEmpty(clientOrderIdOverride))
        {
            // MTShared OrderRequestData carries clientOrderId; the venue may still
            // overwrite it with its broker-prefix (Binance/OKX), but for the cases
            // where the venue passes it through (Bybit), our id survives end to end.
            orderRequest.clientOrderId = clientOrderIdOverride;
        }

        // BUG-2 fix: snapshot pre-place open-order ids so we can recover the
        // exchange-assigned ClientOrderId post-send (the wire response does not
        // echo it directly; we diff the AccountStore instead).
        conn.ForceRefreshOrders(timeoutMs: 1_500);
        var preIds = new HashSet<string>(
            (conn.AccountStore.GetOrders(activeOnly: true) ?? Array.Empty<OrderSnapshot>())
                .Select(o => o.ClientOrderId ?? string.Empty));

        NotificationMessageData? notification = conn.PlaceOrder(orderRequest);

        // BYBIT venue-drift recovery: the venue can reject with
        // retCode 10001 "position idx not match position mode" when the
        // account-wide PositionMode flag we derived from disagrees with the
        // per-symbol mode the venue actually enforces (some venues advertise
        // an account-wide PositionMode that disagrees with the per-symbol
        // mode actually enforced). When auto-derive picked the wrong side AND
        // no override was supplied, retry once with the alternate side.
        if (notification != null
            && !hasPositionSideOverride
            && marketType == MarketType.FUTURES
            && notification.msgString != null
            && notification.msgString.IndexOf("position idx not match position mode", StringComparison.OrdinalIgnoreCase) >= 0)
        {
            PositionSide retrySide = positionSide == PositionSide.BOTH
                ? (side == OrderSideType.BUY ? PositionSide.LONG : PositionSide.SHORT)
                : PositionSide.BOTH;
            orderRequest.positionSide = retrySide;
            NotificationMessageData? retryNotif = conn.PlaceOrder(orderRequest);
            if (retryNotif != null && retryNotif.IsOk)
            {
                notification = retryNotif;
                positionSide = retrySide;
            }
            else if (retryNotif != null)
            {
                // Retry also failed — surface BOTH attempts in the message so
                // the operator can see the venue-drift signal clearly.
                notification = new NotificationMessageData
                {
                    notificationCode = retryNotif.notificationCode,
                    msgString = $"position_side retry FAILED on both sides. " +
                        $"first({positionSide})={notification.msgString}; " +
                        $"second({retrySide})={retryNotif.msgString}",
                };
            }
        }

        if (notification == null)
        {
            // The reply may have been lost after Core accepted the order. A
            // fresh active-order read can prove acceptance for a limit order;
            // for a market fill there is no active row, so stay unconfirmed.
            bool readBack = conn.ForceRefreshOrders(timeoutMs: 1_500);
            IReadOnlyList<OrderSnapshot> after =
                conn.AccountStore.GetOrders(activeOnly: true) ?? Array.Empty<OrderSnapshot>();
            var newOrders = new List<OrderSnapshot>();
            foreach (OrderSnapshot o in after)
            {
                if (!preIds.Contains(o.ClientOrderId ?? string.Empty))
                {
                    newOrders.Add(o);
                }
            }

            if (readBack && !string.IsNullOrEmpty(orderRequest.clientOrderId))
            {
                foreach (OrderSnapshot o in newOrders)
                {
                    if (string.Equals(o.ClientOrderId, orderRequest.clientOrderId,
                            StringComparison.OrdinalIgnoreCase))
                    {
                        return CommandResult.Ok(
                            $"[{conn.Name}] Place {side} {qty} {symbol}: no reply, but order " +
                            $"{o.ClientOrderId} is live in the order book — accepted; " +
                            "confirm fill state with `account orders`.",
                            new
                            {
                                Server = conn.Name,
                                Symbol = symbol,
                                Side = side.ToString(),
                                ClientOrderId = o.ClientOrderId,
                                ReadBack = "active_order",
                            });
                    }
                }
            }

            string detail = !readBack
                ? "the order-book read-back did not complete."
                : newOrders.Count == 0
                    ? "no new active order was observed (a market order may have filled)."
                    : $"{newOrders.Count} new active orders were observed; none can be attributed.";
            return VendorReply.Unconfirmed(
                $"[{conn.Name}] Place {side} {qty} {symbol}",
                detail: detail);
        }

        // Best-effort coid recovery: poll for the new order to appear in
        // AccountStore. If unavailable (race / paper-only), we still return
        // success without a coid rather than failing. A MARKET order fills at
        // once and never rests in the active book (its TP/SL legs are on the
        // opposite side), so polling could only ever time out — ~9 s per
        // market place on the remote cores. Skip it for MARKET orders.
        string? newCoid = null;
        if (notification.IsOk && orderType != OrderType.MARKET)
        {
            for (int attempt = 0; attempt < 10 && newCoid == null; attempt++)
            {
                conn.ForceRefreshOrders(timeoutMs: 500);
                var post = conn.AccountStore.GetOrders(activeOnly: true) ?? Array.Empty<OrderSnapshot>();
                var match = post.FirstOrDefault(o =>
                    o.ClientOrderId is not null
                    && !preIds.Contains(o.ClientOrderId)
                    && string.Equals(o.Symbol, symbol, StringComparison.OrdinalIgnoreCase)
                    && o.Side == side);
                if (match is not null) { newCoid = match.ClientOrderId; break; }
                System.Threading.Thread.Sleep(100);
            }
        }

        return notification.IsOk
            ? CommandResult.Ok($"[{conn.Name}] Order placed: {side} {qty} {symbol} ✓" + (emulated ? " (emulated)" : "") + (newCoid != null ? $" [{newCoid}]" : ""),
                new { Server = conn.Name, Symbol = symbol, Side = side.ToString(), Qty = qty, Price = price, Type = orderType.ToString(), Emulated = emulated, ClientOrderId = newCoid, Action = "PLACE" })
            : CommandResult.Fail($"[{conn.Name}] Place order FAILED — {notification.notificationCode}: {notification}");
    }

    private CommandResult MoveOrder(string[] args, string? targetProfile, bool confirmed)
    {
        CoreConnection? conn = ResolveConnection(targetProfile, out CommandResult? error);
        if (conn == null)
        {
            return error!;
        }

        if (args.Length < 2)
        {
            return CommandResult.Fail("Usage: orders move <clientOrderId> <newPrice> --confirm");
        }

        string? clientOrderId = args[0];
        if (!double.TryParse(args[1], System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.InvariantCulture, out double newPrice) || !double.IsFinite(newPrice) || newPrice <= 0)
        {
            return CommandResult.Fail($"Invalid price: {args[1]}");
        }

        // Find the order to get its market type
        conn.ForceRefreshOrders();
        IReadOnlyList<OrderSnapshot>? orders = conn.AccountStore.GetOrders(activeOnly: true);
        OrderSnapshot? order = null;
        foreach (OrderSnapshot o in orders)
        {
            if (o.ClientOrderId == clientOrderId)
            {
                order = o;
                break;
            }
        }

        MarketType marketType = order?.MarketType ?? MarketType.FUTURES;

        if (!confirmed)
        {
            string? info = order != null ? $" ({order.Symbol} {order.Side} currently @ {order.Price})" : "";
            return CommandResult.Fail(
                $"[{conn.Name}] ⚠ Move order {clientOrderId}{info} to {newPrice}?\n" +
                $"  Re-run with --confirm flag.");
        }

        // BUG-5 fix: snapshot the pre-move active-order id set so we can
        // detect cancel-and-replace exchanges (Bybit) where MoveOrder
        // produces a new ClientOrderId server-side.
        conn.ForceRefreshOrders(timeoutMs: 1_500);
        var preIds = new HashSet<string>(
            (conn.AccountStore.GetOrders(activeOnly: true) ?? Array.Empty<OrderSnapshot>())
                .Select(o => o.ClientOrderId ?? string.Empty));

        NotificationMessageData? notification = conn.MoveOrder(
            conn.Profile.Exchange, marketType, clientOrderId, newPrice);

        if (notification == null)
        {
            return VendorReply.Unconfirmed(
                $"[{conn.Name}] Move order {clientOrderId} to {newPrice}");
        }

        // Best-effort post-move id recovery. The id may be kept and repriced
        // (okx) or the order cancel-and-replaced under a new id (binance, bybit).
        // Live 2026-12-18: the core rounds the price to the tick size, and bybit
        // also re-sizes the quantity to keep the notional (10 @ 0.6473 → 10.6 @
        // 0.6092), so exact price / quantity matches never held and every move
        // polled all 10 attempts (~11-14 s) and returned the stale id.
        string newCoid = clientOrderId;
        if (notification.IsOk)
        {
            decimal targetPrice = (decimal)newPrice;
            for (int attempt = 0; attempt < 10; attempt++)
            {
                conn.ForceRefreshOrders(timeoutMs: 500);
                var post = conn.AccountStore.GetOrders(activeOnly: true) ?? Array.Empty<OrderSnapshot>();
                // Same id, repriced: the price left its pre-move value (or hit the target).
                var same = post.FirstOrDefault(o => o.ClientOrderId == clientOrderId);
                if (same is not null
                    && (same.Price == targetPrice || (order is not null && same.Price != order.Price)))
                {
                    newCoid = clientOrderId;
                    break;
                }
                // Replaced: the old id left the book and a new id appeared on the same
                // symbol and side (price and quantity not compared, see above).
                var replaced = same is not null ? null : post.FirstOrDefault(o =>
                    o.ClientOrderId is not null
                    && !preIds.Contains(o.ClientOrderId)
                    && order is not null
                    && string.Equals(o.Symbol, order.Symbol, StringComparison.OrdinalIgnoreCase)
                    && o.Side == order.Side);
                if (replaced is not null) { newCoid = replaced.ClientOrderId!; break; }
                System.Threading.Thread.Sleep(100);
            }
        }

        bool replacedId = newCoid != clientOrderId;
        return notification.IsOk
            ? CommandResult.Ok($"[{conn.Name}] Order {clientOrderId} moved to {newPrice} ✓" + (replacedId ? $" [new id: {newCoid}]" : ""),
                new { Server = conn.Name, ClientOrderId = newCoid, OriginalClientOrderId = clientOrderId, NewPrice = newPrice, Replaced = replacedId, Action = "MOVE" })
            : CommandResult.Fail($"[{conn.Name}] Move order FAILED — {notification.notificationCode}: {notification}");
    }

    private CommandResult SetLeverage(string[] args, string? targetProfile, bool confirmed)
    {
        CoreConnection? conn = ResolveConnection(targetProfile, out CommandResult? error);
        if (conn == null)
        {
            return error!;
        }

        if (args.Length < 2)
        {
            return CommandResult.Fail("Usage: orders set-leverage <symbol> <leverage> --confirm\n  e.g. orders set-leverage BTCUSDT 10 --confirm");
        }

        string? symbol = args[0].ToUpperInvariant();
        if (!short.TryParse(args[1], out short leverage) || leverage < 1 || leverage > 125)
        {
            return CommandResult.Fail($"Invalid leverage: {args[1]}. Must be 1-125.");
        }

        if (!confirmed)
        {
            return CommandResult.Fail($"[{conn.Name}] ⚠ Set {symbol} leverage to {leverage}x? Re-run with --confirm.");
        }

        MarketType marketType = DerivativesMarketFor(conn.ExchangeInfoStore.GetTradePair(symbol)?.MarketType);

        // Bybit rejects a single CROSS-typed leverage request on an isolated-margin account
        // ("Leverage CROSS isn't available"); the native client sets Bybit leverage through the
        // buy/sell request instead, so mirror that with buy = sell = leverage.
        NotificationMessageData? notification = conn.Profile.Exchange == ExchangeType.BYBIT
            ? conn.ModifyLeverageBuySell(marketType, symbol, leverage, leverage)
            : conn.ModifyLeverage(marketType, symbol, leverage);

        if (notification == null)
        {
            return VendorReply.Unconfirmed($"[{conn.Name}] Set leverage {symbol} {leverage}x");
        }

        // Bybit refuses a request for the leverage it already has with "leverage not modified".
        // Always send — the cached leverage can lag — and turn only that refusal into a no-op
        // success.
        if (!notification.IsOk && IsAlreadyAtLeverage(conn.Profile.Exchange, notification.msgString))
        {
            return AlreadyAtLeverage(conn, symbol, leverage);
        }

        // Binance refuses a request for the leverage it already has with "No need to change
        // leverage". That wording has also shown up as a false refusal (wrong market, or a core
        // that hadn't applied the change), so accept it as a no-op only when the cached
        // leverage_info already shows the requested value.
        if (!notification.IsOk &&
            IsConfirmedBinanceNoChange(conn.Profile.Exchange, notification.msgString,
                conn.ExchangeInfoStore.GetLeverageInfo(symbol, marketType).Leverages, leverage))
        {
            return AlreadyAtLeverage(conn, symbol, leverage);
        }

        return notification.IsOk
            ? CommandResult.Ok($"[{conn.Name}] {symbol} leverage set to {leverage}x ✓",
                new { Server = conn.Name, Symbol = symbol, Leverage = leverage, Action = "SET_LEVERAGE" })
            : CommandResult.Fail($"[{conn.Name}] Set leverage FAILED — {notification.notificationCode}: {notification}");
    }

    public const string BYBIT_LEVERAGE_NOT_MODIFIED = "leverage not modified";

    /// <summary>
    /// Market for a derivatives-only request (leverage, margin type, position mode, position
    /// margin). The trade-pair lookup is keyed by symbol only, so a symbol listed on both SPOT
    /// and FUTURES (BTCUSDT) returns whichever market loaded last. A SPOT leverage request made
    /// Binance answer "No need to change leverage" and Bybit answer "Illegal category",
    /// intermittently. Use the looked-up market only when it is DELIVERY (coin-margined
    /// symbols), and FUTURES otherwise — the same default leverage_info uses.
    /// </summary>
    public static MarketType DerivativesMarketFor(MarketType? lookedUp)
    {
        return lookedUp == MarketType.DELIVERY ? MarketType.DELIVERY : MarketType.FUTURES;
    }

    public static bool IsAlreadyAtLeverage(ExchangeType exchange, string? message)
    {
        return exchange == ExchangeType.BYBIT && !string.IsNullOrEmpty(message) &&
            message.Contains(BYBIT_LEVERAGE_NOT_MODIFIED, StringComparison.OrdinalIgnoreCase);
    }

    public const string BINANCE_NO_NEED_TO_CHANGE_LEVERAGE = "no need to change leverage";

    /// <summary>
    /// True when Binance answered "No need to change leverage" AND the cached leverage_info
    /// already holds the requested value for every leverage type it reports. Without that
    /// read-back the wording alone is not trusted (see the binance false-ack history).
    /// </summary>
    public static bool IsConfirmedBinanceNoChange(ExchangeType exchange, string? message,
        IReadOnlyDictionary<LeverageType, int> cachedLeverages, short leverage)
    {
        if (exchange != ExchangeType.BINANCE || string.IsNullOrEmpty(message) ||
            !message.Contains(BINANCE_NO_NEED_TO_CHANGE_LEVERAGE, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return cachedLeverages.Count > 0 && cachedLeverages.Values.All(v => v == leverage);
    }

    private static CommandResult AlreadyAtLeverage(CoreConnection conn, string symbol, short leverage)
    {
        return CommandResult.Ok($"[{conn.Name}] {symbol} leverage set to {leverage}x ✓ (already {leverage}x, exchange reported no change)",
            new { Server = conn.Name, Symbol = symbol, Leverage = leverage, Action = "SET_LEVERAGE", AlreadySet = true });
    }

    private CommandResult SetMarginType(string[] args, string? targetProfile, bool confirmed)
    {
        CoreConnection? conn = ResolveConnection(targetProfile, out CommandResult? error);
        if (conn == null)
        {
            return error!;
        }

        if (args.Length < 2)
        {
            return CommandResult.Fail("Usage: orders set-margin-type <symbol> <CROSS|ISOLATED> --confirm");
        }

        string? symbol = args[0].ToUpperInvariant();
        if (!Enum.TryParse<MarginType>(args[1].ToUpperInvariant(), out MarginType marginType) || marginType == MarginType.UNKNOWN)
        {
            return CommandResult.Fail($"Invalid margin type: {args[1]}. Use CROSS or ISOLATED.");
        }

        if (!confirmed)
        {
            return CommandResult.Fail($"[{conn.Name}] ⚠ Set {symbol} margin type to {marginType}? Re-run with --confirm.");
        }

        MarketType marketType = DerivativesMarketFor(conn.ExchangeInfoStore.GetTradePair(symbol)?.MarketType);

        // The overload that keeps the core's success flag: an applied change replies
        // success=true with an EMPTY message, which the text alone can't prove.
        NotificationMessageData? notification = conn.ModifyMarginType(marketType, symbol, marginType, 10_000);

        return AccountSettingReply.ToResult(
            $"[{conn.Name}] Set margin type {symbol} {marginType}",
            notification != null,
            notification?.IsOk == true,
            notification?.msgString,
            new { Server = conn.Name, Symbol = symbol, MarginType = marginType.ToString(), Action = "SET_MARGIN_TYPE" },
            new { Server = conn.Name, Symbol = symbol, MarginType = marginType.ToString(), Action = "SET_MARGIN_TYPE", AlreadySet = true });
    }

    private CommandResult SetPositionMode(string[] args, string? targetProfile, bool confirmed)
    {
        CoreConnection? conn = ResolveConnection(targetProfile, out CommandResult? error);
        if (conn == null)
        {
            return error!;
        }

        if (args.Length < 2)
        {
            return CommandResult.Fail("Usage: orders set-position-mode <symbol> <HEDGE|ONE_WAY> --confirm");
        }

        string? symbol = args[0].ToUpperInvariant();
        if (!Enum.TryParse<PositionModeType>(args[1].ToUpperInvariant(), out PositionModeType mode))
        {
            return CommandResult.Fail($"Invalid mode: {args[1]}. Use HEDGE or ONE_WAY.");
        }

        if (!confirmed)
        {
            return CommandResult.Fail($"[{conn.Name}] ⚠ Set {symbol} position mode to {mode}? Re-run with --confirm.");
        }

        MarketType marketType = DerivativesMarketFor(conn.ExchangeInfoStore.GetTradePair(symbol)?.MarketType);

        // See SetMarginType: judge by the success flag, not the (often empty) message.
        NotificationMessageData? notification = conn.SetPositionMode(marketType, symbol, mode, 10_000);

        return AccountSettingReply.ToResult(
            $"[{conn.Name}] Set position mode {symbol} {mode}",
            notification != null,
            notification?.IsOk == true,
            notification?.msgString,
            new { Server = conn.Name, Symbol = symbol, Mode = mode.ToString(), Action = "SET_POSITION_MODE" },
            new { Server = conn.Name, Symbol = symbol, Mode = mode.ToString(), Action = "SET_POSITION_MODE", AlreadySet = true });
    }

    private CommandResult GetPositionMode(string[] args, string? targetProfile)
    {
        CoreConnection? conn = ResolveConnection(targetProfile, out CommandResult? error);
        if (conn == null)
        {
            return error!;
        }

        if (args.Length < 1)
        {
            return CommandResult.Fail("Usage: orders get-position-mode <symbol>");
        }

        // Bybit's vendor SDK does not implement GetPositionModeType per symbol —
        // a SendGetPositionModeType call times out (5+s). Redirect callers
        // to the account-wide tool instead of paying that timeout.
        if (conn.Profile.Exchange == ExchangeType.BYBIT)
        {
            return CommandResult.Fail(
                $"[{conn.Name}] Position mode on Bybit is account-wide, not per-symbol. " +
                "Use 'orders get-position-mode-account' (MCP: mt_orders_get_position_mode_account) instead.");
        }

        string? symbol = args[0].ToUpperInvariant();
        MarketType marketType = DerivativesMarketFor(conn.ExchangeInfoStore.GetTradePair(symbol)?.MarketType);

        return PositionModeNotReported(conn.Name, symbol, marketType);
    }

    /// <summary>
    /// The core cannot report a symbol's position mode: MTCore fetches it from the
    /// exchange, then discards it and echoes the REQUEST's positionModeType (default
    /// HEDGE) with an empty message. Proven live 2026-12-08 — a request carrying
    /// ONE_WAY came back "ONE_WAY" on a HEDGE account (binance-server, okx-server).
    /// So no request is sent; the caller gets a clear unsupported answer instead of
    /// a value that always reads HEDGE. Confirm a mode change by the set reply.
    /// </summary>
    public static CommandResult PositionModeNotReported(string server, string symbol, MarketType marketType)
    {
        return CommandResult.Fail(
            $"[{server}] Position mode for {symbol}: not reported by the core " +
            "(its reply echoes the request, not the exchange state). " +
            "Use the reply of mt_orders_set_position_mode to confirm a mode change.",
            "unsupported",
            new { Server = server, Symbol = symbol, Market = marketType.ToString(), Reported = false, Action = "GET_POSITION_MODE" });
    }

    private CommandResult GetPositionModeAccount(string? targetProfile)
    {
        CoreConnection? conn = ResolveConnection(targetProfile, out CommandResult? error);
        if (conn == null)
        {
            return error!;
        }

        // Per-symbol exchanges: redirect to the symbol-keyed tool. The account-wide
        // snapshot's PositionMode field is not meaningful on Binance/OKX (mode
        // varies per pair), so we don't return a value that would mislead.
        if (conn.Profile.Exchange != ExchangeType.BYBIT)
        {
            return CommandResult.Fail(
                $"[{conn.Name}] Position mode on {conn.Profile.Exchange} is per-symbol, not account-wide. " +
                "Use 'orders get-position-mode <symbol>' (MCP: mt_orders_get_position_mode) instead.");
        }

        // Prime the AccountStore on first call so a cold-connect read still
        // returns the real mode rather than null. ForceRefreshAccount opens a
        // transient UDS subscribe and returns once AccountInfoData arrives.
        // Bybit's position mode is account-wide, but the FUTURES drop is the
        // one that carries the meaningful value (SPOT drop reports HEDGE=0
        // default for an unused field). Read the FUTURES snapshot specifically.
        AccountInfoSnapshot? snapshot = conn.AccountStore.GetAccountInfo(MarketType.FUTURES);
        if (snapshot == null)
        {
            conn.ForceRefreshAccount();
            snapshot = conn.AccountStore.GetAccountInfo(MarketType.FUTURES);
        }

        if (snapshot == null)
        {
            return CommandResult.Fail(
                $"[{conn.Name}] Position mode unknown — AccountInfo cache is empty and the " +
                "force-refresh transient subscribe did not yield a snapshot. Try again after the " +
                "connection settles.");
        }

        string mode = snapshot.PositionMode.ToString();
        return CommandResult.Ok(
            $"[{conn.Name}] Account-wide position mode: {mode}",
            new { Server = conn.Name, Mode = mode, Exchange = conn.Profile.Exchange.ToString() });
    }

    private CommandResult PanicSell(string[] args, string? targetProfile, bool confirmed)
    {
        CoreConnection? conn = ResolveConnection(targetProfile, out CommandResult? error);
        if (conn == null)
        {
            return error!;
        }

        if (args.Length < 1)
        {
            return CommandResult.Fail("Usage: orders panic-sell <symbol> [--deactivate] --confirm\n  Emergency market-close all positions for a symbol.");
        }

        string? symbol = args[0].ToUpperInvariant();
        bool activate = !ContainsIgnoreCase(args, "--deactivate");

        if (!confirmed)
        {
            return CommandResult.Fail($"[{conn.Name}] ⚠⚠ PANIC SELL {symbol}?? This will MARKET CLOSE all positions!\n  Re-run with --confirm flag.");
        }

        MarketType marketType = ResolvePanicSellMarketType(conn.AccountStore, conn.ExchangeInfoStore, symbol);
        NotificationMessageData? notification = conn.PanicSell(marketType, symbol, activate);
        return BuildPanicSellResult(conn.Name, symbol, activate, notification);
    }

    /// <summary>Prefer the open position's market when the symbol-only pair cache is ambiguous.</summary>
    private static MarketType ResolvePanicSellMarketType(
        AccountStore accountStore, ExchangeInfoStore exchangeInfoStore, string symbol)
    {
        // Symbols can exist on several markets. Prefer the actual open position
        // over the pair cache's default market; fall back to the cache, then
        // FUTURES, when no matching position is open.
        MarketType marketType = MarketType.FUTURES;
        PositionSnapshot? openPosition = null;
        foreach (PositionSnapshot p in accountStore.GetPositions(openOnly: true))
        {
            if (p.Symbol.Equals(symbol, StringComparison.OrdinalIgnoreCase))
            {
                openPosition = p;
                break;
            }
        }

        if (openPosition != null)
        {
            marketType = openPosition.MarketType;
        }
        else
        {
            TradePairSnapshot? pairInfo = exchangeInfoStore.GetTradePair(symbol);
            if (pairInfo != null)
            {
                marketType = pairInfo.MarketType;
            }
        }

        return marketType;
    }

    /// <summary>Preserve explicit core failures and distinguish them from an unacknowledged send.</summary>
    private static CommandResult BuildPanicSellResult(
        string server, string symbol, bool activate, NotificationMessageData? notification)
    {
        if (notification == null)
        {
            return VendorReply.Unconfirmed($"[{server}] Panic sell {symbol}");
        }

        return notification.IsOk
            ? CommandResult.Ok($"[{server}] Panic sell {symbol} {(activate ? "ACTIVATED" : "DEACTIVATED")}: {notification.msgString}",
                new { Server = server, Symbol = symbol, Activated = activate, Action = "PANIC_SELL" })
            : CommandResult.Fail($"[{server}] Panic sell {symbol} FAILED — {notification.notificationCode}: {notification.msgString}");
    }

    private CommandResult ChangeMargin(string[] args, string? targetProfile, bool confirmed)
    {
        CoreConnection? conn = ResolveConnection(targetProfile, out CommandResult? error);
        if (conn == null)
        {
            return error!;
        }

        if (args.Length < 3)
        {
            return CommandResult.Fail(
                "Usage: orders change-margin <symbol> <LONG|SHORT|BOTH> <amount> [add|reduce] --confirm\n" +
                "  Adjust isolated margin on a position. Default action: add.");
        }

        string? symbol = args[0].ToUpperInvariant();
        if (!Enum.TryParse<PositionSide>(args[1].ToUpperInvariant(), out PositionSide posSide))
        {
            return CommandResult.Fail($"Invalid position side: {args[1]}. Use LONG, SHORT, or BOTH.");
        }

        if (!decimal.TryParse(args[2], System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.InvariantCulture, out decimal amount) || amount <= 0)
        {
            return CommandResult.Fail($"Invalid amount: {args[2]}");
        }

        bool isAdd = true;
        if (args.Length >= 4 && args[3].Equals("reduce", StringComparison.OrdinalIgnoreCase))
        {
            isAdd = false;
        }

        if (!confirmed)
        {
            string? action = isAdd ? "ADD" : "REDUCE";
            return CommandResult.Fail(
                $"[{conn.Name}] ⚠ {action} {amount} margin on {symbol} {posSide}? Re-run with --confirm.");
        }

        MarketType marketType = DerivativesMarketFor(conn.ExchangeInfoStore.GetTradePair(symbol)?.MarketType);

        NotificationMessageData? notification = conn.ChangePositionMargin(
            marketType, symbol, posSide, amount, isAdd);

        if (notification == null)
        {
            return VendorReply.Unconfirmed($"[{conn.Name}] Change margin {symbol}");
        }

        return notification.IsOk
            ? CommandResult.Ok($"[{conn.Name}] {symbol} margin {(isAdd ? "added" : "reduced")} by {amount} ✓",
                new { Server = conn.Name, Symbol = symbol, Amount = amount, IsAdd = isAdd, Action = "CHANGE_MARGIN" })
            : CommandResult.Fail($"[{conn.Name}] Change margin FAILED — {notification.notificationCode}: {notification}");
    }

    private CommandResult TransferFunds(string[] args, string? targetProfile, bool confirmed)
    {
        CoreConnection? conn = ResolveConnection(targetProfile, out CommandResult? error);
        if (conn == null)
        {
            return error!;
        }

        if (args.Length < 4)
        {
            return CommandResult.Fail(
                "Usage: orders transfer <asset> <amount> <from> <to> --confirm\n" +
                "  from/to: SPOT or FUTURES\n" +
                "  e.g. orders transfer USDT 100 SPOT FUTURES --confirm");
        }

        string? asset = args[0].ToUpperInvariant();
        if (!double.TryParse(args[1], System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.InvariantCulture, out double amount) || !double.IsFinite(amount) || amount <= 0)
        {
            return CommandResult.Fail($"Invalid amount: {args[1]}");
        }

        if (!Enum.TryParse<MarketType>(args[2].ToUpperInvariant(), out MarketType fromMarket))
        {
            return CommandResult.Fail($"Invalid source: {args[2]}. Use SPOT or FUTURES.");
        }

        if (!Enum.TryParse<MarketType>(args[3].ToUpperInvariant(), out MarketType toMarket))
        {
            return CommandResult.Fail($"Invalid destination: {args[3]}. Use SPOT or FUTURES.");
        }

        if (!confirmed)
        {
            return CommandResult.Fail(
                $"[{conn.Name}] ⚠ Transfer {amount} {asset} from {fromMarket} to {toMarket}? Re-run with --confirm.");
        }

        NotificationMessageData? notification = conn.TransferFunds(fromMarket, toMarket, asset, amount);

        if (notification == null)
        {
            return VendorReply.ToResult(
                $"[{conn.Name}] Transfer {amount} {asset} from {fromMarket} to {toMarket}", "timed out");
        }

        return notification.IsOk
            ? CommandResult.Ok($"[{conn.Name}] Transferred {amount} {asset} from {fromMarket} to {toMarket} ✓",
                new { Server = conn.Name, Asset = asset, Amount = amount, From = fromMarket.ToString(), To = toMarket.ToString(), Action = "TRANSFER" })
            : CommandResult.Fail($"[{conn.Name}] Transfer FAILED — {notification.notificationCode}: {notification}", "rejected");
    }

    #endregion

    private static List<string> MarketTypesToStrings(List<MarketType> types)
    {
        var result = new List<string>(types.Count);
        foreach (MarketType t in types)
        {
            result.Add(t.ToString());
        }

        return result;
    }

    private static bool ContainsIgnoreCase(string[] args, string value)
    {
        foreach (string a in args)
        {
            if (a.Equals(value, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }
        return false;
    }


    /// <summary>Only Bybit has split buy/sell leverage on the core.</summary>
    public static bool SupportsBuySellLeverage(ExchangeType exchange)
    {
        return exchange == ExchangeType.BYBIT;
    }

    public static string BuySellNotSupportedMessage(string profileName, ExchangeType exchange)
    {
        return $"[{profileName}] Split buy/sell leverage is Bybit-only; {exchange} does not support it " +
            "(the core does not answer the request). Use mt_orders_set_leverage to set one leverage.";
    }

    private CommandResult SetLeverageBuySell(string[] args, string? targetProfile, bool confirm)
    {
        CoreConnection? conn = ResolveConnection(targetProfile, out CommandResult? error);
        if (conn == null)
        {
            return error!;
        }

        if (args.Length < 3)
        {
            return CommandResult.Fail("Usage: orders set-leverage-buysell <asset> <buy_leverage> <sell_leverage> [market] --confirm");
        }

        if (!confirm)
        {
            return CommandResult.Fail("Add --confirm to proceed with leverage change.");
        }

        // Split buy/sell leverage is a Bybit request: the native client sends it only from its
        // Bybit leverage tool, and on BINANCE / OKX the core receives it but never answers
        // (live 2026-12-17: 10 s timeout, nothing changed). Refuse up front instead of waiting.
        if (!SupportsBuySellLeverage(conn.Profile.Exchange))
        {
            return CommandResult.Fail(BuySellNotSupportedMessage(conn.Name, conn.Profile.Exchange));
        }

        if (!TryParseBuySellArgs(args, out string asset, out short buyLev, out short sellLev,
                out MarketType marketType, out string? parseError))
        {
            return CommandResult.Fail(parseError!);
        }

        NotificationMessageData? result = conn.ModifyLeverageBuySell(marketType, asset, buyLev, sellLev);
        if (result == null)
        {
            return CommandResult.Fail($"[{conn.Name}] Set buy/sell leverage {asset}: request timed out or connection lost.");
        }

        return BuySellLeverageResult(conn.Name, conn.Profile.Exchange, asset, buyLev, sellLev, result.IsOk, result.msgString);
    }

    /// <summary>
    /// Parse <c>asset buy sell [market]</c>. Coverage v26 security review: a space in the
    /// asset shifted every later argument (asset "BTCUSDT 50" made 50 the buy leverage and
    /// pushed the sell leverage into the market slot), 0 / negative leverage was sent to the
    /// core, and a misspelt market silently became (MarketType)0 because the
    /// Enum.TryParse result was ignored. Refuse all three up front.
    /// </summary>
    public static bool TryParseBuySellArgs(string[] args, out string asset, out short buyLeverage,
        out short sellLeverage, out MarketType marketType, out string? error)
    {
        asset = string.Empty;
        buyLeverage = 0;
        sellLeverage = 0;
        marketType = MarketType.FUTURES;
        error = null;

        if (args.Length < 3 || args.Length > 4)
        {
            error = "Usage: orders set-leverage-buysell <asset> <buy_leverage> <sell_leverage> [market] --confirm " +
                    $"(got {args.Length} argument(s); the asset must be one word).";
            return false;
        }

        asset = args[0].ToUpperInvariant();
        System.Globalization.CultureInfo inv = System.Globalization.CultureInfo.InvariantCulture;
        if (!short.TryParse(args[1], System.Globalization.NumberStyles.Integer, inv, out buyLeverage)
            || !short.TryParse(args[2], System.Globalization.NumberStyles.Integer, inv, out sellLeverage))
        {
            error = "Leverage values must be integers.";
            return false;
        }
        if (buyLeverage < 1 || sellLeverage < 1)
        {
            error = $"Leverage must be at least 1 (got buy {buyLeverage}, sell {sellLeverage}).";
            return false;
        }

        if (args.Length == 4)
        {
            if (!Enum.TryParse(args[3], true, out MarketType parsed)
                || !Enum.IsDefined(typeof(MarketType), parsed)
                || int.TryParse(args[3], out _))
            {
                error = $"Unknown market '{args[3]}' (use FUTURES or SPOT).";
                return false;
            }
            marketType = parsed;
        }
        return true;
    }

    /// <summary>
    /// Turn the core's reply into the command result. The reply's success flag decides — the
    /// old code reported "Leverage set" for every reply, including core errors such as
    /// "cannot set leverage [50000] gt maxLeverage [15000] by risk limit" and
    /// "params error: symbol invalid" (live, bybit-server 2026-12-17). Bybit's
    /// "leverage not modified" (already at those values) is a no-op success.
    /// </summary>
    public static CommandResult BuySellLeverageResult(
        string profileName, ExchangeType exchange, string asset, short buyLeverage, short sellLeverage,
        bool isOk, string? coreMessage)
    {
        bool alreadySet = !isOk && IsAlreadyAtLeverage(exchange, coreMessage);
        if (!isOk && !alreadySet)
        {
            return CommandResult.Fail(
                $"[{profileName}] Set buy/sell leverage FAILED for {asset} (buy={buyLeverage}x sell={sellLeverage}x) — {coreMessage}");
        }

        string suffix = alreadySet ? $" (already buy={buyLeverage}x sell={sellLeverage}x, exchange reported no change)" : string.Empty;
        return CommandResult.Ok(
            $"[{profileName}] {asset} leverage set to buy={buyLeverage}x sell={sellLeverage}x ✓{suffix}",
            new
            {
                Server = profileName,
                Symbol = asset,
                BuyLeverage = buyLeverage,
                SellLeverage = sellLeverage,
                Action = "SET_LEVERAGE_BUYSELL",
                AlreadySet = alreadySet,
            });
    }

    private CommandResult GetMultiAssetMode(string[] args, string? targetProfile)
    {
        CoreConnection? conn = ResolveConnection(targetProfile, out CommandResult? error);
        if (conn == null)
        {
            return error!;
        }

        MarketType marketType = MarketType.FUTURES;
        if (args.Length > 0)
        {
            Enum.TryParse(args[0], true, out marketType);
        }

        MultiAssetModeResultData? result = conn.GetMultiAssetMode(marketType);
        if (result == null)
        {
            return CommandResult.Fail("Request timed out or connection lost.");
        }

        return CommandResult.Ok(
            $"Multi-asset mode ({marketType}): {(result.isMultiAssetModeEnabled ? "ENABLED" : "DISABLED")}",
            new { enabled = result.isMultiAssetModeEnabled });
    }

    private CommandResult SetMultiAssetMode(string[] args, string? targetProfile, bool confirm)
    {
        CoreConnection? conn = ResolveConnection(targetProfile, out CommandResult? error);
        if (conn == null)
        {
            return error!;
        }

        if (args.Length < 1)
        {
            return CommandResult.Fail("Usage: orders set-multiasset <true|false> [market] --confirm");
        }

        if (!confirm)
        {
            return CommandResult.Fail("Add --confirm to proceed with multiasset mode change.");
        }

        bool enabled = args[0].Equals("true", StringComparison.OrdinalIgnoreCase) ||
                       args[0].Equals("on", StringComparison.OrdinalIgnoreCase) ||
                       args[0].Equals("1", StringComparison.OrdinalIgnoreCase);

        MarketType marketType = MarketType.FUTURES;
        if (args.Length > 1)
        {
            Enum.TryParse(args[1], true, out marketType);
        }

        MultiAssetModeResultData? result = conn.SetMultiAssetMode(marketType, enabled);
        if (result == null)
        {
            return CommandResult.Fail("Request timed out or connection lost.");
        }

        return CommandResult.Ok(
            $"Multi-asset mode ({marketType}): set to {(enabled ? "ENABLED" : "DISABLED")} — {result.msgString}",
            new { enabled = result.isMultiAssetModeEnabled, message = result.msgString });
    }

    private CommandResult MoveBatchOrders(string[] args, string? targetProfile, bool confirmed)
    {
        CoreConnection? conn = ResolveConnection(targetProfile, out CommandResult? error);
        if (conn == null)
        {
            return error!;
        }

        if (args.Length < 1)
        {
            return CommandResult.Fail("Usage: orders move-batch <orders_json> [market] --confirm\n  JSON: {\"clientOrderId\": newPrice, ...}");
        }

        if (!confirmed)
        {
            return CommandResult.Fail($"[{conn.Name}] ⚠ Move batch orders? Re-run with --confirm.");
        }

        MarketType marketType = MarketType.FUTURES;
        string ordersJson = args[0];

        if (args.Length > 1)
        {
            if (Enum.TryParse<MarketType>(args[1].ToUpperInvariant(), out MarketType mt))
            {
                marketType = mt;
            }
        }

        var orders = new Dictionary<string, decimal>();
        try
        {
            var parsed = Newtonsoft.Json.JsonConvert.DeserializeObject<Dictionary<string, decimal>>(ordersJson);
            if (parsed != null)
            {
                orders = parsed;
            }
        }
        catch
        {
            return CommandResult.Fail("Invalid JSON. Expected: {\"clientOrderId\": newPrice, ...}");
        }

        // Judge by the core's success flag: an applied batch replies with an empty message.
        NotificationMessageData? notification = conn.MoveBatchOrders(marketType, orders);
        return MoveBatchResult(conn.Name, marketType, orders, notification);
    }

    /// <summary>
    /// Result of a batch move, judged by the reply's success flag (not its text).
    /// null reply → unconfirmed (read the book back before retrying).
    /// </summary>
    public static CommandResult MoveBatchResult(string server, MarketType marketType,
        IReadOnlyDictionary<string, decimal> orders, NotificationMessageData? notification)
    {
        string action = $"[{server}] Move batch ({orders.Count} orders)";
        object BuildData(bool success, string message) => new
        {
            Server = server,
            Market = marketType.ToString(),
            Count = orders.Count,
            Orders = orders.Select(kv => new { ClientOrderId = kv.Key, NewPrice = kv.Value }).ToList(),
            Success = success,
            Message = message,
            Action = "MOVE_BATCH",
        };

        if (notification == null)
        {
            return VendorReply.Unconfirmed(action, BuildData(false, string.Empty));
        }

        string text = (notification.msgString ?? string.Empty).Trim();
        if (notification.IsOk)
        {
            string suffix = string.IsNullOrEmpty(text) ? string.Empty : $" — {text}";
            return CommandResult.Ok($"{action}: OK ✓{suffix}", BuildData(true, text));
        }

        string body = string.IsNullOrEmpty(text) ? "(empty reply)" : text;
        return CommandResult.Fail($"{action}: FAILED — {body}", "rejected", BuildData(false, text));
    }

    private CommandResult JoinOrder(string[] args, string? targetProfile)
    {
        CoreConnection? conn = ResolveConnection(targetProfile, out CommandResult? error);
        if (conn == null)
        {
            return error!;
        }

        if (args.Length < 1)
        {
            return CommandResult.Fail("Usage: orders join <client_order_id> [market]");
        }

        string clientOrderId = args[0];
        MarketType marketType = MarketType.FUTURES;
        if (args.Length > 1)
        {
            if (Enum.TryParse<MarketType>(args[1].ToUpperInvariant(), out MarketType mt))
            {
                marketType = mt;
            }
        }

        return SendWithTpslReadBack(conn, clientOrderId, $"[{conn.Name}] Join order {clientOrderId}", "JOIN",
            () => conn.JoinOrder(marketType, clientOrderId), TpslSplitJoinReadBack.JoinApplied);
    }

    /// <summary>
    /// Send a split/join and judge it by the TPSL book, not the reply text: live, the
    /// core applies a split while replying "could not find tpsl" and applies a join
    /// with an empty reply (see <see cref="TpslSplitJoinReadBack"/>). The book is read
    /// for the order's symbol before and after the send. When the order or the book
    /// can't be read first, the reply-based result is kept (no proof either way).
    /// </summary>
    private static CommandResult SendWithTpslReadBack(CoreConnection conn, string clientOrderId, string label,
        string action, Func<string> send,
        Func<IReadOnlyList<TpslEntry>, IReadOnlyList<TpslEntry>, bool> applied)
    {
        OrderSnapshot? order = null;
        if (conn.ForceRefreshOrders(5_000))
        {
            order = conn.AccountStore.GetOrders(activeOnly: true)
                .FirstOrDefault(o => String.Equals(o.ClientOrderId, clientOrderId, StringComparison.Ordinal));
        }
        if (order == null || !TpslBookRead.TryRead(conn, 5_000))
        {
            return VendorReply.ToResult(label, send());
        }

        string symbol = order.Symbol;
        IReadOnlyList<TpslEntry> before = TpslSplitJoinReadBack.ForSymbol(TpslBook(conn), symbol);
        string reply = send();
        string body = String.IsNullOrWhiteSpace(reply) ? "(empty reply)" : reply.Trim();

        IReadOnlyList<TpslEntry> after = before;
        bool confirmed = false;
        System.Diagnostics.Stopwatch sw = System.Diagnostics.Stopwatch.StartNew();
        // Read first, then pause between reads: the book is often updated by the
        // time the reply arrives, and the old leading 750 ms sleep cost that on
        // every split / join.
        bool firstRead = true;
        while (sw.ElapsedMilliseconds < 6_000)
        {
            if (!firstRead)
            {
                System.Threading.Thread.Sleep(750);
            }
            firstRead = false;
            if (TpslBookRead.TryRead(conn, 2_000))
            {
                after = TpslSplitJoinReadBack.ForSymbol(TpslBook(conn), symbol);
                if (applied(before, after))
                {
                    confirmed = true;
                    break;
                }
            }
        }

        if (confirmed)
        {
            return CommandResult.Ok(
                $"{label}: applied — verified via TPSL book ({before.Count} → {after.Count} TPSL for {symbol}); core reply: {body}",
                new
                {
                    Server = conn.Name,
                    ClientOrderId = clientOrderId,
                    Symbol = symbol,
                    Action = action,
                    TpslBefore = before.Count,
                    TpslAfter = after.Count,
                    CoreReply = body,
                });
        }

        VendorOutcome outcome = VendorReply.Classify(reply, out _);
        if (outcome is VendorOutcome.Applied or VendorOutcome.Unknown)
        {
            return CommandResult.Fail(
                $"{label}: unconfirmed — core reply: {body}, but the TPSL book for {symbol} did not change " +
                $"as expected within 6s ({before.Count} → {after.Count} TPSL). Re-check with `tpsl list`.",
                "unconfirmed");
        }
        return VendorReply.ToResult(label, reply);
    }

    private static IEnumerable<TpslEntry> TpslBook(CoreConnection conn)
    {
        TPSLStore? store = conn.TPSLStore;
        if (store == null)
        {
            return Enumerable.Empty<TpslEntry>();
        }
        return store.GetAll().Select(p => new TpslEntry(p.Id, p.Symbol, p.Qty));
    }

    private CommandResult SplitOrder(string[] args, string? targetProfile)
    {
        if (args.Length < 1)
        {
            return CommandResult.Fail("Usage: orders split <client_order_id> [count] [percentage] [market]");
        }

        string clientOrderId = args[0];
        byte count = 2;
        float percentage = PartialClose.SPLIT_OFFSET_PERCENT;
        MarketType marketType = MarketType.FUTURES;

        if (args.Length > 1 && (!byte.TryParse(args[1], System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture, out count) || count < 2))
        {
            return CommandResult.Fail(
                $"invalid_count: '{args[1]}' is not a whole number from 2 to 255.", "invalid_count");
        }
        if (args.Length > 2)
        {
            if (!OrderArgParser.TryParseSharePercent(args[2], out decimal pct,
                    out string? pctCode, out string? pctError))
            {
                return CommandResult.Fail(OrderArgParser.FormatError(pctCode, pctError), pctCode);
            }
            percentage = (float)pct;
        }
        if (args.Length > 3)
        {
            if (!OrderArgParser.TryParseMarketType(args[3], out marketType,
                    out string? mtCode, out string? mtError))
            {
                return CommandResult.Fail(OrderArgParser.FormatError(mtCode, mtError), mtCode);
            }
        }

        CoreConnection? conn = ResolveConnection(targetProfile, out CommandResult? error);
        if (conn == null)
        {
            return error!;
        }

        return SendWithTpslReadBack(conn, clientOrderId, $"[{conn.Name}] Split order {clientOrderId} into {count} parts",
            "SPLIT", () => conn.SplitOrder(marketType, clientOrderId, count, percentage),
            TpslSplitJoinReadBack.SplitApplied);
    }

    private CommandResult TransferAccountFunds(string[] args, string? targetProfile, bool confirmed)
    {
        CoreConnection? conn = ResolveConnection(targetProfile, out CommandResult? error);
        if (conn == null)
        {
            return error!;
        }

        if (args.Length < 4)
        {
            return CommandResult.Fail("Usage: orders fund-transfer <FUNDING|TRADING> <asset> <amount> <FUNDING|TRADING> --confirm");
        }

        if (!confirmed)
        {
            return CommandResult.Fail($"[{conn.Name}] ⚠ Transfer funds? Re-run with --confirm.");
        }

        if (!Enum.TryParse<AccountType>(args[0].ToUpperInvariant(), out AccountType fromAccount) ||
            fromAccount == AccountType.UNKNOWN)
        {
            return CommandResult.Fail($"Invalid from account: {args[0]}. Use FUNDING or TRADING.");
        }

        string asset = args[1].ToUpperInvariant();
        // Invariant and without thousands separators: "1,5" used to be read as 15.
        if (!double.TryParse(args[2], System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out double amount)
            || !double.IsFinite(amount) || amount <= 0)
        {
            return CommandResult.Fail($"Invalid amount: {args[2]}");
        }

        if (!Enum.TryParse<AccountType>(args[3].ToUpperInvariant(), out AccountType toAccount) ||
            toAccount == AccountType.UNKNOWN)
        {
            return CommandResult.Fail($"Invalid to account: {args[3]}. Use FUNDING or TRADING.");
        }

        string result = conn.TransferFunds(fromAccount, asset, amount, toAccount);
        return VendorReply.ToResult(
            $"[{conn.Name}] Transfer {amount} {asset} from {fromAccount} to {toAccount}", result);
    }

    private CommandResult ClosePositionByTPSL(string[] args, string? targetProfile, bool confirmed)
    {
        CoreConnection? conn = _manager.Resolve(targetProfile);
        if (conn == null)
        {
            return CommandResult.Fail("Not connected. Use: connect <profile>");
        }

        if (!confirmed)
        {
            return CommandResult.Fail("close-by-tpsl requires --confirm. This will close the position via TPSL.");
        }

        if (args.Length < 1)
        {
            return CommandResult.Fail("Usage: orders close-by-tpsl <symbol> [--market <type>] [--side <LONG|SHORT>] --confirm");
        }

        string symbol = args[0];
        MarketType marketType = MarketType.FUTURES;
        PositionSide posSide = PositionSide.BOTH;
        // order_type defaults to MARKET (back-compat with earlier behaviour).
        // The MCP wrapper exposes the semantic via the order_type schema field;
        // callers that pass no override still get MARKET.
        OrderType orderType = OrderType.MARKET;

        for (int i = 1; i < args.Length; i++)
        {
            if (args[i] == "--market" && i + 1 < args.Length)
            {
                Enum.TryParse(args[++i], true, out marketType);
            }
            else if (args[i] == "--side" && i + 1 < args.Length)
            {
                Enum.TryParse(args[++i], true, out posSide);
            }
            else if (args[i] == "--order-type" && i + 1 < args.Length)
            {
                // Semantic-first per CD-6: v423's controller has the
                // "close-to-report single/list" name pair swapped; we use
                // the order_type value semantically (MARKET = immediate
                // close, LIMIT = post-only-style close at last price).
                // An unrecognised value must NOT fall back to the default —
                // a typo would flip a LIMIT close into an immediate MARKET
                // close of the position.
                if (!OrderArgParser.TryParseCloseByTpslOrderType(args[++i], out OrderType parsedOrderType,
                        out string? otCode, out string? otError))
                {
                    return CommandResult.Fail(OrderArgParser.FormatError(otCode, otError), otCode);
                }
                orderType = parsedOrderType;
            }
        }

        // close-by-tpsl closes through MTCore's TPSL bookkeeping path so the
        // round-trip lands in the reports DB. On CORE 25810 the dedicated
        // SendClosePositionByTPSLRequest wire method is silently ignored (no ack,
        // no close). The canonical path — the one mt_tpsl_panic uses and that is
        // confirmed working on 25810 — is the per-TPSL panic-sell
        // (SendPanicSellRequest echoing the full cached TPSLInfoData). Resolve the
        // symbol's TPSL and route through it. Prime the TPSL book first: a read
        // that produced no list is not an empty book and cannot prove absence.
        if (!TpslBookRead.TryRead(conn, 5_000))
        {
            return CommandResult.Fail(
                $"[{conn.Name}] close-by-tpsl read_failed: no TPSL list arrived within the read window " +
                "(5s); no request was sent. Re-run `tpsl list`.",
                "read_failed");
        }
        conn.ForceRefreshAccount();

        // Find the TPSL entry for this symbol (+ side on HEDGE accounts). The
        // TPSL's exit-order Side is the inverse of the position side: a LONG
        // position is closed by a SELL bracket, a SHORT by a BUY.
        var matches = new List<TPSLPositionSnapshot>();
        TPSLStore? tpslStore = conn.TPSLStore;
        if (tpslStore != null)
        {
            foreach (TPSLPositionSnapshot t in tpslStore.GetAll())
            {
                if (string.Equals(t.Symbol, symbol, StringComparison.OrdinalIgnoreCase)
                    && t.MarketType == marketType)
                {
                    matches.Add(t);
                }
            }
        }
        if (matches.Count == 0)
        {
            return CommandResult.Fail(
                $"[{conn.Name}] No TPSL found for {symbol} ({marketType}). close-by-tpsl closes via the " +
                "TPSL bookkeeping path, so the position must have a TPSL attached — check `tpsl list` " +
                "(run `tpsl subscribe` first). To force a plain market close use `orders panic-sell`.");
        }
        // Narrow by side on HEDGE accounts (LONG→SELL bracket, SHORT→BUY). One-way
        // accounts key the position BOTH and carry a single bracket, so if the
        // side hint matches nothing we keep the sole candidate.
        List<TPSLPositionSnapshot> picked = matches;
        if (posSide == PositionSide.LONG || posSide == PositionSide.SHORT)
        {
            OrderSideType wantExit = posSide == PositionSide.LONG ? OrderSideType.SELL : OrderSideType.BUY;
            var narrowed = new List<TPSLPositionSnapshot>();
            foreach (TPSLPositionSnapshot t in matches)
            {
                if (t.Side == wantExit) { narrowed.Add(t); }
            }
            if (narrowed.Count > 0) { picked = narrowed; }
        }
        if (picked.Count > 1)
        {
            var ids = new List<string>();
            foreach (TPSLPositionSnapshot t in picked) { ids.Add(t.Id.ToString()); }
            // Each order brings its own TPSL, so one position can have several on the
            // same side; --side only helps when a long and a short are both open.
            bool bothSides = picked.Any(t => t.Side != picked[0].Side);
            return CommandResult.Fail(
                $"[{conn.Name}] {picked.Count} TPSLs match {symbol} ({marketType}): {string.Join(", ", ids)}. " +
                (bothSides ? "Pass --side LONG or SHORT, or close" : "Close") +
                $" one part with `tpsl panic <id>`; `orders close {symbol}` closes a whole position.",
                "multiple_tpsl");
        }
        long tpslId = picked[0].Id;

        // Capture the position side for the post-close book check (one-way keys BOTH).
        PositionData? posData = conn.AccountStore.GetPositionRaw(symbol, posSide)
            ?? conn.AccountStore.GetPositionRawBySymbol(symbol);
        PositionSide verifySide = posData?.positionSide ?? posSide;
        string verifySymbol = posData?.symbol ?? symbol;

        // Panic is always MARKET; surface a note if the caller asked for LIMIT so
        // the market execution isn't silent.
        string orderTypeNote = orderType == OrderType.LIMIT
            ? " (note: order_type=LIMIT requested, but the TPSL close path executes MARKET on this CORE)"
            : "";

        // Route through the canonical per-TPSL panic-sell. Short ack timeout; the
        // position book — not the ack — is the source of truth.
        NotificationMessageData? result = conn.PanicSellTpsl(tpslId, timeoutMs: 4_000);

        bool closed = WaitForPositionGone(conn, verifySymbol, verifySide, 6_000, 750);
        if (closed)
        {
            return CommandResult.Ok(
                $"[{conn.Name}] Close-by-TPSL: {verifySymbol} {verifySide} closed via TPSL {tpslId}" +
                (result != null && result.IsOk
                    ? $" — {result.notificationCode}"
                    : " (verified via position book; wire ack not received)") + orderTypeNote);
        }
        if (result == null)
        {
            return CommandResult.Fail(
                $"[{conn.Name}] Close-by-TPSL UNCONFIRMED: no wire ack, and {verifySymbol} {verifySide} is " +
                $"still open after 6s (TPSL {tpslId}). Re-check with `account positions` / `tpsl list`.{orderTypeNote}");
        }
        return result.IsOk
            // Live 2026-12-21 (bybit): the core acks a panic on receipt and closes the
            // position 0.3–44 s later, so an open position here is usually still settling.
            ? CommandResult.Ok(
                $"[{conn.Name}] Close-by-TPSL: {verifySymbol} {verifySide} — TPSL {tpslId} {result.notificationCode} " +
                "(ack OK; position still shows open after 6s — the core can take up to ~45 s to close it, " +
                $"re-check `account positions`){orderTypeNote}",
                new { Server = conn.Name, Symbol = verifySymbol, Side = verifySide.ToString(), TpslId = tpslId, Outcome = "settling" })
            : CommandResult.Fail(
                $"[{conn.Name}] Close-by-TPSL failed: {result.notificationCode} — {result.msgString}{orderTypeNote}");
    }

    /// <summary>
    /// Poll the position book until the target (symbol, side) position is gone
    /// or <paramref name="timeoutMs"/> elapses. Each poll forces a fresh
    /// AccountInfo drop, then checks both the exact (symbol, side) key and the
    /// symbol-only fallback (one-way positions key BOTH). Returns true once the
    /// position is no longer open. This is the version-robust success signal for
    /// TPSL/position closes: it observes the actual book state instead of a
    /// per-CORE-build notification that may never arrive.
    /// </summary>
    private static bool WaitForPositionGone(
        CoreConnection conn, string symbol, PositionSide side, int timeoutMs, int pollMs)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (true)
        {
            conn.ForceRefreshAccount(2_000);
            bool stillOpen =
                conn.AccountStore.GetPositionRaw(symbol, side) != null ||
                conn.AccountStore.GetPositionRawBySymbol(symbol) != null;
            if (!stillOpen) { return true; }
            if (sw.ElapsedMilliseconds >= timeoutMs) { return false; }
            System.Threading.Thread.Sleep(pollMs);
        }
    }

    private CommandResult ResetPositionTPSL(string[] args, string? targetProfile, bool confirmed)
    {
        CoreConnection? conn = _manager.Resolve(targetProfile);
        if (conn == null)
        {
            return CommandResult.Fail("Not connected. Use: connect <profile>");
        }

        if (!confirmed)
        {
            return CommandResult.Fail("reset-tpsl requires --confirm. This clears both take-profit and stop-loss on the position.");
        }

        if (args.Length < 1)
        {
            return CommandResult.Fail("Usage: orders reset-tpsl <symbol> [--market <type>] [--side <LONG|SHORT>] --confirm");
        }

        string symbol = args[0];
        MarketType marketType = MarketType.FUTURES;
        PositionSide posSide = PositionSide.BOTH;

        for (int i = 1; i < args.Length; i++)
        {
            if (args[i] == "--market" && i + 1 < args.Length)
            {
                Enum.TryParse(args[++i], true, out marketType);
            }
            else if (args[i] == "--side" && i + 1 < args.Length)
            {
                Enum.TryParse(args[++i], true, out posSide);
            }
        }

        // Prime the position cache (positions ride the AccountInfoData drop) so
        // the first reset-tpsl after connect doesn't fail on an empty cache.
        conn.ForceRefreshAccount();

        // Echo the cached PositionData with its full identity tuple. Resolve
        // exact (symbol, side) first, then the unique open position for the
        // symbol (one-way positions key BOTH but display LONG/SHORT).
        PositionData? posData = conn.AccountStore.GetPositionRaw(symbol, posSide)
            ?? conn.AccountStore.GetPositionRawBySymbol(symbol);
        if (posData == null)
        {
            return CommandResult.Fail(
                $"[{conn.Name}] No open position for {symbol} ({posSide}). " +
                "If a HEDGE account has both LONG and SHORT open on this symbol, pass --side to disambiguate.");
        }

        TakeProfitSettings tpSettings = new TakeProfitSettings();
        StopLossSettings slSettings = new StopLossSettings();

        // Read-back needs the TPSL book; without a list from this call the reply
        // can only be an acknowledgement, and that has to be explicit.
        bool readBackAvailable = TpslBookRead.TryRead(conn, 2_000);

        NotificationMessageData? result = conn.ResetTPSL(
            conn.Profile.Exchange, posData, tpSettings, slSettings);
        if (result == null)
        {
            return CommandResult.Fail(
                $"[{conn.Name}] Reset TPSL on {symbol}: no response from Core — outcome unknown.",
                "unconfirmed");
        }
        if (!result.IsOk)
        {
            return CommandResult.Fail(
                $"[{conn.Name}] Reset TPSL failed: {result.notificationCode} — {result.jsonData}",
                "rejected");
        }

        var remaining = new List<TPSLPositionSnapshot>();
        bool anyReadBack = false;
        if (readBackAvailable)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            while (true)
            {
                bool readThisPass = TpslBookRead.TryRead(conn, 2_000);
                anyReadBack |= readThisPass;
                if (readThisPass)
                {
                    remaining = (conn.TPSLStore!.GetAll())
                        .Where(p => string.Equals(p.Symbol, symbol, StringComparison.OrdinalIgnoreCase))
                        .ToList();
                }
                if (readThisPass &&
                    (remaining.Count == 0 || remaining.All(p => !p.TakeProfitEnabled && !p.StopLossEnabled)))
                {
                    break;
                }
                if (sw.ElapsedMilliseconds >= 4_000)
                {
                    break;
                }
                System.Threading.Thread.Sleep(400);
            }
        }

        if (readBackAvailable && !anyReadBack)
        {
            return CommandResult.Fail(
                $"[{conn.Name}] Reset TPSL on {symbol}: acknowledged ({result.notificationCode}), but no TPSL " +
                "list arrived during the read-back — the effect could not be confirmed. Re-check with `tpsl list`.",
                "unconfirmed");
        }

        string positionId = $"symbol={symbol} side={posSide} market={marketType}";
        string legs = remaining.Count == 0
            ? "no TPSL entry remains for this symbol"
            : string.Join("; ", remaining.Select(p =>
                $"id {p.Id}: TP {(p.TakeProfitEnabled ? "ON" : "OFF")}, SL {(p.StopLossEnabled ? "ON" : "OFF")}"));

        if (!readBackAvailable)
        {
            return CommandResult.Fail(
                $"[{conn.Name}] Reset TPSL on {symbol}: the request was sent and acknowledged " +
                $"({result.notificationCode}), but no TPSL list arrived for the read-back — outcome " +
                "unconfirmed. Re-check with `tpsl list`.",
                "unconfirmed");
        }

        bool cleared = remaining.Count == 0
                       || remaining.All(p => !p.TakeProfitEnabled && !p.StopLossEnabled);
        return CommandResult.Ok(
            $"[{conn.Name}] Reset TPSL on {symbol}: {(cleared ? "both legs cleared" : "acknowledged — legs still enabled in read-back")}. " +
            $"Position {positionId}. Remaining: {legs}.",
            new
            {
                Server = conn.Name,
                Ack = result.notificationCode.ToString(),
                ReadBack = true,
                Position = positionId,
                ClearedBothLegs = cleared,
                Remaining = remaining.Select(p => new
                {
                    p.Id,
                    TakeProfitEnabled = p.TakeProfitEnabled,
                    StopLossEnabled = p.StopLossEnabled,
                }).ToList(),
            });
    }

    /// <summary>
    /// Update Take-Profit / Stop-Loss (and optional trailing spread) on
    /// an active order or open position.  Wires
    /// <see cref="CoreConnection.UpdateOrderTPSL"/> →
    /// <c>SendOrderTPSLUpdateRequest</c> on the MTShared wire.
    ///
    /// CLI form:
    ///   orders update-tpsl &lt;symbol&gt; &lt;BUY|SELL&gt;
    ///         [--market FUTURES|SPOT|MARGIN|DELIVERY]
    ///         [--position-side BOTH|LONG|SHORT]
    ///         [--tp &lt;percent&gt;] [--sl &lt;percent&gt;] [--trailing-spread &lt;percent&gt;]
    ///         [--client-order-id &lt;id&gt;] --confirm
    /// </summary>
    private CommandResult UpdateOrderTpsl(string[] args, string? targetProfile, bool confirmed)
    {
        if (!confirmed)
        {
            return CommandResult.Fail(
                "orders update-tpsl requires --confirm. This mutates open position TP/SL state.");
        }
        if (args.Length < 2)
        {
            return CommandResult.Fail(
                "Usage: orders update-tpsl <symbol> <BUY|SELL> " +
                "[--market FUTURES|SPOT|MARGIN|DELIVERY] " +
                "[--position-side BOTH|LONG|SHORT] " +
                "[--tp <percent>] [--sl <percent>] [--trailing-spread <percent>] " +
                "[--client-order-id <id>] --confirm");
        }

        string symbol = args[0].ToUpperInvariant();
        if (!Enum.TryParse<OrderSideType>(args[1].ToUpperInvariant(), out OrderSideType side))
        {
            return CommandResult.Fail($"Invalid side: {args[1]}. Use BUY or SELL.");
        }

        MarketType marketType = MarketType.FUTURES;
        PositionSide positionSide = side == OrderSideType.BUY ? PositionSide.LONG : PositionSide.SHORT;
        bool hasPositionSideOverride = false;
        decimal tpPercent = 0m, slPercent = 0m, trailSpread = 0m;
        bool hasTrail = false;
        string? clientOrderId = null;

        for (int i = 2; i < args.Length; i++)
        {
            if (args[i].Equals("--market", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
            {
                if (!OrderArgParser.TryParseMarketType(args[++i], out marketType,
                        out string? mtCode, out string? mtError))
                {
                    return CommandResult.Fail(OrderArgParser.FormatError(mtCode, mtError), mtCode);
                }
            }
            else if (args[i].Equals("--position-side", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
            {
                if (!OrderArgParser.TryParsePositionSide(args[++i], out positionSide,
                        out string? psCode, out string? psError))
                {
                    return CommandResult.Fail(OrderArgParser.FormatError(psCode, psError), psCode);
                }
                hasPositionSideOverride = true;
            }
            else if (args[i].Equals("--tp", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
            {
                // An unreadable value used to become 0, which switches this leg OFF.
                if (!OrderArgParser.TryParseDistancePercent(args[++i], "invalid_tp_percent", side == OrderSideType.SELL,
                        out tpPercent, out string? tpCode, out string? tpError))
                {
                    return CommandResult.Fail(OrderArgParser.FormatError(tpCode, tpError), tpCode);
                }
            }
            else if (args[i].Equals("--sl", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
            {
                // An unreadable value used to become 0, which switches this leg OFF.
                if (!OrderArgParser.TryParseDistancePercent(args[++i], "invalid_sl_percent", side == OrderSideType.BUY,
                        out slPercent, out string? slCode, out string? slError))
                {
                    return CommandResult.Fail(OrderArgParser.FormatError(slCode, slError), slCode);
                }
            }
            else if (args[i].Equals("--trailing-spread", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
            {
                if (!OrderArgParser.TryParseDistancePercent(args[++i], "invalid_trailing_spread", true,
                        out trailSpread, out string? spreadCode, out string? spreadError))
                {
                    return CommandResult.Fail(OrderArgParser.FormatError(spreadCode, spreadError), spreadCode);
                }
                hasTrail = true;
            }
            else if (args[i].Equals("--client-order-id", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
            {
                clientOrderId = args[++i];
                if (!OrderArgParser.IsValidClientOrderId(clientOrderId))
                {
                    return CommandResult.Fail(OrderArgParser.DescribeInvalidClientOrderId(clientOrderId),
                        "invalid_client_order_id");
                }
            }
        }

        if (tpPercent <= 0m && slPercent <= 0m)
        {
            return CommandResult.Fail(
                "orders update-tpsl: at least one of --tp / --sl must be > 0 (otherwise there's nothing to update).");
        }

        CoreConnection? conn = ResolveConnection(targetProfile, out CommandResult? error);
        if (conn == null) return error!;

        // The server identifies the target order by the full identity
        // tuple in OrderRequestData (clientOrderId + parentClientOrderId +
        // orderSettings + qty + price + stopPrice). A sparse request
        // built only from MCP arguments is silently rejected — the cached
        // OrderData must be echoed back with only the TP/SL settings
        // mutated. Look up the order by clientOrderId, or fall back to a
        // unique symbol+side match in the active orders list.
        conn.ForceRefreshOrders();
        OrderData? cachedOrder = null;
        if (!string.IsNullOrEmpty(clientOrderId))
        {
            cachedOrder = conn.AccountStore.GetOrderRaw(clientOrderId!);
        }
        if (cachedOrder == null)
        {
            // No clientOrderId or stale id — try a symbol+side match in
            // the active orders. If exactly one matches, use it.
            var candidates = new List<OrderSnapshot>();
            foreach (OrderSnapshot snap in conn.AccountStore.GetOrders(activeOnly: true))
            {
                if (string.Equals(snap.Symbol, symbol, StringComparison.OrdinalIgnoreCase)
                    && snap.Side == side
                    && (!hasPositionSideOverride || snap.PositionSide == positionSide))
                {
                    candidates.Add(snap);
                }
            }
            if (candidates.Count == 1)
            {
                cachedOrder = conn.AccountStore.GetOrderRaw(candidates[0].ClientOrderId);
            }
            else if (candidates.Count > 1)
            {
                return CommandResult.Fail(
                    $"[{conn.Name}] {candidates.Count} active orders match {symbol} {side}. " +
                    "Pass --client-order-id <id> to disambiguate.");
            }
        }
        if (cachedOrder == null)
        {
            return CommandResult.Fail(
                $"[{conn.Name}] No active order found for {symbol} {side} in the local cache. " +
                "Run `account orders` first to populate it, then retry with --client-order-id <id>.");
        }

        // TakeProfitSettings / StopLossSettings.isOn = true arms the leg;
        // isOn = false leaves it disabled. Percentage / trailingSpread are
        // `float` in MTShared.
        var tp = new TakeProfitSettings
        {
            isOn = tpPercent > 0m,
            percentage = (float)tpPercent,
        };
        var sl = new StopLossSettings
        {
            isOn = slPercent > 0m,
            percentage = (float)slPercent,
            tralingIsOn = hasTrail && slPercent > 0m,
            trailingSpread = (float)trailSpread,
        };

        // Echo the cached OrderData back with mutated TP/SL settings.
        var orderRequest = new OrderRequestData
        {
            exchangeType         = conn.Profile.Exchange,
            marketType           = cachedOrder.marketType,
            symbol               = cachedOrder.symbol,
            orderSideType        = cachedOrder.side,
            positionSide         = hasPositionSideOverride ? positionSide : cachedOrder.positionSide,
            qty                  = cachedOrder.qty,
            price                = cachedOrder.price,
            stopPrice            = cachedOrder.stopPrice,
            clientOrderId        = cachedOrder.clientOrderId,
            parentClientOrderId  = cachedOrder.parentClientOrderId,
            orderSettings        = cachedOrder.orderSettings,
            takeProfitSettings   = tp,
            stopLossSettings     = sl,
        };

        NotificationMessageData? notification = conn.UpdateOrderTPSL(orderRequest);
        if (notification == null)
        {
            return VendorReply.Unconfirmed(
                $"[{conn.Name}] update-tpsl {symbol} {side} (TP={tpPercent}%, SL={slPercent}%)");
        }

        string summary =
            $"TP={(tp.isOn ? tpPercent + "%" : "off")} " +
            $"SL={(sl.isOn ? slPercent + "%" : "off")}" +
            (sl.tralingIsOn ? $" trail={trailSpread}%" : "") +
            (hasPositionSideOverride ? $" positionSide={positionSide}" : "");

        return notification.IsOk
            ? CommandResult.Ok(
                $"[{conn.Name}] update-tpsl {symbol} {side} ✓ {summary} — {notification.notificationCode}",
                new
                {
                    Server = conn.Name,
                    Symbol = symbol,
                    Side = side.ToString(),
                    Market = marketType.ToString(),
                    PositionSide = positionSide.ToString(),
                    TakeProfitPercent = tp.isOn ? tpPercent : 0m,
                    StopLossPercent = sl.isOn ? slPercent : 0m,
                    TrailingSpread = sl.tralingIsOn ? trailSpread : 0m,
                    NotificationCode = notification.notificationCode.ToString(),
                    Action = "UPDATE_TPSL",
                })
            : CommandResult.Fail(
                $"[{conn.Name}] update-tpsl failed: {notification.notificationCode} — {notification.msgString}");
    }
}
