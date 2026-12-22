using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using MTShared.Network;
using MTShared.Types;

namespace MTTextClient.Commands;

/// <summary>
/// Every setting of one auto-stop, for both kinds (on balance / on reports). It is filled from the
/// core's record, changed by the command's options, checked, and written back to a record. Being a
/// record type, two instances compare by value, which is the read-back check of a write.
///
/// The rules follow the native client's dialogs: at least one condition, at least one action, losses
/// stored as -|x|, profit as |x|, the pause in milliseconds, whitelist symbols in lower case.
/// Options that would be ignored or guessed are refused instead.
/// </summary>
public sealed record AutoStopSettings
{
    public const string KIND_BALANCE = "balance";
    public const string KIND_REPORTS = "reports";

    private const string OFF = "off";
    private const Int32 DEFAULT_PAUSE_MS = 60_000;
    private const string DEFAULT_ASSET = "usdt";

    private static readonly string[] BALANCE_ONLY = { "--market", "--asset" };
    private static readonly string[] REPORTS_ONLY =
    {
        "--lookback", "--markets", "--symbols", "--exclude-symbols", "--opened-by", "--exclude-opened-by",
        "--exclude-emulated", "--liquidation-loss", "--liquidation-count",
    };
    private static readonly string[] COMMON =
    {
        "--name", "--max-loss", "--target-profit", "--stop", "--keywords", "--exclude-keywords", "--include-keywords",
        "--pause", "--pause-seconds", "--pause-keywords", "--exclude-pause-keywords", "--panic-sell", "--no-panic-sell",
        "--panic-whitelist", "--panic-whitelist-market", "--enabled",
    };

    public string Kind { get; private set; } = KIND_BALANCE;
    public long Id { get; init; }
    public string Name { get; private set; } = "";
    public bool IsRunning { get; private set; }

    public double? MaxLoss { get; private set; }
    public double? TargetProfit { get; private set; }

    public bool Stop { get; private set; }
    public string StopKeywords { get; private set; } = "";
    public bool ExcludeStopKeywords { get; private set; }
    public bool Pause { get; private set; }
    public string PauseKeywords { get; private set; } = "";
    public bool ExcludePauseKeywords { get; private set; }
    public Int32 PauseMs { get; private set; }
    public bool PanicSell { get; private set; }
    public bool PanicWhitelist { get; private set; }
    public MarketType PanicWhitelistMarket { get; private set; }
    public string PanicWhitelistSymbols { get; private set; } = "";

    // On balance
    public MarketType Market { get; private set; }
    public string Asset { get; private set; } = "";

    // On reports
    public AutoStopsTimeFrame Lookback { get; private set; }
    public string Markets { get; private set; } = "";
    public string Symbols { get; private set; } = "";
    public bool ExcludeSymbols { get; private set; }
    public string OpenedBy { get; private set; } = "";
    public bool ExcludeOpenedBy { get; private set; }
    public bool ExcludeEmulated { get; private set; }
    public double? LiquidationLoss { get; private set; }
    public Int32? LiquidationCount { get; private set; }

    /// <summary>A new, stopped auto-stop with the Stop action on (what add always created).</summary>
    public static AutoStopSettings New(string kind)
    {
        return kind == KIND_REPORTS
            ? new AutoStopSettings { Kind = kind, Stop = true, Lookback = AutoStopsTimeFrame.H1 }
            : new AutoStopSettings { Kind = kind, Stop = true, Market = MarketType.FUTURES, Asset = DEFAULT_ASSET };
    }

