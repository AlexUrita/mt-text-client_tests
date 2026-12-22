using FluentAssertions;
using MTShared.Network.Notifications;
using MTTextClient.Core;
using MTTextClient.Tests.Infrastructure;
using Xunit;

namespace MTTextClient.Tests.Unit;

/// <summary>A stored notification says what happened, not only its name (live 2026-12-22, auto-stop pause).</summary>
[Trait("Category", TraitCategories.Unit)]
public sealed class NotificationTextUnitTests
{
    [Fact]
    public void An_auto_stop_says_why_it_triggered_and_what_it_did()
    {
        AutoStopNotificationData data = new AutoStopNotificationData
        {
            notificationType = AutoStopNotificationData.AutoStopNotificationType.ON_BALANCE,
            filterName = "my stop",
            asset = "usdt",
            action = AutoStopNotificationData.AutoStopActionType.PAUSE,
            pausedAlgorithmsCount = 2,
            pauseDurationMs = 60_000,
            threshold = -5,
            amount = -6,
        };

        string text = NotificationText.Of(data);

        text.Should().StartWith(data.notificationDescriptor.Id + ": ", "existing checks match on the name");
        text.Should().Contain("my stop").And.Contain("Algorithms paused: 2");
    }

    [Fact]
    public void A_notification_whose_text_cannot_be_written_keeps_its_name()
    {
        AutoStopNotificationData data = new AutoStopNotificationData
        {
            notificationType = (AutoStopNotificationData.AutoStopNotificationType)99,
        };

        NotificationText.Of(data).Should().Be(data.notificationDescriptor.Id);
    }
}
