using System.Net;
using System.Text.RegularExpressions;
using robert_brands_com.Models;
using Xunit;

namespace robert_brands_com.Tests;

public sealed class SecurityTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("User")]
    public async Task CalendarDeletionRequiresCoordinatorEvenWithValidToken(string role)
    {
        using var factory = new AppFactory();
        using var client = factory.CreateSiteClient();
        if (role != null)
            client.DefaultRequestHeaders.Add("X-Test-Role", role);
        var item = Calendar();
        factory.Repository<CalendarItem>().Items.Add(item);
        var token = await GetToken(client, "/Termine/Anmelden/test");

        var response = await Post(client, "/Termine/Index?handler=delete&documentid=event", token);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Single(factory.Repository<CalendarItem>().Items);
    }

    [Theory]
    [InlineData("/Fotos/Index?handler=deletelink&documentid=target")]
    [InlineData("/Fotos/Index?handler=deletecontentitem&documentid=target&contentitemid=item")]
    [InlineData("/Fotos/Album?handler=deletelink&documentid=target")]
    [InlineData("/Rad/Index?handler=deletelink&documentid=target")]
    [InlineData("/Rad/Reisen?handler=deletelink&documentid=target")]
    [InlineData("/Rad/Ausfahrten?handler=deletelink&documentid=target")]
    [InlineData("/Rad/Scuderia?handler=deletelink&documentid=target")]
    [InlineData("/Wanderungen/Index?handler=deletelink&documentid=target")]
    [InlineData("/Termine/Index?handler=deletecontentitem&documentid=event&contentitemid=item")]
    public async Task AdministrativeDeletionRejectsOtherRoles(string url)
    {
        using var factory = new AppFactory();
        using var client = factory.CreateSiteClient();
        client.DefaultRequestHeaders.Add("X-Test-Role", "User");
        factory.Repository<CalendarItem>().Items.Add(Calendar());
        var token = await GetToken(client, "/Termine/Anmelden/test");

        var response = await Post(client, url, token);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task BlogDeletionRequiresAuthorRole()
    {
        using var factory = new AppFactory();
        using var client = factory.CreateSiteClient();
        factory.Repository<CalendarItem>().Items.Add(Calendar());
        var article = new Article { Id = "article", ListName = "Blog", Title = "Test" };
        factory.Repository<Article>().Items.Add(article);
        var token = await GetToken(client, "/Termine/Anmelden/test");
        var url = "/Blog/Index?handler=deletearticle&documentid=article";

        Assert.Equal(HttpStatusCode.Forbidden, (await Post(client, url, token)).StatusCode);
        Assert.Contains(article, factory.Repository<Article>().Items);
    }

    [Theory]
    [InlineData("User", "Blog", "Admin", HttpStatusCode.Forbidden)]
    [InlineData("Admin", "Blog", "Admin", HttpStatusCode.Redirect)]
    [InlineData("User", "Other", "Admin", HttpStatusCode.Forbidden)]
    [InlineData("Admin", "Other", "User", HttpStatusCode.Forbidden)]
    [InlineData("User", "Other", "Admin,User", HttpStatusCode.Redirect)]
    [InlineData("Admin", "Other", null, HttpStatusCode.Forbidden)]
    [InlineData("Admin", "Other", "", HttpStatusCode.Forbidden)]
    [InlineData("Admin", null, null, HttpStatusCode.Forbidden)]
    public async Task BlogDeletionRequiresTargetListWriteAccess(string role, string listName, string writeAccess, HttpStatusCode expected)
    {
        using var factory = new AppFactory();
        if (listName != null && writeAccess != null)
            factory.Overrides[$"NewsConfig:{listName}:WriteAccess"] = writeAccess;
        using var client = factory.CreateSiteClient();
        client.DefaultRequestHeaders.Add("X-Test-Role", role);
        factory.Repository<CalendarItem>().Items.Add(Calendar());
        var article = new Article { Id = "article", ListName = listName, Title = "Test" };
        factory.Repository<Article>().Items.Add(article);
        var token = await GetToken(client, "/Termine/Anmelden/test");

        var response = await Post(client, "/Blog/Index?handler=deletearticle&documentid=article", token);

        Assert.Equal(expected, response.StatusCode);
        Assert.Equal(expected != HttpStatusCode.Redirect, factory.Repository<Article>().Items.Contains(article));
    }

    [Theory]
    [InlineData("")]
    [InlineData("missing")]
    public async Task BlogDeletionReturnsNotFoundForMissingArticle(string documentId)
    {
        using var factory = new AppFactory();
        using var client = factory.CreateSiteClient();
        client.DefaultRequestHeaders.Add("X-Test-Role", "Admin");
        factory.Repository<CalendarItem>().Items.Add(Calendar());
        var token = await GetToken(client, "/Termine/Anmelden/test");

        var response = await Post(client, $"/Blog/Index?handler=deletearticle&documentid={documentId}", token);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task CalendarDeletionRequiresPostAndAntiforgeryToken()
    {
        using var factory = new AppFactory();
        using var client = factory.CreateSiteClient();
        client.DefaultRequestHeaders.Add("X-Test-Role", "Admin");
        factory.Repository<CalendarItem>().Items.Add(Calendar());

        await client.GetAsync("/Termine/Index?handler=delete&documentid=event");
        Assert.Single(factory.Repository<CalendarItem>().Items);
        var noToken = await client.PostAsync("/Termine/Index?handler=delete&documentid=event", new FormUrlEncodedContent([]));
        Assert.Equal(HttpStatusCode.BadRequest, noToken.StatusCode);
        Assert.Single(factory.Repository<CalendarItem>().Items);

        var page = await client.GetStringAsync("/Termine/Index");
        var form = Regex.Match(page, "<form\\b[^>]*action=\"([^\"]*handler=delete[^\"]*)\"[^>]*>(.*?)</form>", RegexOptions.Singleline);
        Assert.True(form.Success, "Delete form not found");
        var token = ExtractToken(form.Groups[2].Value);
        var authorized = await Post(client, WebUtility.HtmlDecode(form.Groups[1].Value), token);
        Assert.Equal(HttpStatusCode.Redirect, authorized.StatusCode);
        Assert.Empty(factory.Repository<CalendarItem>().Items);
    }

    [Fact]
    public async Task RegistrationDeletionRequiresPostAndAntiforgeryToken()
    {
        using var factory = new AppFactory();
        using var client = factory.CreateSiteClient();
        client.DefaultRequestHeaders.Add("X-Test-Role", "Admin");
        var item = Calendar();
        item.Members = [new Member { UniqueId = "member", Name = "Person", EMail = "a@example.com", Count = 1 }];
        factory.Repository<CalendarItem>().Items.Add(item);
        var url = "/Termine/AdminRegistration?handler=delete&documentid=event&memberid=member";

        await client.GetAsync(url);
        Assert.Single(item.Members);
        var noToken = await client.PostAsync(url, new FormUrlEncodedContent([]));
        Assert.Equal(HttpStatusCode.BadRequest, noToken.StatusCode);
        var token = await GetToken(client, "/Termine/AdminRegistration?documentid=event");
        var authorized = await Post(client, url, token);
        Assert.Equal(HttpStatusCode.Redirect, authorized.StatusCode);
        Assert.Empty(item.Members);
    }

    [Fact]
    public async Task NonCoordinatorCannotReadOrOverwriteExistingRegistration()
    {
        using var factory = new AppFactory();
        using var client = factory.CreateSiteClient();
        client.DefaultRequestHeaders.Add("X-Test-Role", "User");
        var item = Calendar();
        item.Members = [new Member { UniqueId = "member", Name = "Original", EMail = "a@example.com", Count = 1 }];
        factory.Repository<CalendarItem>().Items.Add(item);

        var change = await client.GetAsync("/Termine/Anmelden?handler=change&documentid=event&registrationid=member");
        Assert.Equal(HttpStatusCode.Forbidden, change.StatusCode);
        var token = await GetToken(client, "/Termine/Anmelden/test");
        var response = await client.PostAsync("/Termine/Anmelden", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = token,
            ["CalendarItemId"] = "event",
            ["NewMember.UniqueId"] = "member",
            ["NewMember.Name"] = "Another",
            ["NewMember.EMail"] = "b@example.com",
            ["NewMember.Count"] = "1"
        }));
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal(2, item.Members.Length);
        Assert.Contains(item.Members, member => member.UniqueId == "member" && member.Name == "Original");
        Assert.Contains(item.Members, member => member.UniqueId != "member" && member.Name == "Another");
    }

    [Fact]
    public async Task RegistrationExportQuotesFieldsAndNeutralizesFormulas()
    {
        using var factory = new AppFactory();
        using var client = factory.CreateSiteClient();
        client.DefaultRequestHeaders.Add("X-Test-Role", "Admin");
        var item = Calendar();
        item.Members = [
            new Member { Name = " =1+1", EMail = "a@example.com", Count = 1, Remark = "value;\"quoted\"\r\nnext" },
            new Member { Name = "\t@SUM(1)", EMail = "+formula", Count = 1, Remark = "-1" }
        ];
        factory.Repository<CalendarItem>().Items.Add(item);

        var response = await client.GetAsync("/Calendar/ExportRegistrationsAsCSV/event");
        var csv = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("\"' =1+1\";\"a@example.com\";1;", csv);
        Assert.Contains("\"value;\"\"quoted\"\"\r\nnext\"", csv);
        Assert.Contains("\"'\t@SUM(1)\";\"'+formula\";1;", csv);
        Assert.Contains("\"'-1\"", csv);
    }

    private static CalendarItem Calendar() => new()
    {
        Id = "event", Title = "Event", UrlTitle = "test", CalendarName = "Test",
        StartDate = DateTime.Today, EndDate = DateTime.Today.AddDays(1),
        PublicListing = true, RegistrationOpen = true
    };

    private static async Task<string> GetToken(HttpClient client, string path)
    {
        var response = await client.GetAsync(path);
        response.EnsureSuccessStatusCode();
        var html = await response.Content.ReadAsStringAsync();
        return ExtractToken(html);
    }

    private static string ExtractToken(string html)
    {
        var match = Regex.Match(html, "name=\"__RequestVerificationToken\" type=\"hidden\" value=\"([^\"]+)\"");
        Assert.True(match.Success, "Antiforgery token not found");
        return WebUtility.HtmlDecode(match.Groups[1].Value);
    }

    private static Task<HttpResponseMessage> Post(HttpClient client, string path, string token) =>
        client.PostAsync(path, new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = token
        }));
}