    public static AutoStopSettings From(AutoStopBaseData data)
    {
        if (data is AutoStopOnReportsData r)
        {
            return new AutoStopSettings
            {
                Kind = KIND_REPORTS,
                Id = r.id,
                Name = r.name ?? "",
                IsRunning = r.isRunning,
                MaxLoss = Value(r.maxLossThreshold),
                TargetProfit = Value(r.targetProfitThreshold),
                LiquidationLoss = Value(r.liquidationLossThreshold),
                LiquidationCount = r.liquidationCountThreshold.toggle ? r.liquidationCountThreshold.value : null,
                Stop = r.stopEnabled,
                StopKeywords = r.stopKeywords ?? "",
                ExcludeStopKeywords = r.excludeStopKeywords,
                Pause = r.pauseEnabled,
                PauseKeywords = r.pauseKeywords ?? "",
                ExcludePauseKeywords = r.excludePauseKeywords,
                PauseMs = r.pauseDuration,
                PanicSell = r.panicSellEnabled,
                PanicWhitelist = r.panicSellWhitelistEnabled,
                PanicWhitelistMarket = r.panicSellWhitelistMarketType,
                PanicWhitelistSymbols = r.panicSellWhitelistSymbols ?? "",
                Lookback = r.lookbackPeriod,
                Markets = JoinMarkets(r.marketTypes),
                Symbols = r.symbols ?? "",
                ExcludeSymbols = r.excludeSymbols,
                OpenedBy = r.openedBy ?? "",
                ExcludeOpenedBy = r.excludeOpenedBy,
                ExcludeEmulated = r.excludeEmulatedTrades,
            };
        }

        AutoStopOnBalanceData b = (AutoStopOnBalanceData)data;
        return new AutoStopSettings
        {
            Kind = KIND_BALANCE,
            Id = b.id,
            Name = b.name ?? "",
            IsRunning = b.isRunning,
            MaxLoss = Value(b.maxLossThreshold),
            TargetProfit = Value(b.targetProfitThreshold),
            Stop = b.stopEnabled,
            StopKeywords = b.stopKeywords ?? "",
            ExcludeStopKeywords = b.excludeStopKeywords,
            Pause = b.pauseEnabled,
            PauseKeywords = b.pauseKeywords ?? "",
            ExcludePauseKeywords = b.excludePauseKeywords,
            PauseMs = b.pauseDuration,
            PanicSell = b.panicSellEnabled,
            PanicWhitelist = b.panicSellWhitelistEnabled,
            PanicWhitelistMarket = b.panicSellWhitelistMarketType,
            PanicWhitelistSymbols = b.panicSellWhitelistSymbols ?? "",
            Market = b.marketType,
            Asset = (b.quoteAsset ?? "").ToLowerInvariant(),
        };
    }

    public AutoStopBaseData ToData()
    {
        if (Kind == KIND_REPORTS)
        {
            return new AutoStopOnReportsData
            {
                id = Id,
                name = Name,
                isRunning = IsRunning,
                maxLossThreshold = Threshold(MaxLoss),
                targetProfitThreshold = Threshold(TargetProfit),
                liquidationLossThreshold = Threshold(LiquidationLoss),
                liquidationCountThreshold = new ToggleIntValueData(LiquidationCount.HasValue, LiquidationCount ?? 0),
                stopEnabled = Stop,
                stopKeywords = StopKeywords,
                excludeStopKeywords = ExcludeStopKeywords,
                pauseEnabled = Pause,
                pauseKeywords = PauseKeywords,
                excludePauseKeywords = ExcludePauseKeywords,
                pauseDuration = PauseMs,
                panicSellEnabled = PanicSell,
                panicSellWhitelistEnabled = PanicWhitelist,
                panicSellWhitelistMarketType = PanicWhitelistMarket,
                panicSellWhitelistSymbols = PanicWhitelistSymbols,
                lookbackPeriod = Lookback,
                marketTypes = Markets.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(Enum.Parse<MarketType>).ToList(),
                symbols = Symbols,
                excludeSymbols = ExcludeSymbols,
                openedBy = OpenedBy,
                excludeOpenedBy = ExcludeOpenedBy,
                excludeEmulatedTrades = ExcludeEmulated,
            };
        }

        return new AutoStopOnBalanceData
        {
            id = Id,
            name = Name,
            isRunning = IsRunning,
            marketType = Market,
            quoteAsset = Asset,
            maxLossThreshold = Threshold(MaxLoss),
            targetProfitThreshold = Threshold(TargetProfit),
            stopEnabled = Stop,
            stopKeywords = StopKeywords,
            excludeStopKeywords = ExcludeStopKeywords,
            pauseEnabled = Pause,
            pauseKeywords = PauseKeywords,
            excludePauseKeywords = ExcludePauseKeywords,
            pauseDuration = PauseMs,
            panicSellEnabled = PanicSell,
            panicSellWhitelistEnabled = PanicWhitelist,
            panicSellWhitelistMarketType = PanicWhitelistMarket,
            panicSellWhitelistSymbols = PanicWhitelistSymbols,
        };
    }

