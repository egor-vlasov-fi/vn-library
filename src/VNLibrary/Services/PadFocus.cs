using System.Windows;

namespace VNLibrary.Services;

/// <summary>
/// v1.22: "the controller is in use" as an inherited property on every VN Library window. While it is true, the controller focus
/// ring (PadNavigator's halo) is the only focus indicator, so the shared button styles skip their own keyboard-focus border
/// (before, both showed together with the halo's own layers and the saved state, which read as several stacked borders).
/// With the keyboard the buttons keep their focus border, and there is no halo.
/// </summary>
public static class PadFocus
{
    public static readonly DependencyProperty ActiveProperty = DependencyProperty.RegisterAttached("Active", typeof(bool), typeof(PadFocus),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.Inherits));

    public static bool GetActive(DependencyObject d) => (bool)d.GetValue(ActiveProperty);
    public static void SetActive(DependencyObject d, bool value) => d.SetValue(ActiveProperty, value);

    private static bool _active, _hooked;

    /// <summary>Apply to every open window, and to windows opened later (dialogs) when they load.</summary>
    public static void Set(bool active)
    {
        _active = active;
        if (!_hooked)
        {
            _hooked = true;
            EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent, new RoutedEventHandler((s, _) => { if (s is Window w) SetActive(w, _active); }));
        }
        if (Application.Current is null) return;
        foreach (Window w in Application.Current.Windows) SetActive(w, active);
    }
}
