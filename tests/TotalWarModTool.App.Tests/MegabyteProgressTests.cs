using TotalWarModTool.Operations;

namespace TotalWarModTool.App.Tests;

public sealed class MegabyteProgressTests
{
    private const long Package = 72_351_744;

    private sealed class Collector : IProgress<OperationProgress>
    {
        public List<OperationProgress> Reports { get; } = [];

        public void Report(OperationProgress value) => Reports.Add(value);
    }

    private static OperationProgress Converted(long done, long? total)
    {
        var target = new Collector();
        new MegabyteProgress(target, "MB", "unpacking").Report(new OperationProgress(done, total, "file.zip"));
        return Assert.Single(target.Reports);
    }

    [Theory]
    [InlineData(Package, Package, 69, 69)]
    [InlineData(1_048_575, Package, 0, 69)]
    [InlineData(1_048_576, 1_048_577, 1, 2)]
    [InlineData(1_048_577, 1_048_577, 2, 2)]
    [InlineData(0, 10, 0, 1)]
    public void Bytes_become_megabytes(long done, long total, long expectedDone, long expectedTotal) =>
        Assert.Equal(new OperationProgress(expectedDone, expectedTotal, "MB"), Converted(done, total));

    [Fact]
    public void Without_a_total_only_the_unpacking_is_passed_on() =>
        Assert.Equal(new OperationProgress(0, null, "unpacking"), Converted(17, null));
}
