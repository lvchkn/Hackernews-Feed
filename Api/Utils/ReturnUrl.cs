using Microsoft.AspNetCore.Http.HttpResults;
using Shared.Exceptions;

namespace Api.Utils;

public static class ReturnUrl
{
    // Only local paths and the client's own origins are allowed. Otherwise a link to our
    // login page could send users to any site.
    public static string Validate(string? returnUrl, IEnumerable<string> allowedOrigins)
    {
        if (string.IsNullOrEmpty(returnUrl))
        {
            return "/";
        }

        if (RedirectHttpResult.IsLocalUrl(returnUrl))
        {
            return returnUrl;
        }

        if (Uri.TryCreate(returnUrl, UriKind.Absolute, out Uri? uri)
            && allowedOrigins.Contains(uri.GetLeftPart(UriPartial.Authority), StringComparer.OrdinalIgnoreCase))
        {
            // The parsed form, so that the browser can't read the raw string differently
            return uri.AbsoluteUri;
        }

        throw new QueryParameterException("returnUrl is not allowed");
    }
}
