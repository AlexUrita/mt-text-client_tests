using System.Collections.Generic;
using System.Diagnostics;
using FluentAssertions;
using MTShared.Network;
using MTShared.Types;
using MTTextClient.Commands;
using MTTextClient.Tests.Infrastructure;
using Xunit;

namespace MTTextClient.Tests.Unit;

/// <summary>
/// PR #69 review point 3: the import looked for the new folder once after 300 ms,
/// missed the core's ~650 ms list push on a remote core, and saved that folder's
/// algorithms with the client-side folder id (a folder that does not exist), still
/// reporting "complete".
/// </summary>
[Trait("Category", TraitCategories.Unit)]
public sealed class ImportGroupRemapUnitTests
{
    private static AlgorithmGroupData Group(long id, string name, AlgorithmGroupType type) =>
        new AlgorithmGroupData { id = id, name = name, groupType = type };

    [Fact]
    public void The_folder_is_matched_by_name_and_type()
    {
        AlgorithmGroupType type = Group(0, "", default).groupType;
        var groups = new[] { Group(7, "other", type), Group(9, "imported", type) };
        ImportGroupRemap.FindGroupId(groups, "imported", type).Should().Be(9);
        ImportGroupRemap.FindGroupId(groups, "missing", type).Should().BeNull();
    }

    [Fact]
    public void A_folder_announced_late_is_still_found()
    {
        AlgorithmGroupType type = default;
        int reads = 0;
        IReadOnlyList<AlgorithmGroupData> Read()
        {
            reads++;
            return reads < 4 ? new AlgorithmGroupData[0] : new[] { Group(42, "late", type) };
        }

        ImportGroupRemap.AwaitGroupId(Read, "late", type, timeoutMs: 2_000, pollMs: 10).Should().Be(42);
        reads.Should().Be(4);
    }

    [Fact]
    public void A_folder_that_never_appears_gives_up_after_the_timeout()
    {
        Stopwatch sw = Stopwatch.StartNew();
        ImportGroupRemap.AwaitGroupId(() => new AlgorithmGroupData[0], "never", default, timeoutMs: 200, pollMs: 20)
            .Should().BeNull();
        sw.ElapsedMilliseconds.Should().BeGreaterOrEqualTo(200);
    }
}
