using System.Text;
using System.Xml;

namespace ExileBuilder.Engine;

/// <summary>A saved build in the builds folder, with the details shown in the build list.</summary>
public sealed record BuildFileInfo(
    string Path,
    string Name,
    string Folder,
    string? ClassName,
    string? Ascendancy,
    int? Level,
    DateTime Modified);

/// <summary>
/// Path of Building's builds folder: finding it, listing the builds in it and
/// saving builds to it. Builds are PoB's own XML format, so PoB and ExileBuilder can
/// open each other's files.
/// </summary>
public static class BuildLibrary
{
    /// <summary>
    /// The folder PoB saves builds to: the "Build save path" from PoB's settings if
    /// one is set, otherwise Documents\Path of Building\Builds.
    /// </summary>
    public static string LocateBuildsFolder() => LocateBuildsFolder(Game.Poe1);

    /// <summary>
    /// The game's Path of Building builds folder: Documents\Path of Building\Builds for PoE1 and
    /// Documents\Path of Building (PoE2)\Builds for PoE2, or the "Build save path" set in that
    /// Path of Building's settings.
    /// </summary>
    public static string LocateBuildsFolder(Game game)
    {
        var documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        if (string.IsNullOrEmpty(documents))
        {
            documents = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        }
        var pobUserFolder = System.IO.Path.Combine(documents, game == Game.Poe2 ? "Path of Building (PoE2)" : "Path of Building");
        var custom = ReadCustomBuildPath(System.IO.Path.Combine(pobUserFolder, "Settings.xml"));
        return custom ?? System.IO.Path.Combine(pobUserFolder, "Builds");
    }

    private static string? ReadCustomBuildPath(string settingsFile)
    {
        try
        {
            if (!File.Exists(settingsFile)) return null;
            using var reader = XmlReader.Create(settingsFile, new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore });
            while (reader.Read())
            {
                if (reader.NodeType == XmlNodeType.Element && reader.Name == "Misc" && reader.GetAttribute("buildPath") is { Length: > 0 } path)
                {
                    return Directory.Exists(path) ? System.IO.Path.GetFullPath(path) : null;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or XmlException or UnauthorizedAccessException)
        {
            // Unreadable settings: fall back to the default folder.
        }
        return null;
    }

    /// <summary>Lists the builds in a folder and its subfolders, newest first.</summary>
    public static IReadOnlyList<BuildFileInfo> ListBuilds(string folder)
    {
        if (!Directory.Exists(folder)) return [];
        var builds = new List<BuildFileInfo>();
        foreach (var file in Directory.EnumerateFiles(folder, "*.xml", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true }))
        {
            var (className, ascendancy, level) = ReadHeader(file);
            var relativeFolder = System.IO.Path.GetRelativePath(folder, System.IO.Path.GetDirectoryName(file)!);
            builds.Add(new BuildFileInfo(
                file,
                System.IO.Path.GetFileNameWithoutExtension(file),
                relativeFolder == "." ? "" : relativeFolder,
                className,
                ascendancy is null or "None" ? null : ascendancy,
                level,
                File.GetLastWriteTime(file)));
        }
        return builds.OrderByDescending(b => b.Modified).ToList();
    }

    /// <summary>Reads class, ascendancy and level from a build file's &lt;Build&gt; element without loading the whole file.</summary>
    private static (string? ClassName, string? Ascendancy, int? Level) ReadHeader(string file)
    {
        try
        {
            using var reader = XmlReader.Create(file, new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore });
            while (reader.Read())
            {
                if (reader.NodeType == XmlNodeType.Element && reader.Name == "Build")
                {
                    return (reader.GetAttribute("className"), reader.GetAttribute("ascendClassName"),
                        int.TryParse(reader.GetAttribute("level"), out var level) ? level : null);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or XmlException or UnauthorizedAccessException)
        {
            // Not a readable build file; list it without details.
        }
        return (null, null, null);
    }

    /// <summary>Turns a build name into a safe file name (PoB uses the file name as the build name).</summary>
    public static string SafeFileName(string name)
    {
        var invalid = System.IO.Path.GetInvalidFileNameChars().Concat(['<', '>', ':', '"', '/', '\\', '|', '?', '*']).ToHashSet();
        var cleaned = new string(name.Trim().Select(c => invalid.Contains(c) ? ' ' : c).ToArray()).Trim().TrimEnd('.');
        return cleaned.Length == 0 ? "Unnamed build" : cleaned;
    }

    /// <summary>
    /// Writes a build's XML. Writes to a temporary file first and then replaces the
    /// target, so a failed save never leaves a half-written build behind.
    /// </summary>
    public static void Save(string path, string xml)
    {
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
        var temp = path + ".exilebuilder-tmp";
        File.WriteAllText(temp, xml, new UTF8Encoding(false));
        File.Move(temp, path, overwrite: true);
    }
}
