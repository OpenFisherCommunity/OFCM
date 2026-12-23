using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Rf4.Ofcm.Api;

namespace Rf4.Ofcm.SkipIntro;

// Unity 创建窗口后、图形设备提交第一帧之前，窗口里是系统底色（实测纯白 255,255,255），
// 与场景、开场 UI、视频都无关——这段时间游戏代码还画不出任何东西，实测约 2 秒。
//
// 本类在自己的线程上开一个深色无边框置顶分层窗口盖住游戏窗口的客户区：
// 窗口一出现就是不透明的（白底在当前帧结束，不再保留几百毫秒的全亮白），
// 游戏真正出帧后淡出销毁，把白屏换成深色过渡占位。
// 窗口可穿透（不响应鼠标）、不抢焦点、不进任务栏；最迟 8 秒或进程退出时自动移除。
internal sealed class StartupCover
{
    private const string WindowClass = "OfcmSkipIntroStartupCover";
    private const int MaxLifetimeMs = 8000;
    private const int FadeOutMs = 220;
    // 出帧检测的采样间隔。白屏阶段只是读屏幕像素，20ms 一次足够便宜，
    // 又不会像 120ms 那样让遮罩在首帧之后多停留一小段时间。
    private const int ProbeIntervalMs = 20;
    private const int IdleSleepMs = 4;
    private const int ActiveSleepMs = 5;

    private const uint WsPopup = 0x80000000;
    private const uint WsExTopmost = 0x00000008;
    private const uint WsExTransparent = 0x00000020;
    private const uint WsExToolWindow = 0x00000080;
    private const uint WsExNoActivate = 0x08000000;
    private const uint WsExLayered = 0x00080000;
    private const uint LwaAlpha = 0x00000002;
    private const uint SwShowNoActivate = 4;
    private const int SwHide = 0;
    private const uint SwpNoActivate = 0x0010;
    private const uint SwpNoMove = 0x0002;
    private const uint SwpNoSize = 0x0001;
    private const uint WmPaint = 0x000F;
    private const uint WmEraseBackground = 0x0014;
    private const uint WmNcHitTest = 0x0084;
    private const int HtTransparent = -1;
    private const uint DtCenter = 0x0001;
    private const uint DtVCenter = 0x0004;
    private const uint DtSingleLine = 0x0020;
    private const int DefaultCharset = 1;
    private const int TransparentBkMode = 1;
    private const uint ClrInvalid = 0xFFFFFFFF;
    private const uint SrcCopy = 0x00CC0020;

    private static readonly DateTime ProcessStartedAt = GetProcessStartedAt();

    private readonly IOfcmLogger _logger;
    private readonly int _fadeInMs;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly WndProcDelegate _wndProc;
    private readonly IntPtr _wndProcPtr;
    private readonly EnumWindowsProc _enumWindowsProc;

    private Thread? _thread;
    private volatile bool _stopped;
    private bool _classRegistered;
    private bool _failed;
    private IntPtr _hwnd;
    private IntPtr _gameWindow;
    private IntPtr _bgBrush;
    private IntPtr _trackBrush;
    private IntPtr _fillBrush;
    private IntPtr _font;
    private int _windowWidth;
    private int _windowHeight;
    private int _windowX;
    private int _windowY;
    private long _lastAnimate;
    private long _lastProbe;
    private long _phase;
    private bool _released;
    private bool _shown;
    private int _probeY;
    private IntPtr _foundWindow;
    private uint _pid;
    private long _shownAt;
    private long _fadeOutStarted;
    private int _alpha = -1;
    private long _firstSeenUptime;
    private IntPtr _sampleMemDc;
    private IntPtr _sampleBitmap;
    private IntPtr _samplePrevious;

