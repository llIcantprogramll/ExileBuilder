namespace ExileBuilder.Engine;

/// <summary>Turns what a user pastes or picks (a build code, a pobb.in or pastebin link, or a file) into build XML.</summary>
public static class BuildInput
{
    private static readonly HttpClient Http = CreateHttpClient();

    /// <summary>Reads a build. Throws FormatException, HttpRequestException or IOException with a readable message.</summary>
    public static async Task<(string Xml, string Name)> ReadAsync(string input, CancellationToken ct = default)
    {
        input = input.Trim().Trim('"');
        if (input.Length == 0)
        {
            throw new FormatException("Paste a build code or link first.");
        }
        if (BuildCode.RawLinkFor(input) is { } raw)
        {
            var code = await Http.GetStringAsync(raw, ct);
            return (BuildCode.Decode(code), input);
        }
        if (input.Length < 260 && File.Exists(input))
        {
            var text = await File.ReadAllTextAsync(input, ct);
            var fileName = Path.GetFileNameWithoutExtension(input);
            return text.TrimStart().StartsWith('<') ? (text, fileName) : (BuildCode.Decode(text), fileName);
        }
        return (BuildCode.Decode(input), "Imported build");
    }

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("ExileBuilder/0.1");
        return client;
    }
}
