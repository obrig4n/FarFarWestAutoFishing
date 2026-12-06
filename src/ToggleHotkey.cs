using System.Runtime.InteropServices;

internal sealed class ToggleHotkey : IDisposable
{
    private const int HOTKEY_ID = 1;
    private const uint VK_F9 = 0x78;
    private const uint MOD_CONTROL = 0x0002;
    private const uint MOD_SHIFT = 0x0004;
    private const uint MOD_NOREPEAT = 0x4000;
    private const uint WM_HOTKEY = 0x0312;
    private const uint PM_REMOVE = 0x0001;
    private readonly bool _registered;
    private bool _held;

    public ToggleHotkey()
    {
        _registered = RegisterHotKey(0, HOTKEY_ID, MOD_CONTROL | MOD_SHIFT | MOD_NOREPEAT, VK_F9);
        _held = Windows.IsTogglePressed();
    }

    public bool TakePress()
    {
        if (_registered)
        {
            return PeekMessage(out Message message, new nint(-1), WM_HOTKEY, WM_HOTKEY, PM_REMOVE)
                && message.Id == WM_HOTKEY && message.Parameter == HOTKEY_ID;
        }

        bool pressed = Windows.IsTogglePressed();
        bool edge = pressed && _held == false;
        _held = pressed;
        return edge;
    }

    public void Dispose()
    {
        if (_registered)
        {
            UnregisterHotKey(0, HOTKEY_ID);
        }
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(nint window, int id, uint modifiers, uint key);

    [DllImport("user32.dll")]
    private static extern bool UnregisterHotKey(nint window, int id);

    [DllImport("user32.dll", EntryPoint = "PeekMessageW", ExactSpelling = true)]
    private static extern bool PeekMessage(out Message message, nint window, uint minimum, uint maximum, uint options);

    [StructLayout(LayoutKind.Sequential)]
    private struct Message
    {
        public nint Window;
        public uint Id;
        public nuint Parameter;
        public nint Data;
        public uint Time;
        public int X;
        public int Y;
        public uint Private;
    }
}