    /// <summary>The settings after <paramref name="flags"/>, or null and the reason.</summary>
    public AutoStopSettings? With(IReadOnlyDictionary<string, string> flags, out string? error)
    {
        error = null;
        string[] otherKind = Kind == KIND_REPORTS ? BALANCE_ONLY : REPORTS_ONLY;
        string[] ownKind = Kind == KIND_REPORTS ? REPORTS_ONLY : BALANCE_ONLY;
        foreach (string flag in flags.Keys)
        {
            if (otherKind.Contains(flag, StringComparer.OrdinalIgnoreCase))
            {
                string hint = flag.Equals("--market", StringComparison.OrdinalIgnoreCase) ? " (use markets)" : "";
                error = $"{Arg(flag)} does not apply to an auto-stop on {Kind}{hint}.";
                return null;
            }
            if (!COMMON.Contains(flag, StringComparer.OrdinalIgnoreCase) && !ownKind.Contains(flag, StringComparer.OrdinalIgnoreCase))
            {
                error = $"unknown option {flag}.";
                return null;
            }
        }

        AutoStopSettings s = this with { };
        Reader read = new Reader(flags);

        s.Name = read.Text("--name", s.Name);
        s.IsRunning = read.Bool("--enabled", s.IsRunning);
        s.MaxLoss = read.Amount("--max-loss", s.MaxLoss, negative: true);
        s.TargetProfit = read.Amount("--target-profit", s.TargetProfit, negative: false);

        s.Stop = read.Bool("--stop", s.Stop);
        s.StopKeywords = read.List("--keywords", s.StopKeywords);
        s.ExcludeStopKeywords = read.Bool("--exclude-keywords", s.ExcludeStopKeywords);
        if (read.Bool("--include-keywords", false))
        {
            s.ExcludeStopKeywords = false;
        }

        bool pauseGiven = flags.ContainsKey("--pause");
        s.PauseMs = read.Seconds("--pause-seconds", s.PauseMs);
        s.Pause = read.Bool("--pause", s.Pause || (!pauseGiven && flags.ContainsKey("--pause-seconds")));
        s.PauseKeywords = read.List("--pause-keywords", s.PauseKeywords);
        s.ExcludePauseKeywords = read.Bool("--exclude-pause-keywords", s.ExcludePauseKeywords);
        if (s.Pause && s.PauseMs <= 0)
        {
            s.PauseMs = DEFAULT_PAUSE_MS;
        }

        s.PanicSell = read.Bool("--panic-sell", s.PanicSell);
        if (read.Bool("--no-panic-sell", false))
        {
            s.PanicSell = false;
        }

        if (Kind == KIND_REPORTS)
        {
            s.Lookback = read.Period("--lookback", s.Lookback);
            s.Markets = read.MarketList("--markets", s.Markets);
            s.Symbols = read.List("--symbols", s.Symbols).ToLowerInvariant();
            s.ExcludeSymbols = read.Bool("--exclude-symbols", s.ExcludeSymbols);
            s.OpenedBy = read.List("--opened-by", s.OpenedBy);
            s.ExcludeOpenedBy = read.Bool("--exclude-opened-by", s.ExcludeOpenedBy);
            s.ExcludeEmulated = read.Bool("--exclude-emulated", s.ExcludeEmulated);
            s.LiquidationLoss = read.Amount("--liquidation-loss", s.LiquidationLoss, negative: true);
            s.LiquidationCount = read.Count("--liquidation-count", s.LiquidationCount);
        }
        else
        {
            s.Market = read.Market("--market", s.Market);
            s.Asset = read.Text("--asset", s.Asset).ToLowerInvariant();
        }

        ReadPanicWhitelist(s, flags, read);

        error = read.Error ?? s.FindProblem(flags);
        return error == null ? s : null;
    }

