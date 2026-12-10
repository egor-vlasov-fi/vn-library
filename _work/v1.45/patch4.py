exec(open('_work/v1.45/patch1.py').read().split("src = 'src/VNLibrary/'")[0])
x = 'src/VNLibrary/Views/EditEntryWindow.xaml.cs'
edit(x, '''    public EditEntryWindow(LibraryEntry entry, bool isNew, EditSection section = EditSection.Details, BannerPreset? preset = null)
    {
        InitializeComponent();''', '''    /// <summary>v1.45 Game Shelf's form: no VNDB or language fields; a Year field. The launch fields are the same.</summary>
    private readonly bool _game;
    /// <summary>v1.45 the year typed in the game form (null = empty or not a year).</summary>
    public int? GameYear { get; private set; }
    /// <summary>v1.45 the year field was emptied (the game has no year now).</summary>
    public bool GameYearCleared { get; private set; }

    public EditEntryWindow(LibraryEntry entry, bool isNew, EditSection section = EditSection.Details, BannerPreset? preset = null, bool game = false, int? year = null)
    {
        _game = game;
        InitializeComponent();''')
edit(x, '''        RefreshBackgroundPreview();
        UpdateVndbUi();''', '''        RefreshBackgroundPreview();
        UpdateVndbUi();
        if (game)
        {
            Title = isNew ? "Add a game" : $"Game settings · {entry.Title}";
            Heading.Text = isNew ? "Add a local game" : "Game settings";
            SubHeading.Text = steam ? "Steam game" : "Local game · launched directly from its executable. A catalog match never changes these launch settings.";
            SaveButton.Content = isNew ? "Add to Game Shelf" : "Save";
            EditionBox.ToolTip = "e.g. Enhanced Edition, Director's Cut, GOG";
            AliasesHint.Text = "Search finds this game by these names too, as well as its title. Separate names with commas.";
            foreach (var el in new UIElement[] { VndbLabel, VndbBox, LanguagesLabel, VndbLanguagesText, LanguagesGrid, DescriptionHint }) el.Visibility = Visibility.Collapsed;
            GameYearSection.Visibility = Visibility.Visible;
            GameYearBox.Text = year?.ToString() ?? "";
            DescriptionBox.Text = entry.Description;
        }''')
edit(x, '''    private void UpdateVndbUi()
    {''', '''    private void UpdateVndbUi()
    {
        if (_game) return; // v1.45''')
edit(x, '''        var updated = _entry.Clone();
        updated.Title = title;''', '''        if (_game)
        {
            var yt = GameYearBox.Text.Trim();
            if (yt.Length == 0) GameYearCleared = true;
            else if (int.TryParse(yt, out var y) && y is > 1950 and < 2100) GameYear = y;
            else { ShowError("The year should be four digits, like 2003."); GameYearBox.Focus(); return; }
        }
        var updated = _entry.Clone();
        updated.Title = title;''')
edit(x, '''        var dlg = new OpenFileDialog { Title = "Choose the game's executable", Filter = "Programs (*.exe)|*.exe|All files|*.*", CheckFileExists = true };''', '''        // v1.45 verification only (debug window): the executable a test chose, instead of the real file dialog ("cancel" = cancelled)
        if (Environment.GetEnvironmentVariable("VNLIBRARY_DEBUG_PICK_EXE") is { Length: > 0 } dbgExe && !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("VNLIBRARY_DEBUG_WINDOW")))
        {
            Core.Log.Info($"Debug: executable picker → {dbgExe}");
            if (dbgExe == "cancel") return;
            ExeBox.Text = dbgExe;
            if (string.IsNullOrWhiteSpace(TitleBox.Text)) TitleBox.Text = GuessTitle(dbgExe);
            return;
        }
        var dlg = new OpenFileDialog { Title = "Choose the game's executable", Filter = "Programs (*.exe)|*.exe|All files|*.*", CheckFileExists = true };''')
print('ok')
