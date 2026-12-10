D2 = 'C:/Claude Projects/VN/src/VNLibrary.Core/'
def patch2(f, pairs):
    global D
    old = D; D = D2
    try: patch(f, pairs)
    finally: D = old
patch2('Models/AppSettings.cs', [
('''    /// <summary>v1.24 TV UI size as a scale factor of the 1920×1080 design.</summary>''',
 '''    /// <summary>v1.29 My Collections: the user's collections sorted by Name or Created (newest first); pinned ones stay first.</summary>
    public string CollectionSort { get; set; } = CollectionOrder.ByName;
    /// <summary>v1.29 pinned collections (manual and smart ones of the user's), shown right after All games and Favorites.</summary>
    public List<Guid> PinnedCollections { get; set; } = new();
    /// <summary>v1.24 TV UI size as a scale factor of the 1920×1080 design.</summary>'''),
])
patch2('Storage/PreviewSidecar.cs', [
('''        "tvSounds", "tvSoundVolume", // v1.28
    ];''', '''        "tvSounds", "tvSoundVolume", // v1.28
        "collectionSort", "pinnedCollections", // v1.29
    ];'''),
])
