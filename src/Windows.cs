using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

internal static class Windows
{
    private const int VK_CONTROL = 0x11;
    private const int VK_SHIFT = 0x10;
    private const int VK_F9 = 0x78;
    private const uint MOUSE_MOVE = 0x0001;
    private const uint LEFT_DOWN = 0x0002;
    private const uint LEFT_UP = 0x0004;
    private const uint RIGHT_DOWN = 0x0008;
    private const uint RIGHT_UP = 0x0010;
    private const uint MOUSE_MOVE_NO_COALESCE = 0x2000;
    private const uint MOUSE_VIRTUAL_DESKTOP = 0x4000;
    private const uint MOUSE_ABSOLUTE = 0x8000;
    private const int VIRTUAL_LEFT = 76;
    private const int VIRTUAL_TOP = 77;
    private const int VIRTUAL_WIDTH = 78;
    private const int VIRTUAL_HEIGHT = 79;
    private const int ABSOLUTE_RANGE = 65536;

    public static bool IsTogglePressed()
    {
        return IsKeyDown(VK_CONTROL) && IsKeyDown(VK_SHIFT) && IsKeyDown(VK_F9);
    }

    public static bool IsGame(uint processId)
    {
        string? name = GetProcessName(processId);
        return name?.Replace(" ", "", StringComparison.Ordinal)
            .StartsWith("FarFarWest", StringComparison.OrdinalIgnoreCase) == true;
    }

    public static uint GetProcessId(nint window)
    {
        return window != 0 && GetWindowThreadProcessId(window, out uint processId) != 0 ? processId : 0;
    }

    public static string? GetProcessName(uint processId)
    {
        if (processId == 0)
        {
            return null;
        }

        try
        {
            using Process process = Process.GetProcessById((int)processId);
            return process.ProcessName;
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException or Win32Exception)
        {
            return null;
        }
    }

    public static bool IsForeground(nint window)
    {
        return window != 0 && GetForegroundWindow() == window;
    }

    public static bool TryClick(nint window, uint processId, bool right, bool allowReposition)
    {
        if (IsForeground(window) == false || TryPositionForClick(window, processId, allowReposition) == false
            || SendMouse(window, right ? RIGHT_DOWN : LEFT_DOWN, 0, 0) == false)
        {
            return false;
        }

        Thread.Sleep(35);
        SendMouse(window, right ? RIGHT_UP : LEFT_UP, 0, 0, true);
        return true;
    }

    private static bool TryPositionForClick(nint window, uint processId, bool allowReposition)
    {
        if (GetCursorPos(out Point pointer) && GetProcessId(WindowFromPoint(pointer)) == processId)
        {
            return true;
        }

        if (allowReposition == false || TryGetClientArea(window, out ClientArea area) == false)
        {
            return false;
        }

        Point center = new() { X = area.Left + area.Width / 2, Y = area.Top + area.Height / 2 };
        if (IsForeground(window) == false || GetProcessId(WindowFromPoint(center)) != processId)
        {
            return false;
        }

        return SetCursorPos(center.X, center.Y) && GetCursorPos(out pointer)
            && GetProcessId(WindowFromPoint(pointer)) == processId;
    }

    public static void Move(nint window, int x, int y)
    {
        SendMouse(window, MOUSE_MOVE | MOUSE_MOVE_NO_COALESCE, x, y);
    }

    public static void PlaceMouse(nint window, Pixel point)
    {
        int width = GetSystemMetrics(VIRTUAL_WIDTH);
        int height = GetSystemMetrics(VIRTUAL_HEIGHT);
        if (width > 0 && height > 0)
        {
            int x = Normalize(point.X - GetSystemMetrics(VIRTUAL_LEFT), width);
            int y = Normalize(point.Y - GetSystemMetrics(VIRTUAL_TOP), height);
            SendMouse(window, MOUSE_MOVE | MOUSE_MOVE_NO_COALESCE | MOUSE_VIRTUAL_DESKTOP | MOUSE_ABSOLUTE, x, y);
        }
    }

    public static bool TryGetClientArea(nint window, out ClientArea area)
    {
        Point origin = default;
        if (GetClientRect(window, out Rect rect) && ClientToScreen(window, ref origin))
        {
            area = new ClientArea(origin.X, origin.Y, rect.Right - rect.Left, rect.Bottom - rect.Top);
            return area.Width >= 640 && area.Height >= 360;
        }

        area = default;
        return false;
    }

    public static Pixel? TryGetMouse()
    {
        return GetCursorPos(out Point point) ? new Pixel(point.X, point.Y) : null;
    }

    public static void RestoreCursorPosition(nint window, Pixel point)
    {
        if (IsForeground(window))
        {
            SetCursorPos(point.X, point.Y);
        }
    }

    private static bool IsKeyDown(int key)
    {
        return (GetAsyncKeyState(key) & 0x8000) != 0;
    }

    private static int Normalize(int pixel, int span)
    {
        return Math.Clamp((int)(((long)pixel * ABSOLUTE_RANGE + ABSOLUTE_RANGE / 2) / span), 0, ABSOLUTE_RANGE - 1);
    }

    private static bool SendMouse(nint window, uint flags, int x, int y, bool release = false)
    {
        if (release == false && IsForeground(window) == false)
        {
            return false;
        }

        Input input = new() { Mouse = new MouseInput { Flags = flags, X = x, Y = y } };
        if (SendInput(1, ref input, Marshal.SizeOf<Input>()) != 1)
        {
            throw new InvalidOperationException("Windows не приняла ввод мыши. Проверь, что игра и утилита запущены с одинаковыми правами.");
        }

        return true;
    }

