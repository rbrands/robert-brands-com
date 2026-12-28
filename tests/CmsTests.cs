using System.Net;
using Azure;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using robert_brands_com.Repositories;
using Xunit;

namespace robert_brands_com.Tests;

public sealed class CmsTests
{
    [Theory]
    [InlineData("```mermaid\ngraph TD\nA --> B\n```", true)]
    [InlineData("> ```MERMAID\n> graph TD\n> A --> B\n> ```", true)]
    [InlineData("```text\nmermaid\n```", false)]
    [InlineData("# No diagrams", false)]
    public async Task MermaidScriptsAreLoadedOnlyForDiagramPages(string markdown, bool hasDiagram)
    {
        var store = new TestMarkdownStore { Files = { ["page.md"] = markdown } };
        using var root = new AppFactory();
        using var factory = root.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
        {
            services.RemoveAll<IMarkdownStore>();
            services.AddSingleton<IMarkdownStore>(store);
        }));
        using var client = factory.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        client.DefaultRequestHeaders.UserAgent.ParseAdd("CmsTests/1.0");

        var response = await client.GetAsync("/cms/page");
        var html = await response.Content.ReadAsStringAsync();
        var rawResponse = await client.GetAsync("/cms/page?raw=true");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(hasDiagram, html.Contains("/lib/mermaid/mermaid.min.js"));
        Assert.Equal(hasDiagram, html.Contains("/js/cms-mermaid.js"));
        Assert.Equal(markdown, await rawResponse.Content.ReadAsStringAsync());
    }

    [Theory]
    [InlineData("/lib/mermaid/mermaid.min.js")]
    [InlineData("/js/cms-mermaid.js")]
    public async Task MermaidScriptsAreServedLocally(string path)
    {
        using var root = new AppFactory();
        using var client = root.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        client.DefaultRequestHeaders.UserAgent.ParseAdd("CmsTests/1.0");

        using var response = await client.GetAsync(path, HttpCompletionOption.ResponseHeadersRead);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("javascript", response.Content.Headers.ContentType?.MediaType);
        Assert.True(response.Content.Headers.ContentLength > 0);
    }

    [Theory]
    [InlineData("/cms/training/page?lang=en", false)]
    [InlineData("/cms/training/page?lang=en&raw=true", true)]
    [InlineData("/cms/training/page/en", false)]
    [InlineData("/cms/training/page.md/en", true)]
    public async Task SuccessfulRequestsLogTheCmsPath(string url, bool authenticated)
    {
        var store = new TestMarkdownStore { Files = { ["training/page.en.md"] = "# English" } };
        var activityLog = new RecordingActivityLog();
        using var root = new AppFactory();
        using var factory = root.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
        {
            services.RemoveAll<IMarkdownStore>();
            services.AddSingleton<IMarkdownStore>(store);
            services.RemoveAll<IActivityLog>();
            services.AddSingleton<IActivityLog>(activityLog);
        }));
        using var client = factory.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        client.DefaultRequestHeaders.UserAgent.ParseAdd("CmsTests/1.0");
        if (authenticated)
            client.DefaultRequestHeaders.Add("X-Test-Role", "User");

        var response = await client.GetAsync(url);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var entry = Assert.Single(activityLog.Entries);
        Assert.Equal("robertbrands", entry.Application);
        Assert.Equal("CMS", entry.Category);
        Assert.Equal(authenticated ? "Test user" : null, entry.User);
        Assert.Equal("IndexModel", entry.MessageTag);
        Assert.Equal("training/page", entry.Message);
        Assert.Equal("CmsTests/1.0", entry.ClientInfo);
    }

    [Theory]
    [InlineData("/cms/missing", HttpStatusCode.NotFound)]
    [InlineData("/cms/page?lang=zz", HttpStatusCode.BadRequest)]
    [InlineData("/cms/page?raw=invalid", HttpStatusCode.BadRequest)]
    [InlineData("/cms/invalid.name", HttpStatusCode.NotFound)]
    [InlineData("/cms/page", HttpStatusCode.InternalServerError)]
    public async Task UnsuccessfulRequestsDoNotLogActivity(string url, HttpStatusCode expected)
    {
        var store = new TestMarkdownStore { Files = { ["page.md"] = "---\ntitle: [broken\n---\n# Content" } };
        var activityLog = new RecordingActivityLog();
        using var root = new AppFactory();
        using var factory = root.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
        {
            services.RemoveAll<IMarkdownStore>();
            services.AddSingleton<IMarkdownStore>(store);
            services.RemoveAll<IActivityLog>();
            services.AddSingleton<IActivityLog>(activityLog);
        }));
        using var client = factory.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        client.DefaultRequestHeaders.UserAgent.ParseAdd("CmsTests/1.0");

        var response = await client.GetAsync(url);

        Assert.Equal(expected, response.StatusCode);
        Assert.Empty(activityLog.Entries);
    }

    [Theory]
    [InlineData("/cms/page")]
    [InlineData("/cms/page?raw=true")]
    public async Task ActivityLoggingFailureReturnsServerError(string url)
    {
        var store = new TestMarkdownStore { Files = { ["page.md"] = "# Content" } };
        var activityLog = new RecordingActivityLog { Failure = new InvalidOperationException("Logging unavailable") };
        using var root = new AppFactory();
        using var factory = root.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
        {
            services.RemoveAll<IMarkdownStore>();
            services.AddSingleton<IMarkdownStore>(store);
            services.RemoveAll<IActivityLog>();
            services.AddSingleton<IActivityLog>(activityLog);
        }));
        using var client = factory.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        client.DefaultRequestHeaders.UserAgent.ParseAdd("CmsTests/1.0");

        var response = await client.GetAsync(url);

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
    }

    [Theory]
    [InlineData("/cms/training/einfuehrung", "training/einfuehrung", "https://robert-brands.com/cms/training/einfuehrung")]
    [InlineData("/CMS/training/einfuehrung?lang=en&tracking=123", "training/einfuehrung", "https://robert-brands.com/cms/training/einfuehrung")]
    [InlineData("/cms/training/einf%C3%BChrung?raw=false", "training/einführung", "https://robert-brands.com/cms/training/einf%C3%BChrung")]
    [InlineData("/cms/Training/Page", "Training/Page", "https://robert-brands.com/cms/Training/Page")]
    public async Task CanonicalLinkUsesProductionHostAndRequestedPathWithoutQuery(string url, string path, string canonical)
    {
        var store = new TestMarkdownStore
        {
            Files = { [$"{path}.en.md"] = "# English", [$"{path}.md"] = "# Default" }
        };
        using var root = new AppFactory();
        using var factory = root.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
        {
            services.RemoveAll<IMarkdownStore>();
            services.AddSingleton<IMarkdownStore>(store);
        }));
        using var client = factory.CreateClient(new() { BaseAddress = new Uri("https://alternate.example") });
        client.DefaultRequestHeaders.UserAgent.ParseAdd("CmsTests/1.0");
        client.DefaultRequestHeaders.TryAddWithoutValidation("Accept-Language", "en");

        var response = await client.GetAsync(url);
        var html = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains($"<link rel=\"canonical\" href=\"{canonical}\"", html);
        Assert.Equal(1, html.Split("rel=\"canonical\"").Length - 1);
    }

    [Fact]
    public async Task NestedPageUsesPreferredBaseLanguageAndRendersMarkdown()
    {
        var store = new TestMarkdownStore
        {
            Files = { ["training/einfuehrung.en.md"] = "# Introduction\n\n> A card\n\n**bold**\n\n<div>Trusted HTML</div>" }
        };
        using var root = new AppFactory();
        using var factory = root.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
        {
            services.RemoveAll<IMarkdownStore>();
            services.AddSingleton<IMarkdownStore>(store);
        }));
        using var client = factory.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        client.DefaultRequestHeaders.UserAgent.ParseAdd("CmsTests/1.0");
        client.DefaultRequestHeaders.TryAddWithoutValidation("Accept-Language", "de;q=0.5, en-US;q=0.9");

        var response = await client.GetAsync("/cms/training/einfuehrung");
        var html = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(new[] { "training/einfuehrung.en.md" }, store.Requests);
        Assert.Contains("Accept-Language", response.Headers.Vary);
        Assert.Contains("en", response.Content.Headers.ContentLanguage);
        Assert.Contains("<html lang=\"en\">", html);
        Assert.Contains("<h1", html);
        Assert.Contains("Introduction", html);
        Assert.Contains("<blockquote>", html);
        Assert.Contains("<strong>bold</strong>", html);
        Assert.Contains("<div>Trusted HTML</div>", html);
        Assert.Contains("cms-content", html);
    }

    [Fact]
    public async Task SoftLineBreaksRenderAsHtmlBreaksWithoutChangingRawMarkdown()
    {
        const string markdown = "First line\nSecond line\n\nAnother paragraph";
        var store = new TestMarkdownStore { Files = { ["page.md"] = markdown } };
        using var root = new AppFactory();
        using var factory = root.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
        {
            services.RemoveAll<IMarkdownStore>();
            services.AddSingleton<IMarkdownStore>(store);
        }));
        using var client = factory.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        client.DefaultRequestHeaders.UserAgent.ParseAdd("CmsTests/1.0");

        var response = await client.GetAsync("/cms/page");
        var html = (await response.Content.ReadAsStringAsync()).Replace("\r\n", "\n");
        var rawResponse = await client.GetAsync("/cms/page?raw=true");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("<p>First line<br />\nSecond line</p>", html);
        Assert.Contains("<p>Another paragraph</p>", html);
        Assert.Equal(HttpStatusCode.OK, rawResponse.StatusCode);
        Assert.Equal(markdown, await rawResponse.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task LocalizedFrontMatterSetsEncodedPageAndSocialMetadata()
    {
        const string markdown = "---\ntitle: 'Cloud & \"Security\"'\ndescription: 'Azure & <Entra>'\nimage: https://example.com/image.jpg\nextra: ignored\n---\n# Content";
        var store = new TestMarkdownStore
        {
            Files = { ["page.en.md"] = markdown, ["page.md"] = "# Default" }
        };
        using var root = new AppFactory();
        using var factory = root.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
        {
            services.RemoveAll<IMarkdownStore>();
            services.AddSingleton<IMarkdownStore>(store);
        }));
        using var client = factory.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        client.DefaultRequestHeaders.UserAgent.ParseAdd("CmsTests/1.0");

        var response = await client.GetAsync("/cms/page?lang=en");
        var html = await response.Content.ReadAsStringAsync();
        var rawResponse = await client.GetAsync("/cms/page?lang=en&raw=true");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("<title>Cloud &amp; &quot;Security&quot; - robert-brands.com</title>", html);
        Assert.Contains("<meta property=\"og:title\" content=\"Cloud &amp; &quot;Security&quot;\"", html);
        Assert.Contains("<meta name=\"twitter:title\" content=\"Cloud &amp; &quot;Security&quot;\"", html);
        Assert.Contains("<meta name=\"description\" content=\"Azure &amp; &lt;Entra&gt;\"", html);
        Assert.Contains("<meta property=\"og:description\" content=\"Azure &amp; &lt;Entra&gt;\"", html);
        Assert.Contains("<meta name=\"twitter:description\" content=\"Azure &amp; &lt;Entra&gt;\"", html);
        Assert.Contains("<meta property=\"og:image\" content=\"https://example.com/image.jpg\"", html);
        Assert.Contains("<meta name=\"twitter:image\" content=\"https://example.com/image.jpg\"", html);
        Assert.Contains("<h1", html);
        Assert.Contains(">Content</h1>", html);
        Assert.DoesNotContain("extra: ignored", html);
        Assert.Equal(markdown, await rawResponse.Content.ReadAsStringAsync());
        Assert.Equal(new[] { "page.en.md", "page.en.md" }, store.Requests);
    }

    [Theory]
    [InlineData("# Content")]
    [InlineData("---\ndescription: Page description\n---\n# Content")]
    [InlineData("---\n# comment\n---\n# Content")]
    [InlineData("---\ntitle: \"\"\nimage: \" \"\n---\n# Content")]
    public async Task MissingFrontMatterFieldsUseExistingDefaults(string markdown)
    {
        var store = new TestMarkdownStore { Files = { ["page.md"] = markdown } };
        using var root = new AppFactory();
        using var factory = root.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
        {
            services.RemoveAll<IMarkdownStore>();
            services.AddSingleton<IMarkdownStore>(store);
        }));
        using var client = factory.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        client.DefaultRequestHeaders.UserAgent.ParseAdd("CmsTests/1.0");

        var response = await client.GetAsync("/cms/page");
        var html = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("<title>CMS - robert-brands.com</title>", html);
        Assert.Contains("<meta property=\"og:title\" content=\"CMS\"", html);
        Assert.Contains("<meta property=\"og:image\" content=\"https://robert-brands.com/images/robert-profil.jpg\"", html);
        Assert.Contains(markdown.Contains("description: Page description")
            ? "<meta name=\"description\" content=\"Page description\""
            : "<meta name=\"description\" content=\"Robert Brands - Solution Architect", html);
    }

    [Fact]
    public async Task FrontMatterSupportsYamlMultilineValues()
    {
        const string markdown = "---\r\ntitle: 'A: title'\r\ndescription: >-\r\n  First sentence.\r\n  Second sentence.\r\n---\r\n# Content";
        var store = new TestMarkdownStore { Files = { ["page.md"] = markdown } };
        using var root = new AppFactory();
        using var factory = root.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
        {
            services.RemoveAll<IMarkdownStore>();
            services.AddSingleton<IMarkdownStore>(store);
        }));
        using var client = factory.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        client.DefaultRequestHeaders.UserAgent.ParseAdd("CmsTests/1.0");

        var response = await client.GetAsync("/cms/page");
        var html = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("<title>A: title - robert-brands.com</title>", html);
        Assert.Contains("<meta name=\"description\" content=\"First sentence. Second sentence.\"", html);
    }

    [Theory]
    [InlineData("title: [broken")]
    [InlineData("- item")]
    [InlineData("title:\n  - item")]
    public async Task InvalidFrontMatterReturnsServerErrorButRawRemainsAvailable(string yaml)
    {
        var markdown = $"---\n{yaml}\n---\n# Content";
        var store = new TestMarkdownStore { Files = { ["page.md"] = markdown } };
        using var root = new AppFactory();
        using var factory = root.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
        {
            services.RemoveAll<IMarkdownStore>();
            services.AddSingleton<IMarkdownStore>(store);
        }));
        using var client = factory.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        client.DefaultRequestHeaders.UserAgent.ParseAdd("CmsTests/1.0");

        var response = await client.GetAsync("/cms/page");
        var rawResponse = await client.GetAsync("/cms/page?raw=true");

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Equal(HttpStatusCode.OK, rawResponse.StatusCode);
        Assert.Equal(markdown, await rawResponse.Content.ReadAsStringAsync());
    }

    [Theory]
    [InlineData("en-US,en;q=0.8", "freelancer.en.md")]
    [InlineData("invalid-unknown", null)]
    [InlineData("zz", null)]
    [InlineData("en-XX", null)]
    [InlineData("*", null)]
    [InlineData("en;q=0", null)]
    public async Task MissingLocalizedContentFallsBackToDefault(string header, string first)
    {
        var store = new TestMarkdownStore { Files = { ["freelancer.md"] = "# Default" } };
        using var root = new AppFactory();
        using var factory = root.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
        {
            services.RemoveAll<IMarkdownStore>();
            services.AddSingleton<IMarkdownStore>(store);
        }));
        using var client = factory.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        client.DefaultRequestHeaders.UserAgent.ParseAdd("CmsTests/1.0");
        client.DefaultRequestHeaders.TryAddWithoutValidation("Accept-Language", header);
        var response = await client.GetAsync("/cms/freelancer");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("Default", await response.Content.ReadAsStringAsync());
        Assert.Equal(first == null ? new[] { "freelancer.md" } : new[] { first, "freelancer.md" }, store.Requests);
        Assert.Empty(response.Content.Headers.ContentLanguage);
    }

    [Theory]
    [InlineData("en")]
    [InlineData("EN-us")]
    public async Task QueryLanguageOverridesBrowserLanguage(string requestedLanguage)
    {
        var store = new TestMarkdownStore
        {
            Files = { ["training/page.en.md"] = "# English", ["training/page.de.md"] = "# Deutsch" }
        };
        using var root = new AppFactory();
        using var factory = root.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
        {
            services.RemoveAll<IMarkdownStore>();
            services.AddSingleton<IMarkdownStore>(store);
        }));
        using var client = factory.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        client.DefaultRequestHeaders.UserAgent.ParseAdd("CmsTests/1.0");
        client.DefaultRequestHeaders.TryAddWithoutValidation("Accept-Language", "de");
        var response = await client.GetAsync($"/cms/training/page?lang={requestedLanguage}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("English", await response.Content.ReadAsStringAsync());
        Assert.Equal(new[] { "training/page.en.md" }, store.Requests);
        Assert.Contains("en", response.Content.Headers.ContentLanguage);
    }

    [Theory]
    [InlineData("/cms/training/page/en?lang=de", false)]
    [InlineData("/cms/training/page/EN-us", false)]
    [InlineData("/cms/training/page.md/en?lang=de&raw=false", true)]
    [InlineData("/cms/training/page.md?lang=en", true)]
    public async Task PathLanguageAndMarkdownSuffixSelectContent(string url, bool raw)
    {
        const string markdown = "# English\n\n**bold**";
        var store = new TestMarkdownStore
        {
            Files = { ["training/page.en.md"] = markdown, ["training/page.de.md"] = "# Deutsch" }
        };
        using var root = new AppFactory();
        using var factory = root.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
        {
            services.RemoveAll<IMarkdownStore>();
            services.AddSingleton<IMarkdownStore>(store);
        }));
        using var client = factory.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        client.DefaultRequestHeaders.UserAgent.ParseAdd("CmsTests/1.0");
        client.DefaultRequestHeaders.TryAddWithoutValidation("Accept-Language", "de");

        var response = await client.GetAsync(url);
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("en", response.Content.Headers.ContentLanguage);
        Assert.Equal(raw ? "text/plain" : "text/html", response.Content.Headers.ContentType?.MediaType);
        if (raw)
        {
            Assert.Equal(markdown, body);
            Assert.Equal("nosniff", response.Headers.GetValues("X-Content-Type-Options").Single());
        }
        else
        {
            Assert.Contains("<strong>bold</strong>", body);
            Assert.Contains("href=\"https://robert-brands.com/cms/training/page\"", body);
        }
    }

    [Fact]
    public async Task ExistingNestedArticleTakesPrecedenceOverLanguageSuffix()
    {
        var store = new TestMarkdownStore
        {
            Files = { ["page/en.md"] = "# Nested", ["page.en.md"] = "# English" }
        };
        using var root = new AppFactory();
        using var factory = root.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
        {
            services.RemoveAll<IMarkdownStore>();
            services.AddSingleton<IMarkdownStore>(store);
        }));
        using var client = factory.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        client.DefaultRequestHeaders.UserAgent.ParseAdd("CmsTests/1.0");

        var response = await client.GetAsync("/cms/page/en");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("Nested", await response.Content.ReadAsStringAsync());
        Assert.Equal(new[] { "page/en.md" }, store.Requests);
    }

    [Theory]
    [InlineData("/cms/page/en")]
    [InlineData("/cms/page.md/en")]
    public async Task MissingPathLanguageFallsBackToDefault(string url)
    {
        var store = new TestMarkdownStore { Files = { ["page.md"] = "# Default", ["page.de.md"] = "# Deutsch" } };
        using var root = new AppFactory();
        using var factory = root.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
        {
            services.RemoveAll<IMarkdownStore>();
            services.AddSingleton<IMarkdownStore>(store);
        }));
        using var client = factory.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        client.DefaultRequestHeaders.UserAgent.ParseAdd("CmsTests/1.0");
        client.DefaultRequestHeaders.TryAddWithoutValidation("Accept-Language", "de");

        var response = await client.GetAsync(url);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("Default", await response.Content.ReadAsStringAsync());
        Assert.Empty(response.Content.Headers.ContentLanguage);
        Assert.Equal(new[] { "page.en.md", "page.md" }, store.Requests.TakeLast(2));
    }

    [Fact]
    public async Task MissingQueryLanguageFallsBackToDefaultInsteadOfBrowserLanguage()
    {
        var store = new TestMarkdownStore
        {
            Files = { ["page.md"] = "# Default", ["page.de.md"] = "# Deutsch" }
        };
        using var root = new AppFactory();
        using var factory = root.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
        {
            services.RemoveAll<IMarkdownStore>();
            services.AddSingleton<IMarkdownStore>(store);
        }));
        using var client = factory.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        client.DefaultRequestHeaders.UserAgent.ParseAdd("CmsTests/1.0");
        client.DefaultRequestHeaders.TryAddWithoutValidation("Accept-Language", "de");
        var response = await client.GetAsync("/cms/page?lang=en");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("Default", await response.Content.ReadAsStringAsync());
        Assert.Equal(new[] { "page.en.md", "page.md" }, store.Requests);
        Assert.Empty(response.Content.Headers.ContentLanguage);
    }

    [Theory]
    [InlineData("?lang=")]
    [InlineData("?lang=invalid-unknown")]
    [InlineData("?lang=zz")]
    [InlineData("?lang=en-XX")]
    [InlineData("?lang=en%2F..%2Fde")]
    [InlineData("?lang=en&lang=de")]
    [InlineData("?lang=zz&raw=true")]
    public async Task InvalidQueryLanguageReturnsBadRequestWithoutReadingStorage(string query)
    {
        var store = new TestMarkdownStore();
        using var root = new AppFactory();
        using var factory = root.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
        {
            services.RemoveAll<IMarkdownStore>();
            services.AddSingleton<IMarkdownStore>(store);
        }));
        using var client = factory.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        client.DefaultRequestHeaders.UserAgent.ParseAdd("CmsTests/1.0");
        client.DefaultRequestHeaders.TryAddWithoutValidation("Accept-Language", "de");
        var response = await client.GetAsync("/cms/page" + query);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(store.Requests);
    }

    [Fact]
    public async Task RawReturnsLocalizedMarkdownAsPlainText()
    {
        const string markdown = "# English\n\n**bold** and ü\n\n<script>alert('test')</script>";
        var store = new TestMarkdownStore
        {
            Files = { ["training/page.en.md"] = markdown, ["training/page.de.md"] = "# Deutsch" }
        };
        using var root = new AppFactory();
        using var factory = root.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
        {
            services.RemoveAll<IMarkdownStore>();
            services.AddSingleton<IMarkdownStore>(store);
        }));
        using var client = factory.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        client.DefaultRequestHeaders.UserAgent.ParseAdd("CmsTests/1.0");
        client.DefaultRequestHeaders.TryAddWithoutValidation("Accept-Language", "de");

        var response = await client.GetAsync("/cms/training/page?lang=en&raw=true");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(markdown, await response.Content.ReadAsStringAsync());
        Assert.Equal("text/plain", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal("utf-8", response.Content.Headers.ContentType?.CharSet);
        Assert.Null(response.Content.Headers.ContentDisposition);
        Assert.Equal("nosniff", response.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Contains("en", response.Content.Headers.ContentLanguage);
        Assert.Contains("Accept-Language", response.Headers.Vary);
        Assert.Equal(new[] { "training/page.en.md" }, store.Requests);
    }

    [Fact]
    public async Task RawFallsBackToDefaultWhenBrowserLanguageIsMissing()
    {
        var store = new TestMarkdownStore { Files = { ["page.md"] = "# Default" } };
        using var root = new AppFactory();
        using var factory = root.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
        {
            services.RemoveAll<IMarkdownStore>();
            services.AddSingleton<IMarkdownStore>(store);
        }));
        using var client = factory.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        client.DefaultRequestHeaders.UserAgent.ParseAdd("CmsTests/1.0");
        client.DefaultRequestHeaders.TryAddWithoutValidation("Accept-Language", "en");

        var response = await client.GetAsync("/cms/page?raw=true");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("# Default", await response.Content.ReadAsStringAsync());
        Assert.Equal(new[] { "page.en.md", "page.md" }, store.Requests);
        Assert.Empty(response.Content.Headers.ContentLanguage);
    }

    [Theory]
    [InlineData("?raw=")]
    [InlineData("?raw=1")]
    [InlineData("?raw=true&raw=false")]
    public async Task InvalidRawParameterReturnsBadRequestWithoutReadingStorage(string query)
    {
        var store = new TestMarkdownStore();
        using var root = new AppFactory();
        using var factory = root.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
        {
            services.RemoveAll<IMarkdownStore>();
            services.AddSingleton<IMarkdownStore>(store);
        }));
        using var client = factory.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        client.DefaultRequestHeaders.UserAgent.ParseAdd("CmsTests/1.0");

        var response = await client.GetAsync("/cms/page" + query);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(store.Requests);
    }

    [Fact]
    public async Task RawFalseKeepsHtmlView()
    {
        var store = new TestMarkdownStore { Files = { ["page.md"] = "# Heading" } };
        using var root = new AppFactory();
        using var factory = root.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
        {
            services.RemoveAll<IMarkdownStore>();
            services.AddSingleton<IMarkdownStore>(store);
        }));
        using var client = factory.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        client.DefaultRequestHeaders.UserAgent.ParseAdd("CmsTests/1.0");

        var response = await client.GetAsync("/cms/page?raw=false");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/html", response.Content.Headers.ContentType?.MediaType);
        Assert.Contains("cms-content", await response.Content.ReadAsStringAsync());
    }

    [Theory]
    [InlineData("/cms/missing", HttpStatusCode.NotFound)]
    [InlineData("/cms/missing?raw=true", HttpStatusCode.NotFound)]
    [InlineData("/cms/invalid.name", HttpStatusCode.NotFound)]
    [InlineData("/cms/training//page", HttpStatusCode.NotFound)]
    public async Task MissingOrInvalidPageReturnsNotFound(string path, HttpStatusCode status)
    {
        var store = new TestMarkdownStore();
        using var root = new AppFactory();
        using var factory = root.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
        {
            services.RemoveAll<IMarkdownStore>();
            services.AddSingleton<IMarkdownStore>(store);
        }));
        using var client = factory.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        client.DefaultRequestHeaders.UserAgent.ParseAdd("CmsTests/1.0");
        var response = await client.GetAsync(path);
        Assert.Equal(status, response.StatusCode);
        if (!path.StartsWith("/cms/missing", StringComparison.Ordinal))
            Assert.Empty(store.Requests);
    }

    [Theory]
    [InlineData("/cms/freelancer")]
    [InlineData("/cms/freelancer?raw=true")]
    public async Task StorageFailureIsNotTreatedAsMissingOrUsedForFallback(string path)
    {
        var store = new TestMarkdownStore { Failure = new InvalidOperationException("Storage unavailable") };
        using var root = new AppFactory();
        using var factory = root.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
        {
            services.RemoveAll<IMarkdownStore>();
            services.AddSingleton<IMarkdownStore>(store);
        }));
        using var client = factory.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        client.DefaultRequestHeaders.UserAgent.ParseAdd("CmsTests/1.0");
        client.DefaultRequestHeaders.TryAddWithoutValidation("Accept-Language", "en");
        var response = await client.GetAsync(path);
        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Equal(new[] { "freelancer.en.md" }, store.Requests);
    }

    [Theory]
    [InlineData(404, "BlobNotFound", true)]
    [InlineData(404, "ContainerNotFound", false)]
    [InlineData(403, "AuthorizationPermissionMismatch", false)]
    [InlineData(500, "InternalError", false)]
    public async Task BlobStoreOnlyTreatsMissingBlobAsFallback(int status, string errorCode, bool missing)
    {
        var exception = new RequestFailedException(status, "test", errorCode, null);
        var store = new BlobMarkdownStore(new FailingContainer(exception));
        if (missing)
            Assert.Null(await store.ReadAsync("page.md", CancellationToken.None));
        else
            Assert.Same(exception, await Assert.ThrowsAsync<RequestFailedException>(
                () => store.ReadAsync("page.md", CancellationToken.None)));
    }

    private sealed class RecordingActivityLog : IActivityLog
    {
        public List<(string Application, string Category, string User, string MessageTag, string Message, string ClientInfo)> Entries { get; } = new();
        public Exception Failure { get; init; }

        public Task LogActivity(string application, string category, string user, string messageTag, string message, string clientInfo)
        {
            if (Failure != null)
                throw Failure;
            Entries.Add((application, category, user, messageTag, message, clientInfo));
            return Task.CompletedTask;
        }
    }

    private sealed class FailingContainer(RequestFailedException error) : BlobContainerClient
    {
        public override BlobClient GetBlobClient(string blobName) => new FailingBlob(error);
    }

    private sealed class FailingBlob(RequestFailedException error) : BlobClient
    {
        public override Task<Response<BlobDownloadResult>> DownloadContentAsync(CancellationToken cancellationToken) =>
            Task.FromException<Response<BlobDownloadResult>>(error);
    }

    private sealed class TestMarkdownStore : IMarkdownStore
    {
        public Dictionary<string, string> Files { get; } = new();
        public List<string> Requests { get; } = new();
        public Exception Failure { get; init; }

        public Task<string> ReadAsync(string blobName, CancellationToken cancellationToken)
        {
            Requests.Add(blobName);
            if (Failure != null)
                throw Failure;
            return Task.FromResult(Files.GetValueOrDefault(blobName));
        }
    }
}
