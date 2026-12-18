using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ExileBuilder.Engine;

/// <summary>A Path of Exile realm: PC, Xbox or PlayStation.</summary>
public sealed record PoeRealm(string Id, string Label, string Code)
{
    public static readonly PoeRealm Pc = new("PC", "PC", "pc");
    public static readonly PoeRealm Xbox = new("XBOX", "Xbox", "xbox");
    public static readonly PoeRealm Sony = new("SONY", "PlayStation", "sony");
    public static IReadOnlyList<PoeRealm> All { get; } = [Pc, Xbox, Sony];
}

/// <summary>A character on a public profile. ListEntry is GGG's JSON for it, passed on to PoB's import.</summary>
public sealed record PoeCharacter(string Name, string League, string Class, int Level, string ListEntry);

/// <summary>A problem talking to pathofexile.com, with a message to show the user.</summary>
public sealed class PoeImportException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// Downloads characters from public Path of Exile profiles, the way PoB's Import tab does
/// ("character-window" requests by account name). The downloads are handed to PoB's own import
/// code through the bridge (build.importCharacter). Only profiles whose Characters tab is public
/// can be read this way.
/// </summary>
public sealed class PoeAccountClient
{
    // EXILEBUILDER_POE_HOST points ExileBuilder at a stand-in site, for testing without pathofexile.com.
    private static readonly string Host = Environment.GetEnvironmentVariable("EXILEBUILDER_POE_HOST") is { Length: > 0 } host
        ? host.TrimEnd('/') + "/"
        : "https://www.pathofexile.com/";
    private readonly HttpClient _http;

    public PoeAccountClient(HttpMessageHandler? handler = null)
    {
        _http = handler is null ? new HttpClient() : new HttpClient(handler);
        _http.Timeout = TimeSpan.FromSeconds(30);
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("ExileBuilder/1.0 (Path of Exile build planner using Path of Building's engine)");
    }

    /// <summary>
    /// Tidies an account name as PoB does: spaces removed on PC (trimmed and joined with + on
    /// consoles), and the last - or # before the number becomes # ("Name-1234" -> "Name#1234").
    /// </summary>
    public static string NormalizeAccountName(string name, PoeRealm realm)
    {
        var account = realm.Code == "pc"
            ? Regex.Replace(name, @"\s+", "")
            : Regex.Replace(name.Trim().Trim('?'), @"\s", "+");
        var last = Math.Max(account.LastIndexOf('#'), account.LastIndexOf('-'));
        return last >= 0 ? account[..last] + "#" + account[(last + 1)..] : account;
    }

    private static string AccountForUrl(string account) => account.Replace("#", "%23");

    /// <summary>
    /// The characters on a public profile, and the account name with its exact spelling
    /// (GGG's character list ignores case, but the tree and item requests don't).
    /// </summary>
    public async Task<(string Account, IReadOnlyList<PoeCharacter> Characters)> GetCharactersAsync(string accountName, PoeRealm realm, CancellationToken ct = default)
    {
        var account = NormalizeAccountName(accountName, realm);
        if (account.Length == 0) throw new PoeImportException("Enter your Path of Exile account name, for example Name#1234.");
        var body = await GetAsync($"{Host}character-window/get-characters?accountName={AccountForUrl(account)}&realm={realm.Code}", "the character list", ct);
        var characters = ParseCharacterList(body);
        if (characters.Count == 0) throw new PoeImportException("This account has no characters to import.");

        // PoB's workaround: read the exact account name from the profile page's links.
        try
        {
            var profile = await GetAsync($"{Host}account/view-profile/{AccountForUrl(account)}", "the profile page", ct);
            if (ExactAccountName(profile) is { } exact) account = exact;
        }
        catch (PoeImportException)
        {
            // Keep the name as typed; the character list worked, so it's usually right.
        }
        return (account, characters);
    }

