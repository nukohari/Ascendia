using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;

namespace JondoFix
{
    /// <summary>
    /// A window of Windows' own, without frame and with see-through corners, that shows the pictures it is given and
    /// tells what the mouse does on it. AscendiaCapsule draws the game's panels into it.
    /// </summary>
    /// <remarks>
    /// It lives on its own thread, so moving it does not stop the game, and it never takes the keyboard: a press on it
    /// brings the game forward, which is what lets the chat be typed in while it stands on another screen. Nothing here
    /// touches the game or Unity. Everything is in the screen's pixels.
    /// </remarks>
    internal sealed class CapsuleHost
    {
        internal enum Kind { Down, Up, Wheel }

        internal readonly struct Happened
        {
            public readonly Kind What;
            /// <summary>1 left, 2 right, 4 middle: as the Input System counts them.</summary>
            public readonly int Button;
            public readonly float Notches;
            public readonly int X, Y;
            public Happened(Kind what, int button, float notches, int x, int y) { What = what; Button = button; Notches = notches; X = x; Y = y; }
        }

        internal const int Corner = 22;

        private readonly IntPtr _game;
        private readonly object _frameLock = new object();
        private readonly ConcurrentQueue<Happened> _happened = new ConcurrentQueue<Happened>();
        private readonly ManualResetEventSlim _ready = new ManualResetEventSlim(false);
        private WndProc _proc;
        private IntPtr _window;
        private byte[] _frame;
        private int _frameWidth, _frameHeight;
        private bool _posted;
        private IntPtr _dc, _bitmap, _bits;
        private int _bitmapWidth, _bitmapHeight;
        private volatile int _x, _y, _wantedWidth, _wantedHeight, _localX, _localY, _buttons, _header;
        private volatile bool _inside, _shown, _moving, _sizing;
        private volatile Area[] _controls = Array.Empty<Area>();
        private Point _grip;
        private int _minWidth, _minHeight;

        internal struct Area { public int Left, Top, Right, Bottom; public bool Has(int x, int y) => x >= Left && x < Right && y >= Top && y < Bottom; }

        /// <param name="game">The game's own window, brought forward by a press on this one.</param>
        internal CapsuleHost(IntPtr game, int x, int y, int width, int height, int minWidth, int minHeight)
        {
            _game = game;
            _x = x;
            _y = y;
            _wantedWidth = width;
            _wantedHeight = height;
            _minWidth = minWidth;
            _minHeight = minHeight;
        }

        /// <summary>Why it could not be opened; null when it could.</summary>
        internal string Trouble { get; private set; }

        internal int X => _x;
        internal int Y => _y;
        /// <summary>The size the player pulled it to; it is as large as the last picture it was given.</summary>
        internal int Width => _wantedWidth;
        internal int Height => _wantedHeight;
        /// <summary>Whether the mouse is on it, or was pressed on it and is still held.</summary>
        internal bool Inside => _inside || _buttons != 0;
        internal bool Moving => _moving || _sizing;
        internal int LocalX => _localX;
        internal int LocalY => _localY;
        internal int Buttons => _buttons;
        /// <summary>The strip at the top it is dragged by, and what in it is a button instead.</summary>
        internal void DragBy(int height, Area[] controls) { _header = height; _controls = controls; }

        internal bool TryTake(out Happened happened) => _happened.TryDequeue(out happened);

        internal bool Open()
        {
            var thread = new Thread(Run) { IsBackground = true, Name = "AscendiaCapsule" };
            thread.Start();
            if (!_ready.Wait(3000)) Trouble = "the window did not open in time";
            return Trouble == null;
        }

        internal void Close() { if (_window != IntPtr.Zero) PostMessage(_window, WmClosing, IntPtr.Zero, IntPtr.Zero); }

        /// <summary>Over the other windows again, without taking the keyboard.</summary>
        internal void Raise() { if (_window != IntPtr.Zero) PostMessage(_window, WmRaise, IntPtr.Zero, IntPtr.Zero); }

        internal void Resize(int width, int height) { _wantedWidth = Math.Max(_minWidth, width); _wantedHeight = Math.Max(_minHeight, height); }