    public StartupCover(IOfcmLogger logger, int fadeInMs = 0)
    {
        _logger = logger;
        // 默认 0：遮罩一出现就是不透明的，白底到此为止；需要渐暗过渡时再配大。
        _fadeInMs = Math.Clamp(fadeInMs, 0, 2000);
        _wndProc = OnWindowMessage;
        _wndProcPtr = Marshal.GetFunctionPointerForDelegate(_wndProc);
        _enumWindowsProc = OnWindowEnum;
    }

    // 进程启动到现在的毫秒数：日志与外部像素时间线都按这个时基对齐。
    private static DateTime GetProcessStartedAt()
    {
        try
        {
            return Process.GetCurrentProcess().StartTime;
        }
        catch
        {
            return DateTime.Now;
        }
    }

    private static long UptimeMs() => (long)(DateTime.Now - ProcessStartedAt).TotalMilliseconds;

    public void Start()
    {
        if (_thread is not null)
        {
            return;
        }
        _thread = new Thread(Run)
        {
            IsBackground = true,
            Name = "OFCM startup cover",
        };
        _thread.Start();
        _logger.Info($"Skip intro 启动遮罩线程启动（进程 +{UptimeMs()}ms）。");
    }

    public void Stop()
    {
        _stopped = true;
        try
        {
            _thread?.Join(500);
        }
        catch
        {
        }
        _thread = null;
    }

    private void Run()
    {
        try
        {
            while (!_stopped)
            {
                PumpMessages();
                if (_failed)
                {
                    break;
                }
                if (_hwnd == IntPtr.Zero)
                {
                    // 最小化启动或窗口迟迟没有就绪时也要结束轮询。
                    if (_clock.ElapsedMilliseconds >= MaxLifetimeMs) break;
                    ShowCover();
                }
                else if (_released)
                {
                    UpdateFadeOut();
                }
                else
                {
                    UpdateGeometry();
                    UpdateForegroundVisibility();
                    EnsureTopmost();
                    UpdateFadeIn();
                    Animate();
                    ReleaseIfPresented();
                    if (_clock.ElapsedMilliseconds > MaxLifetimeMs)
                    {
                        Release("超时");
                    }
                }
                Thread.Sleep(_hwnd == IntPtr.Zero ? IdleSleepMs : ActiveSleepMs);
            }
        }
        catch (Exception ex)
        {
            _logger.Warn($"Skip intro 启动遮罩异常: {ex.Message}");
        }
        finally
        {
            if (_hwnd != IntPtr.Zero)
            {
                _logger.Info($"Skip intro 启动遮罩结束（+{_clock.ElapsedMilliseconds}ms）。");
            }
            DestroyCover();
            DisposeBrushes();
        }
    }

    private void PumpMessages()
    {
        while (PeekMessageW(out var message, IntPtr.Zero, 0, 0, 1))
        {
            TranslateMessage(ref message);
            DispatchMessageW(ref message);
        }
    }

