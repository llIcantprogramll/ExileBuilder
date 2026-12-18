using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using ExileBuilder.Engine;

namespace ExileBuilder.App;

/// <summary>
/// Crafts a rare the way PoB's "Craft item" does: pick a base, item level, quality and
/// influences, then each prefix and suffix from the mods that can roll on it, with its tier
/// and roll. Affixes can be sorted by what they'd add to a stat for this build. Each change
/// raises <see cref="Crafted"/> with the item's text, which the Items page compares and equips
/// like a pasted item.
/// </summary>
public sealed class RareCrafter : StackPanel
{
    private static readonly HashSet<string> NoQualityTypes = ["Amulet", "Belt", "Jewel", "Quiver", "Ring", "Graft"];

    private readonly ComboBox _type = new() { Width = 250 };
    private readonly ComboBox _base = new() { Width = 260 };
    private readonly NumericUpDown _itemLevel = new() { Minimum = 1, Maximum = 100, Value = 86, Increment = 1, FormatString = "0", Width = 110 };
    private readonly NumericUpDown _quality = new() { Minimum = 0, Maximum = 30, Value = 20, Increment = 1, FormatString = "0", Width = 110 };
    private readonly ComboBox _influence1 = new() { Width = 150 };
    private readonly ComboBox _influence2 = new() { Width = 150 };
    private readonly TextBox _title = new() { Text = "New Item", Width = 180 };
    private readonly ComboBox _sort = new() { Width = 230 };
    private readonly StackPanel _qualityPair;
    private readonly ComboBox _clusterSkill = new() { Width = 260 };
    private readonly NumericUpDown _clusterCount = new() { Minimum = 2, Maximum = 12, Value = 8, Increment = 1, FormatString = "0", Width = 110 };
    private readonly WrapPanel _clusterRow = new() { Orientation = Orientation.Horizontal, IsVisible = false };
    private readonly StackPanel _affixRows = new() { Spacing = 6 };
    private readonly TextBlock _status = new() { FontSize = 12, Foreground = Palette.Brush(Palette.TextQuiet), TextWrapping = TextWrapping.Wrap };
    private readonly DispatcherTimer _rollTimer = new() { Interval = TimeSpan.FromMilliseconds(220) };
    private IItemEditor? _editor;
    private CraftBases? _bases;
    private CraftResult? _result;
    private Dictionary<string, double> _ranks = [];
    private CraftAffix?[] _prefixes = [];
    private CraftAffix?[] _suffixes = [];
    private bool _updating;
    private int _version;

    /// <summary>Raised with the crafted item's text after each change.</summary>
    public event Action<string>? Crafted;