        /// <summary>A picture to show: 32-bit BGRA, colours already multiplied by their opacity.</summary>
        /// <param name="topFirst">Whether its first row is the highest; the lowest otherwise.</param>
        internal void Show(IntPtr pixels, int width, int height, bool topFirst)
        {
            bool post;
            lock (_frameLock)
            {
                int bytes = width * height * 4;
                if (_frame == null || _frame.Length != bytes) _frame = new byte[bytes];
                int row = width * 4;
                if (!topFirst) Marshal.Copy(pixels, _frame, 0, bytes);
                else for (int y = 0; y < height; y++) Marshal.Copy(pixels + y * row, _frame, (height - 1 - y) * row, row);
                _frameWidth = width;
                _frameHeight = height;
                post = !_posted;
                _posted = true;
            }
            if (post) PostMessage(_window, WmFrame, IntPtr.Zero, IntPtr.Zero);
        }

        // ─── Its thread ─────────────────────────────────────────────────────────────────

        private void Run()
        {
            try
            {
                _proc = Answer;
                string name = "AscendiaCapsule" + Environment.TickCount64;
                var instance = GetModuleHandle(null);
                var kind = new WndClass { Size = Marshal.SizeOf<WndClass>(), Proc = Marshal.GetFunctionPointerForDelegate(_proc), Instance = instance, Cursor = LoadCursor(IntPtr.Zero, Arrow), Name = name };
                if (RegisterClassEx(ref kind) == 0) throw new InvalidOperationException($"its kind was refused ({Marshal.GetLastWin32Error()})");
                _window = CreateWindowEx(ExLayered | ExNoActivate | ExToolWindow, name, "Ascendia", StylePopup, _x, _y, _wantedWidth, _wantedHeight, IntPtr.Zero, IntPtr.Zero, instance, IntPtr.Zero);
                if (_window == IntPtr.Zero) throw new InvalidOperationException($"Windows refused it ({Marshal.GetLastWin32Error()})");
                _ready.Set();
                while (GetMessage(out var message, IntPtr.Zero, 0, 0) > 0)
                {
                    TranslateMessage(ref message);
                    DispatchMessage(ref message);
                }
                UnregisterClass(name, instance);
            }
            catch (Exception ex)
            {
                Trouble = ex.Message;
                _ready.Set();
            }
            finally
            {
                _window = IntPtr.Zero;
                _inside = false;
                _buttons = 0;
                if (_dc != IntPtr.Zero) DeleteDC(_dc);
                if (_bitmap != IntPtr.Zero) DeleteObject(_bitmap);
            }
        }

        private IntPtr Answer(IntPtr window, uint message, IntPtr w, IntPtr l)
        {
            // An exception must not leave through Windows: it would take the game with it.
            try
            {
                switch (message)
                {
                    case WmFrame: Paint(); return IntPtr.Zero;
                    case WmClosing: DestroyWindow(window); return IntPtr.Zero;
                    case WmRaise: SetWindowPos(window, IntPtr.Zero, 0, 0, 0, 0, SwpNoSize | SwpNoMove | SwpNoActivate); return IntPtr.Zero;
                    case WmDestroy: PostQuitMessage(0); return IntPtr.Zero;
                    case WmMouseActivate: return (IntPtr)MaNoActivate;
                    case WmMouseMove: Moved(l); return IntPtr.Zero;
                    case WmMouseLeave: _inside = false; return IntPtr.Zero;
                    case WmLeftDown: Pressed(1, l); return IntPtr.Zero;
                    case WmRightDown: Pressed(2, l); return IntPtr.Zero;
                    case WmMiddleDown: Pressed(4, l); return IntPtr.Zero;
                    case WmLeftUp: Released(1, l); return IntPtr.Zero;
                    case WmRightUp: Released(2, l); return IntPtr.Zero;
                    case WmMiddleUp: Released(4, l); return IntPtr.Zero;
                    case WmCaptureChanged:
                        _moving = _sizing = false;
                        // The button was let go where this window is not told of it.
                        foreach (int button in new[] { 1, 2, 4 })
                            if ((_buttons & button) != 0) _happened.Enqueue(new Happened(Kind.Up, button, 0f, _localX, _localY));
                        _buttons = 0;
                        return IntPtr.Zero;
                    case WmWheel:
                        _happened.Enqueue(new Happened(Kind.Wheel, 0, (short)((long)w >> 16) / 120f, _localX, _localY));
                        return IntPtr.Zero;
                    case WmSetCursor:
                        SetCursor(LoadCursor(IntPtr.Zero, _sizing || InCorner(_localX, _localY) ? SizeArrow : Arrow));
                        return (IntPtr)1;
                }
            }
            catch { }
            return DefWindowProc(window, message, w, l);
        }