    // 等游戏窗口真正出现且可见后，才盖上去，避免在桌面上留下无主窗口。
    private void ShowCover()
    {
        var window = FindGameWindow();
        if (window == IntPtr.Zero || !IsWindowVisible(window) || IsIconic(window))
        {
            return;
        }
        if (_firstSeenUptime == 0)
        {
            _firstSeenUptime = UptimeMs();
        }
        if (!GetClientRect(window, out var client))
        {
            return;
        }
        var width = client.Right - client.Left;
        var height = client.Bottom - client.Top;
        // 引擎会先建一个很小的隐藏窗口再调整成正式尺寸，只在窗口足够大时才盖，
        // 避免桌面上出现一个突兀的小方块。
        if (width < 640 || height < 360)
        {
            return;
        }
        var origin = new POINT { X = 0, Y = 0 };
        if (!ClientToScreen(window, ref origin))
        {
            return;
        }
        var coveredHeight = height - 1;
        var coverTop = origin.Y + 1;

        EnsureWindowClass();
        var instance = GetModuleHandleW(null);
        _hwnd = CreateWindowExW(
            WsExTopmost | WsExToolWindow | WsExTransparent | WsExNoActivate | WsExLayered,
            WindowClass,
            "Russian Fishing 4",
            WsPopup,
            origin.X,
            coverTop,
            width,
            coveredHeight,
            IntPtr.Zero,
            IntPtr.Zero,
            instance,
            IntPtr.Zero);
        if (_hwnd == IntPtr.Zero)
        {
            _failed = true;
            _logger.Warn($"Skip intro 启动遮罩窗口创建失败（{Marshal.GetLastWin32Error()}），跳过遮罩。");
            return;
        }

        _gameWindow = window;
        _windowX = origin.X;
        _windowY = coverTop;
        _windowWidth = width;
        _windowHeight = coveredHeight;
        _probeY = origin.Y;
        _shown = true;
        // 先把内容画好再显示：一次性不透明时第一帧就已经是深色，不会先闪一帧空白。
        InvalidateRect(_hwnd, IntPtr.Zero, false);
        UpdateWindow(_hwnd);
        // 分层窗口（不透明外观）：DWM 会把它当独立图层合成，才能压在白色窗口上。
        // fadeIn=0（默认）时不透明立刻生效，白底在当前帧就结束；
        // 配置 > 0 时仍按 alpha 渐暗，保留原来的观感选项。
        ApplyAlpha(_fadeInMs <= 0 ? 255 : 0);
        _shownAt = _clock.ElapsedMilliseconds;
        ShowWindow(_hwnd, SwShowNoActivate);
        SetWindowPos(_hwnd, new IntPtr(-1), _windowX, _windowY, _windowWidth, _windowHeight, SwpNoActivate);
        var uptime = UptimeMs();
        _logger.Info(
            $"Skip intro 启动遮罩已显示 {width}x{height} @({origin.X},{origin.Y})，等待游戏首帧" +
            $"（进程 +{uptime}ms，窗口可见后 +{uptime - _firstSeenUptime}ms）。");
    }

    // 只在游戏窗口处于前台时显示遮罩：否则置顶窗口会盖到别的程序上。
    private void UpdateForegroundVisibility()
    {
        var foreground = GetForegroundWindow() == _gameWindow;
        if (foreground && !_shown)
        {
            // 回到前台时先看一眼：游戏已经出帧就直接撤掉，不再闪一下遮罩。
            if (StripShowsGameContent())
            {
                Release("已出帧");
                return;
            }
            _shown = true;
            ShowWindow(_hwnd, SwShowNoActivate);
            SetWindowPos(_hwnd, new IntPtr(-1), _windowX, _windowY, _windowWidth, _windowHeight, SwpNoActivate);
        }
        else if (!foreground && _shown)
        {
            _shown = false;
            ShowWindow(_hwnd, SwHide);
        }
    }

    private void ApplyAlpha(int alpha)
    {
        alpha = Math.Clamp(alpha, 0, 255);
        if (alpha == _alpha)
        {
            return;
        }
        _alpha = alpha;
        SetLayeredWindowAttributes(_hwnd, 0, (byte)alpha, LwaAlpha);
    }

    private void UpdateFadeIn()
    {
        if (_fadeInMs <= 0)
        {
            ApplyAlpha(255);
            return;
        }
        var elapsed = _clock.ElapsedMilliseconds - _shownAt;
        if (elapsed >= _fadeInMs)
        {
            ApplyAlpha(255);
            return;
        }
        ApplyAlpha((int)(255L * elapsed / _fadeInMs));
    }

    private void UpdateFadeOut()
    {
        var elapsed = _clock.ElapsedMilliseconds - _fadeOutStarted;
        if (elapsed >= FadeOutMs)
        {
            DestroyCover();
            return;
        }
        ApplyAlpha(255 - (int)(255L * elapsed / FadeOutMs));
    }

    private void DestroyCover()
    {
        var hwnd = _hwnd;
        _hwnd = IntPtr.Zero;
        if (hwnd != IntPtr.Zero)
        {
            DestroyWindow(hwnd);
        }
        _stopped = true;
    }

