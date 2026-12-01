using System.Linq.Expressions;
using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using robert_brands_com.Models;
using robert_brands_com.Repositories;

namespace robert_brands_com.Tests;

public sealed class AppFactory : WebApplicationFactory<Program>
{
    public bool UseMemoryRepositories { get; init; } = true;
    public Dictionary<string, string> Overrides { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.ConfigureAppConfiguration((_, configuration) =>
        {
            configuration.Sources.Clear();
            var settings = new Dictionary<string, string>
            {
                ["AzureAd:Instance"] = "https://login.microsoftonline.com/",
                ["AzureAd:TenantId"] = "11111111-1111-1111-1111-111111111111",
                ["AzureAd:ClientId"] = "22222222-2222-2222-2222-222222222222",
                ["SiteDB:EndPointUrl"] = "https://example.documents.azure.com/",
                ["SiteDB:DatabaseName"] = "existing",
                ["SiteDB:CollectionName"] = "content",
                ["RecaptchaSettings:SiteKey"] = "test-site",
                ["RecaptchaSettings:SecretKey"] = "test-secret",
                ["TinyMCE:ApiKey"] = "test-editor",
                ["NewsConfig:Blog:WriteAccess"] = "Admin",
                ["ActivityLogTTL"] = "172800"
            };
            foreach (var item in Overrides)
                settings[item.Key] = item.Value;
            configuration.AddInMemoryCollection(settings);
        });
        builder.ConfigureServices(services =>
        {
            services.AddAuthentication(options =>
            {
                options.DefaultAuthenticateScheme = "Test";
                options.DefaultChallengeScheme = "Test";
                options.DefaultForbidScheme = "Test";
            }).AddScheme<AuthenticationSchemeOptions, TestAuthenticationHandler>("Test", _ => { });
            if (UseMemoryRepositories)
            {
                services.RemoveAll(typeof(ICosmosDBRepository<>));
                services.AddSingleton(typeof(ICosmosDBRepository<>), typeof(MemoryRepository<>));
                services.RemoveAll<IActivityLog>();
                services.AddSingleton<IActivityLog, MemoryActivityLog>();
            }
        });
    }

    public HttpClient CreateSiteClient()
    {
        var client = CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false
        });
        client.DefaultRequestHeaders.UserAgent.ParseAdd("ModernizationTests/1.0");
        return client;
    }

    public MemoryRepository<T> Repository<T>() where T : DocumentDBEntity =>
        (MemoryRepository<T>)Services.GetRequiredService<ICosmosDBRepository<T>>();
}

public sealed class TestAuthenticationHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!Request.Headers.TryGetValue("X-Test-Role", out var role))
            return Task.FromResult(AuthenticateResult.NoResult());
        var identity = new ClaimsIdentity(new[]
        {
            new Claim(ClaimTypes.Name, "Test user"),
            new Claim(ClaimTypes.Role, role.ToString())
        }, Scheme.Name);
        return Task.FromResult(AuthenticateResult.Success(
            new AuthenticationTicket(new ClaimsPrincipal(identity), Scheme.Name)));
    }
}

public sealed class MemoryRepository<T> : ICosmosDBRepository<T> where T : DocumentDBEntity
{
    public List<T> Items { get; } = new();
    public Func<T, Task> BeforeUpsert { get; set; }
    public Task<T> GetDocument(string id) => Task.FromResult(Items.SingleOrDefault(item => item.Id == id));
    public Task<T> GetDocumentByKey(string key) =>
        Task.FromResult(Items.SingleOrDefault(item => item.LogicalKey == key));
    public Task<IEnumerable<T>> GetDocuments() => Task.FromResult<IEnumerable<T>>(Items.ToArray());
    public Task<IEnumerable<T>> GetDocuments(Expression<Func<T, bool>> predicate, int maxItemCount = -1) =>
        Task.FromResult(Items.Where(predicate.Compile()));
    public async Task<T> UpsertDocument(T document)
    {
        if (BeforeUpsert != null)
            await BeforeUpsert(document);
        if (document.Id == null)
            document.SetUniqueKey();
        Items.RemoveAll(item => item.Id == document.Id);
        Items.Add(document);
        return document;
    }
    public Task<T> CreateDocument(T document) => UpsertDocument(document);
    public Task DeleteDocumentAsync(string id)
    {
        Items.RemoveAll(item => item.Id == id);
        return Task.CompletedTask;
    }
    public Task<PagedResult<T>> GetPagedDocumentsDescending<TKey>(Expression<Func<T, bool>> predicate,
        Expression<Func<T, TKey>> keySelector, int maxItemCount, string pagingToken) =>
        Task.FromResult(new PagedResult<T>
        {
            Result = Items.Where(predicate.Compile()).OrderByDescending(keySelector.Compile()).Take(maxItemCount).ToList()
        });
}

public sealed class MemoryActivityLog : IActivityLog
{
    public int Writes { get; private set; }
    public Task LogActivity(string application, string category, string user, string messageTag, string message, string clientInfo)
    {
        Writes++;
        return Task.CompletedTask;
    }
}
