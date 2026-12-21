using FluentAssertions;
using MTShared.Network;
using MTShared.Types;
using MTTextClient.Commands;
using MTTextClient.Core;
using MTTextClient.Tests.Infrastructure;
using Xunit;

namespace MTTextClient.Tests.Unit;

/// <summary>
/// `algos start-verify` used to sleep its whole window (the suite passes 6 s) before one
/// read. It now polls the store and returns as soon as <see cref="AlgosCommand.IsVerified"/>
/// holds; a silent init failure (running, symbol/market unresolved) never holds, so it
/// still waits the full window and reports the same status as before.
/// </summary>
[Trait("Category", TraitCategories.Unit)]
public sealed class StartVerifyPollUnitTests
{
    private static AlgorithmData Algo(string signature, bool running, string symbol, MarketType market, bool trading = true)
        => new AlgorithmData
        {
            id = 7,
            name = AlgoTypeNames.Resolve(signature) ?? signature,
            signature = signature,
            isTradingAlgo = trading,
            isRunning = running,
            symbol = symbol,
            marketType = market,
        };

    [Fact]
    public void A_missing_algo_is_not_verified()
        => AlgosCommand.IsVerified(null).Should().BeFalse();

    [Fact]
    public void A_stopped_algo_is_not_verified()
        => AlgosCommand.IsVerified(Algo("VA", false, "btcusdt", MarketType.FUTURES)).Should().BeFalse();

    [Fact]
    public void A_running_single_with_symbol_and_market_is_verified()
        => AlgosCommand.IsVerified(Algo("VA", true, "btcusdt", MarketType.FUTURES)).Should().BeTrue();

    [Fact]
    public void The_silent_init_failure_pattern_is_not_verified_so_the_window_is_waited_out()
        => AlgosCommand.IsVerified(Algo("VA", true, "", (MarketType)0)).Should().BeFalse();

    [Fact]
    public void A_running_scanner_group_is_verified_without_a_symbol()
        => AlgosCommand.IsVerified(Algo("DG", true, "", (MarketType)0)).Should().BeTrue();

    [Fact]
    public void A_running_non_trading_algo_is_verified()
        => AlgosCommand.IsVerified(Algo("VA", true, "", (MarketType)0, trading: false)).Should().BeTrue();
}