    private IntPtr FindGameWindow()
    {
        _foundWindow = IntPtr.Zero;
        _pid = (uint)Environment.ProcessId;
        EnumWindows(_enumWindowsProc, IntPtr.Zero);
        return _foundWindow;
    }

    // 用类名找 Unity 主窗口。Process.MainWindowHandle 在窗口刚显示时可能还是 0，
    // 会让遮罩晚几百毫秒出现（那几百毫秒里就是白屏）。
    private bool OnWindowEnum(IntPtr hwnd, IntPtr lParam)
    {
        GetWindowThreadProcessId(hwnd, out var pid);
        if (pid != _pid)
        {
            return true;
        }
        var name = new StringBuilder(64);
        GetClassNameW(hwnd, name, name.Capacity);
        if (!name.ToString().Equals("UnityWndClass", StringComparison.Ordinal))
        {
            return true;
        }
        _foundWindow = hwnd;
        return false;
    }

    // 玩家可能拖动 / 缩放窗口，遮罩跟着对齐客户区。
    private void UpdateGeometry()
    {
        var window = _gameWindow;
        if (window == IntPtr.Zero || !IsWindow(window))
        {
            Release("游戏窗口已关闭");
            return;
        }
        if (!GetClientRect(window, out var client))
        {
            return;
        }
        var origin = new POINT { X = 0, Y = 0 };
        if (!ClientToScreen(window, ref origin))
        {
            return;
        }
        var width = client.Right - client.Left;
        var height = client.Bottom - client.Top;
        if (width < 64 || height < 64)
        {
            return;
        }
        var coveredHeight = height - 1;
        var coverTop = origin.Y + 1;
        if (width == _windowWidth && coveredHeight == _windowHeight &&
            origin.X == _windowX && coverTop == _windowY)
        {
            return;
        }
        _windowX = origin.X;
        _windowY = coverTop;
        _windowWidth = width;
        _windowHeight = coveredHeight;
        _probeY = origin.Y;
        SetWindowPos(_hwnd, new IntPtr(-1), _windowX, _windowY, width, coveredHeight, SwpNoActivate);
    }

    // 游戏窗口出现时会把自身提到最前，这里每轮都重新置顶，避免遮罩被白色窗口盖住。
    private void EnsureTopmost()
    {
        SetWindowPos(
            _hwnd,
            new IntPtr(-1),
            0,
            0,
            0,
            0,
            SwpNoActivate | SwpNoMove | SwpNoSize);
    }

    private void Animate()
    {
        if (_hwnd == IntPtr.Zero || _clock.ElapsedMilliseconds - _lastAnimate < 50)
        {
            return;
        }
        _lastAnimate = _clock.ElapsedMilliseconds;
        _phase += 4;
        // 只让进度条那一条重绘，避免每 50ms 重画整个窗口。
        var band = new RECT
        {
            Left = 0,
            Top = _windowHeight / 2 + 16,
            Right = _windowWidth,
            Bottom = _windowHeight / 2 + 48,
        };
        InvalidateRect(_hwnd, ref band, false);
    }

    // 遮罩比客户区矮 1 像素，露出最上面一行用来判断游戏是否已经开始出帧：
    // 白屏阶段这一行是系统白底（255），游戏真正提交画面后立即变暗。
    private void ReleaseIfPresented()
    {
        if (_clock.ElapsedMilliseconds - _lastProbe < ProbeIntervalMs)
        {
            return;
        }
        _lastProbe = _clock.ElapsedMilliseconds;
        // 窗口还没显示、被移出前台时，采样到的是桌面 / 其它窗口而不是游戏画面。
        if (!_shown || !IsWindowVisible(_gameWindow) || IsIconic(_gameWindow))
        {
            return;
        }
        if (StripShowsGameContent())
        {
            Release("已出帧");
        }
    }

