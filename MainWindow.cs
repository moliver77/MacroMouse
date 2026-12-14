using System.Runtime.InteropServices;

partial class MainWindow : Form
{
    readonly ToolTip tips = new();
    static ToolbarIcon Make(string name, string icon) => new()
    {
        AccessibleName = name,
        Text = icon,
        Font = new Font("Segoe MDL2 Assets", 12),
        Size = new(30, 30),
        Margin = new(1),
        FlatStyle = FlatStyle.Flat,
        UseVisualStyleBackColor = false
    };
    readonly ToolbarIcon record = Make("Record", "\uE7C8"), play = Make("Play", "\uE768"),
        load = Make("Load File", "\uE8E5"),
        save = Make("Save", "\uE74E"), toggle = Make("Expand table", "\uE70D");
    readonly NumericUpDown count = new()
    {
        AccessibleName = "Repeat count",
        Minimum = 1,
        Maximum = 1000000,
        BorderStyle = BorderStyle.None,
        Width = 68,
        Location = new(2, 6)
    };
    readonly Panel countFrame = new() { Size = new(72, 30), Margin = new(1) };
    readonly RepeatToggle forever = new()
    {
        Checked = true,
        Text = "\u221E",
        AccessibleName = "Repeat indefinitely",
        Appearance = Appearance.Button,
        FlatStyle = FlatStyle.Flat,
        Font = new Font("Segoe UI", 15),
        Margin = new(1),
        Size = new(30, 30),
        UseVisualStyleBackColor = false
    };
    Color activeGreen;
    void UpdateRepeat()
    {
        forever.ForeColor = forever.Checked ? activeGreen : bar.ForeColor;
        countFrame.Visible = !forever.Checked;
        if (Visible && countFrame.Parent != null) FitToolbar();
        count.Enabled = !forever.Checked && capture == null && cancel == null;
    }
    void FitToolbar()
    {
        int width = bar.Controls.Cast<Control>().Where(c => c.Visible)
            .Sum(c => c.Width + c.Margin.Horizontal);
        ClientSize = new(width + Padding.Horizontal, ClientSize.Height);
    }
    readonly FlowLayoutPanel bar = new() { Dock = DockStyle.Top, Height = 32, WrapContents = false };
    bool expanded;
    readonly DataGridView grid = new()
    {
        Dock = DockStyle.Fill,
        ReadOnly = false,
        VirtualMode = true,
        AllowUserToAddRows = false,
        AllowUserToDeleteRows = false,
        RowHeadersVisible = false,
        AllowUserToResizeRows = false,
        BackgroundColor = SystemColors.Window,
        AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
        ColumnHeadersHeight = 30
    };
    List<Step> rows = [];
    Capture capture;
    nint hook;
    readonly Win.Callback callback;
    CancellationTokenSource cancel;
    bool closing;
    readonly System.Windows.Forms.Timer refresh = new() { Interval = 100 };

