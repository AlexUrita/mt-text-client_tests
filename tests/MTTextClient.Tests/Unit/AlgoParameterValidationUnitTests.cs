using FluentAssertions;
using MTShared.Network;
using MTTextClient.Core;
using Newtonsoft.Json.Linq;
using Xunit;

namespace MTTextClient.Tests.Unit;

/// <summary>
/// <see cref="AlgorithmStore.UpdateParameter"/> must refuse a value the argument type cannot hold:
/// mt_algos_save sends argsJson to the live core, so a malformed value has to fail at config_set.
/// Shapes below are the real stored ones (as returned by mt_algos_export).
/// </summary>
public sealed class AlgoParameterValidationUnitTests
{
    private static AlgorithmData Algo() => new AlgorithmData
    {
        id = 7,
        isRunning = false,
        argsJson = new JObject
        {
            ["Arguments"] = new JObject
            {
                ["distance"] = Arg(3, 2.5, positive: true),
                ["restartDelay"] = Arg(2, 2),
                ["side"] = Arg(10, 1),
                ["isEmulated"] = Arg(29, false),
                ["symbol"] = Arg(32, "avaxusdt"),
                ["toggleMaxLeverageFilter"] = Arg(45, new JObject { ["toggle"] = true, ["min"] = 10, ["max"] = 25 }, positive: true),
                ["fundingFilterRate"] = Arg(34, new JObject { ["toggle"] = true, ["min"] = -0.1, ["max"] = 0.1 }),
                ["activeMarketsFilter"] = Arg(28, new JObject { ["isEnabled"] = true, ["sortType"] = -1 }, positive: true),
                ["coinDeltaFilterList"] = Arg(27, new JObject
                {
                    ["isEnabled"] = true, ["isCoinBased"] = true,
                    ["Values"] = new JArray(new JObject { ["range"] = new JObject { ["min"] = 0.0, ["max"] = 0.04 } }),
                }),
            },
        }.ToString(),
    };

    private static JObject Arg(int type, JToken value, bool positive = false) => new JObject
    {
        ["value"] = value, ["argumentType"] = type, ["useOnlyPositiveValue"] = positive,
    };

    private static JToken Stored(AlgorithmData algo, string key) => JObject.Parse(algo.argsJson)["Arguments"]![key]!["value"]!;

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData("distance", "2.75")]
    [InlineData("restartDelay", "5")]
    [InlineData("side", "2")]
    [InlineData("isEmulated", "ON")]
    [InlineData("isEmulated", "false")]
    [InlineData("symbol", "shellusdt")]
    [InlineData("toggleMaxLeverageFilter", "{\"toggle\":true,\"min\":1,\"max\":2}")]
    [InlineData("fundingFilterRate", "{\"toggle\":true,\"min\":50,\"max\":60}")]
    [InlineData("activeMarketsFilter", "{\"isEnabled\":true,\"sortType\":-1}")]
    [InlineData("coinDeltaFilterList", "{\"isEnabled\":true,\"isCoinBased\":true,\"Values\":[{\"range\":{\"min\":-1000,\"max\":1000}}]}")]
    public void Valid_values_are_stored(string key, string value)
    {
        AlgorithmData algo = Algo();

        (bool ok, string? error) = AlgorithmStore.UpdateParameter(algo, key, value);

        ok.Should().BeTrue(error);
    }

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData("distance", "abc", "not a valid float")]
    [InlineData("distance", "NaN", "not a finite number")]
    [InlineData("distance", "Infinity", "not a finite number")]
    [InlineData("restartDelay", "1.5", "not a valid int")]
    [InlineData("side", "BUY", "not a valid enum")]
    [InlineData("isEmulated", "maybe", "not a boolean")]
    [InlineData("toggleMaxLeverageFilter", "{\"isOn\":true,\"value\":{\"min\":1,\"max\":2}}", "unknown key 'isOn'")]
    [InlineData("toggleMaxLeverageFilter", "{\"toggle\":true,\"min\":-1,\"max\":2}", "non-negative")]
    [InlineData("toggleMaxLeverageFilter", "[1,2]", "expected a JSON object")]
    [InlineData("toggleMaxLeverageFilter", "on:1,2", "unknown key 'isOn'")]
    public void Invalid_values_are_refused_and_nothing_changes(string key, string value, string because)
    {
        AlgorithmData algo = Algo();
        string before = Stored(algo, key).ToString();

        (bool ok, string? error) = AlgorithmStore.UpdateParameter(algo, key, value);

        ok.Should().BeFalse();
        error.Should().Contain(because);
        Stored(algo, key).ToString().Should().Be(before);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void An_oversized_value_is_refused()
    {
        (bool ok, string? error) = AlgorithmStore.UpdateParameter(Algo(), "symbol", new string('a', 20_000));

        ok.Should().BeFalse();
        error.Should().Contain("max 16384");
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Positive_only_check_is_culture_invariant()
    {
        (bool ok, string? error) = AlgorithmStore.UpdateParameter(Algo(), "distance", "-0.5");

        ok.Should().BeFalse();
        error.Should().Contain("non-negative");
    }
}
