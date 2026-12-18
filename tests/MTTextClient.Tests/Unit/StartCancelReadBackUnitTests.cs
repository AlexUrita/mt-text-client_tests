using FluentAssertions;
using MTTextClient.Commands;
using MTTextClient.Tests.Infrastructure;
using Xunit;

namespace MTTextClient.Tests.Unit;

/// <summary>
/// Live 2026-12-18 (okx / bybit servers):
/// • the core acks algos START on receipt — a Depth Shots group whose filters match no
///   pair got "START ✓", raised TradeListEmpty and was never created; after "STOP ✓" the
///   store still showed the algo running for up to ~1.5 s (an immediate config_set was
///   refused). START / STOP now read the running state back.
/// • the bybit core acks a cancel of an already-cancelled order; a cancel by a stale id
///   printed "CANCELLED ✓" while the live replacement stayed open.
/// </summary>
[Trait("Category", TraitCategories.Unit)]
public sealed class StartCancelReadBackUnitTests
{
    [Theory]
    [InlineData(true, true, false, AlgosCommand.AlgoStateReadBack.Reached)]
    [InlineData(true, false, true, AlgosCommand.AlgoStateReadBack.StillStarting)]
    [InlineData(true, false, false, AlgosCommand.AlgoStateReadBack.NotReached)]
    public void Start_readback_classifies_the_row(bool found, bool running, bool processing, AlgosCommand.AlgoStateReadBack expected)
        => AlgosCommand.ClassifyAlgoState(true, found, running, processing).Should().Be(expected);

    [Fact]
    public void Start_of_a_row_that_vanished_is_not_reached()
        => AlgosCommand.ClassifyAlgoState(true, false, false, false).Should().Be(AlgosCommand.AlgoStateReadBack.NotReached);

    [Theory]
    [InlineData(true, false, false, AlgosCommand.AlgoStateReadBack.Reached)]
    [InlineData(false, false, false, AlgosCommand.AlgoStateReadBack.Reached)]
    [InlineData(true, true, false, AlgosCommand.AlgoStateReadBack.NotReached)]
    [InlineData(true, false, true, AlgosCommand.AlgoStateReadBack.NotReached)]
    public void Stop_readback_classifies_the_row(bool found, bool running, bool processing, AlgosCommand.AlgoStateReadBack expected)
        => AlgosCommand.ClassifyAlgoState(false, found, running, processing).Should().Be(expected);

    [Fact]
    public void Start_failure_names_trade_list_empty_when_seen()
    {
        string msg = AlgosCommand.StartNotRunningMessage("okx-server", 42, "Depth Shots Group", true, 3000);

        msg.Should().Contain("START acknowledged but the algorithm is not running after 3 s")
            .And.Contain("TradeListEmpty")
            .And.Contain("quoteAssets");
    }

    [Fact]
    public void Start_failure_without_trade_list_empty_points_to_notifications()
        => AlgosCommand.StartNotRunningMessage("okx-server", 42, "Shot", false, 3000)
            .Should().Contain("notifications list").And.NotContain("TradeListEmpty");

    [Fact]
    public void Ok_cancel_of_an_id_missing_from_a_fresh_book_is_not_active()
        => OrdersCommand.CancelNotActiveMessage("bybit-server", "mtc-1", coreOk: true, freshBook: true, wasActive: false)
            .Should().Contain("is not active").And.Contain("nothing to cancel");

    [Theory]
    [InlineData(true, true, true)]    // order was live: normal CANCELLED
    [InlineData(true, false, false)]  // book read failed: cannot tell, keep the core's answer
    [InlineData(false, true, false)]  // core refused: its own error applies
    public void Normal_cancel_results_are_unchanged(bool coreOk, bool freshBook, bool wasActive)
        => OrdersCommand.CancelNotActiveMessage("bybit-server", "mtc-1", coreOk, freshBook, wasActive).Should().BeNull();
}
