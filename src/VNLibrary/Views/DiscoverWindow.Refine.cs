using System.Windows.Controls;
using VNLibrary.Core;
using VNLibrary.Core.Vndb;

namespace VNLibrary.Views;

/// <summary>
/// v1.30 the TV Refine screen drives this (never shown) form: the same filters, search and results. Everything here is
/// side-effect free for focus (the TV page owns focus), so the TV screen can read and change filters directly.
/// </summary>
public partial class DiscoverWindow
{
    /// <summary>The filters as one value: taken when Refine opens, put back when it is left without Find suggestions.</summary>
    public sealed record RefineState(int Mode, int GameIndex, int LangIndex, int LengthIndex, bool Owned, IReadOnlyList<DiscoverTag> Tags,
        TagMatch TagMode = TagMatch.Any, bool HideWanted = false)
    {
        /// <summary>v1.31 the same search (tags compared by id, in any order).</summary>
        public bool SameAs(RefineState? o) => o is not null && Mode == o.Mode && (Mode != 0 || GameIndex == o.GameIndex) && LangIndex == o.LangIndex
            && LengthIndex == o.LengthIndex && Owned == o.Owned && HideWanted == o.HideWanted && (Tags.Count < 2 || TagMode == o.TagMode)
            && Tags.Select(t => t.Id).Order().SequenceEqual(o.Tags.Select(t => t.Id).Order());
    }

    public RefineState GetState() => new(ModeGame.IsChecked == true ? 0 : ModeFavorites.IsChecked == true ? 1 : 2, GameBox.SelectedIndex,
        LangBox.SelectedIndex, LengthBox.SelectedIndex, OwnedCheck.IsChecked == true, _tags.ToList(), TagMode, HideWanted);

    public void SetState(RefineState s)
    {
        SetMode(s.Mode);
        if (s.GameIndex >= 0 && s.GameIndex < GameBox.Items.Count) GameBox.SelectedIndex = s.GameIndex;
        LangBox.SelectedIndex = s.LangIndex; LengthBox.SelectedIndex = s.LengthIndex; OwnedCheck.IsChecked = s.Owned;
        MatchAllCheck.IsChecked = s.TagMode == TagMatch.All; HideWantedCheck.IsChecked = s.HideWanted;
        _tags.Clear(); _tags.AddRange(s.Tags);
        BuildTagPicker();
    }

    /// <summary>v1.31 the normal search: from the first library game (or filters only), any language and length, no tags (Match any),
    /// owned games and saved titles shown as usual. Applied by the next Find suggestions.</summary>
    public RefineState DefaultState => new(_games.Count > 0 ? 0 : 2, _games.Count > 0 ? 0 : -1, 0, 0, false, [], TagMatch.Any, false);

    public void ResetFilters()
    {
        SetState(DefaultState);
        Log.Info("Discover: filters reset to the defaults");
    }

    /// <summary>v1.31 the filters were changed since the results on screen were found (Find suggestions applies them).</summary>
    public bool Pending => Applied is { } a && !GetState().SameAs(a.State);

    /// <summary>v1.31 a result needs any of the chosen tags, or all of them.</summary>
    public TagMatch TagMode { get => MatchAllCheck.IsChecked == true ? TagMatch.All : TagMatch.Any; set => MatchAllCheck.IsChecked = value == TagMatch.All; }

    /// <summary>v1.31 titles saved to Want to read are left out of the suggestions (independent of games you own).</summary>
    public bool HideWanted { get => HideWantedCheck.IsChecked == true; set => HideWantedCheck.IsChecked = value; }

    // ---------- Source ----------
    public IReadOnlyList<string> ModeNames => ["A game in my library", "My favorites", "Filters only"];
    public bool ModeAvailable(int m) => m switch { 0 => ModeGame.IsEnabled, 1 => ModeFavorites.IsEnabled, _ => true };
    public int Mode => ModeGame.IsChecked == true ? 0 : ModeFavorites.IsChecked == true ? 1 : 2;
    public void SetMode(int m) { (m switch { 0 => ModeGame, 1 => ModeFavorites, _ => ModeFilters }).IsChecked = true; }
    public IReadOnlyList<DiscoverGame> Games => _games;
    public int GameIndex { get => GameBox.SelectedIndex; set { if (value >= 0 && value < _games.Count) { GameBox.SelectedIndex = value; ModeGame.IsChecked = true; } } }
    public int FavoriteCount => _favorites.Count;