    /// <summary>The character's passive tree and jewels (get-passive-skills), as JSON.</summary>
    public Task<string> GetPassiveTreeAsync(string account, string character, PoeRealm realm, CancellationToken ct = default) =>
        GetAsync($"{Host}character-window/get-passive-skills?accountName={AccountForUrl(account)}&character={Uri.EscapeDataString(character)}&realm={realm.Code}", "the passive tree", ct);

    /// <summary>The character's equipment and socketed gems (get-items), as JSON.</summary>
    public Task<string> GetItemsAsync(string account, string character, PoeRealm realm, CancellationToken ct = default) =>
        GetAsync($"{Host}character-window/get-items?accountName={AccountForUrl(account)}&character={Uri.EscapeDataString(character)}&realm={realm.Code}", "the items", ct);

    public static IReadOnlyList<PoeCharacter> ParseCharacterList(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Array) throw new PoeImportException("Path of Exile sent an unexpected character list. Try again later.");
            var list = new List<PoeCharacter>();
            foreach (var c in doc.RootElement.EnumerateArray())
            {
                string Text(string key) => c.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
                var level = c.TryGetProperty("level", out var l) && l.TryGetInt32(out var n) ? n : 0;
                list.Add(new PoeCharacter(Text("name"), Text("league"), Text("class"), level, c.GetRawText()));
            }
            return list;
        }
        catch (JsonException ex)
        {
            throw new PoeImportException("Path of Exile sent a character list ExileBuilder couldn't read. Try again later.", ex);
        }
    }

    /// <summary>The account name from a profile page's ".../view-profile/Name-1234/characters" link, as Name#1234.</summary>
    public static string? ExactAccountName(string profileHtml)
    {
        var match = Regex.Match(profileHtml, @"/view-profile/([^/""'?]+)/characters");
        if (!match.Success) return null;
        var name = match.Groups[1].Value;
        // Non-ASCII characters stay percent-encoded, as PoB keeps them for the URL.
        var encoded = string.Concat(name.Select(ch => ch > 127 ? Uri.EscapeDataString(ch.ToString()) : ch.ToString()));
        var last = Math.Max(encoded.LastIndexOf('#'), encoded.LastIndexOf('-'));
        return last >= 0 ? encoded[..last] + "#" + encoded[(last + 1)..] : encoded;
    }

    private async Task<string> GetAsync(string url, string what, CancellationToken ct)
    {
        HttpResponseMessage response;
        try
        {
            response = await _http.GetAsync(url, ct);
        }
        catch (TaskCanceledException ex) when (!ct.IsCancellationRequested)
        {
            throw new PoeImportException($"pathofexile.com took too long to send {what}. Check your connection and try again.", ex);
        }
        catch (HttpRequestException ex)
        {
            throw new PoeImportException($"Couldn't reach pathofexile.com ({ex.Message}). Check your internet connection.", ex);
        }
        using (response)
        {
            var body = await response.Content.ReadAsStringAsync(ct);
            switch (response.StatusCode)
            {
                case HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden:
                    throw new PoeImportException("This profile is private, or the account doesn't exist.\n\n"
                        + "To import, set your Characters tab to public: on pathofexile.com go to My Account, then Privacy Settings, "
                        + "and untick \"Hide Characters\".");
                case HttpStatusCode.NotFound:
                    throw new PoeImportException("No account or character with that name. Check the spelling, including the #1234 part of the account name.");
                case HttpStatusCode.TooManyRequests:
                    throw new PoeImportException("pathofexile.com is limiting requests. Wait a minute, then try again.");
            }
            if (!response.IsSuccessStatusCode)
            {
                throw new PoeImportException($"pathofexile.com couldn't send {what} (error {(int)response.StatusCode}). Try again later.");
            }
            if (body.Trim() == "false")
            {
                throw new PoeImportException($"pathofexile.com didn't send {what}. Try again.");
            }
            return body;
        }
    }
}
