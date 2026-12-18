using Velopack;
using Velopack.Sources;

namespace ExileBuilder.App;

/// <summary>
/// ExileBuilder's updates, through Velopack (the installer). Updates come from where ExileBuilder's
/// releases are published: a GitHub repository's releases, or a web folder with Velopack's
/// release files. Only an installed ExileBuilder (from Setup.exe) can update itself.
/// </summary>
public sealed class Updater
{
    /// <summary>Where releases are published: the GitHub repository's releases.</summary>
    public const string DefaultFeed = "https://github.com/llIcantprogramll/ExileBuilder";

    private readonly UpdateManager? _manager;

    public Updater(string? feed)
    {
        Feed = string.IsNullOrWhiteSpace(feed) ? DefaultFeed : feed.Trim();
        if (Feed.Length == 0) return;
        IUpdateSource source = Feed.Contains("github.com", StringComparison.OrdinalIgnoreCase)
            ? new GithubSource(Feed, null, false)
            : new SimpleWebSource(Feed);
        try { _manager = new UpdateManager(source); }
        catch (Exception) { _manager = null; }
    }

    public string Feed { get; }

    /// <summary>True when ExileBuilder was installed with Setup.exe (a copied folder can't update itself).</summary>
    public bool IsInstalled => _manager?.IsInstalled ?? false;

    public bool HasFeed => _manager is not null;

    /// <summary>This ExileBuilder's version.</summary>
    public static string CurrentVersion =>
        typeof(Updater).Assembly.GetName().Version is { } v ? $"{v.Major}.{v.Minor}.{v.Build}" : "1.0.0";

    /// <summary>A newer release, or null. Throws on network problems.</summary>
    public async Task<UpdateInfo?> CheckAsync()
    {
        if (_manager is null || !_manager.IsInstalled) return null;
        return await _manager.CheckForUpdatesAsync();
    }

    public async Task DownloadAsync(UpdateInfo update, Action<int>? progress = null)
    {
        if (_manager is null) return;
        await _manager.DownloadUpdatesAsync(update, progress);
    }

    /// <summary>Closes ExileBuilder, installs the downloaded update and starts the new version.</summary>
    public void ApplyAndRestart(UpdateInfo update) => _manager?.ApplyUpdatesAndRestart(update);
}
