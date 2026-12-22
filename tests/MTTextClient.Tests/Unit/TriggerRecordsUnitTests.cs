using System.Collections.Generic;
using FluentAssertions;
using MTShared.Network;
using MTShared.Triggers.ActionInfo;
using MTShared.Triggers.Info;
using MTTextClient.Commands;
using MTTextClient.Core;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Xunit;

namespace MTTextClient.Tests.Unit;

[Trait("Category", "Unit")]
public sealed class TriggerRecordsUnitTests
{
    private const string VALID = "{\"name\":\"t\",\"filters\":[{\"TriggerType\":\"ORDER_PLACED_TRIGGER\",\"triggerKeys\":[\"k\"]}]," +
        "\"actions\":[{\"TriggerActionType\":\"STOP_ALGORITHM\",\"algorithmId\":7}]}";

    private static TriggerActionRecord Record(long id, string name, bool enabled = false) =>
        new TriggerActionRecord { id = id, name = name, isEnabled = enabled };

    private static TriggerRequestData Push(TriggerRequestData.ActionType type, string json) =>
        new TriggerRequestData { actionType = type, dataJson = json };

    [Fact]
    public void Save_accepts_type_names_and_builds_the_vendor_classes()
    {
        List<TriggerActionRecord>? records = TriggerRecords.ParseForSave(VALID, out string? error);

        error.Should().BeNull();
        records.Should().ContainSingle();
        records![0].isEnabled.Should().BeFalse();
        records[0].filters[0].Should().BeOfType<OrderPlacedTriggerInfoFilter>().Which.triggerKeys.Should().Equal("k");
        records[0].actions[0].Should().BeOfType<StopAlgorithmTriggerActionInfo>().Which.algorithmId.Should().Be(7);
    }

    [Theory]
    [InlineData("")]
    [InlineData("[]")]
    [InlineData("[1]")]
    [InlineData("not json")]
    [InlineData("{\"name\":\"t\"}")]
    [InlineData("{\"name\":\"t\",\"filters\":[{}],\"actions\":[{\"TriggerActionType\":3}]}")]
    [InlineData("{\"name\":\"t\",\"filters\":[{\"TriggerType\":7}],\"actions\":[{\"TriggerActionType\":99}]}")]
    [InlineData("{\"filters\":[{\"TriggerType\":7}],\"actions\":[{\"TriggerActionType\":3}]}")]
    public void Save_refuses_an_incomplete_trigger(string json)
    {
        TriggerRecords.ParseForSave(json, out string? error).Should().BeNull();
        error.Should().NotBeNullOrEmpty();
    }

    [Theory]
    [InlineData("12", new long[] { 12 })]
    [InlineData("12, 34,12", new long[] { 12, 34 })]
    [InlineData("[12,34]", new long[] { 12, 34 })]
    [InlineData("{\"id\":12}", new long[] { 12 })]
    [InlineData("[{\"id\":12},{\"id\":34}]", new long[] { 12, 34 })]
    [InlineData("", new long[0])]
    [InlineData("12,abc", new long[0])]
    [InlineData("0", new long[0])]
    [InlineData("-5", new long[0])]
    [InlineData("{\"name\":\"x\"}", new long[0])]
    [InlineData("[12", new long[0])]
    public void Ids_are_read_in_full_or_not_at_all(string text, long[] expected)
    {
        TriggerRecords.ParseIds(text).Should().Equal(expected);
    }

    [Fact]
    public void Request_carries_a_list_of_records_like_the_native_client()
    {
        TriggerRequestData one = TriggerRecords.BuildRequest(TriggerRequestData.ActionType.STOP_ACTION, new[] { Record(1, "a") });
        one.triggerName.Should().Be("a");
        one.isSelectedList.Should().BeFalse();
        JArray.Parse(one.dataJson)[0]["id"]!.Value<long>().Should().Be(1);

        TriggerRequestData two = TriggerRecords.BuildRequest(TriggerRequestData.ActionType.STOP_ACTION, new[] { Record(1, "a"), Record(2, "b") });
        two.triggerName.Should().BeNull();
        two.isSelectedList.Should().BeTrue();

        TriggerRecords.BuildRequest(TriggerRequestData.ActionType.STOP_ALL_ACTIONS, new TriggerActionRecord[0]).dataJson.Should().BeEmpty();
    }

    [Fact]
    public void Saved_ids_are_the_new_entry_or_the_updated_one()
    {
        long[] before = { 1 };
        TriggerActionRecord[] after = { Record(1, "a"), Record(2, "a") };

        TriggerRecords.FindSaved(before, after, new[] { Record(0, "a") }).Should().Equal(2);
        TriggerRecords.FindSaved(before, after, new[] { Record(1, "a") }).Should().Equal(1);
        TriggerRecords.FindSaved(before, new[] { Record(1, "a") }, new[] { Record(0, "a") }).Should().BeNull();
        TriggerRecords.FindSaved(before, after, new[] { Record(1, "renamed") }).Should().BeNull();
    }

    [Fact]
    public void Store_routes_each_push_to_its_list_and_keeps_the_list_on_an_unreadable_one()
    {
        TriggerStore store = new TriggerStore();
        string json = JsonConvert.SerializeObject(TriggerRecords.ParseForSave(VALID, out _));

        store.Apply(Push(TriggerRequestData.ActionType.UNKNOWN, json)).Should().Be(TriggerStore.KIND_TRIGGERS);
        store.Apply(Push(TriggerRequestData.ActionType.GROUP_SOURCE, "[{\"id\":5,\"name\":\"g\"}]")).Should().Be(TriggerStore.KIND_GROUPS);
        store.Apply(Push(TriggerRequestData.ActionType.TRIGGER_SOURCE, "[]")).Should().Be(TriggerStore.KIND_SOURCES);
        store.Apply(Push(TriggerRequestData.ActionType.UNKNOWN, "{broken")).Should().BeNull();

        store.Records.Should().ContainSingle().Which.name.Should().Be("t");
        store.Groups.Should().ContainSingle().Which.name.Should().Be("g");

        store.Apply(Push(TriggerRequestData.ActionType.UNKNOWN, "[]"));
        store.Records.Should().BeEmpty();
    }

    [Fact]
    public void State_check_needs_every_id()
    {
        TriggerActionRecord[] list = { Record(1, "a", true), Record(2, "b") };

        TriggersCommand.InState(TriggerRequestData.ActionType.START_ACTION, list, new long[] { 1 }).Should().BeTrue();
        TriggersCommand.InState(TriggerRequestData.ActionType.START_ALL_ACTIONS, list, new long[] { 1, 2 }).Should().BeFalse();
        TriggersCommand.InState(TriggerRequestData.ActionType.STOP_ACTION, list, new long[] { 3 }).Should().BeFalse();
        TriggersCommand.InState(TriggerRequestData.ActionType.DELETE_ACTION, list, new long[] { 3 }).Should().BeTrue();
        TriggersCommand.InState(TriggerRequestData.ActionType.DELETE_ACTION, list, new long[] { 1 }).Should().BeFalse();
    }

    [Theory]
    [InlineData("start-all")]
    [InlineData("stop-all")]
    public void Account_wide_actions_need_confirm(string verb)
    {
        CommandResult result = new TriggersCommand(new ConnectionManager()).Execute(new[] { verb });

        result.Success.Should().BeFalse();
        result.Message.Should().Contain("--confirm");
    }
}
