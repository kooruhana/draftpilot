using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;
using DraftPilot;

internal static class WindowChecks
{
    [DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr handle, int message, IntPtr wParam, IntPtr lParam);
    private const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;
    private static T ControlField<T>(PickWindow window, string name) { return (T)typeof(PickWindow).GetField(name, Private).GetValue(window); }

    private static async Task Until(Func<bool> condition, string description)
    {
        var elapsed = Stopwatch.StartNew();
        while (!condition())
        {
            if (elapsed.Elapsed > TimeSpan.FromSeconds(35)) throw new Exception("Timeout: " + description);
            await Task.Delay(50);
        }
    }

    internal static void Run(string directory)
    {
        var storage = new LocalData(directory);
        var prefs = storage.ReadPreferences();
        prefs.role = "MIDDLE";
        storage.SavePreferences(prefs);
        Exception failed = null;
        Application.EnableVisualStyles();
        var startup = Stopwatch.StartNew();
        using (var window = new PickWindow(storage) { Opacity = 0, ShowInTaskbar = false })
        {
            window.Shown += async (sender, args) =>
            {
                try
                {
                    var grid = ControlField<DataGridView>(window, "grid");
                    var search = ControlField<TextBox>(window, "search");
                    if (!search.Focused) throw new Exception("Search not focused at first show");
                    Console.WriteLine("Window construction to initial search focus: {0} ms", startup.ElapsedMilliseconds);
                    var options = ControlField<ListBox>(window, "suggestions");
                    var roles = ControlField<Button[]>(window, "roleButtons");
                    var poolOnly = ControlField<CheckBox>(window, "poolOnly");
                    var status = ControlField<Label>(window, "status");
                    await Until(() => grid.Rows.Count > 1, "cold start");
                    search.Text = "阿狸";
                    if (!(options.SelectedItem is Champion) || ((Champion)options.SelectedItem).Id != "103")
                        throw new Exception("Chinese search");
                    typeof(Control).GetMethod("OnKeyDown", Private).Invoke(search, new object[] { new KeyEventArgs(Keys.Enter) });
                    await Until(() => grid.Rows.Cast<DataGridViewRow>().Any(r => Equals(r.Cells["direction"].Value, "好打")), "matchup grid");
                    await Until(() => grid.Rows.Cast<DataGridViewRow>().Any(r => Equals(r.Tag, "134") &&
                        !Equals(r.Cells["matchup"].Value, "—") && !Equals(r.Cells["games"].Value, "—")), "Syndra guide stats against Ahri");
                    var art = ControlField<ChampionArt>(window, "art");
                    if (art.Face("103") == null || art.Banner("103") == null || grid.Columns["matchup"].DefaultCellStyle.Font.Italic)
                        throw new Exception("Champion art or rate font");
                    using (var screen = new System.Drawing.Bitmap(window.Width, window.Height))
                    {
                        window.DrawToBitmap(screen, window.ClientRectangle);
                        screen.Save(Path.Combine(directory, "matchup.png"));
                    }
                    var toggle = ControlField<Button>(window, "languageButton");
                    var syndra = grid.Rows.Cast<DataGridViewRow>().Single(r => Equals(r.Tag, "134"));
                    var rate = syndra.Cells["matchup"].Value;
                    toggle.PerformClick();
                    syndra = grid.Rows.Cast<DataGridViewRow>().Single(r => Equals(r.Tag, "134"));
                    if (roles[2].Text != "Mid" || grid.Columns["champion"].HeaderText != "Champion" ||
                        !Equals(syndra.Cells["champion"].Value, "Syndra") || !Equals(rate, syndra.Cells["matchup"].Value) ||
                        storage.ReadPreferences().language != "en" || toggle.Text != "中文")
                        throw new Exception("English switch and persistence");
                    using (var screen = new System.Drawing.Bitmap(window.Width, window.Height))
                    {
                        window.DrawToBitmap(screen, window.ClientRectangle);
                        screen.Save(Path.Combine(directory, "matchup-en.png"));
                    }
                    toggle.PerformClick();
                    if (storage.ReadPreferences().language != "zh" || roles[2].Text != "中路")
                        throw new Exception("Switch back to Chinese");
                    var first = grid.Rows[0];
                    if (!Equals(first.Cells["direction"].Value, "好打") || first.Cells["matchup"].Value.ToString() == "—")
                        throw new Exception("Recommendation direction");
                    var newFavorite = (string)first.Tag;
                    typeof(DataGridView).GetMethod("OnCellClick", Private).Invoke(grid,
                        new object[] { new DataGridViewCellEventArgs(0, 0) });
                    poolOnly.Checked = true;
                    if (grid.Rows.Count != 1 || (string)grid.Rows[0].Tag != newFavorite) throw new Exception("Favorite filter");
                    poolOnly.Checked = false;
                    typeof(Control).GetMethod("OnKeyDown", Private).Invoke(search, new object[] { new KeyEventArgs(Keys.Back) });
                    roles[0].PerformClick();
                    roles[1].PerformClick();
                    roles[2].PerformClick();
                    await Task.Delay(250);
                    if (grid.Columns["matchup"].Visible || storage.ReadPreferences().role != "MIDDLE" ||
                        grid.Rows.Count <= 1 || (string)grid.Rows[0].Tag != newFavorite) throw new Exception("Rapid role changes");
                    if (!status.Text.Contains("Ctrl+Shift+F")) throw new Exception("Hotkey unavailable");
                    var samples = new long[8];
                    for (int i = 0; i < samples.Length; i++)
                    {
                        window.Hide();
                        var restore = Stopwatch.StartNew();
                        SendMessage(window.Handle, 0x0312, (IntPtr)1, IntPtr.Zero);
                        if (!window.Visible || !search.Focused) throw new Exception("Hotkey did not focus search");
                        samples[i] = restore.ElapsedMilliseconds;
                    }
                    Array.Sort(samples);
                    Console.WriteLine("Cached WM_HOTKEY to search focus (8 runs): median {0} ms, max {1} ms", samples[4], samples[7]);
                    if (!storage.ReadPreferences().Pool("MIDDLE").Contains(newFavorite) || storage.ReadPage("MIDDLE", "103") == null ||
                        storage.ReadPage("MIDDLE", "103", true) == null)
                        throw new Exception("Restart data");
                    Console.WriteLine("PASS WinForms cold load, Chinese search, matchup, favorites, rapid switches, tray restore focus and disk cache");
                }
                catch (Exception error) { failed = error; }
                finally
                {
                    typeof(PickWindow).GetField("exiting", Private).SetValue(window, true);
                    window.Close();
                }
            };
            Application.Run(window);
        }
        if (failed != null) throw new Exception("Window check failed", failed);
    }
}
