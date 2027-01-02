using Api.Middleware;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Tests.Unit;

public class CrossSiteRequestBlockerTests
{
    [Theory]
    [InlineData("POST", "https://client.example")]
    [InlineData("DELETE", "https://www.client.example")]
    [InlineData("POST", "https://api.client.example")] // the API itself
    [InlineData("POST", null)]
    [InlineData("GET", "https://evil.example")]
    public async Task InvokeAsync_LetsAllowedRequestsThrough(string method, string? origin)
    {
        // Act
        (bool isNextCalled, _) = await SendAsync(method, origin);

        // Assert
        Assert.True(isNextCalled);
    }

    [Theory]
    [InlineData("POST", "https://evil.example")]
    [InlineData("PUT", "https://evil.example")]
    [InlineData("DELETE", "https://client.example.evil.example")]
    [InlineData("POST", "null")] // sent by sandboxed iframes
    public async Task InvokeAsync_RefusesChangesFromOtherSites(string method, string origin)
    {
        // Act
        (bool isNextCalled, int statusCode) = await SendAsync(method, origin);

        // Assert
        Assert.False(isNextCalled);
        Assert.Equal(StatusCodes.Status403Forbidden, statusCode);
    }

    private static async Task<(bool IsNextCalled, int StatusCode)> SendAsync(string method, string? origin)
    {
        bool isNextCalled = false;

        IConfiguration configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["ClientUrl"] = "client.example" })
            .Build();

        var blocker = new CrossSiteRequestBlocker(_ =>
        {
            isNextCalled = true;
            return Task.CompletedTask;
        }, configuration);

        await using ServiceProvider services = new ServiceCollection().AddLogging().BuildServiceProvider();

        var httpContext = new DefaultHttpContext { RequestServices = services };

        httpContext.Request.Method = method;
        httpContext.Request.Scheme = "https";
        httpContext.Request.Host = new HostString("api.client.example");

        if (origin is not null)
        {
            httpContext.Request.Headers.Origin = origin;
        }

        await blocker.InvokeAsync(httpContext);

        return (isNextCalled, httpContext.Response.StatusCode);
    }
}