    private static void ReadPanicWhitelist(AutoStopSettings s, IReadOnlyDictionary<string, string> flags, Reader read)
    {
        s.PanicWhitelistMarket = read.Market("--panic-whitelist-market", s.PanicWhitelistMarket);
        if (!flags.TryGetValue("--panic-whitelist", out string? symbols))
        {
            return;
        }
        if (symbols.Trim().Equals(OFF, StringComparison.OrdinalIgnoreCase))
        {
            s.PanicWhitelist = false;
            return;
        }
        s.PanicWhitelist = true;
        s.PanicWhitelistSymbols = read.List("--panic-whitelist", "").ToLowerInvariant();
        if (s.PanicWhitelistMarket == MarketType.UNKNOWN && s.Kind == KIND_BALANCE)
        {
            s.PanicWhitelistMarket = s.Market;
        }
    }

    private string? FindProblem(IReadOnlyDictionary<string, string> flags)
    {
        if (Kind == KIND_REPORTS && Markets.Length == 0)
        {
            return "an auto-stop on reports needs markets (e.g. FUTURES or SPOT,FUTURES).";
        }
        if (Kind == KIND_BALANCE && (Asset.Length == 0 || Market == MarketType.UNKNOWN))
        {
            return "an auto-stop on balance needs a market and an asset.";
        }
        if (MaxLoss == null && TargetProfit == null && LiquidationLoss == null && LiquidationCount == null)
        {
            return Kind == KIND_REPORTS
                ? "at least one condition is needed: max_loss, target_profit, liquidation_loss or liquidation_count."
                : "at least one condition is needed: max_loss or target_profit.";
        }
        if (!Stop && !Pause && !PanicSell)
        {
            return "at least one action is needed: stop, pause or panic_sell.";
        }
        if (flags.ContainsKey("--panic-whitelist") && PanicWhitelist && !PanicSell)
        {
            return "panic_whitelist needs panic_sell=true.";
        }
        if (PanicSell && PanicWhitelist)
        {
            if (PanicWhitelistSymbols.Length == 0)
            {
                return "panic_whitelist needs at least one symbol (or 'off').";
            }
            if (PanicWhitelistMarket == MarketType.UNKNOWN)
            {
                return "panic_whitelist needs panic_whitelist_market.";
            }
        }
        return null;
    }

    private static double? Value(ToggleDoubleValueData threshold) => threshold.toggle ? threshold.value : null;

    private static ToggleDoubleValueData Threshold(double? value) => new ToggleDoubleValueData(value.HasValue, value ?? 0);

    private static string JoinMarkets(IEnumerable<MarketType>? markets)
    {
        return markets == null ? "" : string.Join(",", markets.Distinct().OrderBy(m => (int)m));
    }

    /// <summary>The argument name of a flag: --pause-seconds is pause_seconds.</summary>
    private static string Arg(string flag) => flag.TrimStart('-').Replace('-', '_');

    /// <summary>Reads typed options; the first bad one is kept in <see cref="Error"/>.</summary>
    private sealed class Reader
    {
        private readonly IReadOnlyDictionary<string, string> _flags;

        public Reader(IReadOnlyDictionary<string, string> flags)
        {
            _flags = flags;
        }

        public string? Error { get; private set; }

        public string Text(string flag, string current)
        {
            return _flags.TryGetValue(flag, out string? text) ? text.Trim() : current;
        }

