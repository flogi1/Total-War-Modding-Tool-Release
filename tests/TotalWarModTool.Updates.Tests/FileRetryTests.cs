namespace TotalWarModTool.Updates.Tests;

public class FileRetryTests
{
    [Theory]
    [InlineData(typeof(IOException))]
    [InlineData(typeof(UnauthorizedAccessException))]
    public void A_locked_file_is_tried_again(Type error)
    {
        var calls = 0;

        FileRetry.Run(() =>
        {
            if (++calls < 3)
            {
                throw (Exception)Activator.CreateInstance(error)!;
            }
        }, attempts: 3, TimeSpan.Zero);

        Assert.Equal(3, calls);
    }

    [Fact]
    public void The_last_attempt_passes_the_error_on()
    {
        var calls = 0;

        Assert.Throws<IOException>(() => FileRetry.Run(() =>
        {
            calls++;
            throw new IOException();
        }, attempts: 4, TimeSpan.Zero));

        Assert.Equal(4, calls);
    }

    [Fact]
    public void Other_errors_are_not_retried()
    {
        var calls = 0;

        Assert.Throws<InvalidOperationException>(() => FileRetry.Run(() =>
        {
            calls++;
            throw new InvalidOperationException();
        }, attempts: 4, TimeSpan.Zero));

        Assert.Equal(1, calls);
    }
}
