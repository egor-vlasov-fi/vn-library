using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using VNLibrary.Core.Models;
using VNLibrary.Services;

namespace VNLibrary.Views;

/// <summary>v1.19: a small dialog asking for one name (collections). Enter accepts, Esc cancels.</summary>
public sealed class NameDialog : Window
{
    private readonly TextBox _box;

    private NameDialog(string title, string label, string initial, string ok, double scale, bool focusAccept)
    {
        Title = title;
        Width = 440;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        DarkWindow.Apply(this);
        var root = new StackPanel { Margin = new Thickness(26, 20, 26, 20) };
        root.Children.Add(new TextBlock { Text = title, FontFamily = (System.Windows.Media.FontFamily)FindResource("DisplayFont"), FontSize = 20, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 14) });
        root.Children.Add(new TextBlock { Text = label, Margin = new Thickness(0, 0, 0, 6) });
        _box = new TextBox { Text = initial, MaxLength = CollectionSet.MaxNameLength, Padding = new Thickness(8, 6, 8, 6) };
        System.Windows.Automation.AutomationProperties.SetName(_box, $"{title}: {label}");
        root.Children.Add(_box);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0) };
        var cancel = new Button { Content = "Cancel", IsCancel = true, MinWidth = 90, Margin = new Thickness(0, 0, 8, 0), Style = (Style)FindResource("SecondaryButton") };
        var accept = new Button { Content = ok, IsDefault = true, MinWidth = 110, Style = (Style)FindResource("AccentButton") };
        System.Windows.Automation.AutomationProperties.SetName(accept, ok); System.Windows.Automation.AutomationProperties.SetName(cancel, "Cancel"); // v1.74
        accept.Click += (_, _) => { if (CollectionSet.CleanName(_box.Text).Length > 0) DialogResult = true; };
        _box.TextChanged += (_, _) => accept.IsEnabled = CollectionSet.CleanName(_box.Text).Length > 0;
        buttons.Children.Add(cancel);
        buttons.Children.Add(accept);
        root.Children.Add(buttons);
        Content = root;
        // v1.22 TV Mode: couch-sized, and focus starts on the accept button (A keeps the suggested name; Up edits it).
        if (scale > 1.01) { root.LayoutTransform = new System.Windows.Media.ScaleTransform(scale, scale); Width *= scale; }
        Loaded += (_, _) => { if (focusAccept) PadNavigator.SetFocus(accept); else { PadNavigator.SetFocus(_box); _box.SelectAll(); } };
    }

    /// <summary>
    /// v1.50 a secret (the Steam Web API key) in Desktop Mode: a masked PasswordBox (Ctrl+V and the context menu's Paste work there),
    /// empty on every open so a saved secret is never shown. Returns the text without spaces, or null when cancelled.
    /// </summary>
    public static string? AskSecret(Window owner, string title, string note, string ok)
    {
        var w = new Window { Title = title, Width = 480, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize, WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false, Owner = owner };
        DarkWindow.Apply(w);
        var root = new StackPanel { Margin = new Thickness(26, 20, 26, 20) };
        root.Children.Add(new TextBlock { Text = title, FontFamily = (System.Windows.Media.FontFamily)w.FindResource("DisplayFont"), FontSize = 20, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 10) });
        if (note.Length > 0) root.Children.Add(new TextBlock { Text = note, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10), Opacity = 0.8 });
        var box = new PasswordBox { Padding = new Thickness(8, 6, 8, 6), MaxLength = 64 };
        System.Windows.Automation.AutomationProperties.SetName(box, title);
        root.Children.Add(box);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0) };
        var cancel = new Button { Content = "Cancel", IsCancel = true, MinWidth = 90, Margin = new Thickness(0, 0, 8, 0), Style = (Style)w.FindResource("SecondaryButton") };
        var accept = new Button { Content = ok, IsDefault = true, MinWidth = 110, IsEnabled = false, Style = (Style)w.FindResource("AccentButton") };
        System.Windows.Automation.AutomationProperties.SetName(accept, ok); System.Windows.Automation.AutomationProperties.SetName(cancel, "Cancel"); // v1.74
        accept.Click += (_, _) => w.DialogResult = true;
        box.PasswordChanged += (_, _) => accept.IsEnabled = box.Password.Trim().Length > 0;
        buttons.Children.Add(cancel); buttons.Children.Add(accept);
        root.Children.Add(buttons);
        w.Content = root;
        w.Loaded += (_, _) => PadNavigator.SetFocus(box);
        var r = w.ShowDialog() == true ? new string(box.Password.Where(c => !char.IsWhiteSpace(c)).ToArray()) : null;
        box.Clear();
        return r;
    }

    /// <summary>The entered name (trimmed), or null when cancelled.</summary>
    public static string? Ask(Window owner, string title, string label, string initial, string ok, double scale = 1, bool focusAccept = false)
    {
        var d = new NameDialog(title, label, initial, ok, scale, focusAccept) { Owner = owner };
        return d.ShowDialog() == true ? CollectionSet.CleanName(d._box.Text) : null;
    }
}
