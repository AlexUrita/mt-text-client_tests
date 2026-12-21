using System;
using System.Collections.Generic;
using System.IO;
using FluentAssertions;
using MTTextClient.Core;
using MTTextClient.Tests.Infrastructure;
using Xunit;

namespace MTTextClient.Tests.Unit;

/// <summary>
/// Live 2026-12-21: `reports export` named its default file reports_&lt;yyyyMMdd_HHmmss&gt;.csv,
/// so binance-server and bybit-server exporting in the same second got one file and the
/// second silently replaced the first (14 trades lost). The default name now carries the
/// profile (or "fleet") and milliseconds, and never overwrites an existing file.
/// </summary>
[Trait("Category", TraitCategories.Unit)]
public sealed class ReportExportFileNameUnitTests
{
    private static readonly DateTime Now = new DateTime(2026, 12, 21, 14, 32, 55, 391, DateTimeKind.Utc);

    [Fact]
    public void Default_name_carries_the_profile_and_milliseconds()
        => ReportCsvExporter.DefaultFileName("binance-server", Now).Should().Be("reports_binance-server_20261221_143255_391.csv");

    [Fact]
    public void Two_servers_in_the_same_millisecond_still_get_different_names()
        => ReportCsvExporter.DefaultFileName("binance-server", Now)
            .Should().NotBe(ReportCsvExporter.DefaultFileName("bybit-server", Now));

    [Fact]
    public void The_fleet_export_has_its_own_label()
        => ReportCsvExporter.DefaultFileName(ReportCsvExporter.FLEET_LABEL, Now).Should().Be("reports_fleet_20261221_143255_391.csv");

    [Fact]
    public void Without_a_label_the_name_is_the_timestamp_only()
        => ReportCsvExporter.DefaultFileName(null, Now).Should().Be("reports_20261221_143255_391.csv");

    [Theory]
    [InlineData("okx-server", "okx-server")]
    [InlineData("my profile/../x", "my-profile-..-x")]
    [InlineData("..hidden", "hidden")]
    [InlineData("a:b*c?", "a-b-c-")]
    [InlineData("   ", "")]
    public void Labels_keep_only_file_safe_characters(string label, string expected)
        => ReportCsvExporter.SanitizeLabel(label).Should().Be(expected);

    [Fact]
    public void A_free_path_is_used_as_is()
        => ReportCsvExporter.UniquePath(Path.Combine("d", "r.csv"), _ => false).Should().Be(Path.Combine("d", "r.csv"));

    [Fact]
    public void A_taken_path_gets_the_first_free_numeric_suffix()
    {
        HashSet<string> taken = new HashSet<string> { Path.Combine("d", "r.csv"), Path.Combine("d", "r-2.csv") };

        ReportCsvExporter.UniquePath(Path.Combine("d", "r.csv"), taken.Contains).Should().Be(Path.Combine("d", "r-3.csv"));
    }
}