    // 复用一份 1x1 内存位图：现在每 20ms 采样一次，不能每次都新建 GDI 对象。
    private bool EnsureSampleSurface()
    {
        if (_sampleMemDc != IntPtr.Zero)
        {
            return true;
        }
        var screen = GetDC(IntPtr.Zero);
        if (screen == IntPtr.Zero)
        {
            return false;
        }
        _sampleMemDc = CreateCompatibleDC(screen);
        _sampleBitmap = CreateCompatibleBitmap(screen, 1, 1);
        ReleaseDC(IntPtr.Zero, screen);
        if (_sampleMemDc == IntPtr.Zero || _sampleBitmap == IntPtr.Zero)
        {
            ReleaseSampleSurface();
            return false;
        }
        _samplePrevious = SelectObject(_sampleMemDc, _sampleBitmap);
        return true;
    }

    private void ReleaseSampleSurface()
    {
        if (_sampleMemDc != IntPtr.Zero)
        {
            if (_sampleBitmap != IntPtr.Zero)
            {
                SelectObject(_sampleMemDc, _samplePrevious);
            }
            DeleteDC(_sampleMemDc);
            _sampleMemDc = IntPtr.Zero;
        }
        if (_sampleBitmap != IntPtr.Zero)
        {
            DeleteObject(_sampleBitmap);
            _sampleBitmap = IntPtr.Zero;
        }
        _samplePrevious = IntPtr.Zero;
    }

    private bool StripShowsGameContent()
    {
        if (!EnsureSampleSurface())
        {
            return false;
        }
        var screen = GetDC(IntPtr.Zero);
        if (screen == IntPtr.Zero)
        {
            return false;
        }
        try
        {
            var sampleY = _probeY;
            var bright = 0;
            var trusted = 0;
            for (var index = 1; index <= 3; index++)
            {
                var sampleX = _windowX + _windowWidth * index / 4;
                // 只有这个像素确实属于游戏窗口时才相信它（被别的窗口挡住时读到的是别的程序）。
                if (WindowFromPoint(new POINT { X = sampleX, Y = sampleY }) != _gameWindow)
                {
                    continue;
                }
                if (!BitBlt(_sampleMemDc, 0, 0, 1, 1, screen, sampleX, sampleY, SrcCopy))
                {
                    continue;
                }
                var color = GetPixel(_sampleMemDc, 0, 0);
                if (color == ClrInvalid)
                {
                    continue;
                }
                trusted++;
                if ((color & 0xFF) >= 235)
                {
                    bright++;
                }
            }
            return trusted > 0 && bright < trusted;
        }
        finally
        {
            ReleaseDC(IntPtr.Zero, screen);
        }
    }


    private IntPtr OnWindowMessage(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam)
    {
        try
        {
            switch (message)
            {
                case WmEraseBackground:
                    return new IntPtr(1);
                case WmPaint:
                    Paint(hwnd);
                    return IntPtr.Zero;
                case WmNcHitTest:
                    return new IntPtr(HtTransparent);
            }
        }
        catch (Exception ex)
        {
            _logger.Warn($"Skip intro 启动遮罩绘制异常: {ex.Message}");
        }
        return DefWindowProcW(hwnd, message, wParam, lParam);
    }

