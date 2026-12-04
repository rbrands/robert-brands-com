using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Markdig;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Net.Http.Headers;
using robert_brands_com.Repositories;

namespace robert_brands_com.Pages.Cms;

[AllowAnonymous]
public sealed class IndexModel(IMarkdownStore store, MarkdownPipeline pipeline) : PageModel
{
    private static readonly HashSet<string> SupportedCultures = new(
        CultureInfo.GetCultures(CultureTypes.AllCultures).Select(culture => culture.Name),
        StringComparer.OrdinalIgnoreCase);

    public string Html { get; private set; }
    public string Language { get; private set; }

    public async Task<IActionResult> OnGetAsync(string path, CancellationToken cancellationToken)
    {
        Response.Headers.Append(HeaderNames.Vary, HeaderNames.AcceptLanguage);
        if (string.IsNullOrEmpty(path) || path.Split('/').Any(segment =>
            segment.Length == 0 || segment.Any(character =>
                !char.IsLetterOrDigit(character) && character != '-' && character != '_')))
            return NotFound();

        var raw = false;
        if (Request.Query.TryGetValue("raw", out var requestedRaw) &&
            (requestedRaw.Count != 1 || !bool.TryParse(requestedRaw[0], out raw)))
            return BadRequest("Invalid raw parameter.");

        string language;
        if (Request.Query.TryGetValue("lang", out var requestedLanguage))
        {
            if (requestedLanguage.Count != 1 || !SupportedCultures.Contains(requestedLanguage[0]) ||
                (language = BaseLanguage(requestedLanguage[0])) == null)
                return BadRequest("Invalid lang parameter.");
        }
        else
        {
            language = PreferredLanguage(Request.Headers.AcceptLanguage);
        }
        string content = null;
        if (language != null)
        {
            content = await store.ReadAsync($"{path}.{language}.md", cancellationToken);
            if (content != null)
                Language = language;
        }
        content ??= await store.ReadAsync($"{path}.md", cancellationToken);
        if (content == null)
            return NotFound();
        if (Language != null)
            Response.Headers.ContentLanguage = Language;
        if (raw)
        {
            Response.Headers.XContentTypeOptions = "nosniff";
            return Content(content, "text/plain; charset=utf-8");
        }
        Html = Markdown.ToHtml(content, pipeline);
        return Page();
    }

    private static string PreferredLanguage(Microsoft.Extensions.Primitives.StringValues header)
    {
        if (!StringWithQualityHeaderValue.TryParseList(header.ToArray(), out var values))
            return null;
        var preferred = values.OrderByDescending(value => value.Quality ?? 1)
            .FirstOrDefault(value => (value.Quality ?? 1) > 0);
        if (preferred == null || preferred.Value.Value == "*")
            return null;
        return BaseLanguage(preferred.Value.Value);
    }

    private static string BaseLanguage(string value)
    {
        if (string.IsNullOrEmpty(value))
            return null;
        try
        {
            var language = CultureInfo.GetCultureInfo(value).TwoLetterISOLanguageName;
            return language.All(character => character is >= 'a' and <= 'z') ? language : null;
        }
        catch (CultureNotFoundException)
        {
            return null;
        }
    }
}
