patch('Views/SettingsWindow.xaml.cs', [
('''                // From the sidebar, Right enters the open section at its first control.''',
 '''                // v1.29: Up from Done goes back to the last control of the open section (never into the sidebar, which would switch sections).
                if (cmd == Core.Input.NavCommand.Up && ReferenceEquals(f, DoneButton) && LastControl() is { } back)
                {
                    PadNavigator.SetFocus(back);
                    Reveal(back);
                    return true;
                }
                // From the sidebar, Right enters the open section at its first control.'''),
])
