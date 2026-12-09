using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using VNLibrary.Core;
using VNLibrary.Core.Input;
using VNLibrary.Services;

namespace VNLibrary;

/// <summary>
/// v1.25 on-screen keyboard for TV Mode (search titles, Discover's tag search): a key grid the D-pad moves over. A types the focused
/// key, X deletes, Y adds a space, B cancels (the text goes back to what it was), Menu / Start (or the Done key) keeps it. The
/// field updates as you type, so results follow. A physical keyboard works at the same time (letters, Backspace, Enter, Esc).
/// Focus returns to the field it was opened from.
/// </summary>
public partial class MainWindow
{
    private Grid? _osk;
    private Border? _oskCard;
    private TextBlock? _oskText;
    private TextBox? _oskTarget;
    private string _oskOriginal = "";
    private bool _oskShift;
    private readonly List<Button> _oskLetterKeys = new();
    private bool OskOpen => _osk is { Visibility: Visibility.Visible };
    /// <summary>v1.26 naming (tags, collections, saved filters): a heading above the field, and who gets the result.</summary>
    private string? _oskTitle;
    private Action<bool, string>? _oskDone;
    private TextBlock? _oskHeading;
    private TextBlock? _oskLegend;

    private static readonly string[] OskRows = ["1234567890", "qwertyuiop", "asdfghjkl'", "zxcvbnm,.-"];

    /// <summary>Opens the keyboard for <paramref name="target"/> (TV Mode only).</summary>
    private void OpenOsk(TextBox target, string how)
    {
        if (!_tv) { target.Focus(); return; }
        BuildOsk();
        _oskTarget = target;
        _oskOriginal = target.Text ?? "";
        _oskShift = false;
        UpdateOskKeys();
        UpdateOskText();
        _oskHeading!.Text = _oskTitle ?? "";
        if (_oskLegend is { } lg) lg.Text = $"A type   ·   X delete   ·   Y space   ·   B {(OskKeepsOnBack ? "close" : "cancel")}   ·   ≡ done   ·   a keyboard works too"; // v1.40
        _oskHeading.Visibility = _oskTitle is null ? Visibility.Collapsed : Visibility.Visible;
        double s = Math.Max(0.8, TvScale.ScaleX);
        _oskCard!.LayoutTransform = new ScaleTransform(s, s);
        _oskCard.Margin = new Thickness(0, 0, 0, 104 * TvScale.ScaleY); // above the footer, so its hints stay readable
        _osk!.Visibility = Visibility.Visible;
        if (Animate) PanelEntrance(_oskCard, 150, 18);
        var first = _oskLetterKeys.FirstOrDefault(k => (string)k.Tag == "q") ?? _oskLetterKeys[0];
        PadNavigator.SetFocus(first);
        QueueTvHints();
        Log.Info($"On-screen keyboard opened ({how}) for '{System.Windows.Automation.AutomationProperties.GetName(target)}'");
    }

    private void CloseOsk(bool keep, string how)
    {
        if (!OskOpen || _oskTarget is not { } t) return;
        if (!keep) t.Text = _oskOriginal;
        _osk!.Visibility = Visibility.Collapsed;
        _oskTarget = null;
        if (_oskDone is { } done)
        {
            // v1.26 naming: the caller decides where focus goes next (back to the sheet row it came from).
            _oskDone = null; _oskTitle = null;
            Log.Info($"On-screen keyboard closed ({how}; {(keep ? "kept" : "cancelled")}): '{t.Text}'");
            done(keep, t.Text);
            if (_tv) QueueTvHints();
            return;
        }
        PadNavigator.SetFocus(t); // exact focus return: the field
        t.CaretIndex = t.Text.Length;
        if (_tv) QueueTvHints();
        Log.Info($"On-screen keyboard closed ({how}; {(keep ? "kept" : "cancelled")}): '{t.Text}'");
    }

