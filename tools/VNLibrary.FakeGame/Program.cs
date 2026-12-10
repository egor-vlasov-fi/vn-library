using System.Diagnostics;
using System.Windows.Forms;

// FakeGame [--handoff] [--seconds N] [--nowindow N] [--topmost] [--rect x,y,w,h] [--linger N] [--hang N] [--retop] [--title T] [--delay N]
//   --handoff   start a copy of itself (without --handoff) and exit at once, like a launcher stub
//   --seconds N close the window after N seconds (default: stay open until closed)
//   --nowindow N exit after N seconds without ever showing a window (a crash / untracked hand-off)
// v1.38 (focus and stacking checks):
//   --topmost   an always-on-top window, like a fullscreen visual-novel engine
//   --retop     put itself back on top every 300 ms (a game that insists)
//   --rect      window position and size in pixels
//   --linger N  after the window closes, the process stays alive N seconds (a game that exits slowly)
//   --hang N    after N seconds the UI thread stops pumping messages for good (a game that stops responding)
//   --delay N   show the window only after N seconds (a slow start)
//   --title T   window title
static string? Opt(string[] v, string n) { int i = Array.IndexOf(v, n); return i >= 0 && i + 1 < v.Length ? v[i + 1] : null; }

var a = args;
if (a.Contains("--handoff"))
{
    var rest = string.Join(" ", a.Where(x => x != "--handoff"));
    Process.Start(new ProcessStartInfo(Environment.ProcessPath!, rest) { UseShellExecute = false })?.Dispose();
    return;
}
if (Opt(a, "--nowindow") is { } nw) { Thread.Sleep(TimeSpan.FromSeconds(double.Parse(nw))); return; }
if (Opt(a, "--delay") is { } dl) Thread.Sleep(TimeSpan.FromSeconds(double.Parse(dl)));

ApplicationConfiguration.Initialize();
int[] rc = Opt(a, "--rect")?.Split(',').Select(int.Parse).ToArray() ?? [4200, 1300, 640, 360];
var f = new Form { Text = Opt(a, "--title") ?? "VN Library test game", StartPosition = FormStartPosition.Manual, Left = rc[0], Top = rc[1], Width = rc[2], Height = rc[3],
    BackColor = System.Drawing.Color.FromArgb(30, 20, 40), TopMost = a.Contains("--topmost") };
if (a.Contains("--rect")) f.FormBorderStyle = FormBorderStyle.None;
f.Controls.Add(new Label { Text = f.Text, ForeColor = System.Drawing.Color.White, AutoSize = true, Left = 24, Top = 24, Font = new System.Drawing.Font("Segoe UI", 20) });
if (Opt(a, "--seconds") is { } s)
{
    var t = new System.Windows.Forms.Timer { Interval = (int)(double.Parse(s) * 1000) };
    t.Tick += (_, _) => f.Close();
    t.Start();
}
if (a.Contains("--retop"))
{
    var t = new System.Windows.Forms.Timer { Interval = 300 };
    t.Tick += (_, _) => { f.TopMost = false; f.TopMost = true; };
    t.Start();
}
if (Opt(a, "--hang") is { } hg)
{
    var t = new System.Windows.Forms.Timer { Interval = (int)(double.Parse(hg) * 1000) };
    t.Tick += (_, _) => Thread.Sleep(Timeout.Infinite);
    t.Start();
}
Application.Run(f);
if (Opt(a, "--linger") is { } lg) Thread.Sleep(TimeSpan.FromSeconds(double.Parse(lg)));
