using System.Runtime.InteropServices;

sealed class ShortcutField : TextBox
{
    public Keys Binding { get; private set; }
    public void Set(Keys key)
    {
        Binding = key;
        Text = Display(key);
    }
    public static string Display(Keys key) => key == Keys.None ? "Unassigned" : new KeysConverter().ConvertToString(key);
    public static bool Valid(Keys key)
    {
        var code = key & Keys.KeyCode;
        return key == Keys.None || ((key & ~(Keys.Control | Keys.Shift | Keys.Alt | Keys.KeyCode)) == 0 &&
            (code is >= Keys.F1 and <= Keys.F24 ||
             ((key & (Keys.Control | Keys.Alt)) != 0 &&
              code is >= Keys.A and <= Keys.Z or >= Keys.D0 and <= Keys.D9 or >= Keys.NumPad0 and <= Keys.NumPad9)));
    }
    protected override bool ProcessCmdKey(ref Message msg, Keys key)
    {
        if (key is Keys.Tab or (Keys.Shift | Keys.Tab) or Keys.Escape or Keys.Enter or (Keys.Alt | Keys.F4))
            return base.ProcessCmdKey(ref msg, key);
        if (key is Keys.Delete or Keys.Back) Set(Keys.None);
        else if (Valid(key)) Set(key);
        return true;
    }
}

sealed class ShortcutDialog : Form
{
    readonly ShortcutField[] fields = new ShortcutField[MainWindow.ActionNames.Length];
    public ShortcutDialog(Keys[] keys, Func<Keys[], string> apply)
    {
        Text = "Global hotkeys";
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new(96, 96);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        MaximizeBox = MinimizeBox = ShowInTaskbar = false;
        ClientSize = new(312, 160);
        var names = MainWindow.ActionNames;
        Controls.Add(new Label { Text = "Press a function key or use Ctrl or Alt with a letter or number.", Bounds = new(10, 8, 294, 36) });
        for (int i = 0; i < names.Length; i++)
        {
            int y = 47 + i * 32;
            var field = fields[i] = new() { ReadOnly = true, AccessibleName = names[i], Bounds = new(70, y, 164, 24) };
            field.Set(keys[i]);
            var clear = new Button { Text = "Clear", AccessibleName = "Clear " + names[i], Bounds = new(240, y - 1, 62, 26) };
            clear.Click += (_, _) => field.Set(Keys.None);
            Controls.AddRange([new Label { Text = names[i], Bounds = new(10, y + 3, 60, 21) }, field, clear]);
        }
        var ok = new Button { Text = "Save", Bounds = new(150, 120, 72, 28) };
        var cancel = new Button { Text = "Cancel", Bounds = new(230, 120, 72, 28), DialogResult = DialogResult.Cancel };
        Controls.AddRange([ok, cancel]);
        AcceptButton = ok;
        CancelButton = cancel;
        ok.Click += (_, _) =>
        {
            var error = apply(fields.Select(f => f.Binding).ToArray());
            if (error == null) DialogResult = DialogResult.OK;
            else MessageBox.Show(this, error, Text);
        };
    }
}

partial class MainWindow
{
    [DllImport("user32")] static extern bool RegisterHotKey(nint h, int id, uint modifiers, uint key);
    [DllImport("user32")] static extern bool UnregisterHotKey(nint h, int id);
    readonly Button keyboard = Make("Hotkey settings", "\uE765");
    readonly string settingsPath;
    Keys[] bindings = new Keys[ActionNames.Length];
    internal static readonly string[] ActionNames = ["Record", "Play"];
    internal string Tip(Button button) => tips.GetToolTip(button);

    void RefreshTips()
    {
        Button[] buttons = [record, play];
        for (int i = 0; i < buttons.Length; i++)
        {
            bool active = i == 0 ? capture != null : cancel != null;
            buttons[i].AccessibleName = active ? (i == 0 ? "Stop recording" : "Stop playback") : ActionNames[i];
            var text = buttons[i].AccessibleName + " (" + ShortcutField.Display(bindings[i]) + ")";
            tips.SetToolTip(buttons[i], text);
            buttons[i].AccessibleDescription = text;
        }
    }
    void ReleaseKeys()
    {
        for (int i = 0; i < bindings.Length; i++) if (bindings[i] != Keys.None) UnregisterHotKey(Handle, i + 1);
    }
    protected override void OnHandleDestroyed(EventArgs e)
    {
        ReleaseKeys();
        base.OnHandleDestroyed(e);
    }
    string RegisterKeys(Keys[] keys)
    {
        List<string> failed = [];
        bindings = new Keys[ActionNames.Length];
        for (int i = 0; i < keys.Length; i++)
        {
            var k = keys[i];
            if (k == Keys.None) continue;
            uint mods = 0x4000u | (k.HasFlag(Keys.Alt) ? 1u : 0) | (k.HasFlag(Keys.Control) ? 2u : 0) | (k.HasFlag(Keys.Shift) ? 4u : 0);
            if (RegisterHotKey(Handle, i + 1, mods, (uint)(k & Keys.KeyCode))) bindings[i] = k;
            else failed.Add(ActionNames[i] + " (" + ShortcutField.Display(k) + ")");
        }
        RefreshTips();
        return failed.Count == 0 ? null : "Hotkey unavailable or reserved by Windows: " + string.Join(", ", failed);
    }
    void LoadKeys()
    {
        try
        {
            Keys[] saved = File.Exists(settingsPath) ? LocalJson.Read<Keys[]>(settingsPath)
                : [Keys.Control | Keys.R, Keys.Control | Keys.P];
            if (saved?.Length == 3) saved = saved[..2];
            if (saved?.Length != 2 || !saved.All(ShortcutField.Valid)) throw new InvalidDataException("Invalid hotkey settings.");
            var error = RegisterKeys(saved);
            if (error != null) BeginInvoke(() => MessageBox.Show(this, error, "Global hotkeys"));
        }
        catch (Exception ex)
        {
            RefreshTips();
            BeginInvoke(() => MessageBox.Show(this, ex.Message, "Global hotkeys"));
        }
    }
    internal string SaveKeys(Keys[] keys)
    {
        if (keys.Length != 2 || !keys.All(ShortcutField.Valid)) return "Invalid shortcut.";
        if (keys.Where(k => k != Keys.None).GroupBy(k => k).Any(g => g.Count() > 1)) return "Choose a different shortcut for each action.";
        var old = bindings;
        ReleaseKeys();
        var error = RegisterKeys(keys);
        if (error == null)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(settingsPath));
                LocalJson.Write(settingsPath, keys);
                return null;
            }
            catch (Exception ex) { error = ex.Message; }
        }
        ReleaseKeys();
        return (error + " " + RegisterKeys(old)).Trim();
    }
    void EditKeys()
    {
        var previous = bindings;
        ReleaseKeys();
        using var dialog = new ShortcutDialog(previous, keys =>
        {
            var error = SaveKeys(keys);
            if (error != null) ReleaseKeys();
            return error;
        });
        if (dialog.ShowDialog(this) != DialogResult.OK)
        {
            var error = RegisterKeys(previous);
            if (error != null) MessageBox.Show(this, error, "Global hotkeys");
        }
    }
}