    public MainWindow(string path = null)
    {
        settingsPath = path ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MacroMouse", "hotkeys.json");
        Text = "MacroMouse";
        TopMost = true;
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new(96, 96);
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        Padding = new(4);
        ClientSize = new(356, 40);
        countFrame.Controls.Add(count);
        countFrame.Paint += (_, e) => ControlPaint.DrawBorder(e.Graphics, countFrame.ClientRectangle,
            play.FlatAppearance.BorderColor, ButtonBorderStyle.Solid);
        tips.SetToolTip(forever, forever.AccessibleName);
        grid.Visible = false;
        record.Margin = keyboard.Margin = new Padding(7, 1, 1, 1);
        bar.Controls.AddRange([load,save,record,play,
            new Label(){Text="Repeat",AutoSize=true,Margin=new(5,8,0,0)},countFrame,forever,keyboard,toggle]);
        foreach (var b in bar.Controls.OfType<Button>()) tips.SetToolTip(b, b.AccessibleName);
        keyboard.Click += (_, _) => EditKeys();
        tips.ShowAlways = true;
        // Disabled buttons pass mouse messages to their parent.
        bar.MouseMove += (_, e) =>
        {
            var child = bar.GetChildAtPoint(e.Location);
            var text = child is Button { Enabled: false } ? Tip((Button)child) : "";
            if (tips.GetToolTip(bar) != text) tips.SetToolTip(bar, text);
        };
        toggle.Click += (_, _) =>
        {
            if (!CommitEdit()) return;
            expanded = !expanded;
            grid.Visible = expanded;
            toggle.Text = expanded ? "\uE70E" : "\uE70D";
            toggle.AccessibleName = expanded ? "Collapse table" : "Expand table";
            tips.SetToolTip(toggle, toggle.AccessibleName);
            ClientSize = new(ClientSize.Width, bar.Height + Padding.Vertical + (expanded ? LogicalToDeviceUnits(192) : 0));
            refresh.Enabled = expanded && capture != null;
            if (expanded) ShowRows();
        };
        grid.Columns.Add("action", "Action");
        grid.Columns.Add("delay", "Delay (ms)");
        grid.Columns.Add("coordinates", "Coordinates");
        grid.Columns[0].ReadOnly = true;
        grid.Columns[1].FillWeight = 85;
        grid.Columns[2].FillWeight = 115;
        grid.CellValidating += (sender, e) =>
        {
            if (!grid.IsCurrentCellInEditMode || e.ColumnIndex < 1) return;
            var cell = grid[e.ColumnIndex, e.RowIndex];
            e.Cancel = !TryEdit(rows[e.RowIndex], e.ColumnIndex, e.FormattedValue, out _);
            cell.ErrorText = e.Cancel ? EditError(e.ColumnIndex) : "";
        };
        grid.CellEndEdit += (_, e) => grid[e.ColumnIndex, e.RowIndex].ErrorText = "";
        grid.CellValuePushed += (_, e) =>
        {
            if (TryEdit(rows[e.RowIndex], e.ColumnIndex, e.Value, out var step)) rows[e.RowIndex] = step;
        };
        foreach (DataGridViewColumn col in grid.Columns) col.SortMode = DataGridViewColumnSortMode.NotSortable;
        grid.Columns[1].DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight;
        grid.CellValueNeeded += (_, e) =>
        {
            if (e.RowIndex < 0 || e.RowIndex >= rows.Count) return;
            var s = rows[e.RowIndex];
            e.Value = e.ColumnIndex switch { 0 => s.Action, 1 => s.Delay.ToString(), _ => $"{s.X}, {s.Y}" };
        };
        Controls.Add(grid);
        Controls.Add(bar);
        VisibleChanged += (_, _) => { if (Visible) FitToolbar(); };
        callback = Hook;
        refresh.Tick += (_, _) => { if (grid.RowCount != rows.Count) ShowRows(); };
        record.Click += (_, _) => { if (capture != null) Stop(); else Record(); };
        play.Click += async (_, _) => { if (cancel != null) Stop(); else await Play(); };
        forever.CheckedChanged += (_, _) => UpdateRepeat();
        save.Click += (_, _) => FileDialog(true);
        load.Click += (_, _) => FileDialog(false);
        UpdateControls();
    }
    [DllImport("dwmapi")]
    static extern int DwmSetWindowAttribute(nint hwnd, int attribute, ref int value, int size);
    internal static bool SystemDark() => !SystemInformation.HighContrast &&
        Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
            "AppsUseLightTheme", 1) is 0;
    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        ApplyTheme(SystemDark());
        LoadKeys();
    }
    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x312 && (int)m.WParam is >= 1 and <= 2)
        {
            int index = (int)m.WParam - 1;
            if (Enabled && bindings[index] != Keys.None)
            {
                var button = index == 0 ? record : play;
                if (button.Enabled && CommitEdit()) button.PerformClick();
            }
            return;
        }
        base.WndProc(ref m);
        if (m.Msg is 0x1A or 0x31A && IsHandleCreated && !IsDisposed) ApplyTheme(SystemDark());
    }
    internal void ApplyTheme(bool dark)
    {
        int value = dark ? 1 : 0;
        DwmSetWindowAttribute(Handle, 20, ref value, sizeof(int));
        bool contrast = SystemInformation.HighContrast;
        var surface = dark ? Color.FromArgb(32, 32, 32) : contrast ? SystemColors.Control : Color.FromArgb(243, 243, 243);
        var field = dark ? Color.FromArgb(43, 43, 43) : contrast ? SystemColors.Window : Color.White;
        var ink = dark ? Color.WhiteSmoke : contrast ? SystemColors.WindowText : Color.FromArgb(26, 26, 26);
        var edge = dark ? Color.FromArgb(57, 57, 57) : contrast ? SystemColors.ControlDark : Color.LightGray;
        BackColor = bar.BackColor = surface;
        ForeColor = bar.ForeColor = count.ForeColor = forever.ForeColor = ink;
        countFrame.BackColor = count.BackColor = field;
        foreach (var label in bar.Controls.OfType<Label>())
        {
            label.ForeColor = ink;
            label.BackColor = surface;
        }
        forever.BackColor = field;
        forever.FlatAppearance.BorderColor = edge;
        activeGreen = dark ? Color.FromArgb(87, 219, 136) : Color.FromArgb(0, 125, 56);
        foreach (var b in bar.Controls.OfType<Button>())
        {
            b.FlatAppearance.BorderColor = edge;
            b.BackColor = field;
            b.ForeColor = ink;
        }
        play.ForeColor = cancel != null ? activeGreen : ink;
        UpdateRepeat();
        countFrame.Invalidate();
        grid.EnableHeadersVisualStyles = false;
        grid.BackgroundColor = grid.DefaultCellStyle.BackColor = field;
        grid.ColumnHeadersDefaultCellStyle.BackColor = surface;
        grid.ColumnHeadersDefaultCellStyle.ForeColor = grid.DefaultCellStyle.ForeColor = ink;
        grid.GridColor = edge;
    }
    protected override void Dispose(bool disposing)
    {
        if (disposing) { tips.Dispose(); refresh.Dispose(); }
        base.Dispose(disposing);
    }
    void ShowRows()
    {
        if (grid.RowCount != rows.Count)
        {
            grid.RowCount = rows.Count;
            if (grid.Visible && rows.Count > 0) grid.FirstDisplayedScrollingRowIndex = Math.Max(0, rows.Count - grid.DisplayedRowCount(false));
        }
        grid.Invalidate();
    }
    void UpdateControls()
    {
        bool busy = capture != null || cancel != null;
        keyboard.Enabled = load.Enabled = forever.Enabled = grid.Enabled = !busy;
        record.Enabled = cancel == null;
        record.Active = capture != null;
        play.Active = cancel != null;
        save.Enabled = !busy && rows.Count > 0;
        play.Enabled = capture == null && rows.Count > 0;
        play.ForeColor = cancel == null ? bar.ForeColor : activeGreen;
        UpdateRepeat();
        RefreshTips();
        if (busy) (capture != null ? record : play).Focus();
    }
    nint Hook(int code, nint message, nint data)
    {
        if (code >= 0 && message != 512 && capture != null)
        {
            var m = Marshal.PtrToStructure<Win.Mouse>(data);
            string x = m.Data >> 16 == 1 ? "X1" : "X2";
            string action = (int)message switch
            {
                513 => "Left Down",
                514 => "Left Up",
                516 => "Right Down",
                517 => "Right Up",
                519 => "Middle Down",
                520 => "Middle Up",
                523 => x + " Down",
                524 => x + " Up",
                _ => null
            };
            if (action != null && (m.Flags & 1) == 0)
            {
                bool own = action.EndsWith(" Down") && Win.GetAncestor(Win.WindowFromPoint(m.Pt), 2) == Handle;
                capture.Add(action, m.Pt, m.Time, own);
            }
        }
        return Win.CallNextHookEx(0, code, message, data);
    }
    static string EditError(int column) => column == 1 ? "Enter whole milliseconds from 0 to 4294967295." :
        "Enter two whole numbers, e.g. -100, 250.";
    static bool TryEdit(Step old, int column, object value, out Step step)
    {
        step = old;
        string text = value?.ToString() ?? "";
        if (column == 1 && uint.TryParse(text, out var delay))
        {
            step = old with { Delay = delay };
            return true;
        }
        var parts = text.Split(',');
        if (column != 2 || parts.Length != 2 || !int.TryParse(parts[0], out var x) || !int.TryParse(parts[1], out var y)) return false;
        step = old with { X = x, Y = y };
        return true;
    }
    bool CommitEdit()
    {
        if (!grid.IsCurrentCellInEditMode) return true;
        var cell = grid.CurrentCell;
        if (!TryEdit(rows[cell.RowIndex], cell.ColumnIndex, grid.EditingControl.Text, out var step))
        {
            cell.ErrorText = EditError(cell.ColumnIndex);
            return false;
        }
        if (!grid.EndEdit()) return false;
        rows[cell.RowIndex] = step;
        return true;
    }
    void Record()
    {
        if (!CommitEdit()) return;
        hook = Win.SetWindowsHookExW(14, callback, Win.GetModuleHandleW(0), 0);
        if (hook == 0) { MessageBox.Show(this, "Windows could not start recording."); return; }
        capture = new();
        rows = capture.Rows;
        ShowRows();
        UpdateControls();
        refresh.Enabled = expanded;
    }
    void Stop()
    {
        cancel?.Cancel();
        if (capture == null) return;
        Win.UnhookWindowsHookEx(hook);
        refresh.Stop();
        capture.Finish();
        capture = null;
        ShowRows();
        UpdateControls();
    }
    protected virtual Task Replay(List<Step> steps, int runs, Rectangle desktop, CancellationToken token) =>
        Task.Run(() => Macro.Run(steps, runs, token, s => Win.Send(s, desktop), Win.Release));
    static bool OnScreen(Step s, Rectangle[] screens)
    {
        foreach (var screen in screens) if (screen.Contains(s.X, s.Y)) return true;
        return false;
    }
    async Task Play()
    {
        if (!CommitEdit()) return;
        var screens = Screen.AllScreens.Select(s => s.Bounds).ToArray();
        if (rows.Exists(s => !OnScreen(s, screens)))
        {
            MessageBox.Show(this, "Some positions are outside the connected screens."); return;
        }
        var desktop = SystemInformation.VirtualScreen;
        int runs = forever.Checked ? 0 : (int)count.Value;
        cancel = new();
        UpdateControls();
        try
        {
            await Replay(rows, runs, desktop, cancel.Token);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { MessageBox.Show(this, ex.Message); }
        finally
        {
            cancel.Dispose();
            cancel = null;
            UpdateControls();
            if (closing) Close();
        }
    }
    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (cancel != null) closing = e.Cancel = true;
        Stop();
        base.OnFormClosing(e);
    }
    internal bool SaveRecording(string path)
    {
        if (!CommitEdit()) return false;
        if (!Path.HasExtension(path)) path += ".mouse";
        LocalJson.Write(path, rows);
        return true;
    }
    internal void LoadRecording(string path)
    {
        rows = Macro.ClicksOnly(LocalJson.Read<List<Step>>(path));
        ShowRows();
        UpdateControls();
    }
    internal static System.Windows.Forms.FileDialog RecordingDialog(bool writing)
    {
        System.Windows.Forms.FileDialog dialog = writing ? new SaveFileDialog() : new OpenFileDialog();
        dialog.Filter = "MacroMouse recordings (*.mouse)|*.mouse";
        if (!writing) dialog.Filter += "|Legacy recordings (*.macro.json)|*.macro.json|All files (*.*)|*.*";
        dialog.DefaultExt = "mouse";
        dialog.AddExtension = true;
        return dialog;
    }
    void FileDialog(bool writing)
    {
        if (!CommitEdit()) return;
        using var dialog = RecordingDialog(writing);
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            if (writing) SaveRecording(dialog.FileName);
            else LoadRecording(dialog.FileName);
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message); }
    }
    [STAThread]
    static int Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
#pragma warning disable WFO5001
        Application.SetColorMode(SystemColorMode.System);
#pragma warning restore WFO5001
        if (args.Contains("--test")) return Tests.Run();
        return SingleInstance.Run();
    }
}
