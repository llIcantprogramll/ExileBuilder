using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using ExileBuilder.Engine;

namespace ExileBuilder.App;

/// <summary>
/// "Import a character": realm, account name, then the account's characters (filtered by league)
/// with an Import button each. Characters come from public profiles on pathofexile.com, as in
/// PoB's Import tab; the window that owns this does the import itself.
/// </summary>
public sealed class ImportOverlay : Grid
{
    private readonly PoeAccountClient _client = new();
    private readonly ExileBuilderSettings _settings = ExileBuilderSettings.Load();
    private readonly ComboBox _realm = new() { Width = 130 };
    private readonly TextBox _account = new() { PlaceholderText = "Account name, for example Name#1234", MinWidth = 0 };
    private readonly Button _find = new() { Content = "Find characters", Classes = { "accent" } };
    private readonly TextBlock _status = new() { FontSize = 12.5, TextWrapping = TextWrapping.Wrap, Foreground = Palette.Brush(Palette.TextQuiet) };
    private readonly ComboBox _league = new() { Width = 220, IsVisible = false };
    private readonly StackPanel _list = new() { Spacing = 4 };
    private readonly ScrollViewer _scroll;
    private IReadOnlyList<PoeCharacter> _characters = [];
    private string _foundAccount = "";
    private PoeRealm _foundRealm = PoeRealm.Pc;
    private bool _busy;

    /// <summary>
    /// Imports the character; returns null when done (the overlay closes) or a message to show.
    /// </summary>
    public Func<string, PoeRealm, PoeCharacter, PoeAccountClient, Task<string?>>? ImportCharacter { get; set; }

