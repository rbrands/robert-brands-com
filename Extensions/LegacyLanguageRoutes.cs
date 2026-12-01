using System;
using System.Linq;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace robert_brands_com.Extensions
{
    public static class LegacyLanguageRoutes
    {
        public static void MapLegacyLanguageRedirects(this IEndpointRouteBuilder endpoints)
        {
            const string languageSuffix = "/{legacyLanguage:regex(^(de|en|fr|es|it|pt)$)}";
            foreach (var prefix in new[] { "/Blog/Artikel", "/Termine", "/Termine/Index" })
            {
                MapRedirect(endpoints, prefix + "/{permalink}" + languageSuffix);
            }
            foreach (var prefix in new[] { "/Rad", "/Rad/Index", "/Rad/Ausfahrten", "/Rad/Reisen",
                "/Wanderungen", "/Wanderungen/Index" })
            {
                MapRedirect(endpoints, prefix + "/{category}/{permalink}" + languageSuffix);
            }
        }

        private static void MapRedirect(IEndpointRouteBuilder endpoints, string pattern)
        {
            endpoints.MapMethods(pattern, new[] { "GET", "HEAD" }, (HttpContext context) =>
            {
                var path = context.Request.Path.ToUriComponent().TrimEnd('/');
                var query = QueryString.Create(context.Request.Query
                    .Where(item => !item.Key.Equals("language", StringComparison.OrdinalIgnoreCase)));
                return Results.LocalRedirect(context.Request.PathBase.ToUriComponent()
                    + path.Substring(0, path.LastIndexOf('/')) + query, permanent: true);
            }).AllowAnonymous();
        }
    }
}
