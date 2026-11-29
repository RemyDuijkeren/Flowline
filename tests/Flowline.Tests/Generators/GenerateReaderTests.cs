using FluentAssertions;
using Flowline.Core;
using Flowline.Generators;

namespace Flowline.Tests.Generators;

public class GenerateReaderTests
{
    [Fact]
    public void BuildEntityFilter_NoTables_ThrowsInsteadOfGeneratingEverything()
    {
        var act = () => GenerateReader.BuildEntityFilter([], [], "MySolution");

        act.Should().Throw<FlowlineException>()
            .Where(e => e.ExitCode == ExitCode.ValidationFailed)
            .WithMessage("*'MySolution' has no tables*--extra-tables*");
    }

    [Fact]
    public void BuildEntityFilter_ExtraTablesOnly_ReturnsThem()
    {
        GenerateReader.BuildEntityFilter([], ["contact"], "MySolution").Should().Equal("contact");
    }

    [Fact]
    public void BuildEntityFilter_MergesDedupesAndSorts()
    {
        GenerateReader.BuildEntityFilter(["contact", "Account"], ["account", "lead"], "MySolution")
            .Should().Equal("Account", "contact", "lead");
    }
}
