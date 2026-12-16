using System;
using System.Collections.Generic;
using FluentAssertions;
using MTShared.Types;
using MTTextClient.Commands;
using MTTextClient.Core;
using Xunit;

namespace MTTextClient.Tests.Unit;

/// <summary>
/// Book-evidence attribution of a TPSL JOIN. Live 2026-12-14 (binance-server): a
/// routed join is acknowledged OK with an EMPTY message, then the book shows the
/// parts 1797245785592 (qty 4) + 1797245785593 (qty 4) replaced by 1797245785594 (qty 8).
/// </summary>
public sealed class TpslJoinEvidenceUnitTests
{
    private static TPSLPositionSnapshot E(Int64 id, double qty, string symbol = "btwusdt",
        OrderSideType side = OrderSideType.SELL) =>
        new TPSLPositionSnapshot { Id = id, Qty = qty, Symbol = symbol, Side = side };

    private static readonly Int64[] Requested = { 92, 93 };

    [Fact]
    [Trait("Category", "Unit")]
    public void The_live_join_is_attributed()
    {
        List<TPSLPositionSnapshot> before = new List<TPSLPositionSnapshot> { E(92, 4), E(93, 4) };
        List<TPSLPositionSnapshot> after = new List<TPSLPositionSnapshot> { E(94, 8) };

        TPSLPositionSnapshot? merged = TpslJoinEvidence.FindMergedEntry(before, after, Requested);

        merged.Should().NotBeNull();
        merged!.Id.Should().Be(94);
    }

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData(true, "", true)]                      // binance-server: OK + empty
    [InlineData(true, "joined", true)]
    [InlineData(false, "", true)]                     // bybit/okx-server: ERROR + empty, merge applied
    [InlineData(false, null, true)]
    [InlineData(false, "   ", true)]
    [InlineData(false, "insufficient margin", false)] // a real answer: never "applied" from the book
    public void Only_ok_or_an_empty_error_reply_allows_book_attribution(bool isOk, string? message, bool expected)
    {
        TpslJoinEvidence.ReplyAllowsBookAttribution(isOk, message).Should().Be(expected);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Unrelated_entries_do_not_block_attribution()
    {
        List<TPSLPositionSnapshot> before = new List<TPSLPositionSnapshot> { E(92, 4), E(93, 4), E(50, 1, "dogeusdt") };
        List<TPSLPositionSnapshot> after = new List<TPSLPositionSnapshot> { E(50, 1, "dogeusdt"), E(94, 8) };

        TpslJoinEvidence.FindMergedEntry(before, after, Requested)!.Id.Should().Be(94);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void A_part_still_in_the_book_is_not_a_join()
    {
        List<TPSLPositionSnapshot> before = new List<TPSLPositionSnapshot> { E(92, 4), E(93, 4) };
        List<TPSLPositionSnapshot> after = new List<TPSLPositionSnapshot> { E(93, 4), E(94, 4) };

        TpslJoinEvidence.FindMergedEntry(before, after, Requested).Should().BeNull();
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void A_new_entry_with_the_wrong_qty_is_not_a_join()
    {
        List<TPSLPositionSnapshot> before = new List<TPSLPositionSnapshot> { E(92, 4), E(93, 4) };
        List<TPSLPositionSnapshot> after = new List<TPSLPositionSnapshot> { E(94, 5) };

        TpslJoinEvidence.FindMergedEntry(before, after, Requested).Should().BeNull();
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Parts_simply_disappearing_is_not_a_join()
    {
        List<TPSLPositionSnapshot> before = new List<TPSLPositionSnapshot> { E(92, 4), E(93, 4) };
        List<TPSLPositionSnapshot> after = new List<TPSLPositionSnapshot>();

        TpslJoinEvidence.FindMergedEntry(before, after, Requested).Should().BeNull();
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Two_new_entries_on_the_symbol_are_ambiguous()
    {
        List<TPSLPositionSnapshot> before = new List<TPSLPositionSnapshot> { E(92, 4), E(93, 4) };
        List<TPSLPositionSnapshot> after = new List<TPSLPositionSnapshot> { E(94, 8), E(95, 8) };

        TpslJoinEvidence.FindMergedEntry(before, after, Requested).Should().BeNull();
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void A_requested_id_missing_from_the_before_book_is_not_attributed()
    {
        List<TPSLPositionSnapshot> before = new List<TPSLPositionSnapshot> { E(92, 4) };
        List<TPSLPositionSnapshot> after = new List<TPSLPositionSnapshot> { E(94, 4) };

        TpslJoinEvidence.FindMergedEntry(before, after, Requested).Should().BeNull();
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Parts_on_different_symbols_are_not_attributed()
    {
        List<TPSLPositionSnapshot> before = new List<TPSLPositionSnapshot> { E(92, 4), E(93, 4, "dogeusdt") };
        List<TPSLPositionSnapshot> after = new List<TPSLPositionSnapshot> { E(94, 8) };

        TpslJoinEvidence.FindMergedEntry(before, after, Requested).Should().BeNull();
    }
}
