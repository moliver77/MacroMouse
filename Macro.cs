using System.Diagnostics;
using System.Runtime.InteropServices;

record Step(string Action, long Delay, int X, int Y);

class Capture
{
    public readonly List<Step> Rows = [];
    readonly HashSet<string> held = [];
    uint last;
    public void Add(string action, Point p, uint time, bool own = false)
    {
        if (!Macro.Actions.TryGetValue(action, out var button)) return;
        if (button.Down ? own || !held.Add(button.Button) : !held.Remove(button.Button)) return;
        if (Rows.Count > 0) Rows[^1] = Rows[^1] with { Delay = unchecked(time - last) };
        last = time;
        Rows.Add(new(action, 0, p.X, p.Y));
    }
    public void Finish()
    {
        foreach (var key in held.ToArray()) Add(key + " Up", new(Rows[^1].X, Rows[^1].Y), last);
    }
}

static class Macro
{
    // Decode each action once. The file format keeps the original action names.
    internal readonly record struct ButtonEvent(string Button, bool Down, uint Flags, uint Data);
    internal static readonly Dictionary<string, ButtonEvent> Actions = BuildActions();
    static Dictionary<string, ButtonEvent> BuildActions()
    {
        Dictionary<string, ButtonEvent> actions = new(StringComparer.Ordinal);
        void Add(string name, uint down, uint data = 0)
        {
            actions.Add(name + " Down", new(name, true, down, data));
            actions.Add(name + " Up", new(name, false, down << 1, data));
        }
        Add("Left", 0x02);
        Add("Right", 0x08);
        Add("Middle", 0x20);
        Add("X1", 0x80, 1);
        Add("X2", 0x80, 2);
        return actions;
    }
    // Older recordings stored the elapsed interval on each motion sample.
    public static List<Step> ClicksOnly(List<Step> source)
    {
        if (source == null) throw new InvalidDataException("Empty recording.");
        if (!source.Exists(s => s?.Action == "Move"))
        {
            Validate(source);
            return source;
        }
        List<Step> clicks = new(source.Count);
        foreach (var s in source)
        {
            if (s?.Action != "Move") clicks.Add(s);
            else if (s.Delay < 0 || s.Delay > uint.MaxValue) throw new InvalidDataException("Invalid delay.");
            else if (clicks.Count > 0 && clicks[^1] != null)
                clicks[^1] = clicks[^1] with { Delay = checked(clicks[^1].Delay + s.Delay) };
        }
        Validate(clicks);
        return clicks;
    }
    public static void Validate(List<Step> rows)
    {
        if (rows == null || rows.Count == 0) throw new InvalidDataException("Empty recording.");
        HashSet<string> held = [];
        foreach (var s in rows)
        {
            if (s?.Action == null || s.Delay < 0 || s.Delay > uint.MaxValue)
                throw new InvalidDataException("Invalid event or delay.");

            if (!Actions.TryGetValue(s.Action, out var button) ||
               !(button.Down ? held.Add(button.Button) : held.Remove(button.Button)))
                throw new InvalidDataException("Invalid button sequence.");
        }
        if (held.Count != 0) throw new InvalidDataException("Missing button release.");
    }
    public static void Run(List<Step> rows, int runs, CancellationToken token,
                           Action<Step> send, Action<string> release)
    {
        HashSet<string> held = [];
        try
        {
            var clock = Stopwatch.StartNew();
            long due = 0;
            for (long i = 0; runs == 0 || i < runs; i++)
            {
                foreach (var s in rows)
                {
                    token.ThrowIfCancellationRequested();
                    var button = Actions[s.Action];
                    if (button.Down) held.Add(button.Button);
                    send(s);
                    if (!button.Down) held.Remove(button.Button);
                    due += s.Delay;
                    while (due > clock.ElapsedMilliseconds)
                    {
                        token.ThrowIfCancellationRequested();
                        var left = due - clock.ElapsedMilliseconds;
                        if (left > 2) token.WaitHandle.WaitOne((int)Math.Min(left - 2, 1000));
                        else Thread.Yield();
                    }
                }
                // Avoid an unbounded tight loop on zero-delay recordings.
                if (due == 0 && (runs == 0 || i + 1 < runs)) token.WaitHandle.WaitOne(10);
            }
        }
        finally
        {
            bool failed = false;
            foreach (var key in held) try { release(key); } catch { failed = true; }
            if (failed) throw new IOException("Windows blocked a button release. Click and release the mouse buttons manually.");
        }
    }
}

static class Win
{
    public delegate nint Callback(int code, nint message, nint data);
    [DllImport("user32")] public static extern nint SetWindowsHookExW(int id, Callback cb, nint module, uint thread);
    [DllImport("kernel32")] public static extern nint GetModuleHandleW(nint name);
    [DllImport("user32")] public static extern bool UnhookWindowsHookEx(nint hook);
    [DllImport("user32")] public static extern nint CallNextHookEx(nint h, int n, nint w, nint l);
    [DllImport("user32")] public static extern nint WindowFromPoint(Point p);
    [DllImport("user32")] public static extern nint GetAncestor(nint h, uint flags);
    [StructLayout(LayoutKind.Sequential)]
    public struct Mouse { public Point Pt; public uint Data, Flags, Time; public nuint Extra; }
    [StructLayout(LayoutKind.Sequential)]
    struct Input { public uint Type; public Mouse M; }
    [DllImport("user32")] static extern uint SendInput(uint count, Input[] inputs, int size);
    static readonly int InputSize = Marshal.SizeOf<Input>();
    [ThreadStatic] static Input[] buffer;
    static void Emit(string action, Input? move = null)
    {
        var button = Macro.Actions[action];
        var inputs = buffer ??= new Input[2];
        int index = 0;
        if (move.HasValue) inputs[index++] = move.Value;
        inputs[index++] = new Input { M = new() { Flags = button.Flags, Data = button.Data } };
        if (SendInput((uint)index, inputs, InputSize) != index)
            throw new IOException("Windows blocked mouse input.");
    }
    public static void Release(string key) => Emit(key + " Up");
    public static void Send(Step s, Rectangle desktop)
    {
        static int Scale(int x, int width) => (int)(((long)x * 65536 + 32768) / width);
        Input move = new() { M = new() { Flags = 0xC001, Pt = new(Scale(s.X - desktop.Left, desktop.Width), Scale(s.Y - desktop.Top, desktop.Height)) } };
        Emit(s.Action, move);
    }
}
