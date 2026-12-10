namespace VNLibrary;

/// <summary>
/// Segoe Fluent / MDL2 icon codepoints shared by the TV action menus (v1.45). Written as escapes on purpose: the Series menu
/// shipped from v1.38 to v1.44.2 with every icon empty because the literal private-use characters were lost when the file was
/// written. Escapes survive any editor or shell.
/// </summary>
internal static class MenuGlyphs
{
    public const string Play = "";
    public const string Details = "";
    public const string Save = "";       // Save to Want to read / Want to play (same as Discover)
    public const string Remove = "";     // Remove from Want to read / Want to play
    public const string LinkLocal = "";  // Choose game executable (same as Want Details)
    public const string Series = "";
    public const string Queue = "";
    public const string Search = "";
    public const string Edit = "";
    public const string Picture = "";
    public const string Open = "";
    public const string Phone = "\uE8EA";     // v1.46 Sync from phone
    public const string Shelf = "";      // Game Shelf
    public const string Book = "";       // VN Library
    public const string Back = "";      // v1.49 Back to Details (Series)
}
