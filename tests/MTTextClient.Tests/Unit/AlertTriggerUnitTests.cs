using FluentAssertions;
using MTShared.Network;
using MTShared.Structs;
using MTShared.Types;
using MTTextClient.Commands;
using MTTextClient.Tests.Infrastructure;
using Xunit;

namespace MTTextClient.Tests.Unit;

[Trait("Category", TraitCategories.Unit)]
public sealed class AlertTriggerUnitTests
{
    private static AlertInfoData Existing() => new AlertInfoData
    {
        id = 7,
        trigger = new TriggerInfoData { isEnabled = true, key = "old", type = TriggerType.ALERT_TRIGGER },
    };

    [Fact]
    public void A_key_is_sent_enabled_and_typed_as_an_alert_trigger()
    {
        TriggerInfoData trigger = AlertTrigger.Resolve(" my_key ", null);

        trigger.isEnabled.Should().BeTrue();
        trigger.key.Should().Be("my_key");
        trigger.type.Should().Be(TriggerType.ALERT_TRIGGER);
    }

    [Fact]
    public void An_update_without_a_key_keeps_the_current_one()
        => AlertTrigger.Resolve(null, Existing()).Should().Be(Existing().trigger);

    [Fact]
    public void An_update_with_another_key_replaces_it()
        => AlertTrigger.Resolve("new", Existing()).key.Should().Be("new");

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    public void An_empty_key_removes_it(string key)
        => AlertTrigger.Resolve(key, Existing()).isEnabled.Should().BeFalse();

    [Fact]
    public void A_new_alert_without_a_key_has_no_trigger()
        => AlertTrigger.Resolve(null, null).isEnabled.Should().BeFalse();
}
