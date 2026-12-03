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

    [Theory]
    [InlineData("en-US,en;q=0.8", "freelancer.en.md")]
    [InlineData("invalid-unknown", null)]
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
    [InlineData("/cms/missing", HttpStatusCode.NotFound)]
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
        if (path != "/cms/missing")
            Assert.Empty(store.Requests);
    }

    [Fact]
    public async Task StorageFailureIsNotTreatedAsMissingOrUsedForFallback()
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
        var response = await client.GetAsync("/cms/freelancer");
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