        private bool InCorner(int x, int y) => x >= _frameWidth - Corner && y >= _frameHeight - Corner;

        private void At(IntPtr l) { _localX = (short)((long)l & 0xffff); _localY = (short)(((long)l >> 16) & 0xffff); }

        private void Moved(IntPtr l)
        {
            At(l);
            if (_moving || _sizing)
            {
                GetCursorPos(out var at);
                if (_moving)
                {
                    _x = at.X - _grip.X;
                    _y = at.Y - _grip.Y;
                    SetWindowPos(_window, IntPtr.Zero, _x, _y, 0, 0, SwpNoSize | SwpNoZOrder | SwpNoActivate);
                }
                else Resize(at.X - _grip.X, at.Y - _grip.Y);
                return;
            }
            if (_inside) return;
            _inside = true;
            var track = new Track { Size = Marshal.SizeOf<Track>(), Flags = TmeLeave, Window = _window };
            TrackMouseEvent(ref track);
        }

        private void Pressed(int button, IntPtr l)
        {
            At(l);
            if (_game != IntPtr.Zero && GetForegroundWindow() != _game)
            {
                SetForegroundWindow(_game);
                // On one screen the game would now lie over it.
                SetWindowPos(_window, IntPtr.Zero, 0, 0, 0, 0, SwpNoSize | SwpNoMove | SwpNoActivate);
            }
            SetCapture(_window);
            if (button == 1 && _buttons == 0)
            {
                GetCursorPos(out var at);
                if (InCorner(_localX, _localY)) { _grip = new Point { X = at.X - _wantedWidth, Y = at.Y - _wantedHeight }; _sizing = true; return; }
                bool control = false;
                foreach (var area in _controls) control |= area.Has(_localX, _localY);
                if (_localY < _header && !control) { _grip = new Point { X = at.X - _x, Y = at.Y - _y }; _moving = true; return; }
            }
            _buttons |= button;
            _happened.Enqueue(new Happened(Kind.Down, button, 0f, _localX, _localY));
        }

        private void Released(int button, IntPtr l)
        {
            At(l);
            if (button == 1 && (_moving || _sizing)) _moving = _sizing = false;
            else if ((_buttons & button) != 0)
            {
                _buttons &= ~button;
                _happened.Enqueue(new Happened(Kind.Up, button, 0f, _localX, _localY));
            }
            if (_buttons != 0) return;
            ReleaseCapture();
            if (_localX < 0 || _localY < 0 || _localX >= _frameWidth || _localY >= _frameHeight) _inside = false;
        }

        private void Paint()
        {
            var screen = GetDC(IntPtr.Zero);
            try
            {
                int width, height;
                lock (_frameLock)
                {
                    _posted = false;
                    if (_frame == null) return;
                    width = _frameWidth;
                    height = _frameHeight;
                    if (width != _bitmapWidth || height != _bitmapHeight)
                    {
                        if (_dc == IntPtr.Zero) _dc = CreateCompatibleDC(screen);
                        // Lowest row first, as the pictures come.
                        var info = new BitmapInfo { Size = 40, Width = width, Height = height, Planes = 1, BitCount = 32 };
                        var made = CreateDIBSection(_dc, ref info, 0, out var bits, IntPtr.Zero, 0);
                        if (made == IntPtr.Zero) return;
                        SelectObject(_dc, made);
                        if (_bitmap != IntPtr.Zero) DeleteObject(_bitmap);
                        _bitmap = made;
                        _bits = bits;
                        _bitmapWidth = width;
                        _bitmapHeight = height;
                    }
                    Marshal.Copy(_frame, 0, _bits, width * height * 4);
                }
                var to = new Point { X = _x, Y = _y };
                var size = new Point { X = width, Y = height };
                var from = new Point();
                var blend = new Blend { Alpha = 255, Format = 1 };
                UpdateLayeredWindow(_window, screen, ref to, ref size, _dc, ref from, 0, ref blend, UlwAlpha);
                if (_shown) return;
                _shown = true;
                ShowWindow(_window, SwShowNoActivate);
            }
            finally { ReleaseDC(IntPtr.Zero, screen); }
        }

        // ─── The screens ────────────────────────────────────────────────────────────────

        /// <summary>The game's own window.</summary>
        internal static IntPtr GameWindow()
        {
            var found = IntPtr.Zero;
            uint own = (uint)Environment.ProcessId;
            EnumWindows((window, _) =>
            {
                GetWindowThreadProcessId(window, out uint process);
                if (process != own) return true;
                var name = new char[64];
                int length = GetClassName(window, name, name.Length);
                if (new string(name, 0, length) != "UnityWndClass") return true;
                found = window;
                return false;
            }, IntPtr.Zero);
            return found;
        }

