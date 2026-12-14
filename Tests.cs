using System.Text.Json;
using System.Diagnostics;
sealed class TestWindow(string path) : MainWindow(path)
{
    internal readonly List<Step> Sent = [];
    internal int Runs;
    internal Action<CancellationToken> DuringPlay;
    protected override Task Replay(List<Step> steps, int runs, Rectangle desktop, CancellationToken token)
    {
        Runs = runs;
        DuringPlay?.Invoke(token);
        if (runs == 0 && !token.IsCancellationRequested) return Task.CompletedTask;
        if (token.IsCancellationRequested) return Task.FromCanceled(token);
        Macro.Run(steps, runs, default, Sent.Add, _ => { });
        return Task.CompletedTask;
    }
    internal void PlayShortcut(int id = 2)
    {
        var message = Message.Create(Handle, 0x312, id, 0);
        WndProc(ref message);
    }
}
static class Tests
{
    public static int Run()
    {
        var c = new Capture();
        c.Add("Left Down", new(0, 0), 1, true);
        c.Add("Left Up", new(0, 0), 2);
        c.Add("Left Down", new(-50, 50), 10);
        c.Add("Move", new(0, 50), 25);
        c.Add("Left Up", new(0, 50), 30);
        c.Add("Move", new(20, 30), 35);
        c.Add("Move", new(30, 40), 50);
        c.Add("Right Down", new(70, 80), 70);
        c.Add("Right Up", new(70, 80), 80);
        c.Finish();
        var rows = JsonSerializer.Deserialize<List<Step>>(JsonSerializer.Serialize(c.Rows));
        Macro.Validate(rows);
        Step[] expected = [new("Left Down",20,-50,50),new("Left Up",40,0,50),
                         new("Right Down",10,70,80),new("Right Up",0,70,80)];
        if (!rows.SequenceEqual(expected)) return 1;
        var legacy = Macro.ClicksOnly([new("Move",9,0,0),rows[0],rows[1] with {Delay=5},
            new("Move",15,20,30),new("Move",20,30,40),rows[2],rows[3]]);
        if (!legacy.SequenceEqual(expected)) return 8;
        rows = Macro.ClicksOnly(rows);
        List<Step> events = [];
        var sw = Stopwatch.StartNew();
        Macro.Run(rows, 2, default, events.Add, _ => throw new Exception());
        if (!events.SequenceEqual(rows.Concat(rows)) || sw.ElapsedMilliseconds < 140) return 2;
        using var stop = new CancellationTokenSource();
        string released = null;
        try
        {
            Macro.Run(rows, 0, stop.Token, s => { events.Add(s); if (events.Count == 13) stop.Cancel(); }, k => released = k);
        }
        catch (OperationCanceledException) { }
        if (released != "Left") return 3;
        try { Macro.Validate([rows[0]]); return 4; } catch (InvalidDataException) { }
        var held = new Capture();
        held.Add("X1 Down", new(-3, 4), uint.MaxValue - 2);
        held.Add("Middle Down", new(4, 5), 1);
        held.Finish();
        Macro.Validate(held.Rows);
        if (held.Rows.Count != 4 || held.Rows[0].Delay != 4 || Macro.Actions["X2 Up"].Data != 2) return 51;
        HashSet<string> releasedButtons = [];
        try
        {
            Macro.Run(held.Rows, 1, default, s => { if (s.Action == "Middle Down") throw new IOException(); }, k => releasedButtons.Add(k));
            return 52;
        }
        catch (IOException) { }
        if (!releasedButtons.SetEquals(["X1", "Middle"])) return 53;

        string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json");
        LocalJson.Write(path, rows);
        try { LocalJson.Write(path, typeof(Tests)); return 54; } catch (NotSupportedException) { }
        if (!LocalJson.Read<List<Step>>(path).SequenceEqual(rows)) return 55;
        File.WriteAllText(path, JsonSerializer.Serialize(new[] { Keys.Control | Keys.F16, Keys.Control | Keys.F17, Keys.Control | Keys.F18 }));
        using var window = new TestWindow(path) { Opacity = 0, ShowInTaskbar = false };
        window.Show();
        var bar = window.Controls.OfType<FlowLayoutPanel>().Single();
        var buttons = bar.Controls.OfType<Button>().ToDictionary(b => b.AccessibleName);
        if (!window.TopMost || !window.IsHandleCreated) return 42;
        bool CheckIcon(Button button, bool active, bool circle)
        {
            using var bmp = new Bitmap(button.Width, button.Height);
            button.DrawToBitmap(bmp, button.ClientRectangle);
            var center = bmp.GetPixel(button.Width / 2, button.Height / 2);
            int white = 0, outline = 0;
            for (int x = 5; x < button.Width - 5; x++)
                for (int y = 5; y < button.Height - 5; y++)
                {
                    var pixel = bmp.GetPixel(x, y);
                    if (pixel.R > 205 && pixel.G > 205 && pixel.B > 205) white++;
                    if (Math.Abs(pixel.GetBrightness() - center.GetBrightness()) > .12) outline++;
                }
            if (active) return white >= 3 && (circle ? center.R > 200 && center.G < 80 : center.G > center.R + 50);
            return outline >= 8 && Math.Abs(center.R - center.G) < 10 && button.ForeColor == bar.ForeColor;
        }
        var table = window.Controls.OfType<DataGridView>().Single();
        var loop = bar.Controls.OfType<RepeatToggle>().Single();
        var repeat = bar.Controls.OfType<Panel>().Single().Controls.OfType<NumericUpDown>().Single();
        if (!loop.Checked || loop.ForeColor.G <= loop.ForeColor.R || repeat.Visible ||
           buttons["Play"].Enabled || window.Sent.Count != 0) return 37;
        bool LayoutMatches()
        {
            Control[] expected = [buttons["Load File"],buttons["Save"],buttons["Record"],buttons["Play"],
                bar.Controls.OfType<Label>().Single(),repeat.Parent,loop,buttons["Hotkey settings"],buttons["Expand table"]];
            var visible = expected.Where(c => c.Visible).ToArray();
            return bar.Controls.Cast<Control>().SequenceEqual(expected) &&
                visible.Zip(visible.Skip(1), (a, b) => a.Right <= b.Left).All(ok => ok) &&
                expected[2].Left - expected[1].Right == expected[2].Margin.Left + expected[1].Margin.Right &&
                expected[7].Left - loop.Right == expected[7].Margin.Left + loop.Margin.Right &&
                expected[2].Margin.Left > expected[1].Margin.Left &&
                bar.Width - expected[8].Right == expected[8].Margin.Right;
        }
        if (!LayoutMatches()) return 39;
        loop.Checked = false;
        if (!LayoutMatches() || !repeat.Visible || !repeat.Enabled || repeat.Value != 1) return 38;
        var small = window.Size;
        var toggle = buttons["Expand table"];
        if (table.Visible || window.ClientSize.Height != bar.Height + window.Padding.Vertical) return 9;
        toggle.PerformClick();
        if (!table.Visible || table.Height <= 0 || window.Height <= small.Height || toggle.AccessibleName != "Collapse table") return 10;
        if (!LayoutMatches()) return 40;
        loop.Checked = true;
        if (!LayoutMatches() || !table.Visible) return 41;
        loop.Checked = false;
        using var saveDialog = MainWindow.RecordingDialog(true);
        using var openDialog = MainWindow.RecordingDialog(false);
        foreach (var dialog in new System.Windows.Forms.FileDialog[] { saveDialog, openDialog })
            if (!dialog.AddExtension || dialog.DefaultExt != "mouse" || dialog.FilterIndex != 1 ||
               dialog.Filter.Split('|')[1] != "*.mouse") return 47;
        if (!openDialog.Filter.Contains("*.macro.json")) return 48;
        var legacyFile = path + ".macro.json";
        var stem = Path.ChangeExtension(path, null);
        var file = stem + ".mouse";
        var pt = Screen.PrimaryScreen.Bounds.Location;
        File.WriteAllText(legacyFile, JsonSerializer.Serialize(new[] { new Step("Left Down", 1, pt.X, pt.Y), new Step("Left Up", 0, pt.X, pt.Y) }));
        window.LoadRecording(legacyFile);
        if (table.Columns.Count != 3 || !table.Columns[0].ReadOnly || table.Columns[2].HeaderText != "Coordinates") return 25;
        void Edit(int col, string text)
        {
            table.Focus();
            table.CurrentCell = table[col, 0];
            if (!table.IsCurrentCellInEditMode) table.BeginEdit(true);
            table.EditingControl.Text = text;
        }
        Edit(1, "-1");
        if (window.SaveRecording(file)) return 26;
        Edit(1, "12");
        Edit(2, "2, bad");
        if (window.SaveRecording(file)) return 27;
        Edit(2, "-42, -15");
        if (!window.SaveRecording(stem) || !File.Exists(file)) return 28;
        if (!window.SaveRecording(file) || File.Exists(file + ".mouse")) return 49;
        if (!window.SaveRecording(stem + ".MOUSE") || File.Exists(stem + ".MOUSE.mouse")) return 50;
        var saved = JsonSerializer.Deserialize<List<Step>>(File.ReadAllText(file));
        if (saved[0] != new Step("Left Down", 12, -42, -15)) return 29;
        window.LoadRecording(file);
        if (table[2, 0].Value.ToString() != "-42, -15") return 30;
        File.WriteAllText(legacyFile, "[null]");
        try { window.LoadRecording(legacyFile); return 56; } catch (InvalidDataException) { }
        if (table[2, 0].Value.ToString() != "-42, -15") return 57;
        Edit(2, $"{pt.X + 2}, {pt.Y + 3}");
        Edit(1, "bad");
        window.PlayShortcut();
        if (window.Sent.Count != 0) return 31;
        Edit(1, "7");
        window.PlayShortcut();
        if (window.Sent.Count != 2 || window.Sent[0] != new Step("Left Down", 7, pt.X + 2, pt.Y + 3)) return 32;
        File.Delete(file);
        File.Delete(legacyFile);
        toggle.PerformClick();
        if (table.Visible || window.Size != small || toggle.AccessibleName != "Expand table") return 11;
        foreach (bool dark in new[] { true, false, MainWindow.SystemDark() })
        {
            window.ApplyTheme(dark);
            if (!CheckIcon(buttons["Record"], false, true) || !CheckIcon(buttons["Play"], false, false)) return 43;
            var infinite = bar.Controls.OfType<RepeatToggle>().Single();
            var frame = bar.Controls.OfType<Panel>().Single();
            var count = frame.Controls.OfType<NumericUpDown>().Single();
            count.Value = 3;
            foreach (bool on in new[] { false, true, false })
            {
                infinite.Checked = on;
                if (count.Visible == on || count.Enabled == on || count.Value != 3 || infinite.Text != "\u221E") return 22;
                if (on ? infinite.ForeColor.G <= infinite.ForeColor.R : infinite.ForeColor != buttons["Play"].ForeColor) return 23;
                using var bmp = new Bitmap(bar.Width, bar.Height);
                bar.DrawToBitmap(bmp, bar.ClientRectangle);
                foreach (Control icon in bar.Controls)
                    if (icon.Visible && icon is ButtonBase or Panel && bmp.GetPixel(icon.Left, icon.Top + 5).ToArgb() != buttons["Play"].FlatAppearance.BorderColor.ToArgb()) return 24;

            }
            if ((window.BackColor.GetBrightness() < 0.5) != dark ||
               (table.DefaultCellStyle.BackColor.GetBrightness() < 0.5) != dark ||
               (buttons["Play"].ForeColor.GetBrightness() > 0.5) != dark) return 12;
        }
        if (buttons.Count != 6 || bar.Controls.Cast<Control>().Any(c => !bar.ClientRectangle.Contains(c.Bounds))) return 5;
        if (window.Tip(buttons["Record"]) != "Record (Ctrl+F16)" ||
           window.Tip(buttons["Play"]) != "Play (Ctrl+F17)" ||
           window.Tip(buttons["Hotkey settings"]) != "Hotkey settings") return 13;
        var play = buttons["Play"];
        if (buttons.ContainsKey("Stop") || play.ForeColor != bar.ForeColor) return 33;
        foreach (var mode in new[] { 0, 1, 2 })
        {
            bool active = false, canceled = false;
            window.DuringPlay = token =>
            {
                active = CheckIcon(play, true, false) && play.Enabled && play.ForeColor.G > play.ForeColor.R &&
                    window.Tip(play) == "Stop playback (Ctrl+F17)";
                if (mode == 1) play.PerformClick();
                if (mode >= 2) window.PlayShortcut(mode);
                canceled = token.IsCancellationRequested;
            };
            loop.Checked = mode == 2;
            if (mode == 2) window.PlayShortcut(); else play.PerformClick();
            if (mode == 2 && window.Runs != 0) return 46;
            if (!active || canceled != (mode != 0) || play.ForeColor != bar.ForeColor ||
                window.Tip(play) != "Play (Ctrl+F17)") return 34;
        }
        window.DuringPlay = null;
        window.PlayShortcut(1);
        if (!CheckIcon(buttons["Record"], true, true) || !window.Tip(buttons["Record"]).Contains("Stop recording")) return 35;
        window.PlayShortcut(1);
        if (!CheckIcon(buttons["Record"], false, true) || buttons["Record"].AccessibleName != "Record") return 36;
        var key = Keys.Control | Keys.Shift | Keys.F22;
        var second = Keys.Alt | Keys.F23;
        if (window.SaveKeys([key, second]) != null || !window.Tip(buttons["Record"]).Contains("F22")) return 14;
        if (window.SaveKeys([key, key]) == null || !window.Tip(buttons["Play"]).Contains("F23")) return 15;
        File.WriteAllText(path + ".other", JsonSerializer.Serialize(new Keys[3]));
        using (var other = new MainWindow(path + ".other") { Opacity = 0, ShowInTaskbar = false })
        {
            other.Show();
            if (other.SaveKeys([key, Keys.None]) == null) return 16;
            other.Close();
        }
        if (window.SaveKeys([Keys.None, key]) != null || window.Tip(buttons["Record"]) != "Record (Unassigned)") return 17;
        using (var editor = new ShortcutDialog([key, second], _ => null) { Opacity = 0, ShowInTaskbar = false })
        {
            editor.Show();
            if (editor.Controls.OfType<ShortcutField>().Count() != 2) return 45;
            var field = editor.Controls.OfType<ShortcutField>().First();
            editor.Controls.OfType<Button>().Single(b => b.AccessibleName == "Clear Record").PerformClick();
            if (field.Binding != Keys.None || field.Text != "Unassigned") return 20;
            editor.Close();
        }
        buttons["Record"].PerformClick();
        if (window.ActiveControl != buttons["Record"] || buttons["Record"].AccessibleName != "Stop recording") return 6;
        buttons["Record"].PerformClick();
        if (!buttons["Record"].Enabled || buttons["Record"].AccessibleName != "Record") return 7;
        window.Close();
        if (JsonSerializer.Deserialize<Keys[]>(File.ReadAllText(path)).Length != 2) return 44;
        File.WriteAllText(path, JsonSerializer.Serialize(new[] { Keys.None, key, second }));
        using var again = new MainWindow(path) { Opacity = 0, ShowInTaskbar = false };
        again.Show();
        var restored = again.Controls.OfType<FlowLayoutPanel>().Single().Controls.OfType<Button>().ToDictionary(b => b.AccessibleName);
        if (again.Tip(restored["Record"]) != "Record (Unassigned)" || !again.Tip(restored["Play"]).Contains("F22")) return 18;
        if (again.SaveKeys(new Keys[2]) != null) return 19;
        again.Close();
        using var cleared = new MainWindow(path) { Opacity = 0, ShowInTaskbar = false };
        cleared.Show();
        var icons = cleared.Controls.OfType<FlowLayoutPanel>().Single().Controls.OfType<Button>();
        if (icons.Count(b => cleared.Tip(b).EndsWith("(Unassigned)")) != 2) return 21;
        cleared.Close();
        File.Delete(path + ".other");
        File.Delete(path);
        return 0;
    }
}