    [DllImport("user32.dll")]
    public static extern nint GetForegroundWindow();

    [DllImport("user32.dll")]
    public static extern bool SetProcessDpiAwarenessContext(nint value);

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int key);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint window, out uint processId);

    [DllImport("user32.dll")]
    private static extern bool GetClientRect(nint window, out Rect rect);

    [DllImport("user32.dll")]
    private static extern bool ClientToScreen(nint window, ref Point point);

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out Point point);

    [DllImport("user32.dll")]
    private static extern bool SetCursorPos(int x, int y);

    [DllImport("user32.dll")]
    private static extern nint WindowFromPoint(Point point);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int index);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint count, ref Input input, int size);

    [StructLayout(LayoutKind.Sequential)]
    private struct Input
    {
        public uint Type;
        public MouseInput Mouse;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MouseInput
    {
        public int X;
        public int Y;
        public uint Data;
        public uint Flags;
        public uint Time;
        public nuint ExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Point
    {
        public int X;
        public int Y;
    }
}

internal readonly record struct ClientArea(int Left, int Top, int Width, int Height)
{
    public Pixel ToDesktop(Pixel point)
    {
        int x = Math.Clamp(point.X, 0, Vision.WIDTH - 1);
        int y = Math.Clamp(point.Y, 0, Vision.HEIGHT - 1);
        return new Pixel(Left + x * Width / Vision.WIDTH, Top + y * Height / Vision.HEIGHT);
    }
}

internal sealed class GameCapture : IDisposable
{
    private const uint SRCCOPY_CAPTURE = 0x40CC0020;
    private const int HALFTONE = 4;
    private static readonly nint _invalidObject = new(-1);
    private nint _desktop;
    private nint _memory;
    private nint _bitmap;
    private nint _previous;
    private nint _pixels;

    public GameCapture()
    {
        _desktop = GetDC(0);

        if (_desktop != 0)
        {
            _memory = CreateCompatibleDC(_desktop);
            BitmapInfo info = new()
            {
                Size = (uint)Marshal.SizeOf<BitmapInfo>(), Width = Vision.WIDTH, Height = -Vision.HEIGHT,
                Planes = 1, BitCount = 32
            };
            _bitmap = CreateDIBSection(_desktop, ref info, 0, out _pixels, 0, 0);
        }

        if (_memory != 0 && _bitmap != 0 && _pixels != 0)
        {
            _previous = SelectObject(_memory, _bitmap);
        }

        if (_previous == 0 || _previous == _invalidObject)
        {
            Dispose();
            throw new InvalidOperationException("Не удалось создать захват экрана.");
        }

        SetStretchBltMode(_memory, HALFTONE);
        SetBrushOrgEx(_memory, 0, 0, 0);
    }

    public unsafe ReadOnlySpan<byte> Read(ClientArea area)
    {
        bool copied = StretchBlt(_memory, 0, 0, Vision.WIDTH, Vision.HEIGHT,
            _desktop, area.Left, area.Top, area.Width, area.Height, SRCCOPY_CAPTURE);

        if (copied == false)
        {
            throw new InvalidOperationException("Не удалось прочитать кадр. Включи оконный режим без рамки.");
        }

        GdiFlush();
        return new ReadOnlySpan<byte>((void*)_pixels, Vision.FRAME_BYTES);
    }

    public void Dispose()
    {
        if (_previous != 0 && _previous != _invalidObject)
        {
            SelectObject(_memory, _previous);
            _previous = 0;
        }

        if (_bitmap != 0)
        {
            DeleteObject(_bitmap);
            _bitmap = 0;
            _pixels = 0;
        }

        if (_memory != 0)
        {
            DeleteDC(_memory);
            _memory = 0;
        }

        if (_desktop != 0)
        {
            ReleaseDC(0, _desktop);
            _desktop = 0;
        }
    }

    [DllImport("user32.dll")]
    private static extern nint GetDC(nint window);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(nint window, nint dc);

    [DllImport("gdi32.dll")]
    private static extern nint CreateCompatibleDC(nint dc);

    [DllImport("gdi32.dll")]
    private static extern nint CreateDIBSection(nint dc, ref BitmapInfo info, uint colors, out nint bits, nint section, uint offset);

    [DllImport("gdi32.dll")]
    private static extern nint SelectObject(nint dc, nint obj);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(nint obj);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteDC(nint dc);

    [DllImport("gdi32.dll")]
    private static extern int SetStretchBltMode(nint dc, int mode);

    [DllImport("gdi32.dll")]
    private static extern bool SetBrushOrgEx(nint dc, int x, int y, nint previous);

    [DllImport("gdi32.dll")]
    private static extern bool StretchBlt(nint destination, int x, int y, int width, int height,
        nint source, int sourceX, int sourceY, int sourceWidth, int sourceHeight, uint operation);

    [DllImport("gdi32.dll")]
    private static extern bool GdiFlush();

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfo
    {
        public uint Size;
        public int Width;
        public int Height;
        public ushort Planes;
        public ushort BitCount;
        public uint Compression;
        public uint ImageSize;
        public int HorizontalResolution;
        public int VerticalResolution;
        public uint ColorsUsed;
        public uint ImportantColors;
    }
}
