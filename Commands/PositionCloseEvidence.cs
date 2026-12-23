namespace MTTextClient.Commands;

public enum PositionCloseState
{
    Closed,
    StillOpen,
    ReadFailed,
}

/// <summary>
/// Panic closes a position through its TPSL entry. TPSL disappearance is the
/// first observation; it is not proof of a position close, because the same
/// entry also disappears when only the bracket is removed. A fresh position
/// book is the second observation.
/// </summary>
public static class PositionCloseEvidence
{
    /// <summary>
    /// Closing one TPSL of several leaves a position open. It counts as closed when the
    /// position is gone, or is smaller by at least <paramref name="part"/>. Without a
    /// reading from before the request, only a gone position is proof.
    /// </summary>
    public static PositionCloseState Classify(bool readCompleted, decimal? before, decimal after, decimal part)
    {
        if (!readCompleted)
        {
            return PositionCloseState.ReadFailed;
        }

        return after == 0m || (before.HasValue && part > 0m && before.Value - after >= part)
            ? PositionCloseState.Closed
            : PositionCloseState.StillOpen;
    }
}
