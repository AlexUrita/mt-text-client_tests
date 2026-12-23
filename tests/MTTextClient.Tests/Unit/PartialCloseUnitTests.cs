using FluentAssertions;
using MTShared.Types;
using MTTextClient.Commands;
using MTTextClient.Core;
using MTTextClient.Tests.Infrastructure;
using Xunit;

namespace MTTextClient.Tests.Unit;

/// <summary>Closing part of a position must never round up to more than was asked.</summary>
[Trait("Category", TraitCategories.Unit)]
public sealed class PartialCloseUnitTests
{
    [Theory]
    [InlineData("12", "50", "1", "1", "6")]
    [InlineData("-14.4", "50", "0.1", "0.1", "7.2")]
    [InlineData("7", "50", "1", "1", "3")]
    [InlineData("0.3", "33.3", "0", "0", "0.0999")]
    public void Quantity_is_the_share_rounded_down_to_the_step(
        string amount, string percent, string step, string min, string expected)
    {
        PartialClose.TryGetQuantity(D(amount), D(percent), D(step), D(min), out decimal qty, out _, out _)
            .Should().BeTrue();
        qty.Should().Be(D(expected));
    }

    [Theory]
    [InlineData("1", "50", "1", "1")]
    [InlineData("12", "10", "1", "5")]
    public void Too_small_a_share_is_refused(string amount, string percent, string step, string min)
    {
        PartialClose.TryGetQuantity(D(amount), D(percent), D(step), D(min), out decimal qty, out string? code, out _)
            .Should().BeFalse();
        qty.Should().Be(0m);
        code.Should().Be("close_size_too_small");
    }

    [Theory]
    [InlineData(PositionSide.LONG, 5, OrderSideType.SELL)]
    [InlineData(PositionSide.SHORT, -5, OrderSideType.BUY)]
    [InlineData(PositionSide.SHORT, 5, OrderSideType.BUY)]
    [InlineData(PositionSide.BOTH, 5, OrderSideType.SELL)]
    [InlineData(PositionSide.BOTH, -5, OrderSideType.BUY)]
    public void The_order_is_on_the_opposite_side(PositionSide side, int amount, OrderSideType expected)
    {
        PartialClose.ClosingSide(side, amount).Should().Be(expected);
    }

    [Fact]
    public void The_part_to_close_is_the_smaller_or_the_newer_one_and_never_too_big()
    {
        PartialClose.PickPart(new[] { (1L, 8m), (2L, 9m) }, 8m).Should().Be(1L);
        PartialClose.PickPart(new[] { (1L, 8m), (2L, 8m) }, 8m).Should().Be(2L);
        PartialClose.PickPart(new[] { (1L, 9m), (2L, 9m) }, 8m).Should().BeNull();
        PartialClose.PickPart(System.Array.Empty<(long, decimal)>(), 8m).Should().BeNull();
    }

    [Theory]
    [InlineData(true, "16", "8", "8", PositionCloseState.Closed)]
    [InlineData(true, "16", "0", "8", PositionCloseState.Closed)]
    [InlineData(true, null, "0", "8", PositionCloseState.Closed)]
    [InlineData(true, "16", "16", "8", PositionCloseState.StillOpen)]
    [InlineData(true, "16", "12", "8", PositionCloseState.StillOpen)]
    [InlineData(true, null, "8", "8", PositionCloseState.StillOpen)]
    [InlineData(false, "16", "0", "8", PositionCloseState.ReadFailed)]
    public void Closing_one_part_is_proven_by_the_size_that_went(
        bool read, string? before, string after, string part, PositionCloseState expected)
    {
        PositionCloseEvidence.Classify(read, before == null ? null : D(before), D(after), D(part))
            .Should().Be(expected);
    }

    private static decimal D(string text) =>
        decimal.Parse(text, System.Globalization.CultureInfo.InvariantCulture);
}
