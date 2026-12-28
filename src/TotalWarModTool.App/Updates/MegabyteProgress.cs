using TotalWarModTool.Operations;

namespace TotalWarModTool.App;

/// <summary>
/// Turns the byte counts of the download into megabytes; reports without a total (unpacking) only say what happens. The texts come in
/// ready made, because reports arrive on another thread.
/// </summary>
internal sealed class MegabyteProgress(IProgress<OperationProgress> target, string megabytes, string unpacking) : IProgress<OperationProgress>
{
    private const long Megabyte = 1024 * 1024;

    public void Report(OperationProgress value)
    {
        if (value.Total is not { } total)
        {
            target.Report(new OperationProgress(0, null, unpacking));
            return;
        }

        var all = Math.Max(1, (total + Megabyte - 1) / Megabyte);
        target.Report(new OperationProgress(value.Done >= total ? all : value.Done / Megabyte, all, megabytes));
    }
}
