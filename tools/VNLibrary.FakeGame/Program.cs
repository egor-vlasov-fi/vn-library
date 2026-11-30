using System.Diagnostics;
using System.Windows.Forms;

// FakeGame [--handoff] [--seconds N] [--nowindow N]
//   --handoff   start a copy of itself (without --handoff) and exit at once, like a launcher stub
//   --seconds N close the window after N seconds (default: stay open until closed)
//   --nowindow N exit after N seconds without ever showing a window (a crash / untracked hand-off)
static string? Opt(string[] v, string n) { int i = Array.IndexOf(v, n); return i >= 0 && i + 1 < v.Length ? v[i + 1] : null; }

var a = args;
if (a.Contains("--handoff"))
{
    var rest = string.Join(" ", a.Where(x => x != "--handoff"));
    Process.Start(new ProcessStartInfo(Environment.ProcessPath!, rest) { UseShellExecute = false })?.Dispose();
    return;
}
if (Opt(a, "--nowindow") is { } nw) { Thread.Sleep(TimeSpan.FromSeconds(double.Parse(nw))); return; }

ApplicationConfiguration.Initialize();
var f = new Form { Text = "VN Library test game", Width = 640, Height = 360, StartPosition = FormStartPosition.Manual, Left = 4200, Top = 1300,
    BackColor = System.Drawing.Color.FromArgb(30, 20, 40) };
f.Controls.Add(new Label { Text = "VN Library test game", ForeColor = System.Drawing.Color.White, AutoSize = true, Left = 24, Top = 24, Font = new System.Drawing.Font("Segoe UI", 20) });
if (Opt(a, "--seconds") is { } s)
{
    var t = new System.Windows.Forms.Timer { Interval = (int)(double.Parse(s) * 1000) };
    t.Tick += (_, _) => f.Close();
    t.Start();
}
Application.Run(f);
