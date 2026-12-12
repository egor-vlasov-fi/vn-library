using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using VNLibrary.Core;
using VNLibrary.Core.Models;
using VNLibrary.Services;
using VNLibrary.ViewModels;

namespace VNLibrary;

/// <summary>
/// v1.54 wallpaper rotation from the background preview:
/// <list type="bullet">
/// <item><b>Add to current rotation</b> (shown when the title plays a set): one press puts the picture, with the framing chosen in the
/// preview, into that set and makes it the picture shown now. Already in the set: nothing is added, the existing picture becomes the
/// one shown, and "Already in this rotation" says so. Every add goes through <see cref="WallpaperSetStore.AddUnique"/>, so repeated or
/// rapid presses never make copies.</item>
/// <item><b>Apply background</b> stays the single-picture action. With a set playing, a single background would be hidden by the set at
/// once (and v1.53 still reported "Background set"), so Apply first asks: add it to the set instead, or switch this title to the
/// single background (the set stops for this title and is kept).</item>
/// </list>
/// </summary>
public partial class MainWindow
{
    private Button? _bgPvAddCur;

    private void UpdateBgAddCurButton(BgFind f, bool ready, bool err, bool rotationPicture)
    {
        if (_bgPvAddCur is null) return;
        var set = f.Poster || f.Want is not null || rotationPicture ? null : Rot.SetOf(f.Vm.Id);
        _bgPvAddCur.Visibility = set is null || err ? Visibility.Collapsed : Visibility.Visible;
        _bgPvAddCur.IsEnabled = ready;
        bool inIt = set is not null && f.PreviewFile is { } pf && SetHasPicture(set, pf) is not null;
        if (set is not null) System.Windows.Automation.AutomationProperties.SetHelpText(_bgPvAddCur, $"Adds it to “{set.Name}” ({set.Entries.Count} pictures) and shows it now");
        SetBgButtonText(_bgPvAddCur, inIt ? "In current rotation" : "Add to current rotation");
        // the main action is the rotation's when one plays; Apply background stays beside it
        _bgPvApply!.Style = (Style)FindResource(set is null ? "TvAccentButton" : "TvButton");
    }

    /// <summary>The set's entry for this picture (same content → same pool file), without storing anything.</summary>
    private WallpaperSetEntry? SetHasPicture(WallpaperSet set, string file)
    {
        try
        {
            using var s = System.IO.File.OpenRead(file);
            string hash = Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(s)).ToLowerInvariant()[..20];
            return set.Entries.FirstOrDefault(e => System.IO.Path.GetFileNameWithoutExtension(e.File).Equals(hash, StringComparison.OrdinalIgnoreCase));
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>One press: into the title's set (with this framing) and shown now; already there: that picture is shown, nothing added.</summary>
    private void AddPreviewToCurrentRotation(BgFind f)
    {
        if (f.PvState != "ready" || f.PreviewFile is not { } file || f.Previewing is not { } h || Rot.SetOf(f.Vm.Id) is not { } set) return;
        try
        {
            var rel = Rot.Store(file);
            var entry = new WallpaperSetEntry { File = rel, Framing = f.Framing.IsDefault ? null : f.Framing.Normalize(), Width = f.PvSize?.W ?? 0, Height = f.PvSize?.H ?? 0, Source = h.SourceName,
                Page = h.PageUrl.Length > 0 && !h.PageUrl.StartsWith("data:", StringComparison.Ordinal) ? h.PageUrl : null };
            var (inSet, added) = WallpaperSetStore.AddUnique(set, entry);
            Rot.Doc.Current[f.Vm.Id] = inSet.Id; // shown now (the existing picture when it was already there)
            Rot.Save();
            foreach (var card in Rot.Doc.Assigned.Where(kv => kv.Value == set.Id).Select(kv => kv.Key).ToList()) RefreshRotationShown(card);
            int at = set.Entries.IndexOf(inSet) + 1;
            if (added)
            {
                Log.Info($"Wallpaper rotation: {h.Source} {h.Id} ({entry.Width}x{entry.Height}, {DescribeBgFraming(f.Framing)}) added to “{set.Name}” as picture {at} of {set.Entries.Count} and shown now for '{f.Vm.Title}' (Add to current rotation)");
                ShowTvToast($"Added to “{set.Name}”", ok: true, sub: $"Picture {at} of {set.Entries.Count} · shown now");
            }
            else
            {
                Log.Info($"Wallpaper rotation: {h.Source} {h.Id} is already picture {at} of “{set.Name}” → nothing added; it is shown now for '{f.Vm.Title}' ({set.Entries.Count} pictures)");
                ShowTvToast("Already in this rotation", ok: true, sub: $"Picture {at} of {set.Entries.Count} in “{set.Name}” · shown now");
            }
            _vm.SetStatus(added ? $"Added to “{set.Name}” (picture {at} of {set.Entries.Count}); it is shown now." : $"Already in “{set.Name}” (picture {at}); nothing added.");
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
        {
            Log.Error("Wallpaper rotation: picture not stored", ex);
            ShowTvToast("The picture couldn't be stored", ok: false, sub: ex.Message);
        }
        UpdateBgPreviewChrome(f);
        QueueTvHints();
    }

    /// <summary>Apply background while a set plays for the title: say what would happen and let the user choose.</summary>
    private void OpenApplyOverRotation(BgFind f, WallpaperSet set)
    {
        _bgPv!.Visibility = Visibility.Hidden; // the sheet sits where the page was; the page comes back as it was
        void Back(string? key = null) { _bgPv.Visibility = Visibility.Visible; UpdateBgPreviewChrome(f); PadNavigator.SetFocus(_bgPvApply!); QueueTvHints(); }
        var rows = new List<SheetRow>
        {
            new(null, false, $"Add to “{set.Name}” instead", false, "Add to the current rotation instead", () => { Back(); AddPreviewToCurrentRotation(f); })
                { Glyph = "", Key = "add", Primary = true, Note = "It joins the set and is shown now" },
            new(null, false, "Use as a single background", false, "Use as a single background", () =>
            {
                Assign(f.Vm.Id, null, "Apply background (single background chosen)");
                _bgPv.Visibility = Visibility.Visible;
                f.ApplyOverRotation = true;
                ApplyBg(f);
            }) { Glyph = MenuGlyphs.Picture, Key = "single", Note = $"“{set.Name}” stops for {f.Vm.Title} (the set is kept)" },
            new(null, false, "Back to the preview", false, "Back to the preview", () => Back()) { Glyph = MenuGlyphs.Back, Key = "back" },
        };
        Log.Info($"Find a background: Apply while “{set.Name}” plays for '{f.Vm.Title}' → choice offered");
        OpenTvSheet($"“{set.Name}” plays for this title", $"A single background would not be seen while the set plays. Add this picture to the set, or switch {f.Vm.Title} to this one picture.",
            rows, _bgPvApply!, "apply over rotation", focusKey: "add", onCancel: () => Back(), width: Math.Clamp(TvLayoutWidth() - 300, 640, 1000), hintColumn: true);
    }
}
