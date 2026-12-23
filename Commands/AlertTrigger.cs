using MTShared.Network;
using MTShared.Structs;
using MTShared.Types;

namespace MTTextClient.Commands;

/// <summary>
/// The trigger key an alert carries: the key a saved trigger with an ALERT_TRIGGER filter matches on.
/// An alert save replaces the whole record, so an update that says nothing about the key has to send
/// the current one back, or the core drops it.
/// <para>Public only because the test project has no InternalsVisibleTo.</para>
/// </summary>
public static class AlertTrigger
{
    /// <summary>
    /// The trigger to send. <paramref name="requestedKey"/>: null keeps what <paramref name="existing"/>
    /// has, empty removes it, anything else sets it.
    /// </summary>
    public static TriggerInfoData Resolve(string? requestedKey, AlertInfoData? existing)
    {
        if (requestedKey == null)
        {
            return existing?.trigger ?? new TriggerInfoData();
        }

        string key = requestedKey.Trim();
        if (key.Length == 0)
        {
            return new TriggerInfoData();
        }
        return new TriggerInfoData { isEnabled = true, key = key, type = TriggerType.ALERT_TRIGGER };
    }
}