    private void Paint(IntPtr hwnd)
    {
        var paint = new PAINTSTRUCT { rgbReserved = new byte[32] };
        var hdc = BeginPaint(hwnd, ref paint);
        if (hdc == IntPtr.Zero)
        {
            return;
        }
        EnsureBrushes();
        if (!GetClientRect(hwnd, out var client))
        {
            EndPaint(hwnd, ref paint);
            return;
        }

        FillRect(hdc, ref client, _bgBrush);

        SetBkMode(hdc, TransparentBkMode);
        var previousFont = SelectObject(hdc, _font);
        SetTextColor(hdc, ColorRef(0x8A, 0x8A, 0x8A));
        var textRect = new RECT
        {
            Left = 0,
            Top = client.Bottom / 2 - 34,
            Right = client.Right,
            Bottom = client.Bottom / 2 + 2,
        };
        DrawTextW(hdc, "正在加载游戏…", -1, ref textRect, DtCenter | DtVCenter | DtSingleLine);

        const int barWidth = 220;
        const int barHeight = 3;
        const int sweep = 56;
        var left = (client.Right - barWidth) / 2;
        var top = client.Bottom / 2 + 28;
        var track = new RECT { Left = left, Top = top, Right = left + barWidth, Bottom = top + barHeight };
        FillRect(hdc, ref track, _trackBrush);

        var offset = (int)(_phase % (barWidth + sweep));
        var highlightLeft = Math.Max(left, left + offset - sweep);
        var highlightRight = Math.Min(left + barWidth, left + offset);
        if (highlightRight > highlightLeft)
        {
            var highlight = new RECT
            {
                Left = highlightLeft,
                Top = top,
                Right = highlightRight,
                Bottom = top + barHeight,
            };
            FillRect(hdc, ref highlight, _fillBrush);
        }

        SelectObject(hdc, previousFont);
        EndPaint(hwnd, ref paint);
    }

    private void EnsureWindowClass()
    {
        if (_classRegistered)
        {
            return;
        }
        _classRegistered = true;
        var windowClass = new WNDCLASSEX
        {
            cbSize = (uint)Marshal.SizeOf<WNDCLASSEX>(),
            lpfnWndProc = _wndProcPtr,
            hInstance = GetModuleHandleW(null),
            lpszClassName = WindowClass,
        };
        if (RegisterClassExW(ref windowClass) == 0 && Marshal.GetLastWin32Error() != 1410)
        {
            _logger.Warn($"Skip intro 注册遮罩窗口类失败（{Marshal.GetLastWin32Error()}）。");
        }
    }

    private void EnsureBrushes()
    {
        if (_bgBrush != IntPtr.Zero)
        {
            return;
        }
        _bgBrush = CreateSolidBrush(ColorRef(0x19, 0x19, 0x19));
        _trackBrush = CreateSolidBrush(ColorRef(0x2E, 0x2E, 0x2E));
        _fillBrush = CreateSolidBrush(ColorRef(0x7A, 0x7A, 0x7A));
        _font = CreateFontW(-20, 0, 0, 0, 400, 0, 0, 0, DefaultCharset, 0, 0, 0, 0, "Microsoft YaHei UI");
    }

    private void DisposeBrushes()
    {
        foreach (var handle in new[] { _bgBrush, _trackBrush, _fillBrush, _font })
        {
            if (handle != IntPtr.Zero)
            {
                DeleteObject(handle);
            }
        }
        _bgBrush = _trackBrush = _fillBrush = _font = IntPtr.Zero;
        ReleaseSampleSurface();
    }

    // 开始淡出；淡出结束（UpdateFadeOut）后销毁窗口并结束线程。
    private void Release(string reason)
    {
        if (_released)
        {
            return;
        }
        _released = true;
        _fadeOutStarted = _clock.ElapsedMilliseconds;
        if (_hwnd == IntPtr.Zero)
        {
            _stopped = true;
            return;
        }
        _logger.Info($"Skip intro 启动遮罩开始淡出（{reason}，+{_clock.ElapsedMilliseconds}ms，进程 +{UptimeMs()}ms）。");
    }

    private static uint ColorRef(byte red, byte green, byte blue) =>
        (uint)(red | (green << 8) | (blue << 16));

    // ---- Win32 ----

    private delegate IntPtr WndProcDelegate(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam);