        /// <summary>Where the pointer is in the game's window, (0, 0) top left; outside it when it is on another screen.</summary>
        internal static bool PointerIn(IntPtr game, out int x, out int y)
        {
            x = y = 0;
            if (!GetCursorPos(out var at) || !ScreenToClient(game, ref at)) return false;
            x = at.X;
            y = at.Y;
            return true;
        }

        /// <summary>Whether enough of a window put there could be seen and taken hold of.</summary>
        internal static bool OnAScreen(int x, int y, int width)
        {
            foreach (var screen in Screens(IntPtr.Zero, out _))
                if (x + width - 60 > screen.Left && x + 60 < screen.Right && y >= screen.Top - 10 && y + 30 < screen.Bottom) return true;
            return false;
        }

        /// <summary>The place for a new window: the middle of a screen the game is not on, or the right of the only one.</summary>
        internal static (int X, int Y, bool Another) Place(IntPtr game, int width, int height)
        {
            var screens = Screens(game, out var its);
            foreach (var screen in screens)
                if (screen.Left != its.Left || screen.Top != its.Top)
                    return (screen.Left + Math.Max(0, (screen.Right - screen.Left - width) / 2), screen.Top + Math.Max(0, (screen.Bottom - screen.Top - height) / 2), true);
            return (Math.Max(its.Left, its.Right - width - 80), its.Top + 80, false);
        }

        /// <summary>The height of the screen a point is on, without the taskbar.</summary>
        internal static int RoomUnder(int x, int y)
        {
            foreach (var screen in Screens(IntPtr.Zero, out _)) if (screen.Has(x, y)) return screen.Bottom - y;
            return 700;
        }

