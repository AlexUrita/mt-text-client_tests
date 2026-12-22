namespace MTTextClient.Core;

/// <summary>
/// What happened to a request that waits for a core notification. A null reply
/// alone cannot tell "never sent" (no connection, circuit breaker open, rate
/// limiter refused: all client-side) from "sent, no reply in time".
/// </summary>
public enum RequestSendState
{
    /// <summary>No UDP client: not connected.</summary>
    NotConnected,

    /// <summary>The client-side circuit breaker refused the call; nothing was sent.</summary>
    CircuitOpen,

    /// <summary>The client-side rate limiter refused the call; nothing was sent.</summary>
    RateLimited,

    /// <summary>Sent, but no reply arrived within the timeout.</summary>
    SentNoReply,

    /// <summary>Sent and the core replied.</summary>
    Replied,
}
