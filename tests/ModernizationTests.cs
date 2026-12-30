using System.Net;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Azure.Cosmos;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using robert_brands_com.Models;
using robert_brands_com.Pages.Blog;
using robert_brands_com.Repositories;
using Xunit;

namespace robert_brands_com.Tests;

public sealed class ModernizationTests
{
    [Theory]
    [InlineData("/Error", HttpStatusCode.OK)]
    [InlineData("/Blog/Artikel/probe.php", HttpStatusCode.NotFound)]
    [InlineData("/wp-admin/setup.php", HttpStatusCode.NotFound)]
    public async Task ProbeRoutesWithoutUserAgentDoNotReturnServerErrors(
        string path, HttpStatusCode expected)
    {
        using var factory = new AppFactory();
        using var client = factory.CreateClient(new()
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = true
        });

        var response = await client.GetAsync(path);

        Assert.Equal(expected, response.StatusCode);
    }

    [Theory]
    [InlineData("Ubuntu/10", HttpStatusCode.NotFound)]
    [InlineData("webapp-mapper", HttpStatusCode.NotFound)]
    [InlineData("webapp-mapper/1.0", HttpStatusCode.NotFound)]
    [InlineData("other-webapp-mapper/1.0", HttpStatusCode.NotFound)]
    [InlineData("other-client/1.0", HttpStatusCode.OK)]
    public async Task UserAgentFilterReturnsExpectedStatus(string userAgent, HttpStatusCode expected)
    {
        using var factory = new AppFactory();
        using var client = factory.CreateClient(new()
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false
        });
        client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", userAgent);

        var response = await client.GetAsync("/Error");

        Assert.Equal(expected, response.StatusCode);
    }

    [Theory]
    [InlineData("/Blog/Artikel/test/en", "/Blog/Artikel/test")]
    [InlineData("/Termine/test/fr", "/Termine/test")]
    [InlineData("/Termine/Index/test/es", "/Termine/Index/test")]
    [InlineData("/Wanderungen/eifel/test/en", "/Wanderungen/eifel/test")]
    [InlineData("/Wanderungen/Index/eifel/test/en", "/Wanderungen/Index/eifel/test")]
    [InlineData("/Rad/eifel/test/en", "/Rad/eifel/test")]
    [InlineData("/Rad/Index/eifel/test/en", "/Rad/Index/eifel/test")]
    [InlineData("/Rad/Ausfahrten/eifel/test/en", "/Rad/Ausfahrten/eifel/test")]
    [InlineData("/Rad/Reisen/eifel/test/en?language=en&ref=bookmark", "/Rad/Reisen/eifel/test?ref=bookmark")]
    public async Task OldLanguagePathsRedirectWithoutAccessingData(string path, string target)
    {
        using var factory = new AppFactory();
        using var client = factory.CreateSiteClient();
        var response = await client.GetAsync(path);
        Assert.Equal(HttpStatusCode.MovedPermanently, response.StatusCode);
        Assert.Equal(target, response.Headers.Location?.OriginalString);
        Assert.Equal(0, ((MemoryActivityLog)factory.Services.GetRequiredService<IActivityLog>()).Writes);
    }

    [Fact]
    public async Task HealthWorksOverInternalHttpWithoutAuthenticationOrActivityWrites()
    {
        using var factory = new AppFactory();
        using var client = factory.CreateSiteClient();
        var response = await client.GetAsync("http://localhost/health");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Healthy", await response.Content.ReadAsStringAsync());
        Assert.Equal(0, ((MemoryActivityLog)factory.Services.GetRequiredService<IActivityLog>()).Writes);
    }

    [Theory]
    [InlineData("Debug", true, "127.0.0.1", "https", "https")]
    [InlineData("Debug", true, "203.0.113.1", "https", "https")]
    [InlineData("Debug", true, "127.0.0.1", null, "http")]
    [InlineData("Information", false, "127.0.0.1", "https", "https")]
    public async Task SignInProxyDiagnosticsAreOptInAndDoNotLogRequestSecrets(
        string level, bool enabled, string peer, string proto, string processedScheme)
    {
        using var rootFactory = new AppFactory();
        rootFactory.Overrides["Logging:LogLevel:Microsoft.AspNetCore.HttpOverrides"] = level;
        using var logs = new DiagnosticLogProvider();
        using var factory = rootFactory.WithWebHostBuilder(builder =>
            builder.ConfigureLogging(logging => logging.AddProvider(logs)));
        using var client = factory.CreateClient(new() { AllowAutoRedirect = false });
        Assert.Equal(ForwardedHeaders.XForwardedHost | ForwardedHeaders.XForwardedProto,
            factory.Services.GetRequiredService<IOptions<ForwardedHeadersOptions>>().Value.ForwardedHeaders);
        await factory.Server.SendAsync(context =>
        {
            context.Connection.RemoteIpAddress = IPAddress.Parse(peer);
            context.Request.Method = "GET";
            context.Request.Scheme = "http";
            context.Request.Host = new HostString("localhost");
            context.Request.Path = "/MicrosoftIdentity/Account/SignIn/Test";
            context.Request.QueryString = new QueryString("?state=private-state");
            if (proto != null)
                context.Request.Headers["X-Forwarded-Proto"] = proto;
            context.Request.Headers.Authorization = "Bearer private-token";
        });

        if (enabled)
        {
            var message = Assert.Single(logs.Messages);
            Assert.Contains($"peer={peer}", message);
            Assert.Contains("original scheme=http", message);
            Assert.Contains($"X-Forwarded-Proto={proto ?? "missing"}", message);
            Assert.Contains($"processed scheme={processedScheme}", message);
            Assert.DoesNotContain("private-token", message);
            Assert.DoesNotContain("private-state", message);
        }
        else
        {
            Assert.Empty(logs.Messages);
        }
    }

    [Fact]
    public async Task SignInRedirectUsesForwardedHttpsAndHost()
    {
        using var rootFactory = new AppFactory();
        using var factory = rootFactory.WithWebHostBuilder(builder =>
            builder.ConfigureServices(services =>
                services.PostConfigure<OpenIdConnectOptions>(OpenIdConnectDefaults.AuthenticationScheme, options =>
                    options.ConfigurationManager = new StaticConfigurationManager<OpenIdConnectConfiguration>(
                        new OpenIdConnectConfiguration { AuthorizationEndpoint = "https://identity.example/authorize" }))));
        using var client = factory.CreateClient(new() { AllowAutoRedirect = false });
        var response = await factory.Server.SendAsync(context =>
        {
            context.Connection.RemoteIpAddress = IPAddress.Parse("203.0.113.1");
            context.Request.Method = "GET";
            context.Request.Scheme = "http";
            context.Request.Host = new HostString("internal.example");
            context.Request.Path = "/MicrosoftIdentity/Account/SignIn/OpenIdConnect";
            context.Request.Headers["X-Forwarded-Proto"] = "https";
            context.Request.Headers["X-Forwarded-Host"] = "public.example";
            context.Request.Headers["X-Forwarded-For"] = "198.51.100.1";
        });

        Assert.Equal(StatusCodes.Status302Found, response.Response.StatusCode);
        var redirect = new Uri(response.Response.Headers.Location.ToString());
        var query = QueryHelpers.ParseQuery(redirect.Query);
        Assert.Equal("https://public.example/signin-oidc", query["redirect_uri"].ToString());
        Assert.Equal(IPAddress.Parse("203.0.113.1"), response.Connection.RemoteIpAddress);
    }

    [Fact]
    public async Task OriginalArticleIgnoresOldLanguageQueryAndDoesNotRenderTranslationControls()
    {
        using var factory = new AppFactory();
        using var client = factory.CreateSiteClient();
        factory.Repository<Article>().Items.Add(new Article
        {
            Id = "Article-test", ListName = "Blog", UrlTitle = "test", Title = "Original article",
            Summary = "Original summary", TranslationIsEnabled = true
        });
        var response = await client.GetAsync("/Blog/Artikel/test?language=en");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var html = await response.Content.ReadAsStringAsync();
        Assert.Contains("Original article", html);
        Assert.DoesNotContain("language=", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("English", html);
    }

    [Theory]
    [InlineData("/Termine/SendMail/CalendarItem-test")]
    [InlineData("/Blog/Artikel/test/not-a-language")]
    public async Task RemovedMailPageAndUnrelatedSuffixesAreNotLanguageRedirects(string path)
    {
        using var factory = new AppFactory();
        using var client = factory.CreateSiteClient();
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(path)).StatusCode);
    }

    [Theory]
    [InlineData("/Rad/Reisen/eifel/test")]
    [InlineData("/Rad/Ausfahrten/eifel/test")]
    public async Task OrdinaryTourPathsAreNotCapturedByLegacyRadRedirect(string path)
    {
        using var factory = new AppFactory();
        using var client = factory.CreateSiteClient();
        factory.Repository<TrackItem>().Items.Add(new TrackItem
        {
            Id = "TrackItem-test", ListName = path.Contains("Reisen") ? "Reise" : "Ausfahrten",
            Category = "eifel", UrlTitle = "test", Title = "Original tour"
        });
        var response = await client.GetAsync(path);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("Original tour", await response.Content.ReadAsStringAsync());
    }

    [Theory]
    [InlineData("/short", "Default", "short")]
    [InlineData("/cycling/short", "cycling", "short")]
    public async Task ShortcutsPreserveTheirTargets(string path, string category, string nickname)
    {
        using var factory = new AppFactory();
        using var client = factory.CreateSiteClient();
        factory.Repository<Shortcut>().Items.Add(new Shortcut
        {
            Id = "Shortcut-test", Category = category, Nickname = nickname, Url = "https://example.org/tour"
        });
        var response = await client.GetAsync(path);
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("https://example.org/tour", response.Headers.Location?.AbsoluteUri);
    }

    [Theory]
    [InlineData(null, HttpStatusCode.Unauthorized)]
    [InlineData("User", HttpStatusCode.Forbidden)]
    [InlineData("Admin", HttpStatusCode.OK)]
    public async Task CalendarEditorKeepsExistingRoleRestrictions(string role, HttpStatusCode expected)
    {
        using var factory = new AppFactory();
        using var client = factory.CreateSiteClient();
        if (role != null)
            client.DefaultRequestHeaders.Add("X-Test-Role", role);
        Assert.Equal(expected, (await client.GetAsync("/Termine/NewEvent")).StatusCode);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task IdentityAndExplicitLegacyKeyBothStartWithoutDatabaseProvisioning(bool useLegacyKey)
    {
        using var factory = new AppFactory { UseMemoryRepositories = false };
        if (useLegacyKey)
            factory.Overrides["SiteDB:AuthorizationKey"] = Convert.ToBase64String(new byte[64]);
        using var client = factory.CreateSiteClient();
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health")).StatusCode);
        Assert.IsType<CosmosClient>(factory.Services.GetRequiredService<CosmosClient>());
        Assert.IsType<ActivityLogDBRepository>(factory.Services.GetRequiredService<IActivityLog>());
    }

    [Fact]
    public async Task DifferentRepositoriesAndActivityLoggingUseTheInjectedCosmosClient()
    {
        var probe = new ProbeCosmosClient();
        using var rootFactory = new AppFactory { UseMemoryRepositories = false };
        using var factory = rootFactory.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
        {
            services.RemoveAll<CosmosClient>();
            services.AddSingleton<CosmosClient>(probe);
        }));
        await Assert.ThrowsAsync<ProbeException>(() =>
            factory.Services.GetRequiredService<ICosmosDBRepository<Article>>().GetDocument("Article-test"));
        await Assert.ThrowsAsync<ProbeException>(() =>
            factory.Services.GetRequiredService<ICosmosDBRepository<CalendarItem>>().GetDocument("CalendarItem-test"));
        await Assert.ThrowsAsync<ProbeException>(() =>
            factory.Services.GetRequiredService<IActivityLog>().LogActivity("test", "test", null, "test", "test", null));
        Assert.Equal(new[] { "existing", "existing", "existing" }, probe.DatabaseRequests);
    }

    [Theory]
    [InlineData("/css/site.css")]
    [InlineData("/images/robert-profil.jpg")]
    [InlineData("/lib/bootstrap/dist/css/bootstrap.min.css")]
    public async Task PublishedAssetPathsAreCaseCorrect(string path)
    {
        using var factory = new AppFactory();
        using var client = factory.CreateSiteClient();
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(path)).StatusCode);
    }

    [Fact]
    public async Task CalendarExportPreservesStoredLocalClockTime()
    {
        using var factory = new AppFactory();
        using var client = factory.CreateSiteClient();
        factory.Repository<CalendarItem>().Items.Add(new CalendarItem
        {
            Id = "CalendarItem-test", Title = "Original event", Host = "mailto:test@example.org",
            StartDate = new DateTime(2026, 12, 2, 9, 0, 0, DateTimeKind.Unspecified),
            EndDate = new DateTime(2026, 12, 2, 11, 0, 0, DateTimeKind.Unspecified)
        });
        var response = await client.GetAsync("/Calendar/ExportICal?calendarItemId=CalendarItem-test");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/calendar", response.Content.Headers.ContentType?.MediaType);
        Assert.Contains("DTSTART:20261202T090000", await response.Content.ReadAsStringAsync());
    }

    [Theory]
    [InlineData("SiteDB:EndPointUrl", "")]
    [InlineData("SiteDB:CreateIfNotExists", "true")]
    [InlineData("RecaptchaSettings:SecretKey", "")]
    public void InvalidConfigurationFailsAtStartup(string key, string value)
    {
        using var factory = new AppFactory();
        factory.Overrides[key] = value;
        var exception = Assert.ThrowsAny<Exception>(() => factory.CreateSiteClient());
        Assert.Contains(key.Split(':')[0], exception.ToString());
        Assert.Contains(nameof(OptionsValidationException), exception.ToString());
    }

    [Fact]
    public async Task ArticleSaveWaitsForTagWriteAndPreservesLegacyFlag()
    {
        var articles = new MemoryRepository<Article>();
        articles.Items.Add(new Article { Id = "Article-test", TranslationIsEnabled = true });
        var tags = new MemoryRepository<ArticleTag>();
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        tags.BeforeUpsert = _ => completion.Task;
        var page = CreateEditor(articles, tags);

        var save = page.OnPost();
        Assert.False(save.IsCompleted);
        completion.SetResult();
        Assert.IsType<RedirectToPageResult>(await save);
        Assert.True(articles.Items.Single().TranslationIsEnabled);
        Assert.Equal("test-tag", tags.Items.Single().Tag);
    }

    [Fact]
    public async Task TagWriteFailureDoesNotFailSavedArticle()
    {
        var articles = new MemoryRepository<Article>();
        var tags = new MemoryRepository<ArticleTag>
        {
            BeforeUpsert = _ => Task.FromException(new InvalidOperationException("Tag write failed"))
        };
        var page = CreateEditor(articles, tags);

        Assert.IsType<RedirectToPageResult>(await page.OnPost());
        Assert.Single(articles.Items);
        Assert.NotNull(articles.Items.Single().Id);
    }

    [Fact]
    public async Task EventEditKeepsInactiveLegacyTranslationFlag()
    {
        var calendar = new MemoryRepository<CalendarItem>();
        calendar.Items.Add(new CalendarItem { Id = "CalendarItem-test", EnableTranslations = true });
        var page = new robert_brands_com.Pages.Termine.NewEventModel(
            calendar, new MemoryRepository<ListCategory>(), new MemoryActivityLog())
        {
            NewEvent = new CalendarItem { Id = "CalendarItem-test", Host = "Test host" }
        };
        Assert.IsType<RedirectToPageResult>(await page.OnPostAsync());
        Assert.True(calendar.Items.Single().EnableTranslations);
    }

    [Fact]
    public void LegacyDocumentsKeepJsonFieldNamesAndInactiveFlagsOnRoundTrip()
    {
        var article = JsonConvert.DeserializeObject<Article>(
            """{"id":"Article-test","partitionKey":"Article","listName":"Blog","translationIsEnabled":true,"title":"Original"}""");
        var calendar = JsonConvert.DeserializeObject<CalendarItem>(
            """{"id":"CalendarItem-test","partitionKey":"CalendarItem","enableTranslations":true,"title":"Original"}""");
        foreach (var (entity, flag, partition) in new (DocumentDBEntity, string, string)[]
        {
            (article, "translationIsEnabled", "Article"), (calendar, "enableTranslations", "CalendarItem")
        })
        {
            var json = JObject.Parse(JsonConvert.SerializeObject(entity));
            Assert.Equal(entity.Id, json.Value<string>("id"));
            Assert.Equal(partition, json.Value<string>("partitionKey"));
            Assert.True(json.Value<bool>(flag));
        }
    }

    private static NewArticleModel CreateEditor(MemoryRepository<Article> articles, MemoryRepository<ArticleTag> tags)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string>
        {
            ["NewsConfig:Blog:WriteAccess"] = "Admin"
        }).Build();
        return new NewArticleModel(articles, tags, new MemoryActivityLog(), configuration, NullLogger<NewArticleModel>.Instance)
        {
            NewArticle = new Article { Id = "Article-test", ListName = "Blog", Summary = "Original", Tags = "test-tag" },
            CallingPage = "/Blog/Index",
            PageContext = new PageContext
            {
                HttpContext = new DefaultHttpContext
                {
                    User = new ClaimsPrincipal(new ClaimsIdentity(new[]
                    {
                        new Claim(ClaimTypes.Name, "Test user"), new Claim(ClaimTypes.Role, "Admin")
                    }, "Test"))
                }
            }
        };
    }

    private sealed class ProbeException : Exception { }

    private sealed class DiagnosticLogProvider : ILoggerProvider
    {
        public List<string> Messages { get; } = new();
        public ILogger CreateLogger(string categoryName) => new DiagnosticLogger(this, categoryName);
        public void Dispose() { }

        private sealed class DiagnosticLogger(DiagnosticLogProvider provider, string category) : ILogger
        {
            public IDisposable BeginScope<TState>(TState state) => null;
            public bool IsEnabled(LogLevel logLevel) => true;
            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception exception,
                Func<TState, Exception, string> formatter)
            {
                if (category == "Microsoft.AspNetCore.HttpOverrides.Diagnostics")
                    provider.Messages.Add(formatter(state, exception));
            }
        }
    }

    private sealed class ProbeCosmosClient : CosmosClient
    {
        public List<string> DatabaseRequests { get; } = new();
        public override Database GetDatabase(string id)
        {
            DatabaseRequests.Add(id);
            throw new ProbeException();
        }
    }
}