        private static List<Area> Screens(IntPtr game, out Area its)
        {
            var all = new List<Area>();
            var own = game == IntPtr.Zero ? IntPtr.Zero : MonitorFromWindow(game, 2);
            var found = default(Area);
            EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr monitor, IntPtr dc, ref Area area, IntPtr data) =>
            {
                var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
                if (!GetMonitorInfo(monitor, ref info)) return true;
                all.Add(info.Work);
                if (monitor == own) found = info.Work;
                return true;
            }, IntPtr.Zero);
            its = found;
            return all;
        }

        // ─── Windows ────────────────────────────────────────────────────────────────────

        private const int ExLayered = 0x80000, ExNoActivate = 0x8000000, ExToolWindow = 0x80, StylePopup = unchecked((int)0x80000000);
        private const uint WmDestroy = 0x2, WmSetCursor = 0x20, WmMouseActivate = 0x21, WmMouseMove = 0x200, WmLeftDown = 0x201, WmLeftUp = 0x202, WmRightDown = 0x204,
            WmRightUp = 0x205, WmMiddleDown = 0x207, WmMiddleUp = 0x208, WmWheel = 0x20A, WmCaptureChanged = 0x215, WmMouseLeave = 0x2A3, WmFrame = 0x8001, WmClosing = 0x8002, WmRaise = 0x8003;
        private const int MaNoActivate = 3, SwShowNoActivate = 4, Arrow = 32512, SizeArrow = 32642, TmeLeave = 2, UlwAlpha = 2;
        private const uint SwpNoSize = 1, SwpNoMove = 2, SwpNoZOrder = 4, SwpNoActivate = 0x10;

        private delegate IntPtr WndProc(IntPtr window, uint message, IntPtr w, IntPtr l);
        private delegate bool EnumWindowsProc(IntPtr window, IntPtr data);
        private delegate bool EnumMonitorsProc(IntPtr monitor, IntPtr dc, ref Area area, IntPtr data);

        [StructLayout(LayoutKind.Sequential)] private struct Point { public int X, Y; }
        [StructLayout(LayoutKind.Sequential)] private struct Message { public IntPtr Window; public uint What; public IntPtr W, L; public uint Time; public Point At; public uint Private; }
        [StructLayout(LayoutKind.Sequential)] private struct Track { public int Size, Flags; public IntPtr Window; public int Hover; }
        [StructLayout(LayoutKind.Sequential, Pack = 1)] private struct Blend { public byte Op, Flags, Alpha, Format; }
        [StructLayout(LayoutKind.Sequential)] private struct MonitorInfo { public int Size; public Area Whole, Work; public int Flags; }
        [StructLayout(LayoutKind.Sequential)] private struct BitmapInfo { public int Size, Width, Height; public short Planes, BitCount; public int Compression, ImageSize, XPer, YPer, Used, Important, Colours; }
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct WndClass
        {
            public int Size, Style;
            public IntPtr Proc;
            public int ClassExtra, WindowExtra;
            public IntPtr Instance, Icon, Cursor, Background;
            [MarshalAs(UnmanagedType.LPWStr)] public string Menu;
            [MarshalAs(UnmanagedType.LPWStr)] public string Name;
            public IntPtr SmallIcon;
        }

        [DllImport("kernel32", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandle(string name);
        [DllImport("user32", CharSet = CharSet.Unicode, SetLastError = true)] private static extern ushort RegisterClassEx(ref WndClass kind);
        [DllImport("user32", CharSet = CharSet.Unicode)] private static extern bool UnregisterClass(string name, IntPtr instance);
        [DllImport("user32", CharSet = CharSet.Unicode, SetLastError = true)] private static extern IntPtr CreateWindowEx(int ex, string kind, string title, int style, int x, int y, int width, int height, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr data);
        [DllImport("user32")] private static extern bool DestroyWindow(IntPtr window);
        [DllImport("user32", CharSet = CharSet.Unicode)] private static extern IntPtr DefWindowProc(IntPtr window, uint message, IntPtr w, IntPtr l);
        [DllImport("user32", CharSet = CharSet.Unicode)] private static extern int GetMessage(out Message message, IntPtr window, uint first, uint last);
        [DllImport("user32")] private static extern bool TranslateMessage(ref Message message);
        [DllImport("user32", CharSet = CharSet.Unicode)] private static extern IntPtr DispatchMessage(ref Message message);
        [DllImport("user32", CharSet = CharSet.Unicode)] private static extern bool PostMessage(IntPtr window, uint message, IntPtr w, IntPtr l);
        [DllImport("user32")] private static extern void PostQuitMessage(int code);
        [DllImport("user32")] private static extern bool ShowWindow(IntPtr window, int how);
        [DllImport("user32")] private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);
        [DllImport("user32", CharSet = CharSet.Unicode)] private static extern IntPtr LoadCursor(IntPtr instance, int name);
        [DllImport("user32")] private static extern IntPtr SetCursor(IntPtr cursor);
        [DllImport("user32")] private static extern IntPtr SetCapture(IntPtr window);
        [DllImport("user32")] private static extern bool ReleaseCapture();
        [DllImport("user32")] private static extern bool GetCursorPos(out Point at);
        [DllImport("user32")] private static extern bool ScreenToClient(IntPtr window, ref Point at);
        [DllImport("user32")] private static extern bool TrackMouseEvent(ref Track track);
        [DllImport("user32")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32")] private static extern bool SetForegroundWindow(IntPtr window);
        [DllImport("user32")] private static extern bool EnumWindows(EnumWindowsProc each, IntPtr data);
        [DllImport("user32")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);
        [DllImport("user32", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr window, [Out] char[] name, int most);
        [DllImport("user32")] private static extern IntPtr MonitorFromWindow(IntPtr window, int otherwise);
        [DllImport("user32")] private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);
        [DllImport("user32")] private static extern bool EnumDisplayMonitors(IntPtr dc, IntPtr clip, EnumMonitorsProc each, IntPtr data);
        [DllImport("user32")] private static extern IntPtr GetDC(IntPtr window);
        [DllImport("user32")] private static extern int ReleaseDC(IntPtr window, IntPtr dc);
        [DllImport("user32")] private static extern bool UpdateLayeredWindow(IntPtr window, IntPtr screen, ref Point to, ref Point size, IntPtr dc, ref Point from, int key, ref Blend blend, int flags);
        [DllImport("gdi32")] private static extern IntPtr CreateCompatibleDC(IntPtr dc);
        [DllImport("gdi32")] private static extern bool DeleteDC(IntPtr dc);
        [DllImport("gdi32")] private static extern IntPtr SelectObject(IntPtr dc, IntPtr what);
        [DllImport("gdi32")] private static extern bool DeleteObject(IntPtr what);
        [DllImport("gdi32")] private static extern IntPtr CreateDIBSection(IntPtr dc, ref BitmapInfo info, uint usage, out IntPtr bits, IntPtr section, uint offset);
    }
}
