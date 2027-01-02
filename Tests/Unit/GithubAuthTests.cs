using Api.ServiceCollectionExtensions;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Tests.Unit;

public class GithubAuthTests
{
    [Fact]
    public async Task Forbid_ForApiRequests_Returns403InsteadOfRedirect()
    {
        // Arrange
        await using ServiceProvider services = new ServiceCollection()
            .AddLogging()
            .AddGithubAuth(new ConfigurationBuilder().Build())
            .BuildServiceProvider();
        var httpContext = new DefaultHttpContext { RequestServices = services };
        httpContext.Request.Path = "/api/interests/1";

        // Act
        await httpContext.ForbidAsync(CookieAuthenticationDefaults.AuthenticationScheme);

        // Assert
        Assert.Equal(StatusCodes.Status403Forbidden, httpContext.Response.StatusCode);
        Assert.True(string.IsNullOrEmpty(httpContext.Response.Headers.Location));
    }
}
