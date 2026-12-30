using Microsoft.Extensions.Logging;
using Moq;
using XtremeIdiots.Portal.Integrations.Servers.Api.V1.Clients;

namespace XtremeIdiots.Portal.Integrations.Servers.Api.Tests.V1;

[Trait("Category", "Unit")]
public class Quake3QueryClientHostnameTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" \t ")]
    public void Configure_WithNullOrWhitespaceHostname_ThrowsArgumentException(string? hostname)
    {
        var client = new Quake3QueryClient(Mock.Of<ILogger>());

        var exception = Assert.ThrowsAny<ArgumentException>(() => client.Configure(hostname!, 28960));

        Assert.Equal("hostname", exception.ParamName);
    }

    [Fact]
    public async Task GetServerStatus_WithoutConfiguration_ThrowsAndLogsArgumentNullException()
    {
        var logger = new Mock<ILogger>();
        var client = new Quake3QueryClient(logger.Object);

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() => client.GetServerStatus());

        Assert.Equal("hostname", exception.ParamName);
        logger.Verify(
            value => value.Log(
                LogLevel.Error,
                It.IsAny<EventId>(),
                It.Is<It.IsAnyType>((state, _) => state.ToString()!.Contains("Failed to execute", StringComparison.Ordinal)),
                It.IsAny<Exception>(),
                It.IsAny<Func<It.IsAnyType, Exception?, string>>()),
            Times.Once);
    }
}
