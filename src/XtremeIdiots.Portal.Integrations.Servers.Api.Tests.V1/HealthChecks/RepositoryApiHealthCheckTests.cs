using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging;
using Moq;
using MX.Api.Client;
using MX.Api.Client.Configuration;
using RestSharp;
using XtremeIdiots.Portal.Integrations.Servers.Api.V1.HealthChecks;
using XtremeIdiots.Portal.Repository.Abstractions.Interfaces.V1;
using XtremeIdiots.Portal.Repository.Api.Client.V1;

namespace XtremeIdiots.Portal.Integrations.Servers.Api.Tests.V1.HealthChecks;

[Trait("Category", "Unit")]
public class RepositoryApiHealthCheckTests
{
    [Fact]
    public async Task CheckHealthAsync_WhenRequestIsCanceled_ThrowsOperationCanceledException()
    {
        var mockApiHealthApi = new Mock<IApiHealthApi>();
        mockApiHealthApi
            .Setup(x => x.CheckHealth(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new TaskCanceledException("Request canceled"));

        var healthCheck = new RepositoryApiHealthCheck(mockApiHealthApi.Object);
        var cancellationTokenSource = new CancellationTokenSource();
        cancellationTokenSource.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            healthCheck.CheckHealthAsync(new HealthCheckContext(), cancellationTokenSource.Token));
    }

    [Fact]
    public async Task CheckHealthAsync_WhenRepositoryCallFails_ReturnsUnhealthyWithException()
    {
        var mockApiHealthApi = new Mock<IApiHealthApi>();
        var exception = new HttpRequestException("Repository unavailable");
        mockApiHealthApi
            .Setup(x => x.CheckHealth(It.IsAny<CancellationToken>()))
            .ThrowsAsync(exception);

        var healthCheck = new RepositoryApiHealthCheck(mockApiHealthApi.Object);

        var result = await healthCheck.CheckHealthAsync(new HealthCheckContext(), CancellationToken.None);

        Assert.Equal(HealthStatus.Unhealthy, result.Status);
        Assert.Equal("Repository API is unreachable", result.Description);
        Assert.Same(exception, result.Exception);
    }

    [Fact]
    public async Task CheckHealthAsync_UsesRepositoryReadyRoute()
    {
        var restClientService = new FakeRestClientService();
        var apiHealthApi = new ApiHealthApi(
            Mock.Of<ILogger<BaseApi<RepositoryApiClientOptions>>>(),
            null,
            restClientService,
            new RepositoryApiClientOptions { BaseUrl = "https://repository.example/repository" });
        var healthCheck = new RepositoryApiHealthCheck(apiHealthApi);

        var result = await healthCheck.CheckHealthAsync(new HealthCheckContext(), CancellationToken.None);

        Assert.Equal(HealthStatus.Healthy, result.Status);
        Assert.Equal("https://repository.example/repository", restClientService.LastBaseUrl);
        Assert.Equal("v1/health/ready", restClientService.LastRequest!.Resource);
        Assert.Equal(Method.Get, restClientService.LastRequest.Method);
    }

    private sealed class FakeRestClientService : IRestClientService
    {
        public string? LastBaseUrl { get; private set; }
        public RestRequest? LastRequest { get; private set; }

        public Task<RestResponse> ExecuteAsync(
            string baseUrl,
            RestRequest request,
            CancellationToken cancellationToken = default)
        {
            LastBaseUrl = baseUrl;
            LastRequest = request;
            return Task.FromResult(new RestResponse { StatusCode = System.Net.HttpStatusCode.OK, Content = "{}" });
        }

        public Task<RestResponse> ExecuteWithNamedOptionsAsync(
            string optionsName,
            RestRequest request,
            CancellationToken cancellationToken = default)
        {
            LastRequest = request;
            return Task.FromResult(new RestResponse { StatusCode = System.Net.HttpStatusCode.OK, Content = "{}" });
        }

        public void Dispose()
        {
        }
    }
}