    public ImportOverlay()
    {
        IsVisible = false;
        Background = Palette.Brush(Color.Parse("#A0000000"));

        foreach (var realm in PoeRealm.All) _realm.Items.Add(new ComboBoxItem { Content = realm.Label, Tag = realm });
        var savedRealm = PoeRealm.All.FirstOrDefault(r => r.Id == _settings.ImportRealm) ?? PoeRealm.Pc;
        _realm.SelectedIndex = PoeRealm.All.ToList().IndexOf(savedRealm);
        _account.Text = _settings.ImportAccount ?? "";

        var title = new TextBlock { Text = "Import a character", FontSize = 17, FontWeight = FontWeight.SemiBold, Foreground = Palette.Brush(Palette.Text) };
        var help = new TextBlock
        {
            Text = "ExileBuilder reads characters from your public Path of Exile profile, like PoB's Import tab. "
                + "If your characters are hidden, make them public on pathofexile.com: My Account, then Privacy Settings, "
                + "then untick \"Hide Characters\". Path of Exile 1 characters only for now: for Path of Exile 2, "
                + "paste a build code or a poe2.ninja / pobb.in link instead.",
            FontSize = 12.5,
            TextWrapping = TextWrapping.Wrap,
            Foreground = Palette.Brush(Palette.TextQuiet),
        };

        var accountRow = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), ColumnSpacing = 8 };
        accountRow.Children.Add(_realm);
        Grid.SetColumn(_account, 1);
        accountRow.Children.Add(_account);
        Grid.SetColumn(_find, 2);
        accountRow.Children.Add(_find);

        _scroll = new ScrollViewer { Content = _list, MaxHeight = 380, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
        var close = new Button { Content = "Close", HorizontalAlignment = HorizontalAlignment.Right };
        close.Click += (_, _) => Close();

        var panel = new StackPanel { Spacing = 12 };
        panel.Children.Add(title);
        panel.Children.Add(help);
        panel.Children.Add(accountRow);
        panel.Children.Add(_status);
        panel.Children.Add(_league);
        panel.Children.Add(_scroll);
        panel.Children.Add(close);

        Children.Add(new Border
        {
            Width = 660,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Background = Palette.Brush(Color.Parse("#12161C")),
            BorderBrush = Palette.Brush(Palette.PanelBorder),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(20, 18),
            BoxShadow = BoxShadows.Parse("0 8 32 0 #A0000000"),
            Child = panel,
        });

        _find.Click += async (_, _) => await FindAsync();
        _account.KeyDown += async (_, e) =>
        {
            if (e.Key == Key.Enter) { e.Handled = true; await FindAsync(); }
        };
        _league.SelectionChanged += (_, _) => ShowList();
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape && !_busy) { e.Handled = true; Close(); }
        };
    }

    public void Open()
    {
        IsVisible = true;
        _account.Focus();
        _account.SelectAll();
        if (_characters.Count == 0) SetStatus("");
    }

    public void Close() => IsVisible = false;

    /// <summary>Looks up an account (for the snapshot tool).</summary>
    internal Task FindAsync(string account)
    {
        _account.Text = account;
        return FindAsync();
    }

    /// <summary>Imports a listed character by name (for the snapshot tool).</summary>
    internal Task ImportByNameAsync(string name) =>
        _characters.FirstOrDefault(c => c.Name == name) is { } character ? ImportAsync(character, new Button()) : Task.CompletedTask;

    /// <summary>The status line's text (for the snapshot tool).</summary>
    internal string StatusText => _status.Text ?? "";

    private PoeRealm SelectedRealm => (_realm.SelectedItem as ComboBoxItem)?.Tag as PoeRealm ?? PoeRealm.Pc;

    private void SetStatus(string text, bool error = false)
    {
        _status.Text = text;
        _status.IsVisible = text.Length > 0;
        _status.Foreground = Palette.Brush(error ? Color.Parse("#E5736B") : Palette.TextQuiet);
    }

    private async Task FindAsync()
    {
        if (_busy) return;
        _busy = true;
        _find.IsEnabled = false;
        SetStatus("Looking up the account on pathofexile.com...");
        try
        {
            var realm = SelectedRealm;
            var (account, characters) = await _client.GetCharactersAsync(_account.Text ?? "", realm);
            _foundAccount = account;
            _foundRealm = realm;
            _characters = characters;
            _account.Text = account;
            _settings.ImportAccount = account;
            _settings.ImportRealm = realm.Id;
            _settings.Save();

            var leagues = characters.Select(c => c.League).Distinct().OrderBy(l => l).ToList();
            _league.Items.Clear();
            _league.Items.Add(new ComboBoxItem { Content = "All leagues", Tag = "" });
            foreach (var league in leagues) _league.Items.Add(new ComboBoxItem { Content = league, Tag = league });
            var preferred = leagues.Contains(_settings.ImportLeague ?? "") ? _settings.ImportLeague : null;
            _league.SelectedIndex = preferred is null ? 0 : leagues.IndexOf(preferred) + 1;
            _league.IsVisible = true;
            SetStatus($"{characters.Count} characters on {account}. Choose one to import.");
            ShowList();
        }
        catch (PoeImportException ex)
        {
            _characters = [];
            _list.Children.Clear();
            _league.IsVisible = false;
            SetStatus(ex.Message, error: true);
        }
        finally
        {
            _busy = false;
            _find.IsEnabled = true;
        }
    }

    private void ShowList()
    {
        _list.Children.Clear();
        var league = (_league.SelectedItem as ComboBoxItem)?.Tag as string ?? "";
        if (league.Length > 0 && _settings.ImportLeague != league)
        {
            _settings.ImportLeague = league;
            _settings.Save();
        }
        foreach (var character in _characters.Where(c => league.Length == 0 || c.League == league).OrderByDescending(c => c.Level))
        {
            _list.Children.Add(CharacterRow(character));
        }
    }

    private Control CharacterRow(PoeCharacter character)
    {
        var import = new Button { Content = "Import", Classes = { "accent" }, VerticalAlignment = VerticalAlignment.Center };
        import.Click += async (_, _) => await ImportAsync(character, import);
        var text = new StackPanel { Spacing = 1, VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new TextBlock { Text = character.Name, FontSize = 14, FontWeight = FontWeight.SemiBold, Foreground = Palette.Brush(Palette.Text) });
        text.Children.Add(new TextBlock
        {
            Text = $"Level {character.Level} {character.Class} · {character.League}",
            FontSize = 12,
            Foreground = Palette.Brush(Palette.TextQuiet),
        });
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        row.Children.Add(text);
        Grid.SetColumn(import, 1);
        row.Children.Add(import);
        return new Border
        {
            Background = Palette.Brush(Palette.Panel),
            BorderBrush = Palette.Brush(Palette.PanelBorder),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(5),
            Padding = new Thickness(12, 7),
            Child = row,
        };
    }

    private async Task ImportAsync(PoeCharacter character, Button button)
    {
        if (_busy || ImportCharacter is null) return;
        _busy = true;
        button.IsEnabled = false;
        SetStatus($"Importing {character.Name}: downloading the passive tree and items...");
        try
        {
            var problem = await ImportCharacter(_foundAccount, _foundRealm, character, _client);
            if (problem is null)
            {
                SetStatus("");
                Close();
            }
            else
            {
                SetStatus(problem, error: true);
            }
        }
        finally
        {
            _busy = false;
            button.IsEnabled = true;
        }
    }
}