    // ---------- Options ----------
    public IReadOnlyList<string> LanguageNames => LangBox.Items.Cast<ComboBoxItem>().Select(i => i.Content as string ?? "").ToList();
    public IReadOnlyList<string> LengthNames => LengthBox.Items.Cast<ComboBoxItem>().Select(i => i.Content as string ?? "").ToList();
    public int LanguageIndex { get => LangBox.SelectedIndex; set => LangBox.SelectedIndex = value; }
    public int LengthIndex { get => LengthBox.SelectedIndex; set => LengthBox.SelectedIndex = value; }
    public bool IncludeOwned { get => OwnedCheck.IsChecked == true; set => OwnedCheck.IsChecked = value; }

    // ---------- Tags ----------
    public IReadOnlyList<DiscoverTag> Tags => _tags;
    public bool TagsFull => _tags.Count >= DiscoverTagCatalog.MaxSelected;

    /// <summary>Adds or removes a tag (the same rules as the form: up to five). False when it couldn't be added.</summary>
    public bool ToggleTag(DiscoverTag t)
    {
        if (_tags.RemoveAll(x => x.Id == t.Id) > 0) Log.Info($"Discover: tag removed {t.Id} '{t.Name}' ({_tags.Count} chosen)");
        else if (TagsFull) return false;
        else { _tags.Add(t); Log.Info($"Discover: tag added {t.Id} '{t.Name}' ({_tags.Count} chosen)"); }
        BuildTagPicker();
        FillTagButtons(TagMatches, _lastMatches, "tagmatch");
        return true;
    }

    public void ClearTagsQuiet()
    {
        _tags.Clear();
        Log.Info("Discover: tags cleared");
        BuildTagPicker();
        FillTagButtons(TagMatches, _lastMatches, "tagmatch");
    }

    /// <summary>VNDB tag search by name for the whole catalog (the same 400 ms pause as typing in the form).</summary>
    public void SearchTagNames(string text) => TagSearchBox.Text = text;
    public IReadOnlyList<DiscoverTag> TagMatchesFound => _lastMatches;
    public string? TagSearchNote => TagMatches.Children.OfType<TextBlock>().FirstOrDefault()?.Text;
    /// <summary>Raised when tag matches arrive (or fail).</summary>
    public event Action? TagMatchesChanged;

    /// <summary>One line for the TV page: "Like CLANNAD · Mystery, Drama · English · Medium".</summary>
    public string FilterSummary
    {
        get
        {
            var parts = new List<string>();
            parts.Add(Mode switch
            {
                0 => GameBox.SelectedItem is DiscoverGame g ? $"Like {g.Title}" : "Like a game in my library",
                1 => "Like my favorites",
                _ => "Filters only",
            });
            if (_tags.Count > 0) parts.Add(TagsText);
            if (LangBox.SelectedIndex > 0) parts.Add(LanguageNames[LangBox.SelectedIndex]);
            if (LengthBox.SelectedIndex > 0) parts.Add(LengthNames[LengthBox.SelectedIndex]);
            if (IncludeOwned) parts.Add("including games I own");
            if (HideWanted) parts.Add("Want to read hidden"); // v1.32 plain wording, also on the Discover page
            return string.Join("  ·  ", parts);
        }
    }

    /// <summary>v1.31 "Mystery or Romance" (Match any) / "Mystery and Romance" (Match all).</summary>
    public string TagsText => _tags.Count switch
    {
        0 => "",
        1 => _tags[0].Name,
        _ => string.Join(", ", _tags.Take(_tags.Count - 1).Select(t => t.Name)) + (TagMode == TagMatch.All ? " and " : " or ") + _tags[^1].Name,
    };

    // ---------- Search state (for the compact TV status line) ----------
    public bool Busy => CancelSearchButton.Visibility == System.Windows.Visibility.Visible;
    /// <summary>The last failed search (cleared by the next success). Earlier results stay listed.</summary>
    public string? LastError { get; private set; }
    public string Status => StatusText.Text;
    public event Action? SearchStateChanged;

    /// <summary>Why Find suggestions can't run yet (nothing to go on), or null.</summary>
    public string? FindBlocker
    {
        get
        {
            bool refs = (ModeGame.IsChecked == true && GameBox.SelectedItem is DiscoverGame) || (ModeFavorites.IsChecked == true && _favorites.Count > 0);
            return refs || _tags.Count > 0 || LangBox.SelectedIndex > 0 || LengthBox.SelectedIndex > 0 ? null
                : "Choose something to go on: a game to start from, your favorites, a tag, a language or a length.";
        }
    }

    /// <summary>Find suggestions with the current filters (the TV Refine screen's button; Retry).</summary>
    public void Find() => Search_Click(this, new System.Windows.RoutedEventArgs());
}
