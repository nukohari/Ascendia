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

        /// <summary>How near a side or a corner a press takes hold of it.</summary>
        private const int Side = 7, Corner = 26;
        private const int OnLeft = CapsulePlaces.OnLeft, OnTop = CapsulePlaces.OnTop, OnRight = CapsulePlaces.OnRight, OnBottom = CapsulePlaces.OnBottom;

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
        private volatile bool _inside, _shown, _moving, _minimized, _maximized;
        /// <summary>The sides that are being pulled.</summary>
        private volatile int _sizing;
        /// <summary>The sides of a panel in it that the mouse is on.</summary>
        private volatile int _over;
        private int _farRight, _farBottom, _pressedAt;
        private Area _normal;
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
        internal bool Moving => _moving || _sizing != 0;
        internal bool Minimized => _minimized;
        internal bool Maximized => _maximized;
        /// <summary>Where it is, or where it goes back to when it fills the screen.</summary>
        internal Area Normal => _maximized ? _normal : new Area { Left = _x, Top = _y, Right = _x + _wantedWidth, Bottom = _y + _wantedHeight };
        internal int LocalX => _localX;
        internal int LocalY => _localY;
        internal int Buttons => _buttons;
        /// <summary>The strip at the top it is dragged by, and what in it is a button instead.</summary>
        internal void DragBy(int height, Area[] controls) { _header = height; _controls = controls; }

        /// <summary>The sides of a panel in it that the mouse is on: the pointer says so.</summary>
        internal void Over(int sides) { _over = sides; }

        internal bool TryTake(out Happened happened) => _happened.TryDequeue(out happened);

        internal bool Open()
        {
            var thread = new Thread(Run) { IsBackground = true, Name = "AscendiaCapsule" };
            thread.Start();
            if (!_ready.Wait(3000)) Trouble = "the window did not open in time";
            return Trouble == null;
        }

        internal void Close() { if (_window != IntPtr.Zero) PostMessage(_window, WmClosing, IntPtr.Zero, IntPtr.Zero); }

        /// <summary>To the taskbar.</summary>
        internal void Minimize() { if (_window != IntPtr.Zero) PostMessage(_window, WmMinimize, IntPtr.Zero, IntPtr.Zero); }

        /// <summary>Back from the taskbar.</summary>
        internal void Restore() { if (_window != IntPtr.Zero) PostMessage(_window, WmRestore, IntPtr.Zero, IntPtr.Zero); }

        /// <summary>As large as its screen, or back as it was.</summary>
        internal void Maximize() { if (_window != IntPtr.Zero) PostMessage(_window, WmMaximize, IntPtr.Zero, IntPtr.Zero); }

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
                var kind = new WndClass { Size = Marshal.SizeOf<WndClass>(), Proc = Marshal.GetFunctionPointerForDelegate(_proc), Instance = instance, Icon = _game == IntPtr.Zero ? IntPtr.Zero : GetClassLongPtr(_game, GameIcon), Cursor = LoadCursor(IntPtr.Zero, Arrow), Name = name };
                if (RegisterClassEx(ref kind) == 0) throw new InvalidOperationException($"its kind was refused ({Marshal.GetLastWin32Error()})");
                _window = CreateWindowEx(ExLayered | ExNoActivate | ExAppWindow, name, "Ascendia panels", StylePopup | StyleMenu | StyleMinimize, _x, _y, _wantedWidth, _wantedHeight, IntPtr.Zero, IntPtr.Zero, instance, IntPtr.Zero);
                if (_window == IntPtr.Zero) throw new InvalidOperationException($"Windows refused it ({Marshal.GetLastWin32Error()})");
                SetTimer(_window, (IntPtr)1, 150, IntPtr.Zero);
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
                    case WmTimer: Order(); return IntPtr.Zero;
                    case WmMinimize: ShowWindow(window, SwMinimizeNoActivate); return IntPtr.Zero;
                    case WmRestore: ShowWindow(window, SwShowNoActivate); return IntPtr.Zero;
                    case WmMaximize: Fill(); return IntPtr.Zero;
                    case WmSize:
                        _minimized = (int)w == SizeMinimized;
                        if (_minimized) _inside = false;
                        return IntPtr.Zero;
                    // The taskbar gave it the keyboard: it goes back to the game, where what is typed belongs.
                    case WmActivate:
                        if (((long)w & 0xffff) != 0 && _game != IntPtr.Zero && !IsIconic(_game)) PostMessage(window, WmGiveBack, IntPtr.Zero, IntPtr.Zero);
                        return IntPtr.Zero;
                    case WmGiveBack:
                        SetForegroundWindow(_game);
                        Order();
                        return IntPtr.Zero;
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
                        _moving = false;
                        _sizing = 0;
                        // The button was let go where this window is not told of it.
                        foreach (int button in new[] { 1, 2, 4 })
                            if ((_buttons & button) != 0) _happened.Enqueue(new Happened(Kind.Up, button, 0f, _localX, _localY));
                        _buttons = 0;
                        return IntPtr.Zero;
                    case WmWheel:
                        _happened.Enqueue(new Happened(Kind.Wheel, 0, (short)((long)w >> 16) / 120f, _localX, _localY));
                        return IntPtr.Zero;
                    case WmSetCursor:
                        int own = _sizing != 0 ? _sizing : _buttons != 0 ? 0 : SidesAt(_localX, _localY);
                        SetCursor(LoadCursor(IntPtr.Zero, CursorOf(own != 0 ? own : _over)));
                        return (IntPtr)1;
                }
            }
            catch { }
            return DefWindowProc(window, message, w, l);
        }

        private bool _front;

        /// <summary>
        /// Over the game for as long as the game is what is used: on one screen every press on the game would otherwise
        /// bring it over this window. When another program is used it goes back among the ordinary windows, under that one.
        /// </summary>
        private void Order()
        {
            if (_minimized || !_shown) return;
            var used = GetForegroundWindow();
            if (used == IntPtr.Zero) return;
            GetWindowThreadProcessId(used, out uint process);
            bool front = process == (uint)Environment.ProcessId;
            if (front == _front) return;
            _front = front;
            SetWindowPos(_window, front ? Topmost : NotTopmost, 0, 0, 0, 0, SwpNoSize | SwpNoMove | SwpNoActivate);
            if (!front) SetWindowPos(_window, used, 0, 0, 0, 0, SwpNoSize | SwpNoMove | SwpNoActivate);
        }

        /// <summary>The sides a press there takes hold of; none while it fills the screen.</summary>
        private int SidesAt(int x, int y)
        {
            if (_maximized) return 0;
            int right = _frameWidth - 1 - x, bottom = _frameHeight - 1 - y;
            if (right < Corner && bottom < Corner) return OnRight | OnBottom;
            int across = x < Side ? OnLeft : right < Side ? OnRight : 0, along = y < Side ? OnTop : bottom < Side ? OnBottom : 0;
            // Near a corner both, on however thin a side it was taken.
            if (across != 0 && along == 0) along = y < Corner ? OnTop : bottom < Corner ? OnBottom : 0;
            if (along != 0 && across == 0) across = x < Corner ? OnLeft : right < Corner ? OnRight : 0;
            return across | along;
        }

        private static int CursorOf(int sides) => sides switch
        {
            0 => Arrow,
            OnLeft or OnRight => 32644,
            OnTop or OnBottom => 32645,
            OnRight | OnTop or OnLeft | OnBottom => 32643,
            _ => 32642,
        };

        private void Fill()
        {
            if (_maximized)
            {
                _maximized = false;
                _x = _normal.Left;
                _y = _normal.Top;
                Resize(_normal.Right - _normal.Left, _normal.Bottom - _normal.Top);
                return;
            }
            Screens(_window, out var screen);
            if (screen.Right <= screen.Left) return;
            _normal = Normal;
            _maximized = true;
            _x = screen.Left;
            _y = screen.Top;
            Resize(screen.Right - screen.Left, screen.Bottom - screen.Top);
        }

        private void At(IntPtr l) { _localX = (short)((long)l & 0xffff); _localY = (short)(((long)l >> 16) & 0xffff); }

        private void Moved(IntPtr l)
        {
            At(l);
            if (_moving || _sizing != 0)
            {
                GetCursorPos(out var at);
                if (_moving)
                {
                    if (_maximized)
                    {
                        // Pulled off the top of the screen: back to its size, held at the same part of the strip.
                        int across = _normal.Right - _normal.Left;
                        _grip.X = Math.Min(_grip.X, across - 60);
                        _maximized = false;
                        Resize(across, _normal.Bottom - _normal.Top);
                    }
                    _x = at.X - _grip.X;
                    _y = at.Y - _grip.Y;
                    SetWindowPos(_window, IntPtr.Zero, _x, _y, 0, 0, SwpNoSize | SwpNoZOrder | SwpNoActivate);
                }
                else
                {
                    int width = (_sizing & OnRight) != 0 ? at.X - _grip.X : (_sizing & OnLeft) != 0 ? _grip.X - at.X : _wantedWidth;
                    int height = (_sizing & OnBottom) != 0 ? at.Y - _grip.Y : (_sizing & OnTop) != 0 ? _grip.Y - at.Y : _wantedHeight;
                    Resize(width, height);
                }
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
                Order();
            }
            SetCapture(_window);
            if (button == 1 && _buttons == 0)
            {
                GetCursorPos(out var at);
                int sides = SidesAt(_localX, _localY);
                if (sides != 0)
                {
                    _farRight = _x + _wantedWidth;
                    _farBottom = _y + _wantedHeight;
                    _grip = new Point { X = (sides & OnLeft) != 0 ? at.X + _wantedWidth : at.X - _wantedWidth, Y = (sides & OnTop) != 0 ? at.Y + _wantedHeight : at.Y - _wantedHeight };
                    _sizing = sides;
                    return;
                }
                bool control = false;
                foreach (var area in _controls) control |= area.Has(_localX, _localY);
                if (_localY < _header && !control)
                {
                    bool twice = Environment.TickCount - _pressedAt < 400;
                    _pressedAt = twice ? 0 : Environment.TickCount;
                    if (twice) { Fill(); return; }
                    _grip = new Point { X = at.X - _x, Y = at.Y - _y }; _moving = true;
                    return;
                }
            }
            _buttons |= button;
            _happened.Enqueue(new Happened(Kind.Down, button, 0f, _localX, _localY));
        }

        private void Released(int button, IntPtr l)
        {
            At(l);
            if (button == 1 && (_moving || _sizing != 0)) { _moving = false; _sizing = 0; }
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
                    if (_minimized) return;
                    // The side that is not pulled stays where it is.
                    if ((_sizing & OnLeft) != 0) _x = _farRight - width;
                    if ((_sizing & OnTop) != 0) _y = _farBottom - height;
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

        private const int ExLayered = 0x80000, ExNoActivate = 0x8000000, ExAppWindow = 0x40000, StyleMenu = 0x80000, StyleMinimize = 0x20000, StylePopup = unchecked((int)0x80000000);
        private const uint WmDestroy = 0x2, WmSetCursor = 0x20, WmMouseActivate = 0x21, WmMouseMove = 0x200, WmLeftDown = 0x201, WmLeftUp = 0x202, WmRightDown = 0x204,
            WmRightUp = 0x205, WmMiddleDown = 0x207, WmMiddleUp = 0x208, WmWheel = 0x20A, WmCaptureChanged = 0x215, WmMouseLeave = 0x2A3, WmFrame = 0x8001, WmClosing = 0x8002, WmTimer = 0x113,
            WmMinimize = 0x8004, WmRestore = 0x8005, WmMaximize = 0x8006, WmGiveBack = 0x8007, WmSize = 0x5, WmActivate = 0x6;
        private const int MaNoActivate = 3, SwShowNoActivate = 4, SwMinimizeNoActivate = 7, SizeMinimized = 1, GameIcon = -14, Arrow = 32512, TmeLeave = 2, UlwAlpha = 2;
        private static readonly IntPtr Topmost = (IntPtr)(-1), NotTopmost = (IntPtr)(-2);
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
        [DllImport("user32")] private static extern bool IsIconic(IntPtr window);
        [DllImport("user32", CharSet = CharSet.Unicode)] private static extern IntPtr GetClassLongPtr(IntPtr window, int what);
        [DllImport("user32")] private static extern bool ShowWindow(IntPtr window, int how);
        [DllImport("user32")] private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);
        [DllImport("user32", CharSet = CharSet.Unicode)] private static extern IntPtr LoadCursor(IntPtr instance, int name);
        [DllImport("user32")] private static extern IntPtr SetCursor(IntPtr cursor);
        [DllImport("user32")] private static extern IntPtr SetCapture(IntPtr window);
        [DllImport("user32")] private static extern bool ReleaseCapture();
        [DllImport("user32")] private static extern bool GetCursorPos(out Point at);
        [DllImport("user32")] private static extern bool TrackMouseEvent(ref Track track);
        [DllImport("user32")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32")] private static extern IntPtr SetTimer(IntPtr window, IntPtr which, uint every, IntPtr proc);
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
