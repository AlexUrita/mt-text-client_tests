using System;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using MTTextClient.Core;
using MTTextClient.Tests.Infrastructure;
using Xunit;

namespace MTTextClient.Tests.Unit;

/// <summary>
/// Raised in the upstream PR #69 review and reproduced live 2026-12-21: every pump worker
/// runs CheckLiveness over every connection, and the 60 s guard was a check-then-set, so
/// one silent core got 2-3 forced reconnects. The claim is now atomic.
/// </summary>
[Trait("Category", TraitCategories.Unit)]
public sealed class LivenessReconnectUnitTests
{
    private static ConnectionHealthRecord Health(string name) =>
        (ConnectionHealthRecord)Activator.CreateInstance(typeof(ConnectionHealthRecord),
            BindingFlags.NonPublic | BindingFlags.Instance, null, new object[] { name }, null)!;

    private static readonly DateTime Now = new DateTime(2026, 12, 21, 16, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void The_first_claim_wins_and_a_second_within_60s_is_refused()
    {
        var health = Health("bybit-server");

        ConnectionManager.TryClaimForcedReconnect(health, Now).Should().BeTrue();
        ConnectionManager.TryClaimForcedReconnect(health, Now.AddSeconds(3)).Should().BeFalse();
        ConnectionManager.TryClaimForcedReconnect(health, Now.AddSeconds(59)).Should().BeFalse();
        ConnectionManager.TryClaimForcedReconnect(health, Now.AddSeconds(60)).Should().BeTrue();
    }

    [Fact]
    public void Racing_workers_get_exactly_one_claim()
    {
        var health = Health("bybit-server");
        using var start = new ManualResetEventSlim(false);
        int wins = 0;

        Task[] workers = Enumerable.Range(0, 16).Select(_ => Task.Run(() =>
        {
            start.Wait();
            if (ConnectionManager.TryClaimForcedReconnect(health, Now))
            {
                Interlocked.Increment(ref wins);
            }
        })).ToArray();
        start.Set();
        Task.WaitAll(workers);

        wins.Should().Be(1);
    }

    [Fact]
    public void Claims_are_per_profile()
    {
        var a = Health("binance-server");
        var b = Health("okx-server");

        ConnectionManager.TryClaimForcedReconnect(a, Now).Should().BeTrue();
        ConnectionManager.TryClaimForcedReconnect(b, Now).Should().BeTrue();
    }
}