    public RareCrafter()
    {
        Spacing = 10;
        _qualityPair = Pair("Quality", _quality);
        var row1 = new WrapPanel { Orientation = Orientation.Horizontal };
        row1.Children.Add(Pair("Item type", _type));
        row1.Children.Add(Pair("Base", _base));
        row1.Children.Add(Pair("Item level", _itemLevel));
        var row2 = new WrapPanel { Orientation = Orientation.Horizontal };
        row2.Children.Add(_qualityPair);
        row2.Children.Add(Pair("Influence", _influence1));
        row2.Children.Add(Pair("and", _influence2));
        row2.Children.Add(Pair("Name", _title));
        row2.Children.Add(Pair("Sort affixes", _sort));
        Children.Add(new TextBlock
        {
            Text = "Build a rare from any base: choose each prefix and suffix from the mods that can roll on it at that item level, then its tier and roll. Sort the affixes by a stat to see what helps this build most.",
            FontSize = 12.5,
            Foreground = Palette.Brush(Palette.TextQuiet),
            TextWrapping = TextWrapping.Wrap,
        });
        _clusterRow.Children.Add(Pair("Added passives grant", _clusterSkill));
        _clusterRow.Children.Add(Pair("Number of passives", _clusterCount));
        Children.Add(row1);
        Children.Add(row2);
        Children.Add(_clusterRow);
        _clusterSkill.SelectionChanged += async (_, _) => { if (!_updating) await RecraftAsync(); };
        _clusterCount.ValueChanged += async (_, _) => { if (!_updating) await RecraftAsync(); };
        Children.Add(_affixRows);
        Children.Add(_status);

        ToolTip.SetTip(_itemLevel, "Higher item levels allow better tiers");
        ToolTip.SetTip(_sort, "Order each list by what the affix (its best tier) would add to this stat for the build, with the item in its slot");
        ToolTip.SetTip(_influence2, "A second influence, as an Awakener's Orb gives");

        _type.SelectionChanged += (_, _) => { if (!_updating) FillBases(); };
        _base.SelectionChanged += async (_, _) => { if (!_updating) await RecraftAsync(); };
        _itemLevel.ValueChanged += async (_, _) => { if (!_updating) await RecraftAsync(); };
        _quality.ValueChanged += async (_, _) => { if (!_updating) await RecraftAsync(); };
        _influence1.SelectionChanged += async (_, _) => { if (!_updating) await RecraftAsync(); };
        _influence2.SelectionChanged += async (_, _) => { if (!_updating) await RecraftAsync(); };
        _sort.SelectionChanged += async (_, _) => { if (!_updating) await RecraftAsync(); };
        _title.LostFocus += async (_, _) => await RecraftAsync();
        _title.KeyDown += async (_, e) => { if (e.Key == Avalonia.Input.Key.Enter) await RecraftAsync(); };
        _rollTimer.Tick += async (_, _) =>
        {
            _rollTimer.Stop();
            await RecraftAsync();
        };
    }

