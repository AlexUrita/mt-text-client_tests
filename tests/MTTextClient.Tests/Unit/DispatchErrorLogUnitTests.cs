using System;
using System.Linq;
using FluentAssertions;
using MTTextClient.Core;
using MTTextClient.Tests.Infrastructure;
using Xunit;

namespace MTTextClient.Tests.Unit;

/// <summary>
/// Event-dispatch errors used to be swallowed by `catch { }` in CoreConnection.PollEvents.
/// They are now counted and reported on stderr: first occurrence, then every 100th.
/// </summary>
[Trait("Category", TraitCategories.Unit)]
public sealed class DispatchErrorLogUnitTests
{
    [Fact]
    public void The_first_occurrence_and_every_hundredth_are_logged()
    {
        DispatchErrorLog log = new DispatchErrorLog();
        Exception ex = new InvalidCastException("Unable to cast X to Y");

        Int64[] logged = Enumerable.Range(1, 250).Select(_ => log.Record(ex)).Where(n => n > 0).ToArray();

        logged.Should().Equal(1, 100, 200);
    }

    [Fact]
    public void Distinct_errors_are_counted_separately()
    {
        DispatchErrorLog log = new DispatchErrorLog();

        log.Record(new InvalidOperationException("a")).Should().Be(1);
        log.Record(new InvalidOperationException("b")).Should().Be(1);
        log.Record(new NullReferenceException("a")).Should().Be(1);
        log.Record(new InvalidOperationException("a")).Should().Be(0);
    }

    [Fact]
    public void A_long_message_is_truncated_in_the_key()
    {
        string key = DispatchErrorLog.Key(new Exception(new string('x', 1000)));

        key.Length.Should().Be(200);
    }

    [Fact]
    public void The_top_frame_points_at_the_thrower()
    {
        Exception caught;
        try
        {
            ThrowHere();
            throw new InvalidOperationException("unreachable");
        }
        catch (Exception ex)
        {
            caught = ex;
        }

        DispatchErrorLog.TopFrame(caught).Should().Contain(nameof(ThrowHere));
        DispatchErrorLog.TopFrame(new Exception("never thrown")).Should().BeEmpty();
    }

    private static void ThrowHere()
    {
        throw new FormatException("bad payload");
    }
}
