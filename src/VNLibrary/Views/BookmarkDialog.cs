using System.Windows;
using System.Windows.Controls;
using VNLibrary.Core.Models;
using VNLibrary.Services;

namespace VNLibrary.Views;

/// <summary>v1.26 add or edit a bookmark: a title and an optional note. Save keeps it, Delete removes it, Esc cancels.</summary>
public sealed class BookmarkDialog : Window
{
    private readonly TextBox _title, _note;

    public enum Outcome { Cancel, Save, Delete }
    public Outcome Result { get; private set; } = Outcome.Cancel;
    public string TitleText => BookmarkSet.CleanTitle(_title.Text);
    public string? NoteText => BookmarkSet.CleanNote(_note.Text);

    public BookmarkDialog(string gameTitle, Bookmark? existing)
    {
        Title = existing is null ? "Add bookmark" : "Edit bookmark";
        Width = 480;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        DarkWindow.Apply(this);
        var root = new StackPanel { Margin = new Thickness(26, 20, 26, 20) };
        root.Children.Add(new TextBlock { Text = Title, FontFamily = (System.Windows.Media.FontFamily)FindResource("DisplayFont"), FontSize = 20, FontWeight = FontWeights.SemiBold });
        root.Children.Add(new TextBlock { Text = gameTitle, Margin = new Thickness(0, 2, 0, 14), Foreground = (System.Windows.Media.Brush)FindResource("MutedBrush"), TextTrimming = TextTrimming.CharacterEllipsis });
        root.Children.Add(new TextBlock { Text = "Title (chapter, scene, route…)", Margin = new Thickness(0, 0, 0, 6) });
        _title = new TextBox { Text = existing?.Title ?? "", MaxLength = BookmarkSet.MaxTitleLength, Padding = new Thickness(8, 6, 8, 6) };
        System.Windows.Automation.AutomationProperties.SetName(_title, "Bookmark title");
        root.Children.Add(_title);
        root.Children.Add(new TextBlock { Text = "Note (optional)", Margin = new Thickness(0, 12, 0, 6) });
        _note = new TextBox { Text = existing?.Note ?? "", MaxLength = BookmarkSet.MaxNoteLength, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 84, MaxHeight = 220,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(8, 6, 8, 6) };
        System.Windows.Automation.AutomationProperties.SetName(_note, "Bookmark note");
        root.Children.Add(_note);
        var buttons = new DockPanel { Margin = new Thickness(0, 18, 0, 0), LastChildFill = false };
        if (existing is not null)
        {
            var del = new Button { Content = "Delete", MinWidth = 90, Style = (Style)FindResource("GhostButton") };
            System.Windows.Automation.AutomationProperties.SetName(del, "Delete bookmark");
            del.Click += (_, _) => { Result = Outcome.Delete; DialogResult = true; };
            DockPanel.SetDock(del, Dock.Left);
            buttons.Children.Add(del);
        }
        var save = new Button { Content = "Save", IsDefault = true, MinWidth = 110, Style = (Style)FindResource("AccentButton") };
        var cancel = new Button { Content = "Cancel", IsCancel = true, MinWidth = 90, Margin = new Thickness(0, 0, 8, 0), Style = (Style)FindResource("SecondaryButton") };
        System.Windows.Automation.AutomationProperties.SetName(save, "Save bookmark");
        save.Click += (_, _) => { if (TitleText.Length > 0) { Result = Outcome.Save; DialogResult = true; } };
        _title.TextChanged += (_, _) => save.IsEnabled = BookmarkSet.CleanTitle(_title.Text).Length > 0;
        save.IsEnabled = BookmarkSet.CleanTitle(_title.Text).Length > 0;
        DockPanel.SetDock(save, Dock.Right); DockPanel.SetDock(cancel, Dock.Right);
        buttons.Children.Add(save); buttons.Children.Add(cancel);
        root.Children.Add(buttons);
        Content = root;
        Loaded += (_, _) => { PadNavigator.SetFocus(_title); _title.SelectAll(); };
    }

    /// <summary>Verification: fill the fields without typing (debug hook).</summary>
    public void SetText(string title, string? note) { _title.Text = title; _note.Text = note ?? ""; }
}
