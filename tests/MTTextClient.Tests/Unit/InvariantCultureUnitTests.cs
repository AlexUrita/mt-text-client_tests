using System;
using System.Globalization;
using FluentAssertions;
using MTTextClient.Core;
using MTTextClient.MCP;
using MTTextClient.Tests.Infrastructure;
using Newtonsoft.Json.Linq;
using Xunit;

namespace MTTextClient.Tests.Unit;

/// <summary>
/// PR #69 review point 5: under a decimal-comma culture 1.4 was sent as "1,4" (the core
/// reads 14), --max-loss 8,5 became 85 and tp / sl "1,5" became 15.
/// </summary>
[Trait("Category", TraitCategories.Unit)]
public sealed class InvariantCultureUnitTests : IDisposable
{
    private readonly CultureInfo _culture = CultureInfo.CurrentCulture;

    public InvariantCultureUnitTests()
    {
        CultureInfo.CurrentCulture = new CultureInfo("ru-RU");
    }

    public void Dispose()
    {
        CultureInfo.CurrentCulture = _culture;
    }

    [Fact]
    public void A_json_number_is_sent_with_a_dot_under_ru_RU()
    {
        JObject o = JObject.Parse("{\"f\":1.4,\"i\":12,\"s\":\"x,y\",\"b\":true}");
        o["f"]!.ToString().Should().Be("1,4", "this is the bug: the default formatting follows the culture");
        InvariantNumbers.Text(o["f"]).Should().Be("1.4");
        InvariantNumbers.Text(o["i"]).Should().Be("12");
        InvariantNumbers.Text(o["s"]).Should().Be("x,y", "strings are sent unchanged");
        InvariantNumbers.Text(o["b"]).Should().Be("True");
        InvariantNumbers.Text(null).Should().BeEmpty();
    }

    [Theory]
    [InlineData("1.5", true)]
    [InlineData("-0.25", true)]
    [InlineData("3", true)]
    [InlineData("1,5", false)]
    [InlineData("1e5", false)]
    [InlineData("1.000,5", false)]
    [InlineData("abc", false)]
    public void Only_plain_dot_decimals_are_accepted(string text, bool ok)
    {
        InvariantNumbers.IsDecimal(text).Should().Be(ok);
    }

    [Fact]
    public void A_comma_tp_or_sl_is_refused_not_turned_into_15()
    {
        McpServer.ValidateDecimalArguments(JObject.Parse("{\"tp_percent\":\"1,5\"}"))
            .Should().Contain("tp_percent").And.Contain("decimal separator");
        McpServer.ValidateDecimalArguments(JObject.Parse("{\"sl_percent\":\"1.5\",\"trailing_spread\":0.3}"))
            .Should().BeNull();
    }

    [Fact]
    public void Max_loss_8_comma_5_no_longer_parses_as_85()
    {
        double.TryParse("8,5", NumberStyles.Any, CultureInfo.InvariantCulture, out double old).Should().BeTrue();
        old.Should().Be(85, "the old style read the comma as a thousands separator");
        double.TryParse("8,5", NumberStyles.Float, CultureInfo.InvariantCulture, out _).Should().BeFalse();
    }

    [Fact]
    public void Core_restart_wait_is_formatted_invariantly()
    {
        McpServer.MapToolToCommand("mt_core_restart", JObject.Parse("{\"confirm\":true,\"wait\":2.5}"))
            .Should().Contain("--wait 2.5");
    }

    [Fact]
    public void The_process_switches_to_the_invariant_culture()
    {
        CultureInfo defaultBefore = CultureInfo.DefaultThreadCurrentCulture!;
        CultureInfo defaultUiBefore = CultureInfo.DefaultThreadCurrentUICulture!;
        CultureInfo uiBefore = CultureInfo.CurrentUICulture;
        try
        {
            Program.UseInvariantCulture();
            CultureInfo.CurrentCulture.Should().Be(CultureInfo.InvariantCulture);
            CultureInfo.DefaultThreadCurrentCulture.Should().Be(CultureInfo.InvariantCulture);
            (1.4).ToString().Should().Be("1.4");
        }
        finally
        {
            CultureInfo.DefaultThreadCurrentCulture = defaultBefore;
            CultureInfo.DefaultThreadCurrentUICulture = defaultUiBefore;
            CultureInfo.CurrentUICulture = uiBefore;
        }
    }
}
