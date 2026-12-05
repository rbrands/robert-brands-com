using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Markdig;
using Markdig.Extensions.Yaml;
using Markdig.Syntax;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Net.Http.Headers;
using robert_brands_com.Repositories;
using YamlDotNet.RepresentationModel;

namespace robert_brands_com.Pages.Cms;

[AllowAnonymous]
public sealed class IndexModel(IMarkdownStore store, MarkdownPipeline pipeline, IActivityLog activityLog)
    : LoggedPageModel(activityLog, "CMS")
{
    private static readonly HashSet<string> SupportedCultures = new(
        CultureInfo.GetCultures(CultureTypes.AllCultures).Select(culture => culture.Name),
        StringComparer.OrdinalIgnoreCase);

    public string Html { get; private set; }
    public string Language { get; private set; }
    public string Title { get; private set; }
    public string Description { get; private set; }
    public string Image { get; private set; }
    public string CanonicalUrl { get; private set; }
    public bool HasMermaidDiagrams { get; private set; }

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
            if (requestedLanguage.Count != 1 || (language = BaseLanguage(requestedLanguage[0])) == null)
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
            await LogActivity(path);
            Response.Headers.XContentTypeOptions = "nosniff";
            return Content(content, "text/plain; charset=utf-8");
        }
        CanonicalUrl = "https://robert-brands.com/cms/" +
            string.Join("/", path.Split('/').Select(Uri.EscapeDataString));
        var document = Markdown.Parse(content, pipeline);
        HasMermaidDiagrams = document.Descendants<FencedCodeBlock>()
            .Any(block => string.Equals(block.Info, "mermaid", StringComparison.OrdinalIgnoreCase));
        if (document.FirstOrDefault() is YamlFrontMatterBlock frontMatter)
        {
            var yaml = new YamlStream();
            yaml.Load(new StringReader(frontMatter.Lines.ToString()));
            if (yaml.Documents.Count > 0)
            {
                if (yaml.Documents.Count != 1 || yaml.Documents[0].RootNode is not YamlMappingNode metadata)
                    throw new InvalidDataException("CMS YAML front matter must be a mapping.");

                Title = GetMetadataValue(metadata, "title");
                Description = GetMetadataValue(metadata, "description");
                Image = GetMetadataValue(metadata, "image");
            }
        }
        Html = Markdown.ToHtml(document, pipeline);
        await LogActivity(path);
        return Page();
    }

    private static string GetMetadataValue(YamlMappingNode metadata, string key)
    {
        if (!metadata.Children.TryGetValue(new YamlScalarNode(key), out var value))
            return null;
        if (value is not YamlScalarNode scalar)
            throw new InvalidDataException($"CMS YAML front matter '{key}' must be a scalar value.");
        return string.IsNullOrWhiteSpace(scalar.Value) ? null : scalar.Value;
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
        if (string.IsNullOrEmpty(value) || !SupportedCultures.Contains(value))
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
