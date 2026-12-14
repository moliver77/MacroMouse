using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;

static class SingleInstance
{
    delegate bool Visitor(nint hwnd, nint data);
    [DllImport("user32")] static extern bool EnumWindows(Visitor visit, nint data);
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern bool SetProp(nint hwnd, string name, nint value);
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern nint GetProp(nint hwnd, string name);
    [DllImport("user32")] static extern bool IsIconic(nint hwnd);
    [DllImport("user32")] static extern bool IsWindowVisible(nint hwnd);
    [DllImport("user32")] static extern bool ShowWindowAsync(nint hwnd, int command);
    [DllImport("user32")] static extern bool SetForegroundWindow(nint hwnd);
    [DllImport("user32")] static extern nint GetLastActivePopup(nint hwnd);
    [DllImport("user32")] static extern uint GetWindowThreadProcessId(nint hwnd, out uint pid);
    [DllImport("user32")] static extern bool AllowSetForegroundWindow(uint pid);
    [DllImport("advapi32")] static extern bool OpenProcessToken(SafeProcessHandle process, uint access, out SafeAccessTokenHandle token);

    static readonly SecurityIdentifier User = WindowsIdentity.GetCurrent().User;
    static readonly string Identity = "MacroMouse.Main." + User.Value;
    static nint FindWindow()
    {
        nint found = 0;
        EnumWindows((hwnd, _) =>
        {
            if (GetProp(hwnd, Identity) == 0) return true;
            found = hwnd;
            return false;
        }, 0);
        return found;
    }
    static nint LegacyWindow()
    {
        using var self = Process.GetCurrentProcess();
        foreach (var p in Process.GetProcessesByName("MacroMouse"))
        {
            using (p) try
                {
                    if (p.Id == self.Id || p.SessionId != self.SessionId || p.MainWindowTitle != "MacroMouse") continue;
                    if (!OpenProcessToken(p.SafeHandle, 8, out var token)) continue;
                    using (token)
                    using (var owner = new WindowsIdentity(token.DangerousGetHandle()))
                        if (owner.User != User) continue;
                    var file = p.MainModule?.FileName;
                    if (file == null || !Path.GetFileName(file).Equals("MacroMouse.exe", StringComparison.OrdinalIgnoreCase)) continue;
                    var bin = new DirectoryInfo(AppContext.BaseDirectory);
                    while (bin != null && !bin.Name.Equals("bin", StringComparison.OrdinalIgnoreCase)) bin = bin.Parent;
                    if (!file.Equals(Environment.ProcessPath, StringComparison.OrdinalIgnoreCase) &&
                       (bin == null || !file.StartsWith(bin.FullName + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))) continue;
                    var handle = p.MainWindowHandle;
                    if (handle != 0) return handle;
                }
                catch (InvalidOperationException) { }
                catch (System.ComponentModel.Win32Exception) { }
                catch (ArgumentException) { }
        }
        return 0;
    }
    static void Activate(nint main)
    {
        GetWindowThreadProcessId(main, out var pid);
        if (pid != 0) AllowSetForegroundWindow(pid);
        if (IsIconic(main) || !IsWindowVisible(main))
        {
            ShowWindowAsync(main, IsIconic(main) ? 9 : 5);
            for (int i = 0; i < 100 && (IsIconic(main) || !IsWindowVisible(main)); i++) Thread.Sleep(10);
        }
        var popup = GetLastActivePopup(main);
        SetForegroundWindow(popup != 0 && IsWindowVisible(popup) ? popup : main);
    }
    public static int Run()
    {
        using var gate = new Mutex(false, @"Local\" + Identity);
        var clock = Stopwatch.StartNew();
        while (true)
        {
            try { if (gate.WaitOne(0)) break; }
            catch (AbandonedMutexException) { break; }
            var main = FindWindow();
            if (main != 0) { Activate(main); return 0; }
            if (clock.ElapsedMilliseconds > 15000) return 1;
            Thread.Sleep(25);
        }
        try
        {
            var old = LegacyWindow();
            if (old != 0) { Activate(old); return 0; }
            using var form = new MainWindow();
            form.HandleCreated += (_, _) => SetProp(form.Handle, Identity, 1);
            if (form.IsHandleCreated) SetProp(form.Handle, Identity, 1);
            Application.Run(form);
            return 0;
        }
        finally { gate.ReleaseMutex(); }
    }
}
