import pathlib, sys

def cut(path, start_marker, end_marker):
    p = pathlib.Path(path)
    s = p.read_text(encoding="utf-8-sig")
    a = s.find(start_marker)
    b = s.find(end_marker, a + 1)
    if a < 0 or b < 0 or s.count(start_marker) != 1:
        sys.exit(f"{path}: markers not found ({a}, {b})")
    s = s[:a] + s[b:]
    p.write_text(s, encoding="utf-8-sig")

root = r"C:\Claude Projects\VN\src\VNLibrary"
# V143Profile.cs: the avatar pickers (OpenAvatarSheet .. SetAvatarFrom) move to MainWindow.V1441Profile.cs; ResetAvatar stays
cut(root + r"\MainWindow.V143Profile.cs", "    private void OpenAvatarSheet()", "    private void ResetAvatar(string how)")
# ProfileSky.cs: the background pickers (OpenBackgroundSheet .. SetProfileBackground) move too; Recently removed stays
cut(root + r"\MainWindow.ProfileSky.cs", "    private void OpenBackgroundSheet(string? focusKey = null)", "    // ---------- Recently removed (with Restore) ----------")
print("ok")
