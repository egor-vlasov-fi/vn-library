using System.Reflection;
using System.Windows.Media;
using VNLibrary.Core;

namespace VNLibrary;

public partial class MainWindow
{
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool GetKeyboardState(byte[] state);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool SetKeyboardState(byte[] state);

    /// <summary>
    /// v1.65 verification: the UI thread's own state of the left button (what GetKeyState reports to WPF), so a posted WM_LBUTTONDOWN /
    /// UP pair acts like a real press on the isolated desktop. Posted messages leave that state "up", and WPF then treats the press as
    /// already released (a Button never clicks). Only the test window's thread is affected; nothing is injected into the system.
    /// </summary>
    private void DebugLeftButtonState(bool down)
    {
        var st = new byte[256];
        if (!GetKeyboardState(st)) return;
        st[0x01] = (byte)(down ? 0x80 : 0); // VK_LBUTTON
        SetKeyboardState(st);
        Log.Info($"Debug lbutton: thread state {(down ? "down" : "up")}");
    }

    /// <summary>
    /// v1.65 verification: whether WPF is in animation mode now (a CompositionTarget.Rendering handler or a running animation clock). In
    /// that mode each frame waits for an Input-priority marker that WPF holds back while real mouse input is pending: the v1.64 carousel
    /// hitch. Read through reflection (MediaContext is internal); "?" when this WPF has other field names.
    /// </summary>
    private string DescribeAnimationMode()
    {
        try
        {
            var asm = typeof(Visual).Assembly;
            var mcType = asm.GetType("System.Windows.Media.MediaContext");
            var mc = mcType?.GetMethod("From", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public, [typeof(System.Windows.Threading.Dispatcher)])?.Invoke(null, [Dispatcher]);
            if (mc is null) return "? (no MediaContext)";
            string handlers = mcType!.GetField("_rendering", BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(mc) is Delegate d
                ? string.Join(", ", d.GetInvocationList().Select(x => $"{x.Method.DeclaringType?.Name}.{x.Method.Name}"))
                : "none";
            var tm = mcType.GetProperty("TimeManager", BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(mc);
            string clocks = "?";
            if (tm?.GetType().GetField("_timeManagerClock", BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(tm) is System.Windows.Media.Animation.Clock root)
            {
                int active = 0; var names = new List<string>();
                void Walk(System.Windows.Media.Animation.Clock c)
                {
                    if (c is System.Windows.Media.Animation.ClockGroup g) { foreach (var ch in g.Children) Walk(ch); return; }
                    if (c.CurrentState == System.Windows.Media.Animation.ClockState.Active && !(c.IsPaused)) { active++; if (names.Count < 6) names.Add($"{c.Timeline.GetType().Name} {c.Timeline.Duration}{(c.Timeline.RepeatBehavior.HasDuration || c.Timeline.RepeatBehavior == System.Windows.Media.Animation.RepeatBehavior.Forever ? " repeat" : "")}"); }
                }
                Walk(root);
                clocks = $"{active} active animation clock(s){(names.Count > 0 ? ": " + string.Join("; ", names) : "")}";
            }
            return $"Rendering handlers [{handlers}]; {clocks}";
        }
        catch (Exception ex) { return $"? ({ex.GetType().Name}: {ex.Message})"; }
    }
}
