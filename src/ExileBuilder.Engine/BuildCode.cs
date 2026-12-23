using System.IO.Compression;
using System.Text;

namespace ExileBuilder.Engine;

/// <summary>
/// PoB build codes: the build's XML, zlib-compressed, then base64 with the
/// URL-safe alphabet ('-' and '_' instead of '+' and '/').
/// </summary>
public static class BuildCode
{
    public static string Decode(string code)
    {
        var base64 = code.Trim().Replace('-', '+').Replace('_', '/');
        base64 = base64.PadRight(base64.Length + (4 - base64.Length % 4) % 4, '=');

        byte[] compressed;
        try
        {
            compressed = Convert.FromBase64String(base64);
        }
        catch (FormatException)
        {
            throw new FormatException("That doesn't look like a Path of Building build code.");
        }

        using var input = new MemoryStream(compressed);
        using var zlib = new ZLibStream(input, CompressionMode.Decompress);
        using var reader = new StreamReader(zlib, Encoding.UTF8);
        return reader.ReadToEnd();
    }

    public static string Encode(string xml)
    {
        using var output = new MemoryStream();
        using (var zlib = new ZLibStream(output, CompressionLevel.Optimal))
        {
            var bytes = Encoding.UTF8.GetBytes(xml);
            zlib.Write(bytes);
        }
        return Convert.ToBase64String(output.ToArray()).Replace('+', '-').Replace('/', '_');
    }

    /// <summary>
    /// Turns a pobb.in, pastebin, pob.codes, poe.ninja / poe2.ninja, Maxroll (PoE2) or poe2db link
    /// into the URL of its raw build code,
    /// or returns null if <paramref name="text"/> isn't a supported link.
    /// </summary>
    public static Uri? RawLinkFor(string text)
    {
        if (!Uri.TryCreate(text.Trim(), UriKind.Absolute, out var uri) || (uri.Scheme != "https" && uri.Scheme != "http"))
        {
            return null;
        }
        var path = uri.AbsolutePath.Trim('/');
        var segments = path.Split('/');
        var id = segments[^1];
        if (id.Length == 0) return null;
        // The sites Path of Building (PoE1 and PoE2) imports from (Modules/BuildSiteTools.lua).
        return uri.Host.ToLowerInvariant() switch
        {
            "pobb.in" or "www.pobb.in" => new Uri($"https://pobb.in/{id}/raw"),
            "pastebin.com" or "www.pastebin.com" => new Uri($"https://pastebin.com/raw/{id}"),
            "pob.codes" or "www.pob.codes" when path.StartsWith("b/") => new Uri($"https://api.pob.codes/{id}/raw"),
            "poe2.ninja" or "www.poe2.ninja" when path.StartsWith("pob/") => new Uri($"https://poe.ninja/poe2/pob/raw/{id}"),
            "poe.ninja" or "www.poe.ninja" when path.StartsWith("poe2/pob/") => new Uri($"https://poe.ninja/poe2/pob/raw/{id}"),
            "poe.ninja" or "www.poe.ninja" when path.StartsWith("pob/") => new Uri($"https://poe.ninja/pob/raw/{id}"),
            "maxroll.gg" or "www.maxroll.gg" when path.StartsWith("poe2/pob/") => new Uri($"https://maxroll.gg/poe2/api/pob/{id}"),
            "poe2db.tw" or "www.poe2db.tw" when path.StartsWith("pob/") => new Uri($"https://poe2db.tw/pob/{id}/raw"),
            _ => null,
        };
    }
}
