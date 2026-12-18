using System.Net;
using ExileBuilder.Engine;
using Xunit;

namespace ExileBuilder.Engine.Tests;

public class PoeAccountClientTests
{
    /// <summary>Answers requests from a table of URL fragments, and records the URLs asked for.</summary>
    private sealed class FakeSite(params (string UrlPart, HttpStatusCode Status, string Body)[] pages) : HttpMessageHandler
    {
        public List<string> Requested { get; } = [];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var url = request.RequestUri!.ToString();
            Requested.Add(url);
            var page = pages.FirstOrDefault(p => url.Contains(p.UrlPart));
            var response = page.UrlPart is null
                ? new HttpResponseMessage(HttpStatusCode.NotFound)
                : new HttpResponseMessage(page.Status) { Content = new StringContent(page.Body) };
            return Task.FromResult(response);
        }
    }

    private const string CharacterList = """
        [{"name":"WardenOfOak","league":"Mirage","classId":2,"ascendancyClass":1,"class":"Warden","level":97},
         {"name":"OldNecro","league":"Standard","class":"Necromancer","level":100}]
        """;

    [Theory]
    [InlineData("Name-1234", "Name#1234")]
    [InlineData(" Name#1234 ", "Name#1234")]
    [InlineData("My Name#0001", "MyName#0001")]
    [InlineData("NoNumber", "NoNumber")]
    public void NormalizeAccountName_FollowsPoB(string typed, string expected) =>
        Assert.Equal(expected, PoeAccountClient.NormalizeAccountName(typed, PoeRealm.Pc));

    [Fact]
    public void NormalizeAccountName_JoinsConsoleNamesWithPlus() =>
        Assert.Equal("Gamer+Tag#12", PoeAccountClient.NormalizeAccountName(" Gamer Tag-12 ", PoeRealm.Xbox));

    [Fact]
    public async Task GetCharacters_ReadsListAndExactAccountName()
    {
        var site = new FakeSite(
            ("get-characters", HttpStatusCode.OK, CharacterList),
            ("view-profile", HttpStatusCode.OK, """<a href="/account/view-profile/RealName-1234/characters">Characters</a>"""));
        var client = new PoeAccountClient(site);

        var (account, characters) = await client.GetCharactersAsync("realname-1234", PoeRealm.Pc);

        Assert.Equal("RealName#1234", account);
        Assert.Equal(2, characters.Count);
        Assert.Equal(("WardenOfOak", "Mirage", "Warden", 97), (characters[0].Name, characters[0].League, characters[0].Class, characters[0].Level));
        Assert.Contains("\"ascendancyClass\":1", characters[0].ListEntry);
        Assert.Contains("accountName=realname%231234&realm=pc", site.Requested[0]);
    }

    [Fact]
    public async Task GetPassiveTreeAndItems_UseTheExactAccountName()
    {
        var site = new FakeSite(("get-passive-skills", HttpStatusCode.OK, "{\"hashes\":[]}"), ("get-items", HttpStatusCode.OK, "{\"items\":[]}"));
        var client = new PoeAccountClient(site);

        Assert.Equal("{\"hashes\":[]}", await client.GetPassiveTreeAsync("RealName#1234", "WardenOfOak", PoeRealm.Pc));
        Assert.Equal("{\"items\":[]}", await client.GetItemsAsync("RealName#1234", "WardenOfOak", PoeRealm.Sony));
        Assert.Contains("get-passive-skills?accountName=RealName%231234&character=WardenOfOak&realm=pc", site.Requested[0]);
        Assert.Contains("realm=sony", site.Requested[1]);
    }

    [Theory]
    [InlineData(HttpStatusCode.Forbidden, "private")]
    [InlineData(HttpStatusCode.Unauthorized, "private")]
    [InlineData(HttpStatusCode.NotFound, "No account")]
    [InlineData(HttpStatusCode.TooManyRequests, "Wait a minute")]
    [InlineData(HttpStatusCode.ServiceUnavailable, "error 503")]
    public async Task GetCharacters_ExplainsFailures(HttpStatusCode status, string expected)
    {
        var client = new PoeAccountClient(new FakeSite(("get-characters", status, "")));
        var ex = await Assert.ThrowsAsync<PoeImportException>(() => client.GetCharactersAsync("Name#1", PoeRealm.Pc));
        Assert.Contains(expected, ex.Message);
    }

    [Fact]
    public async Task GetCharacters_KeepsTypedNameWhenProfilePageFails()
    {
        var client = new PoeAccountClient(new FakeSite(("get-characters", HttpStatusCode.OK, CharacterList)));
        var (account, _) = await client.GetCharactersAsync("Name-7", PoeRealm.Pc);
        Assert.Equal("Name#7", account);
    }

    [Fact]
    public async Task GetCharacters_RejectsEmptyAccounts()
    {
        var client = new PoeAccountClient(new FakeSite(("get-characters", HttpStatusCode.OK, "[]")));
        var ex = await Assert.ThrowsAsync<PoeImportException>(() => client.GetCharactersAsync("Name#1", PoeRealm.Pc));
        Assert.Contains("no characters", ex.Message);
    }
}
