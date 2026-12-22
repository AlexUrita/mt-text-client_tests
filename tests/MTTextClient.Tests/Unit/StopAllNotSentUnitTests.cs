using FluentAssertions;
using MTShared.Types;
using MTTextClient.Commands;
using MTTextClient.Core;
using MTTextClient.Tests.Infrastructure;
using Xunit;

namespace MTTextClient.Tests.Unit;

/// <summary>
/// PR #69 review point 2: STOP_ALL replied "accepted (async)" for every missing ack,
/// including when the client never sent it (no connection, circuit breaker open,
/// rate limiter refused).
/// </summary>
[Trait("Category", TraitCategories.Unit)]
public sealed class StopAllNotSentUnitTests
{
    [Fact]
    public void An_open_circuit_breaker_is_not_sent()
    {
        var circuit = new CircuitBreaker("t", failureThreshold: 1, openDurationMs: 60_000);
        circuit.RecordFailure();
        CoreConnection.AdmitRequest(true, circuit, new RateLimiter("t"), 5_000)
            .Should().Be(RequestSendState.CircuitOpen);
    }

    [Fact]
    public void A_refused_rate_limit_is_not_sent()
    {
        var limiter = new RateLimiter("t", capacity: 1, refillPerSecond: 1);
        limiter.TryConsume().Should().BeTrue();
        CoreConnection.AdmitRequest(true, new CircuitBreaker("t"), limiter, 5_000)
            .Should().Be(RequestSendState.RateLimited);
    }

    [Fact]
    public void No_client_is_not_sent_and_an_admitted_call_is_sent()
    {
        CoreConnection.AdmitRequest(false, new CircuitBreaker("t"), new RateLimiter("t"), 5_000)
            .Should().Be(RequestSendState.NotConnected);
        CoreConnection.AdmitRequest(true, new CircuitBreaker("t"), new RateLimiter("t"), 5_000)
            .Should().Be(RequestSendState.SentNoReply);
    }

    [Theory]
    [InlineData(RequestSendState.NotConnected)]
    [InlineData(RequestSendState.CircuitOpen)]
    [InlineData(RequestSendState.RateLimited)]
    public void Stop_all_that_was_not_sent_fails_instead_of_accepted(RequestSendState state)
    {
        CommandResult r = AlgosCommand.BulkNoReplyResult("bybit-server", AlgoActionType.STOP_ALL, state);
        r.Success.Should().BeFalse();
        r.Code.Should().Be("not_sent");
        r.Message.Should().Contain("NOT SENT").And.NotContain("accepted");
    }

    [Fact]
    public void Stop_all_sent_without_an_ack_is_still_accepted_async()
    {
        CommandResult r = AlgosCommand.BulkNoReplyResult("bybit-server", AlgoActionType.STOP_ALL, RequestSendState.SentNoReply);
        r.Success.Should().BeTrue();
        r.Message.Should().Contain("accepted (async)");
    }

    [Fact]
    public void Start_all_sent_without_a_reply_stays_unconfirmed()
    {
        CommandResult r = AlgosCommand.BulkNoReplyResult("bybit-server", AlgoActionType.START_ALL, RequestSendState.SentNoReply);
        r.Success.Should().BeFalse();
        r.Code.Should().Be("unconfirmed");
    }
}
