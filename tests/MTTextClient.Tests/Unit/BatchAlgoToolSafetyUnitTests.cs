using System.Collections.Generic;
using System.Reflection;
using FluentAssertions;
using MTTextClient.Core;
using MTTextClient.MCP;
using MTTextClient.Tests.Infrastructure;
using Newtonsoft.Json.Linq;
using Xunit;

namespace MTTextClient.Tests.Unit;

/// <summary>
/// Coverage v26 security review (2026-12-18): mt_algos_batch_start / _stop / _config
/// (1) needed no confirm while label search widens what a pattern hits;
/// (2) a space in algo / key / value added target servers, because FleetCommand reads
///     every later token as a profile name;
/// (3) batch_stop / batch_config with no profiles silently ran on every connected server
///     and ignored the 'profile' argument the dashboard routes by.
/// </summary>
[Trait("Category", TraitCategories.Unit)]
public sealed class BatchAlgoToolSafetyUnitTests
{
    private static readonly MethodInfo VALIDATE =
        typeof(McpServer).GetMethod("ValidateArguments", BindingFlags.Static | BindingFlags.NonPublic)!;

    private static string? Validate(string tool, JObject args)
        => (string?)VALIDATE.Invoke(null, new object[] { tool, args });

    public static IEnumerable<object[]> BatchTools()
    {
        yield return new object[] { "mt_algos_batch_start", new JObject { ["algo"] = "AutoExt3" } };
        yield return new object[] { "mt_algos_batch_stop", new JObject { ["algo"] = "AutoExt3" } };
        yield return new object[] { "mt_algos_batch_config", new JObject { ["algo"] = "AutoExt3", ["key"] = "distance", ["value"] = "2" } };
    }

    [Theory]
    [MemberData(nameof(BatchTools))]
    public void Batch_tools_require_confirm(string tool, JObject args)
    {
        ConfirmGate.IsConfirmRequired(tool).Should().BeTrue();
        args["profile"] = "p1";
        ConfirmGate.RejectIfMissing(tool, args).Should().NotBeNull();
        args["confirm"] = true;
        ConfirmGate.RejectIfMissing(tool, args).Should().BeNull();
    }

    [Theory]
    [MemberData(nameof(BatchTools))]
    public void No_target_is_refused_unless_all_servers(string tool, JObject args)
    {
        args["confirm"] = true;
        Validate(tool, (JObject)args.DeepClone()).Should().Contain("need a target");

        var all = (JObject)args.DeepClone();
        all["all_servers"] = true;
        Validate(tool, all).Should().BeNull();

        var empty = (JObject)args.DeepClone();
        empty["profiles"] = new JArray("");
        Validate(tool, empty).Should().Contain("need a target", because: "an empty profiles entry is no target");
    }

    [Theory]
    [MemberData(nameof(BatchTools))]
    public void Single_profile_becomes_the_only_target(string tool, JObject args)
    {
        args["confirm"] = true;
        args["profile"] = "okx-server";

        Validate(tool, args).Should().BeNull();
        McpServer.MapToolToCommand(tool, args).Should().EndWith(" okx-server");
    }

    [Theory]
    [InlineData("algo", "Shot okx-server")]
    [InlineData("key", "distance bybit-server")]
    [InlineData("value", "0.5 bybit-server")]
    public void Whitespace_that_would_add_a_target_is_refused(string field, string bad)
    {
        var args = new JObject
        {
            ["algo"] = "AutoExt3", ["key"] = "distance", ["value"] = "2",
            ["profiles"] = new JArray("binance-server"), ["confirm"] = true,
        };
        args[field] = bad;

        Validate("mt_algos_batch_config", args).Should().Contain($"'{field}' contains whitespace");
    }

    [Fact]
    public void Json_value_may_contain_spaces()
    {
        var args = new JObject
        {
            ["algo"] = "AutoExt3", ["key"] = "deltaRange", ["value"] = "{\"min\": 0, \"max\": 5}",
            ["profiles"] = new JArray("binance-server"), ["confirm"] = true,
        };

        Validate("mt_algos_batch_config", args).Should().BeNull();
    }

    [Fact]
    public void Profiles_list_still_wins_over_profile()
    {
        var args = new JObject
        {
            ["algo"] = "AutoExt3", ["profiles"] = new JArray("binance-server"), ["profile"] = "okx-server", ["confirm"] = true,
        };

        string? cmd = McpServer.MapToolToCommand("mt_algos_batch_stop", args);

        cmd.Should().Be("fleet batchstop AutoExt3 binance-server");
    }
}