        public string List(string flag, string current)
        {
            return _flags.TryGetValue(flag, out string? text)
                ? string.Join(",", text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                : current;
        }

        public bool Bool(string flag, bool current)
        {
            if (!_flags.TryGetValue(flag, out string? text))
            {
                return current;
            }
            switch (text.Trim().ToLowerInvariant())
            {
                case "true":
                case "1":
                    return true;
                case "false":
                case "0":
                    return false;
                default:
                    Fail(flag, "must be true or false", text);
                    return current;
            }
        }

        public double? Amount(string flag, double? current, bool negative)
        {
            if (!_flags.TryGetValue(flag, out string? text))
            {
                return current;
            }
            if (IsOff(text))
            {
                return null;
            }
            if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double value)
                || !double.IsFinite(value) || value == 0)
            {
                // 0 would trigger at once: the check is "<=" for a loss and ">=" for a profit.
                Fail(flag, "must be a number other than 0, in the asset's units, or 'off'", text);
                return current;
            }
            return negative ? -Math.Abs(value) : Math.Abs(value);
        }

        public Int32? Count(string flag, Int32? current)
        {
            if (!_flags.TryGetValue(flag, out string? text))
            {
                return current;
            }
            if (IsOff(text))
            {
                return null;
            }
            if (!Int32.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out Int32 value) || value < 1)
            {
                Fail(flag, "must be a whole number of at least 1, or 'off'", text);
                return current;
            }
            return value;
        }

        public Int32 Seconds(string flag, Int32 currentMs)
        {
            if (!_flags.TryGetValue(flag, out string? text))
            {
                return currentMs;
            }
            if (!Int32.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out Int32 value)
                || value < 1 || value > Int32.MaxValue / 1000)
            {
                Fail(flag, $"must be a whole number of seconds from 1 to {Int32.MaxValue / 1000}", text);
                return currentMs;
            }
            return value * 1000;
        }

        public MarketType Market(string flag, MarketType current)
        {
            if (!_flags.TryGetValue(flag, out string? text))
            {
                return current;
            }
            if (TryMarket(text, out MarketType market))
            {
                return market;
            }
            Fail(flag, "must be SPOT, MARGIN, FUTURES or DELIVERY", text);
            return current;
        }

        public string MarketList(string flag, string current)
        {
            if (!_flags.TryGetValue(flag, out string? text))
            {
                return current;
            }
            List<MarketType> markets = new List<MarketType>();
            foreach (string part in text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (!TryMarket(part, out MarketType market))
                {
                    Fail(flag, "must list SPOT, MARGIN, FUTURES or DELIVERY", text);
                    return current;
                }
                markets.Add(market);
            }
            return JoinMarkets(markets);
        }

        public AutoStopsTimeFrame Period(string flag, AutoStopsTimeFrame current)
        {
            if (!_flags.TryGetValue(flag, out string? text))
            {
                return current;
            }
            foreach (AutoStopsTimeFrame frame in Enum.GetValues<AutoStopsTimeFrame>())
            {
                if (frame.ToString().Equals(text.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    return frame;
                }
            }
            Fail(flag, $"must be one of {string.Join(", ", Enum.GetNames<AutoStopsTimeFrame>())}", text);
            return current;
        }

        private static bool TryMarket(string text, out MarketType market)
        {
            string name = text.Trim();
            market = MarketType.UNKNOWN;
            return name.Length > 0 && name.All(char.IsAsciiLetter)
                && Enum.TryParse(name, ignoreCase: true, out market)
                && market is MarketType.SPOT or MarketType.MARGIN or MarketType.FUTURES or MarketType.DELIVERY;
        }

        private static bool IsOff(string text) => text.Trim().Equals(OFF, StringComparison.OrdinalIgnoreCase);

        private void Fail(string flag, string rule, string text)
        {
            Error ??= $"{Arg(flag)} {rule} (got '{text}').";
        }
    }
}
