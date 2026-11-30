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

    private NameDialog(string title, string label, string initial, string ok)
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
        accept.Click += (_, _) => { if (CollectionSet.CleanName(_box.Text).Length > 0) DialogResult = true; };
        _box.TextChanged += (_, _) => accept.IsEnabled = CollectionSet.CleanName(_box.Text).Length > 0;
        buttons.Children.Add(cancel);
        buttons.Children.Add(accept);
        root.Children.Add(buttons);
        Content = root;
        Loaded += (_, _) => { PadNavigator.SetFocus(_box); _box.SelectAll(); };
    }

    /// <summary>The entered name (trimmed), or null when cancelled.</summary>
    public static string? Ask(Window owner, string title, string label, string initial, string ok)
    {
        var d = new NameDialog(title, label, initial, ok) { Owner = owner };
        return d.ShowDialog() == true ? CollectionSet.CleanName(d._box.Text) : null;
    }
}
