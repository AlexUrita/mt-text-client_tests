using System;
using System.Text;
using MTShared.Network;
using MTShared.Network.Notifications;

namespace MTTextClient.Core;

/// <summary>
/// The readable text of a core notification, written by the vendor's own converter (the one behind the
/// native client's log). The client used to keep only the notification's name, so an auto-stop trigger
/// showed as "AutoStop" with no reason, amounts or number of stopped and paused algorithms.
/// </summary>
public static class NotificationText
{
    private sealed class PlainTextConverter : NotificationToStringConverter
    {
        public PlainTextConverter()
            : base(null, addProfileName: false)
        {
        }
    }

    /// <summary>"name: text", or only the name when the notification has no text or it cannot be written.</summary>
    public static string Of(AbstractNotificationData data)
    {
        string name = data.notificationDescriptor?.Id ?? "";
        if (data is not BaseSwitchableNotificationData switchable)
        {
            return name;
        }
        try
        {
            string text = switchable.ConvertWith<StringBuilder>(new PlainTextConverter()).ToString().Trim();
            return text.Length == 0 ? name : $"{name}: {text}";
        }
        catch (Exception)
        {
            // Runs on the receive thread: a notification without text must still be stored.
            return name;
        }
    }
}
