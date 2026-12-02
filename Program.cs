using System;
using System.Security.Claims;
using Azure.Identity;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Mvc.Authorization;
using Microsoft.Azure.Cosmos;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Identity.Web;
using Microsoft.Identity.Web.UI;
using NetEscapades.AspNetCore.SecurityHeaders;
using reCAPTCHA.AspNetCore;
using robert_brands_com.Extensions;
using robert_brands_com.Filter;
using robert_brands_com.Repositories;

var builder = WebApplication.CreateBuilder(args);

var insightsConnectionString = builder.Configuration["APPLICATIONINSIGHTS_CONNECTION_STRING"]
    ?? builder.Configuration["ApplicationInsights:ConnectionString"];
if (!string.IsNullOrWhiteSpace(insightsConnectionString))
{
    builder.Services.AddApplicationInsightsTelemetry(options => options.ConnectionString = insightsConnectionString);
}
builder.Services.AddHealthChecks();
builder.Services.AddAuthentication(OpenIdConnectDefaults.AuthenticationScheme)
    .AddMicrosoftIdentityWebApp(builder.Configuration.GetSection("AzureAd"));
builder.Services.AddOptions<MicrosoftIdentityOptions>(OpenIdConnectDefaults.AuthenticationScheme)
    .Validate(options => Guid.TryParse(options.TenantId, out _), "AzureAd:TenantId must be a tenant ID.")
    .Validate(options => Guid.TryParse(options.ClientId, out _), "AzureAd:ClientId must be an application ID.")
    .ValidateOnStart();

builder.Services.AddRazorPages().AddMvcOptions(options =>
{
    options.Filters.Add(new AuthorizeFilter(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build()));
    options.Filters.Add(new RejectFilter());
});
builder.Services.AddControllersWithViews().AddMicrosoftIdentityUI();
builder.Services.AddAuthorization(options =>
{
    options.AddPolicy(KnownRoles.PolicyIsBlogAuthor, policy => policy.RequireRole(KnownRoles.BlogAuthorRoles));
    options.AddPolicy(KnownRoles.PolicyIsCalendarCoordinator, policy => policy.RequireRole(KnownRoles.CalendarCoordinatorRoles));
});

builder.Services.AddOptions<RecaptchaSettings>()
    .BindConfiguration("RecaptchaSettings")
    .Validate(options => !string.IsNullOrWhiteSpace(options.SiteKey) && !string.IsNullOrWhiteSpace(options.SecretKey),
        "RecaptchaSettings:SiteKey and SecretKey are required.")
    .ValidateOnStart();
builder.Services.AddTransient<IRecaptchaService, RecaptchaService>();
builder.Services.AddOptions<TinyMCEConfig>()
    .BindConfiguration("TinyMCE")
    .Validate(options => !string.IsNullOrWhiteSpace(options.ApiKey), "TinyMCE:ApiKey is required.")
    .ValidateOnStart();
builder.Services.AddOptions<DbConfig>()
    .BindConfiguration("SiteDB")
    .Validate(options => Uri.TryCreate(options.EndPointUrl, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps,
        "SiteDB:EndPointUrl must be an absolute HTTPS URL.")
    .Validate(options => !string.IsNullOrWhiteSpace(options.DatabaseName) && !string.IsNullOrWhiteSpace(options.CollectionName),
        "SiteDB:DatabaseName and CollectionName are required.")
    .Validate(options => !options.CreateIfNotExists, "SiteDB:CreateIfNotExists is no longer supported. Use an existing database and container.")
    .ValidateOnStart();
builder.Services.AddSingleton(provider =>
{
    var config = provider.GetRequiredService<IOptions<DbConfig>>().Value;
    return string.IsNullOrWhiteSpace(config.AuthorizationKey)
        ? new CosmosClient(config.EndPointUrl, new DefaultAzureCredential())
        : new CosmosClient(config.EndPointUrl, config.AuthorizationKey);
});
builder.Services.AddSingleton(typeof(ICosmosDBRepository<>), typeof(CosmosDBRepository<>));
builder.Services.AddSingleton<IActivityLog, ActivityLogDBRepository>();

if (!string.IsNullOrEmpty(builder.Configuration["WEBSITE_INSTANCE_ID"]))
{
    builder.Services.Configure<ForwardedHeadersOptions>(options =>
    {
        options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
        // App Service terminates TLS on private proxies, including IPv4-mapped IPv6 addresses.
        foreach (var network in new[] { "10.0.0.0/8", "172.16.0.0/12", "192.168.0.0/16",
            "::ffff:10.0.0.0/104", "::ffff:172.16.0.0/108", "::ffff:192.168.0.0/112" })
        {
            options.KnownIPNetworks.Add(System.Net.IPNetwork.Parse(network));
        }
    });
}

var app = builder.Build();
if (string.IsNullOrWhiteSpace(insightsConnectionString))
{
    app.Logger.LogWarning("Application Insights is disabled: no connection string is configured.");
}
var proxyDiagnostics = app.Services.GetRequiredService<ILoggerFactory>()
    .CreateLogger("Microsoft.AspNetCore.HttpOverrides.Diagnostics");
if (proxyDiagnostics.IsEnabled(LogLevel.Debug))
{
    app.Use(async (context, next) =>
    {
        if (!context.Request.Path.StartsWithSegments("/MicrosoftIdentity/Account/SignIn"))
        {
            await next(context);
            return;
        }

        var peer = context.Connection.RemoteIpAddress;
        var originalScheme = context.Request.Scheme;
        var proto = context.Request.Headers["X-Forwarded-Proto"].ToString();
        var forwardedProto = string.IsNullOrEmpty(proto) ? "missing" :
            string.Equals(proto, "https", StringComparison.OrdinalIgnoreCase) ? "https" :
            string.Equals(proto, "http", StringComparison.OrdinalIgnoreCase) ? "http" : "other";
        try
        {
            await next(context);
        }
        finally
        {
            proxyDiagnostics.LogDebug(
                "Sign-in proxy diagnostics: peer={Peer}, original scheme={OriginalScheme}, X-Forwarded-Proto={ForwardedProto}, processed scheme={ProcessedScheme}",
                peer, originalScheme, forwardedProto, context.Request.Scheme);
        }
    });
}
app.UseForwardedHeaders();
if (app.Environment.IsDevelopment())
{
    app.UseDeveloperExceptionPage();
}
else
{
    app.UseExceptionHandler("/Error");
    app.UseHsts();
}

// App Service health probes use internal HTTP and do not follow HTTPS redirects.
app.UseWhen(context => !context.Request.Path.Equals("/health", StringComparison.OrdinalIgnoreCase),
    branch => branch.UseHttpsRedirection());
app.UseStaticFiles();
app.UseStatusCodePages();
app.UseRouting();
app.UseAuthentication();
app.UseAuthorization();
app.UseSecurityHeaders(new HeaderPolicyCollection().AddDefaultSecurityHeaders().RemoveCustomHeader("X-Frame-Options"));

app.MapHealthChecks("/health").AllowAnonymous();
app.MapLegacyLanguageRedirects();
app.MapRazorPages();
app.MapControllers();
app.MapControllerRoute("default", "{controller}/{action=Index}/{id?}");
app.MapControllerRoute("categoryLink", "{category}/{nickname}", new { Controller = "Shortcuts", Action = "Link" });
app.MapControllerRoute("link", "{nickname}", new { Controller = "Shortcuts", Action = "Link", Category = "Default" });
app.Run();

public partial class Program { }
