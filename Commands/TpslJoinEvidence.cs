using System;
using System.Collections.Generic;
using System.Linq;
using MTTextClient.Core;

namespace MTTextClient.Commands;

/// <summary>
/// Attributes a TPSL book change to a JOIN request from book evidence instead of the
/// reply. Live 2026-12-14 (0.7.26869): a correctly-routed JOIN replies OK + EMPTY message
/// on binance-server and ERROR + EMPTY message on bybit-server / okx-server while the
/// merge DID apply, so neither the code nor the text can prove it.
/// The change belongs to this join when every requested part is gone and exactly one
/// new entry appeared on the same symbol + side whose qty equals the parts' total.
/// <para>Public only because the test project has no InternalsVisibleTo.</para>
/// </summary>
public static class TpslJoinEvidence
{
    private const double QTY_TOLERANCE = 1e-9;

    /// <summary>
    /// Whether the core reply leaves room to attribute a book change from evidence.
    /// OK (any text) and ERROR with an EMPTY message are the live false-negative shapes;
    /// an ERROR that carries text is a real answer the classifier didn't recognise, so a
    /// coincident book change must not turn it into "applied".
    /// </summary>
    public static bool ReplyAllowsBookAttribution(bool isOk, string? message)
    {
        return isOk || string.IsNullOrWhiteSpace(message);
    }

    /// <summary>The merged entry, or null when the book change is not this join.</summary>
    public static TPSLPositionSnapshot? FindMergedEntry(
        IReadOnlyList<TPSLPositionSnapshot> before,
        IReadOnlyList<TPSLPositionSnapshot> after,
        IReadOnlyCollection<Int64> requestedIds)
    {
        if (requestedIds.Count < 2)
        {
            return null;
        }

        List<TPSLPositionSnapshot> parts = before.Where(p => requestedIds.Contains(p.Id)).ToList();
        if (parts.Count != requestedIds.Count)
        {
            return null;
        }

        string symbol = parts[0].Symbol;
        if (parts.Any(p => !string.Equals(p.Symbol, symbol, StringComparison.OrdinalIgnoreCase)
                           || p.Side != parts[0].Side))
        {
            return null;
        }

        if (after.Any(a => requestedIds.Contains(a.Id)))
        {
            return null;
        }

        HashSet<Int64> beforeIds = new HashSet<Int64>(before.Select(b => b.Id));
        List<TPSLPositionSnapshot> fresh = after
            .Where(a => !beforeIds.Contains(a.Id)
                        && string.Equals(a.Symbol, symbol, StringComparison.OrdinalIgnoreCase)
                        && a.Side == parts[0].Side)
            .ToList();
        if (fresh.Count != 1)
        {
            return null;
        }

        double total = parts.Sum(p => p.Qty);
        double tolerance = QTY_TOLERANCE * Math.Max(1.0, Math.Abs(total));
        return Math.Abs(fresh[0].Qty - total) <= tolerance ? fresh[0] : null;
    }
}
