using System.Collections.Generic;
using System.Linq;
using FluentAssertions;
using MTShared.Network;
using MTShared.Types;
using MTTextClient.Core;
using MTTextClient.MCP;
using MTTextClient.Tests.Infrastructure;
using Newtonsoft.Json.Linq;
using Xunit;

namespace MTTextClient.Tests.Unit;

/// <summary>
/// paste_from_clipboard / import_json / bulk_edit: confirm is gate-required, so it
/// cannot be the dry-run switch (live 2026-12-17: every accepted call committed,
/// the documented preview was unreachable). Commit now needs no_dry_run=true AND
/// confirm=true, like mt_algos_create. AlgorithmStore.Search also matches the
/// display label (description), so batch ops can target one algo by label.
/// </summary>
[Trait("Category", TraitCategories.Unit)]
public sealed class AlgoDryRunAndLabelSearchUnitTests
{
    public static IEnumerable<object[]> DryRunTools()
    {
        yield return new object[] { "mt_algos_paste_from_clipboard", new JObject { ["destination_profile"] = "p2" } };
        yield return new object[] { "mt_algos_import_json", new JObject { ["destination_profile"] = "p2", ["payload"] = "{\"schema_version\":\"v1\"}" } };
        yield return new object[] { "mt_algos_bulk_edit", new JObject { ["profile"] = "p1", ["filter_json"] = "{\"ids\":[1]}", ["mutation_json"] = "{\"set\":{\"distance\":3}}" } };
    }

    [Theory]
    [MemberData(nameof(DryRunTools))]
    public void Confirm_alone_maps_to_a_dry_run(string tool, JObject args)
    {
        args["confirm"] = true;

        string? cmd = McpServer.MapToolToCommand(tool, args);

        cmd.Should().NotBeNull();
        cmd!.Should().NotContain("--confirm", because: "confirm alone must return the preview");
    }

    [Theory]
    [MemberData(nameof(DryRunTools))]
    public void No_dry_run_plus_confirm_commits(string tool, JObject args)
    {
        args["confirm"] = true;
        args["no_dry_run"] = true;

        string? cmd = McpServer.MapToolToCommand(tool, args);

        cmd!.Should().EndWith(" --confirm");
    }

    [Theory]
    [MemberData(nameof(DryRunTools))]
    public void No_dry_run_without_confirm_does_not_commit(string tool, JObject args)
    {
        args["confirm"] = false;
        args["no_dry_run"] = true;

        McpServer.MapToolToCommand(tool, args)!.Should().NotContain("--confirm");
    }

    [Fact]
    public void Commit_flag_accepts_the_string_form_the_dashboard_stores()
    {
        McpServer.CommitFlag(new JObject { ["no_dry_run"] = "true" }, " --confirm").Should().Be(" --confirm");
        McpServer.CommitFlag(new JObject { ["no_dry_run"] = "false" }, " --confirm").Should().BeEmpty();
        McpServer.CommitFlag(new JObject(), " --confirm").Should().BeEmpty();
    }

    [Theory]
    [InlineData("mt_algos_paste_from_clipboard")]
    [InlineData("mt_algos_import_json")]
    [InlineData("mt_algos_bulk_edit")]
    public void Schema_declares_no_dry_run_and_keeps_confirm_required(string tool)
    {
        JObject t = ToolRegistry.AllTools().Single(x => x["name"]!.Value<string>() == tool);
        t["inputSchema"]!["properties"]!["no_dry_run"].Should().NotBeNull();
        t["inputSchema"]!["required"]!.Values<string>().Should().Contain("confirm");
        ConfirmGate.IsConfirmRequired(tool).Should().BeTrue();
    }

    private static AlgorithmStore StoreWith(params AlgorithmData[] algos)
    {
        var store = new AlgorithmStore();
        store.ProcessData(NetworkMessageType.ALGORITHMS_RESULT, new AlgorithmListEventData
        {
            Data = new AlgorithmListData { algorithms = algos.ToList() },
        });
        return store;
    }

    [Fact]
    public void Search_matches_the_display_label()
    {
        AlgorithmStore store = StoreWith(
            new AlgorithmData { id = 1, name = "Shot", signature = "SA", description = "AutoExt1" },
            new AlgorithmData { id = 2, name = "Shot", signature = "SA", description = "Other" });

        store.Search("autoext1").Select(a => a.id).Should().Equal(1L);
    }

    [Fact]
    public void Search_still_matches_type_signature_and_symbol()
    {
        AlgorithmStore store = StoreWith(
            new AlgorithmData { id = 1, name = "Shot", signature = "SA", description = "a" },
            new AlgorithmData { id = 2, name = "Vector", signature = "VA", symbol = "ethusdt", description = "b" });

        store.Search("shot").Select(a => a.id).Should().Equal(1L);
        store.Search("VA").Select(a => a.id).Should().Equal(2L);
        store.Search("ETHUSDT").Select(a => a.id).Should().Equal(2L);
    }

    [Fact]
    public void Search_tolerates_a_null_label()
    {
        AlgorithmStore store = StoreWith(new AlgorithmData { id = 3, name = "Shot", signature = "SA", description = null });

        store.Search("zzz").Should().BeEmpty();
        store.Search("shot").Should().HaveCount(1);
    }
}