    private void BuildOsk()
    {
        if (_osk is not null) return;
        _oskText = new TextBlock { FontSize = 30, Foreground = (Brush)FindResource("T_FFF8F1EC"), TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        var keys = new StackPanel { Margin = new Thickness(0, 18, 0, 0) };
        foreach (var row in OskRows)
        {
            var line = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 10) };
            foreach (char c in row) line.Children.Add(OskKey(c.ToString(), c.ToString(), 72, () => OskType(_oskShift ? char.ToUpperInvariant(c).ToString() : c.ToString())));
            keys.Children.Add(line);
        }
        var bottom = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
        bottom.Children.Add(OskKey("shift", "⇧ Shift", 150, () => { _oskShift = !_oskShift; UpdateOskKeys(); }));
        bottom.Children.Add(OskKey("space", "Space", 300, () => OskType(" ")));
        bottom.Children.Add(OskKey("back", "⌫ Delete", 170, OskBackspace));
        bottom.Children.Add(OskKey("clear", "Clear", 130, () => { if (_oskTarget is { } t) t.Text = ""; UpdateOskText(); }));
        bottom.Children.Add(OskKey("done", "Done", 150, () => CloseOsk(keep: true, "Done key"), accent: true));
        keys.Children.Add(bottom);
        var field = new Border
        {
            CornerRadius = new CornerRadius(14), Padding = new Thickness(20, 10, 20, 10), Background = (Brush)FindResource("T_B30E0A0B"),
            BorderBrush = (Brush)FindResource("AccentBrush"), BorderThickness = new Thickness(2), Child = _oskText,
        };
        var hint = _oskLegend = new TextBlock
        {
            Text = "A type   ·   X delete   ·   Y space   ·   B cancel   ·   ≡ done   ·   a keyboard works too",
            FontSize = 18, Margin = new Thickness(0, 6, 0, 0), HorizontalAlignment = HorizontalAlignment.Center, Foreground = (Brush)FindResource("T_FFEADFD9"),
        };
        _oskCard = new Border
        {
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 40), Padding = new Thickness(30, 24, 30, 20),
            CornerRadius = new CornerRadius(26), Background = (Brush)FindResource("T_F51D1518"), BorderBrush = (Brush)FindResource("T_40F2A488"), BorderThickness = new Thickness(1.5),
            Child = new StackPanel { Children = { (_oskHeading = new TextBlock { FontSize = 26, FontWeight = FontWeights.SemiBold, Margin = new Thickness(4, 0, 0, 12), Foreground = (Brush)FindResource("T_FFF8F1EC") }), field, keys, hint } },
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 40, ShadowDepth = 8, Direction = 270, Opacity = 0.55, Color = Colors.Black },
        };
        System.Windows.Automation.AutomationProperties.SetName(_oskCard, "On-screen keyboard");
        _osk = new Grid { Visibility = Visibility.Collapsed };
        _osk.Children.Add(new Border { Background = new SolidColorBrush(Color.FromArgb(0x80, 0x08, 0x05, 0x06)) });
        _osk.Children.Add(_oskCard);
        Panel.SetZIndex(_osk, 200);
        if (Content is Grid root) { Grid.SetRowSpan(_osk, Math.Max(1, root.RowDefinitions.Count)); root.Children.Add(_osk); }
    }

    private Button OskKey(string tag, string label, double width, Action press, bool accent = false)
    {
        var b = new Button
        {
            Style = (Style)FindResource(accent ? "TvAccentButton" : "TvButton"), Tag = tag, Width = width, Height = 64, Padding = new Thickness(0), FontSize = 26, Margin = new Thickness(5, 0, 5, 0),
            Content = label,
        };
        b.Click += (_, _) => press();
        System.Windows.Automation.AutomationProperties.SetName(b, tag.Length == 1 ? $"Key {label}" : label);
        if (tag.Length == 1) _oskLetterKeys.Add(b);
        return b;
    }

    private void UpdateOskKeys()
    {
        foreach (var k in _oskLetterKeys) { var c = (string)k.Tag; k.Content = _oskShift ? c.ToUpperInvariant() : c; }
    }

    private void UpdateOskText()
    {
        if (_oskText is null) return;
        string t = _oskTarget?.Text ?? "";
        _oskText.Text = t + "|";
        _oskText.Opacity = 1;
    }

    private void OskType(string s)
    {
        if (_oskTarget is not { } t) return;
        t.Text += s;
        if (_oskShift && s.Length == 1 && char.IsLetter(s[0])) { _oskShift = false; UpdateOskKeys(); } // one capital, like a phone keyboard
        UpdateOskText();
    }

    private void OskBackspace()
    {
        if (_oskTarget is not { Text.Length: > 0 } t) return;
        t.Text = t.Text[..^1];
        UpdateOskText();
    }

    private void HandleOskPad(NavCommand cmd)
    {
        switch (cmd)
        {
            case NavCommand.Back: CloseOsk(keep: OskKeepsOnBack, "B"); return; // v1.40 the two Want to read searches keep what was typed
            case NavCommand.Window: CloseOsk(keep: true, "Menu"); return;
            case NavCommand.Menu: OskBackspace(); break;          // X
            case NavCommand.Details: OskType(" "); break;         // Y
            case NavCommand.Accept:
                if (PadNavigator.FocusOf(this) is FrameworkElement f && _osk!.IsAncestorOf(f)) PadNavigator.Activate(f);
                else PadNavigator.SetFocus(_oskLetterKeys[0]);
                break;
            case NavCommand.Up or NavCommand.Down or NavCommand.Left or NavCommand.Right:
                if (PadNavigator.FocusOf(this) is not FrameworkElement cur || !_osk!.IsAncestorOf(cur)) { PadNavigator.SetFocus(_oskLetterKeys[0]); break; }
                PadNavigator.Move(_oskCard!, cmd, null, (_, _) => { });
                break;
        }
        QueueTvHints();
    }

    /// <summary>A physical keyboard while the on-screen one is open: Enter keeps, Esc cancels, Backspace deletes; letters via TextInput.</summary>
    private bool OskKeyDown(KeyEventArgs e)
    {
        if (!OskOpen) return false;
        switch (e.Key)
        {
            case Key.Enter: CloseOsk(keep: true, "Enter"); break;
            case Key.Escape: CloseOsk(keep: OskKeepsOnBack, "Esc"); break;
            case Key.Back: OskBackspace(); break;
            case Key.Left or Key.Right or Key.Up or Key.Down: HandleOskPad(e.Key switch { Key.Left => NavCommand.Left, Key.Right => NavCommand.Right, Key.Up => NavCommand.Up, _ => NavCommand.Down }); break;
            case Key.Space: OskType(" "); break;
            default: return true; // letters arrive as TextInput
        }
        e.Handled = true;
        return true;
    }

    private void OskTextInput(object sender, TextCompositionEventArgs e)
    {
        if (!OskOpen || string.IsNullOrEmpty(e.Text) || char.IsControl(e.Text[0])) return;
        OskType(e.Text);
        e.Handled = true;
    }
}
