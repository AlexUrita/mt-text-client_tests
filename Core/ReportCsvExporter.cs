using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

using MTShared.Network;
using MTShared.Types;

namespace MTTextClient.Core;

/// <summary>
/// Generates CSV content from ReportData collections.
/// Supports single-core and multi-core merged exports.
/// </summary>
public static class ReportCsvExporter
{
    private const string CSV_HEADER =
        "Id,ServerName,CloseTime,OpenTime,Exchange,MarketType,Symbol,Side," +
        "EntryPrice,ExitPrice,PriceDelta,Qty,ExecutedQty,SizeUSDT," +
        "PnLCoin,PnLUSDT,GrossUSDT,FeeUSDT,ROE%," +
        "ClosedBy,IsEmulated,AlgoSignature,AlgoId,AlgoName,AlgoGroup," +
        "AlgoInfo,OrderComment,OrderOpenByComment,AlgoSource," +
        "DepthVolume,DistanceAtOrder,ShotDepth";

    public static string GenerateCsv(List<ReportData> reports, string serverName)
    {
        StringBuilder sb = new StringBuilder(reports.Count * 256);
        sb.AppendLine(CSV_HEADER);

        foreach (ReportData r in reports)
        {
            AppendRow(sb, r, serverName);
        }

        return sb.ToString();
    }

    public static string GenerateMergedCsv(
        Dictionary<string, List<ReportData>> reportsByServer)
    {
        int totalCount = 0;
        foreach (KeyValuePair<string, List<ReportData>> kvp in reportsByServer)
        {
            totalCount += kvp.Value.Count;
        }

        // Collect all reports with server name, then sort by close time descending
        List<(string Server, ReportData Report)> merged =
            new List<(string, ReportData)>(totalCount);

        foreach (KeyValuePair<string, List<ReportData>> kvp in reportsByServer)
        {
            foreach (ReportData r in kvp.Value)
            {
                merged.Add((kvp.Key, r));
            }
        }

        merged.Sort((a, b) => b.Report.reportTime.CompareTo(a.Report.reportTime));

        StringBuilder sb = new StringBuilder(merged.Count * 256);
        sb.AppendLine(CSV_HEADER);

        foreach ((string server, ReportData r) in merged)
        {
            AppendRow(sb, r, server);
        }

        return sb.ToString();
    }

    /// <summary>Label for the merged fleet export's default file name.</summary>
    public const string FLEET_LABEL = "fleet";

    /// <summary>
    /// Write the CSV. With no <paramref name="filePath"/>, the default is
    /// ~/mt-reports/reports_&lt;label&gt;_&lt;UTC yyyyMMdd_HHmmss_fff&gt;.csv and never
    /// overwrites an existing file. Live 2026-12-21: the old default
    /// (reports_&lt;yyyyMMdd_HHmmss&gt;.csv) gave two servers exporting in the same
    /// second one file, and the second silently replaced the first (binance-server's
    /// 14 trades lost under bybit-server's 121). An explicit path is the caller's
    /// choice and is written as given.
    /// </summary>
    public static string WriteToFile(string csvContent, string? filePath, string? label = null)
    {
        if (string.IsNullOrEmpty(filePath))
        {
            string directoryPath = Path.Combine(HomePaths.UserProfile, "mt-reports");
            filePath = UniquePath(
                Path.Combine(directoryPath, DefaultFileName(label, DateTime.UtcNow)),
                File.Exists);
        }

        string? directory = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
        {
            Directory.CreateDirectory(directory);
        }

        File.WriteAllText(filePath, csvContent, Encoding.UTF8);
        return filePath;
    }

    /// <summary>Default export file name: reports_&lt;label&gt;_&lt;UTC yyyyMMdd_HHmmss_fff&gt;.csv,
    /// or reports_&lt;timestamp&gt;.csv without a label. The label (a profile name or
    /// <see cref="FLEET_LABEL"/>) keeps only letters, digits, '.', '_' and '-'.</summary>
    public static string DefaultFileName(string? label, DateTime utcNow)
    {
        string timestamp = utcNow.ToString("yyyyMMdd_HHmmss_fff", System.Globalization.CultureInfo.InvariantCulture);
        string safe = SanitizeLabel(label);
        return safe.Length == 0 ? $"reports_{timestamp}.csv" : $"reports_{safe}_{timestamp}.csv";
    }

