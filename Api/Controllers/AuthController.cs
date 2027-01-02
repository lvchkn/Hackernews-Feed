using Api.ServiceCollectionExtensions;
using Api.Utils;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc;
using Shared.Utils;

namespace Api.Controllers;

public static class AuthController
{
    public static IEndpointRouteBuilder MapAuthEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/login", ([FromQuery] string? returnUrl, [FromServices] IConfiguration configuration) =>
        {
            return Results.Challenge(new AuthenticationProperties
            {
                RedirectUri = ReturnUrl.Validate(returnUrl, CorsPolicy.GetAllowedOrigins(configuration)),
            }, ["Github"]);
            
        }).WithTags(EndpointGroupTags.Authentication);

        app.MapGet("/logout", ([FromQuery] string? returnUrl, [FromServices] IConfiguration configuration) =>
        {
            return Results.SignOut(new AuthenticationProperties
            {
                RedirectUri = ReturnUrl.Validate(returnUrl, CorsPolicy.GetAllowedOrigins(configuration)),
            });
            
        }).WithTags(EndpointGroupTags.Authentication);

        app.MapGet("/userinfo", (HttpContext httpContext) =>
        {
            var userInfo = GetCurrentUserInfo(httpContext);

            return Results.Ok(userInfo);
            
        }).WithTags(EndpointGroupTags.Authentication);

        return app;
    }

    private record UserInfo(string Name, string AuthenticationType, bool IsAuthenticated);
    
    private static UserInfo GetCurrentUserInfo(HttpContext httpContext)
    {
        if (httpContext.User.Identity is { IsAuthenticated: true } authenticatedUser)
        {
            return new UserInfo(authenticatedUser.Name ?? string.Empty,
                authenticatedUser.AuthenticationType ?? string.Empty,
                authenticatedUser.IsAuthenticated
            );
        }

        return new UserInfo(string.Empty, string.Empty, false);
    }
}