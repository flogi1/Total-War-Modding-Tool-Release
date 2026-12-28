namespace TotalWarModTool.App.Tests;

public sealed class UpdateClientsTests
{
    [Fact]
    public void The_two_clients_have_their_limits()
    {
        using var clients = UpdateClients.Create(null);

        Assert.Equal(TimeSpan.FromSeconds(10), clients.Search.Timeout);
        Assert.Equal(1024 * 1024, clients.Search.MaxResponseContentBufferSize);
        Assert.Equal(TimeSpan.FromSeconds(30), clients.Download.Timeout);
        Assert.NotSame(clients.Search, clients.Download);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void Without_a_folder_no_test_package_is_allowed(string? folder)
    {
        using var clients = UpdateClients.Create(folder);

        Assert.False(clients.AllowTestPackages);
    }

    [Fact]
    public async Task A_feed_folder_works_only_in_a_debug_build()
    {
        using var temp = new TempDir();
        File.WriteAllText(temp.File("package.bin"), "feed");
        using var clients = UpdateClients.Create(temp.Path);

#if DEBUG
        Assert.True(clients.AllowTestPackages);
        // Both clients answer from the folder; nothing goes over the network.
        Assert.Equal("feed", await clients.Search.GetStringAsync("https://github.com/local-feed/package.bin"));
        Assert.Equal("feed", await clients.Download.GetStringAsync("https://github.com/local-feed/package.bin"));
#else
        Assert.False(clients.AllowTestPackages);
        await Task.CompletedTask;
#endif
    }
}