    /// <summary>Profile names become part of a file name: anything outside
    /// [A-Za-z0-9._-] turns into '-', and leading dots are dropped.</summary>
    public static string SanitizeLabel(string? label)
    {
        if (string.IsNullOrWhiteSpace(label))
        {
            return "";
        }
        StringBuilder sb = new StringBuilder(label.Length);
        foreach (char c in label.Trim())
        {
            bool ok = (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9')
                || c == '.' || c == '_' || c == '-';
            sb.Append(ok ? c : '-');
        }
        return sb.ToString().TrimStart('.');
    }

    /// <summary>The path itself when free, else the first free "&lt;name&gt;-2.csv",
    /// "&lt;name&gt;-3.csv", … so a default-named export never overwrites another.</summary>
    public static string UniquePath(string path, Func<string, bool> exists)
    {
        if (!exists(path))
        {
            return path;
        }
        string directory = Path.GetDirectoryName(path) ?? "";
        string stem = Path.GetFileNameWithoutExtension(path);
        string extension = Path.GetExtension(path);
        for (int n = 2; ; n++)
        {
            string candidate = Path.Combine(directory, $"{stem}-{n}{extension}");
            if (!exists(candidate))
            {
                return candidate;
            }
        }
    }

    private static void AppendRow(StringBuilder sb, ReportData r, string serverName)
    {
        string closeTime = DateTimeOffset.FromUnixTimeMilliseconds(r.reportTime)
            .ToString("yyyy-MM-dd HH:mm:ss");
        string openTime = DateTimeOffset.FromUnixTimeMilliseconds(r.reportOpenTime)
            .ToString("yyyy-MM-dd HH:mm:ss");
        string side = r.orderSideType == OrderSideType.BUY ? "BUY" : "SELL";
        string signature = r.orderInfo.signature ?? "Manual";
        if (string.IsNullOrEmpty(signature) || signature == "00")
        {
            signature = "Manual";
        }

        string algoName = r.orderInfo.AlgorithmInfo.name ?? "";
        string algoInfo = r.orderInfo.AlgorithmInfo.info ?? "";
        string orderComment = r.orderInfo.orderComment ?? "";
        string orderOpenByComment = r.orderInfo.orderOpenByComment ?? "";
        string algoSourceName = !string.IsNullOrWhiteSpace(algoInfo)
            ? algoInfo
            : (!string.IsNullOrWhiteSpace(orderOpenByComment) ? orderOpenByComment : algoName);
        string algoSource = !string.IsNullOrWhiteSpace(algoSourceName)
            ? $"{signature}: {algoSourceName}"
            : signature;
        // Escape fields that might contain commas
        algoName = EscapeCsvField(algoName);
        algoInfo = EscapeCsvField(algoInfo);
        orderComment = EscapeCsvField(orderComment);
        orderOpenByComment = EscapeCsvField(orderOpenByComment);
        algoSource = EscapeCsvField(algoSource);

        sb.Append(r.id); sb.Append(',');
        sb.Append(EscapeCsvField(serverName)); sb.Append(',');
        sb.Append(closeTime); sb.Append(',');
        sb.Append(openTime); sb.Append(',');
        sb.Append(r.exchangeType); sb.Append(',');
        sb.Append(r.marketType); sb.Append(',');
        sb.Append(r.symbol); sb.Append(',');
        sb.Append(side); sb.Append(',');
        sb.Append(r.priceOpen); sb.Append(',');
        sb.Append(r.priceClose); sb.Append(',');
        sb.Append(Math.Round((double)r.priceDelta, 6)); sb.Append(',');
        sb.Append(r.qty); sb.Append(',');
        sb.Append(r.executedQty); sb.Append(',');
        sb.Append(Math.Round(r.executedQtyUSDT, 2)); sb.Append(',');
        sb.Append(Math.Round(r.profit, 6)); sb.Append(',');
        sb.Append(Math.Round(r.profitUSDT, 4)); sb.Append(',');
        sb.Append(Math.Round(r.totalUSDT, 4)); sb.Append(',');
        sb.Append(Math.Round(r.commissionUSDT, 4)); sb.Append(',');
        sb.Append(Math.Round((double)r.profitPercentage, 2)); sb.Append(',');
        sb.Append(r.closedBy); sb.Append(',');
        sb.Append(r.isEmulated ? "true" : "false"); sb.Append(',');
        sb.Append(EscapeCsvField(signature)); sb.Append(',');
        sb.Append(r.orderInfo.algorithmId); sb.Append(',');
        sb.Append(algoName); sb.Append(',');
        sb.Append(r.orderInfo.algorithmGroupType); sb.Append(',');
        sb.Append(algoInfo); sb.Append(',');
        sb.Append(orderComment); sb.Append(',');
        sb.Append(orderOpenByComment); sb.Append(',');
        sb.Append(algoSource); sb.Append(',');
        sb.Append(Math.Round(r.depthVolume, 4)); sb.Append(',');
        sb.Append(Math.Round(r.distanceAtOrder, 6)); sb.Append(',');
        sb.Append(r.metrics.shotDepth);
        sb.AppendLine();
    }

    private static string EscapeCsvField(string field)
    {
        if (field.Contains(',') || field.Contains('"') || field.Contains('\n'))
        {
            return "\"" + field.Replace("\"", "\"\"") + "\"";
        }

        return field;
    }
}
