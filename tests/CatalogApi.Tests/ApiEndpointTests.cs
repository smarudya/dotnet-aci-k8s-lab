using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;

namespace CatalogApi.Tests;

public class ApiEndpointTests : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly HttpClient _client;

    public ApiEndpointTests(WebApplicationFactory<Program> factory) => _client = factory.CreateClient();

    [Theory]
    [InlineData("/health")]
    [InlineData("/ready")]
    [InlineData("/api/products")]
    [InlineData("/api/products/1")]
    [InlineData("/api/summary")]
    [InlineData("/api/info")]
    public async Task Endpoint_ReturnsOk(string url)
    {
        var response = await _client.GetAsync(url);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task UnknownProduct_ReturnsNotFound()
    {
        var response = await _client.GetAsync("/api/products/12345");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task CorrelationId_IsEchoed_And_SecurityHeaders_Set()
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/info");
        request.Headers.Add("X-Correlation-ID", "k8s-lab-42");

        var response = await _client.SendAsync(request);

        Assert.Equal("k8s-lab-42", response.Headers.GetValues("X-Correlation-ID").Single());
        Assert.Equal("nosniff", response.Headers.GetValues("X-Content-Type-Options").Single());
    }

    [Fact]
    public async Task CorrelationId_IsGenerated_WhenMissing()
    {
        var response = await _client.GetAsync("/health");

        Assert.False(string.IsNullOrWhiteSpace(response.Headers.GetValues("X-Correlation-ID").Single()));
    }
}