    private delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc callback, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint processId);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassNameW(IntPtr hwnd, StringBuilder buffer, int size);

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PAINTSTRUCT
    {
        public IntPtr hdc;
        public int fErase;
        public RECT rcPaint;
        public int fRestore;
        public int fIncUpdate;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 32)] public byte[] rgbReserved;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WNDCLASSEX
    {
        public uint cbSize;
        public uint style;
        public IntPtr lpfnWndProc;
        public int cbClsExtra;
        public int cbWndExtra;
        public IntPtr hInstance;
        public IntPtr hIcon;
        public IntPtr hCursor;
        public IntPtr hbrBackground;
        [MarshalAs(UnmanagedType.LPWStr)] public string? lpszMenuName;
        [MarshalAs(UnmanagedType.LPWStr)] public string lpszClassName;
        public IntPtr hIconSm;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MSG
    {
        public IntPtr hwnd;
        public uint message;
        public IntPtr wParam;
        public IntPtr lParam;
        public uint time;
        public POINT pt;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandleW(string? name);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern ushort RegisterClassExW(ref WNDCLASSEX windowClass);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateWindowExW(
        uint exStyle,
        string className,
        string windowName,
        uint style,
        int x,
        int y,
        int width,
        int height,
        IntPtr parent,
        IntPtr menu,
        IntPtr instance,
        IntPtr param);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr DefWindowProcW(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool DestroyWindow(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hwnd, uint command);

    [DllImport("user32.dll")]
    private static extern bool UpdateWindow(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern bool SetLayeredWindowAttributes(IntPtr hwnd, uint colorKey, byte alpha, uint flags);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(
        IntPtr hwnd,
        IntPtr insertAfter,
        int x,
        int y,
        int width,
        int height,
        uint flags);

    [DllImport("user32.dll")]
    private static extern bool GetClientRect(IntPtr hwnd, out RECT rect);

    [DllImport("user32.dll")]
    private static extern bool ClientToScreen(IntPtr hwnd, ref POINT point);

    [DllImport("user32.dll")]
    private static extern bool IsWindow(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern IntPtr WindowFromPoint(POINT point);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern bool IsIconic(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern bool InvalidateRect(IntPtr hwnd, IntPtr rect, bool erase);

    [DllImport("user32.dll")]
    private static extern bool InvalidateRect(IntPtr hwnd, ref RECT rect, bool erase);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool PeekMessageW(out MSG message, IntPtr hwnd, uint filterMin, uint filterMax, uint remove);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool TranslateMessage(ref MSG message);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr DispatchMessageW(ref MSG message);

    [DllImport("user32.dll")]
    private static extern IntPtr BeginPaint(IntPtr hwnd, ref PAINTSTRUCT paint);

    [DllImport("user32.dll")]
    private static extern bool EndPaint(IntPtr hwnd, ref PAINTSTRUCT paint);

    [DllImport("user32.dll")]
    private static extern int FillRect(IntPtr hdc, ref RECT rect, IntPtr brush);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int DrawTextW(IntPtr hdc, string text, int length, ref RECT rect, uint format);

    [DllImport("gdi32.dll")]
    private static extern int SetBkMode(IntPtr hdc, int mode);

    [DllImport("gdi32.dll")]
    private static extern uint SetTextColor(IntPtr hdc, uint color);

    [DllImport("user32.dll")]
    private static extern IntPtr GetDC(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(IntPtr hwnd, IntPtr hdc);

    [DllImport("gdi32.dll")]
    private static extern uint GetPixel(IntPtr hdc, int x, int y);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateCompatibleDC(IntPtr hdc);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateCompatibleBitmap(IntPtr hdc, int width, int height);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteDC(IntPtr hdc);

    [DllImport("gdi32.dll")]
    private static extern bool BitBlt(
        IntPtr destination,
        int x,
        int y,
        int width,
        int height,
        IntPtr source,
        int sourceX,
        int sourceY,
        uint rasterOperation);

    [DllImport("gdi32.dll")]
    private static extern IntPtr SelectObject(IntPtr hdc, IntPtr gdiObject);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr gdiObject);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateSolidBrush(uint color);

    [DllImport("gdi32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateFontW(
        int height,
        int width,
        int escapement,
        int orientation,
        int weight,
        uint italic,
        uint underline,
        uint strikeOut,
        uint charSet,
        uint outputPrecision,
        uint clipPrecision,
        uint quality,
        uint pitchAndFamily,
        string faceName);
}