    private static StackPanel Pair(string label, Control control)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Thickness(0, 0, 16, 6) };
        panel.Children.Add(new TextBlock { Text = label, FontSize = 12.5, Foreground = Palette.Brush(Palette.TextQuiet), VerticalAlignment = VerticalAlignment.Center });
        panel.Children.Add(control);
        return panel;
    }

    /// <summary>Loads the bases (once) and crafts the current item.</summary>
    public async Task OpenAsync(IItemEditor editor)
    {
        _editor = editor;
        if (_bases is null)
        {
            _status.Text = "Loading bases...";
            _bases = await editor.GetCraftBasesAsync();
            if (_bases is null)
            {
                _status.Text = "Couldn't load the item bases.";
                return;
            }
            _updating = true;
            foreach (var type in _bases.Types) _type.Items.Add(new ComboBoxItem { Content = type.Type, Tag = type });
            foreach (var combo in new[] { _influence1, _influence2 })
            {
                combo.Items.Add(new ComboBoxItem { Content = "None", Tag = null });
                foreach (var influence in _bases.Influences) combo.Items.Add(new ComboBoxItem { Content = influence.Name, Tag = influence.Key });
                combo.SelectedIndex = 0;
            }
            _sort.Items.Add(new ComboBoxItem { Content = "In PoB's order", Tag = "" });
            foreach (var stat in _bases.SortStats) _sort.Items.Add(new ComboBoxItem { Content = "By " + stat.Label, Tag = stat.Stat });
            _sort.SelectedIndex = 0;
            var start = _bases.Types.ToList().FindIndex(t => t.Type == "Helmet: Armour");
            _type.SelectedIndex = Math.Max(0, start);
            _updating = false;
            FillBases();
            return;
        }
        await RecraftAsync();
    }

    /// <summary>The build changed: rankings are redone.</summary>
    public async Task BuildChangedAsync()
    {
        if (_bases is not null && IsVisible && SortStat is not null) await RecraftAsync(emit: false);
    }

    private void FillBases()
    {
        if (_type.SelectedItem is not ComboBoxItem { Tag: CraftBaseType type }) return;
        _updating = true;
        _base.Items.Clear();
        foreach (var b in type.Bases)
        {
            _base.Items.Add(new ComboBoxItem { Content = $"{b.Label}  (level {b.Level})", Tag = b });
        }
        _base.SelectedIndex = 0;
        var baseType = type.Type.Split(':')[0];
        _qualityPair.IsVisible = !NoQualityTypes.Contains(baseType);
        _updating = false;
        _ = RecraftAsync();
    }

    private string? SortStat => (_sort.SelectedItem as ComboBoxItem)?.Tag is string { Length: > 0 } s ? s : null;

    private CraftRecipe? Recipe()
    {
        if (_base.SelectedItem is not ComboBoxItem { Tag: CraftBase b }) return null;
        var influences = new[] { _influence1, _influence2 }
            .Select(c => (c.SelectedItem as ComboBoxItem)?.Tag as string)
            .Where(k => k is not null).Distinct().Cast<string>().ToList();
        return new CraftRecipe(
            b.Name,
            (int)(_itemLevel.Value ?? 86),
            _qualityPair.IsVisible ? (int)(_quality.Value ?? 20) : 0,
            string.IsNullOrWhiteSpace(_title.Text) ? null : _title.Text.Trim(),
            influences,
            _prefixes,
            _suffixes,
            _clusterRow.IsVisible ? (_clusterSkill.SelectedItem as ComboBoxItem)?.Tag as string : null,
            _clusterRow.IsVisible ? (int?)(int)(_clusterCount.Value ?? 8) : null);
    }

    private async Task RecraftAsync(bool emit = true)
    {
        if (_editor is null || Recipe() is not { } recipe) return;
        var version = ++_version;
        var result = await _editor.CraftAsync(recipe);
        if (result is null || version != _version) return;

        // Drop chosen affixes the item can no longer have (another base, a lower item level).
        bool Pruned(CraftAffix?[] chosen)
        {
            var changed = false;
            for (var i = 0; i < chosen.Length; i++)
            {
                if (chosen[i] is { } a && !result.Mods.Any(m => m.Tiers.Any(t => t.ModId == a.ModId)))
                {
                    chosen[i] = null;
                    changed = true;
                }
            }
            return changed;
        }
        _prefixes = Resize(_prefixes, result.PrefixLimit);
        _suffixes = Resize(_suffixes, result.SuffixLimit);
        if (Pruned(_prefixes) | Pruned(_suffixes))
        {
            result = await _editor.CraftAsync(Recipe()!);
            if (result is null || version != _version) return;
        }
        _result = result;
        ShowCluster(result.Cluster);

        _ranks = [];
        if (SortStat is { } stat && result.Mods.Count > 0)
        {
            var ranking = await _editor.RankCraftModsAsync(Recipe()!, stat, result.Mods.Select(m => m.Tiers[0].ModId));
            if (version != _version) return;
            if (ranking is not null) _ranks = ranking.Changes.ToDictionary(kv => kv.Key, kv => kv.Value);
        }
        ShowAffixRows();
        _status.Text = result.Mods.Count == 0 ? "No modifiers can roll on this base." : "";
        if (emit) Crafted?.Invoke(result.Raw);
    }

    private void ShowCluster(CraftCluster? cluster)
    {
        _updating = true;
        _clusterRow.IsVisible = cluster is not null;
        if (cluster is not null)
        {
            var ids = _clusterSkill.Items.OfType<ComboBoxItem>().Select(i => i.Tag as string).ToList();
            if (!ids.SequenceEqual(cluster.Skills.Select(s => s.Id)))
            {
                _clusterSkill.Items.Clear();
                foreach (var skill in cluster.Skills)
                {
                    var item = new ComboBoxItem { Content = skill.Name, Tag = skill.Id };
                    if (skill.Stats is { Count: > 0 } stats) ToolTip.SetTip(item, string.Join("\n", stats));
                    _clusterSkill.Items.Add(item);
                }
            }
            _clusterSkill.SelectedItem = _clusterSkill.Items.OfType<ComboBoxItem>().FirstOrDefault(i => i.Tag as string == cluster.Skill);
            _clusterCount.Minimum = cluster.MinNodes;
            _clusterCount.Maximum = cluster.MaxNodes;
            _clusterCount.Value = cluster.NodeCount ?? cluster.MaxNodes;
        }
        _updating = false;
    }

    private static CraftAffix?[] Resize(CraftAffix?[] list, int length)
    {
        var resized = new CraftAffix?[length];
        Array.Copy(list, resized, Math.Min(list.Length, length));
        return resized;
    }

    private void ShowAffixRows()
    {
        _affixRows.Children.Clear();
        if (_result is null) return;
        for (var i = 0; i < _prefixes.Length; i++) _affixRows.Children.Add(AffixRow("Prefix", _prefixes, i));
        for (var i = 0; i < _suffixes.Length; i++) _affixRows.Children.Add(AffixRow("Suffix", _suffixes, i));
    }

    private string RankText(CraftModSeries series)
    {
        if (!_ranks.TryGetValue(series.Tiers[0].ModId, out var change) || Math.Abs(change) < 1e-9) return "";
        var label = (_sort.SelectedItem as ComboBoxItem)?.Content?.ToString()?.Replace("By ", "") ?? "";
        var number = Math.Abs(change) >= 100 ? Math.Abs(change).ToString("N0") : Math.Abs(change).ToString("0.##");
        return $"   {(change > 0 ? "+" : "−")}{number} {label}";
    }

    private Control AffixRow(string kind, CraftAffix?[] chosen, int index)
    {
        var current = chosen[index];
        // The other chosen affixes' groups can't be taken twice.
        var usedGroups = _prefixes.Concat(_suffixes)
            .Where((a, i) => a is not null && !ReferenceEquals(a, current))
            .Select(a => SeriesOf(a!.ModId)?.Group)
            .Where(g => g is not null)
            .ToHashSet();
        var options = _result!.Mods
            .Where(m => m.Type == kind && (m.Group is null || !usedGroups.Contains(m.Group) || m.Tiers.Any(t => t.ModId == current?.ModId)))
            .ToList();
        if (SortStat is not null)
        {
            options = options.OrderByDescending(m => _ranks.TryGetValue(m.Tiers[0].ModId, out var v) ? v : 0).ToList();
        }

        var series = new ComboBox { Width = 380, MaxDropDownHeight = 420 };
        series.Items.Add(new ComboBoxItem { Content = "None", Tag = null });
        var selectedSeries = current is null ? null : SeriesOf(current.ModId);
        foreach (var option in options)
        {
            var text = option.Label + (option.Influence is { } inf ? $"  ({inf})" : "") + RankText(option);
            var item = new ComboBoxItem { Content = text, Tag = option };
            if (option.Influence is not null) item.Foreground = Palette.Brush(Color.Parse("#B9A3E8"));
            series.Items.Add(item);
            if (option == selectedSeries) series.SelectedItem = item;
        }
        if (series.SelectedItem is null) series.SelectedIndex = 0;

        var tier = new ComboBox { Width = 230, IsVisible = selectedSeries is not null };
        if (selectedSeries is not null)
        {
            foreach (var t in selectedSeries.Tiers)
            {
                var item = new ComboBoxItem
                {
                    Content = $"Tier {t.Tier}  {t.Name}  (level {t.Level})",
                    Tag = t,
                };
                ToolTip.SetTip(item, string.Join("\n", t.Lines));
                tier.Items.Add(item);
                if (t.ModId == current!.ModId) tier.SelectedItem = item;
            }
        }
        var roll = new Slider { Minimum = 0, Maximum = 1, Value = current?.Range ?? 0.5, Width = 110, IsVisible = selectedSeries is not null, VerticalAlignment = VerticalAlignment.Center };
        ToolTip.SetTip(roll, "The roll within the tier's range (left lowest, right highest)");
        var rollText = new TextBlock
        {
            FontSize = 12,
            Foreground = Palette.Brush(Palette.Text),
            VerticalAlignment = VerticalAlignment.Center,
            Text = current is null ? "" : RolledText(current),
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        ToolTip.SetTip(rollText, current is null ? null : RolledText(current));

        series.SelectionChanged += async (_, _) =>
        {
            var picked = (series.SelectedItem as ComboBoxItem)?.Tag as CraftModSeries;
            chosen[index] = picked is null ? null : new CraftAffix(picked.Tiers[0].ModId, current?.Range ?? 1);
            await RecraftAsync();
        };
        tier.SelectionChanged += async (_, _) =>
        {
            if ((tier.SelectedItem as ComboBoxItem)?.Tag is CraftTier t && t.ModId != chosen[index]?.ModId)
            {
                chosen[index] = new CraftAffix(t.ModId, chosen[index]?.Range ?? 1);
                await RecraftAsync();
            }
        };
        roll.ValueChanged += (_, _) =>
        {
            if (chosen[index] is { } a)
            {
                chosen[index] = a with { Range = Math.Round(roll.Value, 3) };
                rollText.Text = RolledText(chosen[index]!);
                _rollTimer.Stop();
                _rollTimer.Start();
            }
        };

        var label = new TextBlock
        {
            Text = $"{kind} {index + 1}",
            Width = 62,
            FontSize = 12.5,
            FontWeight = FontWeight.SemiBold,
            Foreground = Palette.Brush(kind == "Prefix" ? Color.Parse("#7FB4E8") : Color.Parse("#7FD18B")),
            VerticalAlignment = VerticalAlignment.Center,
        };
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("62,Auto,Auto,Auto,*"), ColumnSpacing = 8 };
        Control[] cells = [label, series, tier, roll, rollText];
        for (var c = 0; c < cells.Length; c++)
        {
            Grid.SetColumn(cells[c], c);
            row.Children.Add(cells[c]);
        }
        return row;
    }

    private CraftModSeries? SeriesOf(string modId) =>
        _result?.Mods.FirstOrDefault(m => m.Tiers.Any(t => t.ModId == modId));

    /// <summary>The tier's lines with the roll applied (as PoB's itemLib.applyRange rounds them).</summary>
    private string RolledText(CraftAffix affix)
    {
        var tier = SeriesOf(affix.ModId)?.Tiers.FirstOrDefault(t => t.ModId == affix.ModId);
        if (tier is null) return "";
        return string.Join(" / ", tier.Lines.Select(line => System.Text.RegularExpressions.Regex.Replace(
            line, @"\((-?[\d.]+)-(-?[\d.]+)\)", m =>
            {
                var lo = double.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
                var hi = double.Parse(m.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture);
                var decimals = m.Groups[1].Value.Contains('.') || m.Groups[2].Value.Contains('.') ? 1 : 0;
                return Math.Round(lo + (hi - lo) * affix.Range, decimals).ToString(System.Globalization.CultureInfo.InvariantCulture);
            })));
    }

    // ---- For the snapshot tool ----------------------------------------------------

    internal async Task ChooseBaseForTestAsync(string baseName)
    {
        if (_bases is null) return;
        for (var i = 0; i < _bases.Types.Count; i++)
        {
            var j = _bases.Types[i].Bases.ToList().FindIndex(b => b.Name == baseName);
            if (j < 0) continue;
            _updating = true;
            _type.SelectedIndex = i;
            _updating = false;
            FillBases();
            _base.SelectedIndex = j;
            await Task.Delay(50);
            await RecraftAsync();
            return;
        }
    }

    internal async Task PickForTestAsync(string kind, string text)
    {
        if (_result is null) return;
        var list = kind == "Prefix" ? _prefixes : _suffixes;
        var slot = Array.FindIndex(list, a => a is null);
        var series = _result.Mods.Where(m => m.Type == kind && m.Label.Contains(text, StringComparison.OrdinalIgnoreCase))
            .OrderBy(m => m.Label.Contains('/')).FirstOrDefault();
        if (slot < 0 || series is null) return;
        list[slot] = new CraftAffix(series.Tiers[0].ModId, 1);
        await RecraftAsync();
    }

    internal async Task SortForTestAsync(string stat)
    {
        foreach (var item in _sort.Items.OfType<ComboBoxItem>())
        {
            if (item.Tag as string == stat) _sort.SelectedItem = item;
        }
        await Task.Delay(50);
        await RecraftAsync();
    }
}
