using Api.ServiceCollectionExtensions;

namespace Api.Middleware;

// The auth cookie is SameSite=None, so browsers may attach it to requests made by other sites.
// CORS doesn't stop simple ones, such as a form post, so changes from unknown origins are refused.
public class CrossSiteRequestBlocker
{
    private readonly RequestDelegate _next;
    private readonly string[] _allowedOrigins;

    public CrossSiteRequestBlocker(RequestDelegate next, IConfiguration configuration)
    {
        _next = next;
        _allowedOrigins = CorsPolicy.GetAllowedOrigins(configuration);
    }

    public async Task InvokeAsync(HttpContext httpContext)
    {
        if (IsReadOnly(httpContext.Request.Method) || IsAllowedOrigin(httpContext.Request))
        {
            await _next(httpContext);
            return;
        }

        await Results.Problem(
                statusCode: StatusCodes.Status403Forbidden,
                detail: "Requests from this origin are not allowed",
                instance: httpContext.Request.Path)
            .ExecuteAsync(httpContext);
    }

    private static bool IsReadOnly(string method)
    {
        return HttpMethods.IsGet(method)
            || HttpMethods.IsHead(method)
            || HttpMethods.IsOptions(method)
            || HttpMethods.IsTrace(method);
    }

    private bool IsAllowedOrigin(HttpRequest request)
    {
        string origin = request.Headers.Origin.ToString();

        // Browsers always send Origin with cross-site changes, so without it this is another kind of client
        if (string.IsNullOrEmpty(origin))
        {
            return true;
        }

        // The API's own origin is needed for Swagger UI
        return _allowedOrigins.Append($"{request.Scheme}://{request.Host}")
            .Contains(origin, StringComparer.OrdinalIgnoreCase);
    }
}
