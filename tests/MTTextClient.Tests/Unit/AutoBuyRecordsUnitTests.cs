using System.Collections.Generic;
using FluentAssertions;
using MTShared.Network;
using MTShared.Types;
using MTTextClient.Commands;
using MTTextClient.Core;
using Xunit;

namespace MTTextClient.Tests.Unit;

[Trait("Category", "Unit")]
public sealed class AutoBuyRecordsUnitTests
{
    private const string VALID = "{\"name\":\"a\",\"marketType\":\"SPOT\",\"buyAsset\":\"BTC\",\"paymentAsset\":\"USDT\"," +
        "\"buyAmount\":1.5,\"minimumBalance\":0,\"checkIntervalMs\":60000}";

    private static AutoBuyInfoData Record(long id, string name = "a", bool running = false) => new AutoBuyInfoData
    {
        id = id,
        name = name,
        marketType = MarketType.SPOT,
        buyAsset = "btc",
        paymentAsset = "usdt",
        buyAmount = 1.5m,
        checkIntervalMs = 60_000,
        isRunning = running,
    };

    [Fact]
    public void Save_reads_one_a_list_or_the_wrapped_form()
    {
        foreach (string json in new[] { VALID, $"[{VALID}]", $"{{\"autoBuys\":[{VALID}]}}" })
        {
            List<AutoBuyInfoData>? records = AutoBuyRecords.ParseForSave(json, out string? error);

            error.Should().BeNull();
            records.Should().ContainSingle();
            records![0].buyAsset.Should().Be("btc");
            records[0].marketType.Should().Be(MarketType.SPOT);
            records[0].buyAmount.Should().Be(1.5m);
            records[0].isRunning.Should().BeFalse();
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("[]")]
    [InlineData("[1]")]
    [InlineData("not json")]
    [InlineData("{\"name\":\"a\"}")]
    [InlineData("{\"name\":\"a\",\"marketType\":\"SPOT\",\"buyAsset\":\"btc\",\"buyAmount\":1,\"checkIntervalMs\":60000}")]
    [InlineData("{\"name\":\"a\",\"marketType\":\"SPOT\",\"buyAsset\":\"btc\",\"paymentAsset\":\"usdt\",\"buyAmount\":0,\"checkIntervalMs\":60000}")]
    [InlineData("{\"name\":\"a\",\"marketType\":\"SPOT\",\"buyAsset\":\"btc\",\"paymentAsset\":\"usdt\",\"buyAmount\":1,\"checkIntervalMs\":1000}")]
    public void Save_refuses_an_incomplete_autobuy(string json)
    {
        AutoBuyRecords.ParseForSave(json, out string? error).Should().BeNull();
        error.Should().NotBeNullOrEmpty();
    }

    [Theory]
    [InlineData("12", new long[] { 12 })]
    [InlineData("12, 34", new long[] { 12, 34 })]
    [InlineData("[12,34]", new long[] { 12, 34 })]
    [InlineData("{\"autoBuyIds\":[12]}", new long[] { 12 })]
    [InlineData("{\"id\":12}", new long[] { 12 })]
    [InlineData("12,abc", new long[0])]
    [InlineData("-5", new long[0])]
    [InlineData("", new long[0])]
    [InlineData("[12", new long[0])]
    public void Ids_are_read_in_full_or_not_at_all(string text, long[] expected)
    {
        AutoBuyRecords.ParseIds(text, out bool all).Should().Equal(expected);
        all.Should().BeFalse();
    }

    [Theory]
    [InlineData("start")]
    [InlineData("stop")]
    [InlineData("delete")]
    public void Apply_to_all_is_refused(string verb)
    {
        CommandResult result = new AutoBuyCommand(new ConnectionManager()).Execute(new[] { verb, "{\"autoBuyIds\":[1],\"applyToAll\":true}" });

        result.Success.Should().BeFalse();
        result.Code.Should().Be("invalid_request");
        result.Message.Should().Contain("applyToAll");
    }

    [Fact]
    public void Store_follows_the_subscription_events()
    {
        AutoBuyStore store = new AutoBuyStore();
        AutoBuyInfoListData list = new AutoBuyInfoListData { autoBuys = new Dictionary<long, AutoBuyInfoData>() };
        list.Add(Record(1));

        store.Apply(new AutoBuyResultSubscribedData { autoBuyInfoList = list }).Should().BeNull();
        store.Apply(new AutoBuyResultAddedData { autoBuyInfo = Record(2, "b") }).Should().Be(2);
        store.Apply(new AutoBuyResultUpdatedData { autoBuyInfo = Record(1, "renamed") }).Should().Be(1);
        store.Records.Should().HaveCount(2);
        store.Records[0].name.Should().Be("renamed");

        store.Apply(new AutoBuyResultDeletedData { autoBuyId = 2 }).Should().Be(2);
        store.Records.Should().ContainSingle();
    }

    [Fact]
    public void Saved_ids_need_matching_settings()
    {
        long[] before = { 1 };
        AutoBuyInfoData[] after = { Record(1), Record(2) };

        AutoBuyRecords.FindSaved(before, after, new[] { Record(0) }).Should().Equal(2);
        AutoBuyRecords.FindSaved(before, after, new[] { Record(1) }).Should().Equal(1);
        AutoBuyRecords.FindSaved(before, after, new[] { Record(1, "renamed") }).Should().BeNull();
        AutoBuyRecords.FindSaved(before, new[] { Record(1) }, new[] { Record(0) }).Should().BeNull();
    }

    [Fact]
    public void State_check_needs_every_id()
    {
        AutoBuyInfoData[] list = { Record(1, "a", true), Record(2) };

        AutoBuyRecords.InState(AutoBuyRequestData.RequestActionType.START, list, new long[] { 1 }).Should().BeTrue();
        AutoBuyRecords.InState(AutoBuyRequestData.RequestActionType.START, list, new long[] { 1, 2 }).Should().BeFalse();
        AutoBuyRecords.InState(AutoBuyRequestData.RequestActionType.STOP, list, new long[] { 3 }).Should().BeFalse();
        AutoBuyRecords.InState(AutoBuyRequestData.RequestActionType.DELETE, list, new long[] { 3 }).Should().BeTrue();
    }
}
