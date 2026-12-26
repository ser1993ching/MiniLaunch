using System.Runtime.InteropServices;
using System.Text;

namespace MiniLaunch;

public sealed class MainWindow
{
    public const string ClassName = "MiniLaunchWnd";
    const int EditId = 1;
    const int VisibleRows = 8;
    const int AnimTimerId = 1;
    const int AnimDurationMs = 140;
    const uint AnimIntervalMs = 15;

    // 基准尺寸（96 DPI）
    const int BaseW = 720, BasePad = 16, BaseRowH = 54, BaseFooterH = 38, BaseIcon = 34;
    const int BaseSearchH = 54, BaseRadius = 12, BaseSearchRadius = 12;

    static readonly Win32.WndProcDelegate s_wndProc = WndProcStatic;
    static readonly Win32.SubclassProcDelegate s_editProc = EditProcStatic;
    /// <summary>explorer 重启后的系统广播：托盘图标需要重建（消息 ID 动态注册）。</summary>
    static readonly uint s_taskbarCreated = Win32.RegisterWindowMessageW("TaskbarCreated");
    static MainWindow? s_this;
    public static MainWindow? Instance => s_this;

    public IntPtr Hwnd;
    IntPtr _edit;

    readonly AppConfig _cfg;
    readonly SearchEngine _search;
    readonly IconCache _icons;
    readonly Action<Entry, bool> _onLaunch; // (条目, 是否管理员运行)
    readonly Action _rescan;
    readonly Action<string[]> _addFiles;

    Entry[] _results = Array.Empty<Entry>();
    int _sel, _offset = -1, _hover = -1;
    bool _trackMouse;
    /// <summary>置位时忽略 EDIT 的 EN_CHANGE（ShowWin 清空搜索框时用，避免一次呼出跑两遍查询）。</summary>
    bool _suppressRequery;
    /// <summary>双缓冲缓存（每帧新建整窗 DIB 太浪费：720×568×4 ≈ 1.6MB/帧）。</summary>
    IntPtr _memDC, _memBmp;
    int _memW, _memH;

    /// <summary>预览模式（--preview 启动）：不因失焦自动隐藏，便于截图与界面调试。</summary>
    public bool PreviewMode;

    /// <summary>窗口显示动画状态（仅淡入，约 140ms；仅显示期间存在临时 timer）。</summary>
    bool _animating;
    long _animStartTicks;

    /// <summary>DPI 重算后的布局尺寸（自检用：校验窗口客户区与之一致）。</summary>
    internal int LayoutWidth => _w;
    internal int LayoutHeight => _h;

    float _scale = 1f;
    int _w, _h, _pad, _rowH, _icon, _radius;
    int _searchTop, _searchH, _dividerY, _listTop, _footerY, _footerH;
    IntPtr _fontMain, _fontSub, _fontEdit, _fontSmall, _fontKey;
    IntPtr _appIcon;
    IntPtr _brushHover, _brushSel, _brushEditBg, _brushCap, _brushTrack, _brushThumb, _brushBorder;

    MainWindow(AppConfig cfg, SearchEngine search, IconCache icons, Action<Entry, bool> onLaunch, Action rescan, Action<string[]> addFiles)
    {
        _cfg = cfg;
        _search = search;
        _icons = icons;
        _onLaunch = onLaunch;
        _rescan = rescan;
        _addFiles = addFiles;
    }

    public static MainWindow Create(AppConfig cfg, SearchEngine search, IconCache icons,
        Action<Entry, bool> onLaunch, Action rescan, Action<string[]> addFiles)
    {
        var self = new MainWindow(cfg, search, icons, onLaunch, rescan, addFiles);
        s_this = self;
        self.RecalcMetrics(1f);

        var hinst = Win32.GetModuleHandleW(null);
        var wc = new Win32.WNDCLASSW
        {
            lpfnWndProc = Marshal.GetFunctionPointerForDelegate(s_wndProc),
            hInstance = hinst,
            hCursor = Win32.LoadCursorW(IntPtr.Zero, Win32.IDC_ARROW),
            hbrBackground = IntPtr.Zero,
            lpszClassName = ClassName,
        };
        ushort atom = Win32.RegisterClassW(ref wc);
        if (atom == 0) throw new InvalidOperationException("RegisterClassW 失败: " + Marshal.GetLastWin32Error());

        IntPtr hwnd = Win32.CreateWindowExW(
            Win32.WS_EX_TOPMOST | Win32.WS_EX_TOOLWINDOW | Win32.WS_EX_LAYERED,
            ClassName, "", Win32.WS_POPUP,
            100, 100, self._w, self._h,
            IntPtr.Zero, IntPtr.Zero, hinst, IntPtr.Zero);
        if (hwnd == IntPtr.Zero) throw new InvalidOperationException("CreateWindowExW 失败: " + Marshal.GetLastWin32Error());
        self.Hwnd = hwnd;
        return self;
    }

    // ================= 显示/隐藏 =================
    public void ToggleShow()
    {
        if (Win32.IsWindowVisible(Hwnd)) HideWin();
        else ShowWin();
    }

    public void ShowWin()
    {
        Win32.GetCursorPos(out var pt);
        IntPtr mon = Win32.MonitorFromPoint(pt, Win32.MONITOR_DEFAULTTONEAREST);
        var mi = new Win32.MONITORINFO { cbSize = Marshal.SizeOf<Win32.MONITORINFO>() };
        int waL = 0, waT = 0, waW = 1920, waH = 1080;
        if (Win32.GetMonitorInfoW(mon, ref mi))
        {
            waL = mi.rcWork.L; waT = mi.rcWork.T;
            waW = mi.rcWork.Width; waH = mi.rcWork.Height;
        }
        int x = waL + (waW - _w) / 2;
        int y = waT + (int)(waH * 0.30);
        // 小屏（工作区高 < 窗口高）时钳到贴底：否则底部行/底栏掉出屏幕（如 1024×768）
        int maxY = waT + Math.Max(0, waH - _h - Scale(8));
        if (y > maxY) y = maxY;

        bool wasVisible = Win32.IsWindowVisible(Hwnd);
        bool animate = !wasVisible && CanAnimate();
        CancelAnimation(reset: true);
        // 窗口位置始终一步到位（不做位移），动画只改透明度
        Win32.SetWindowPos(Hwnd, Win32.HWND_TOPMOST, x, y, 0, 0, Win32.SWP_NOSIZE);
        if (animate)
        {
            _animStartTicks = Environment.TickCount64;
            _animating = true;
            Win32.SetLayeredWindowAttributes(Hwnd, 0, 0, Win32.LWA_ALPHA);
        }
        else
        {
            Win32.SetLayeredWindowAttributes(Hwnd, 0, 255, Win32.LWA_ALPHA);
        }

        Win32.ShowWindow(Hwnd, Win32.SW_SHOW);
        ForceForeground();
        Program.NotifyFirstShown();
        // 清空搜索框：WM_SETTEXT 会派生 EN_CHANGE → Requery，先置标记避免重复跑一遍查询
        _suppressRequery = true;
        try { Win32.SetWindowTextW(_edit, ""); } finally { _suppressRequery = false; }
        Requery();
        if (Win32.SetFocus(_edit) == IntPtr.Zero) { /* 前台切换失败时下次点击仍有焦点 */ }

        if (animate)
        {
            // 先让首帧在 alpha=0 时画好，再开始淡入，避免淡入过程中出现空白帧
            if (_animating && Win32.IsWindowVisible(Hwnd))
            {
                Win32.UpdateWindow(Hwnd);
                if (Win32.SetTimer(Hwnd, (UIntPtr)AnimTimerId, AnimIntervalMs, IntPtr.Zero) == UIntPtr.Zero)
                    FinishAnimation();
            }
            else if (_animating)
            {
                FinishAnimation();
            }
        }
    }

    public void HideWin()
    {
        CancelAnimation(reset: true);
        Win32.ShowWindow(Hwnd, Win32.SW_HIDE);
        Program.NotifyHidden();
    }

    /// <summary>ease-out cubic：开始快、结束慢，让弹出更柔和。</summary>
    internal static float AnimEase(float t)
    {
        t = Math.Clamp(t, 0f, 1f);
        float inv = 1f - t;
        return 1f - inv * inv * inv;
    }

    bool CanAnimate()
    {
        if (PreviewMode || Hwnd == IntPtr.Zero) return false;
        try
        {
            if (Win32.SystemParametersInfoW(Win32.SPI_GETCLIENTAREAANIMATION, 0, out int enabled, 0))
                return enabled != 0;
        }
        catch { }
        return true;
    }

    void OnAnimTick()
    {
        if (!_animating)
        {
            Win32.KillTimer(Hwnd, (UIntPtr)AnimTimerId);
            return;
        }
        long elapsed = Environment.TickCount64 - _animStartTicks;
        float t = Math.Clamp(elapsed / (float)AnimDurationMs, 0f, 1f);
        byte alpha = (byte)Math.Clamp((int)Math.Round(255 * AnimEase(t)), 0, 255);
        Win32.SetLayeredWindowAttributes(Hwnd, 0, alpha, Win32.LWA_ALPHA);
        if (t >= 1f) FinishAnimation();
    }

    void FinishAnimation()
    {
        if (Hwnd != IntPtr.Zero) Win32.KillTimer(Hwnd, (UIntPtr)AnimTimerId);
        _animating = false;
        if (Hwnd != IntPtr.Zero)
            Win32.SetLayeredWindowAttributes(Hwnd, 0, 255, Win32.LWA_ALPHA);
    }

    void CancelAnimation(bool reset)
    {
        if (!_animating) return;
        if (Hwnd != IntPtr.Zero) Win32.KillTimer(Hwnd, (UIntPtr)AnimTimerId);
        _animating = false;
        if (reset && Hwnd != IntPtr.Zero)
            Win32.SetLayeredWindowAttributes(Hwnd, 0, 255, Win32.LWA_ALPHA);
    }

    /// <summary>外部状态变化（如热键改动）后请求重绘，用于刷新底栏提示。</summary>
    public void RequestRepaint()
    {
        if (Hwnd != IntPtr.Zero) Win32.InvalidateRect(Hwnd, IntPtr.Zero, false);
    }

    void ForceForeground()
    {
        IntPtr fg = Win32.GetForegroundWindow();
        uint t1 = fg == IntPtr.Zero ? 0 : Win32.GetWindowThreadProcessId(fg, out _);
        uint t2 = Win32.GetCurrentThreadId();
        bool attached = false;
        try
        {
            if (t1 != 0 && t1 != t2) attached = Win32.AttachThreadInput(t2, t1, true);
            Win32.SetForegroundWindow(Hwnd);
        }
        finally
        {
            if (attached) Win32.AttachThreadInput(t2, t1, false);
        }
    }

    /// <summary>搜索框当前选区是否为空（EM_GETSEL 低 16 位=起点、高 16 位=终点）。</summary>
    bool SelectionCollapsed()
    {
        long packed = (long)Win32.SendMessageW(_edit, Win32.EM_GETSEL, IntPtr.Zero, IntPtr.Zero);
        int start = (int)(packed & 0xFFFF), end = (int)((packed >> 16) & 0xFFFF);
        return start == end;
    }

    // ================= 查询 =================
    /// <summary>调试/预览用：直接设入搜索词（会触发 EN_CHANGE → Requery）。</summary>
    public void SetQuery(string text)
    {
        if (_edit == IntPtr.Zero || string.IsNullOrEmpty(text)) return;
        Win32.SetWindowTextW(_edit, text);
        Win32.SendMessageW(_edit, Win32.EM_SETSEL, (IntPtr)text.Length, (IntPtr)text.Length);
    }

    public void Requery()
    {
        // 用实际长度分配缓冲：固定 512 会把长查询截断（粘贴一大串路径时搜不到尾部）
        int len = Win32.GetWindowTextLengthW(_edit);
        if (len < 0) len = 0;
        var sb = new StringBuilder(len + 1);
        Win32.GetWindowTextW(_edit, sb, len + 1);
        string text = sb.ToString();
        int max = Math.Max(_cfg.MaxResults, VisibleRows) * 3;
        _results = _search.Query(text, max).ToArray();
        _sel = 0;
        _offset = 0;
        _hover = -1;
        Win32.InvalidateRect(Hwnd, IntPtr.Zero, true);
    }

    void MoveSel(int d)
    {
        if (_results.Length == 0) return;
        int ns = Math.Clamp(_sel + d, 0, _results.Length - 1);
        if (ns == _sel) return;
        _sel = ns;
        if (_sel < _offset) _offset = _sel;
        if (_sel >= _offset + VisibleRows) _offset = _sel - VisibleRows + 1;
        Win32.InvalidateRect(Hwnd, IntPtr.Zero, false);
    }

    void LaunchSelected()
    {
        if (_results.Length > 0 && _sel < _results.Length)
            _onLaunch(_results[_sel], false);
    }

    // ================= 布局 =================
    void RecalcMetrics(float scale)
    {
        _scale = scale;
        _pad = Scale(BasePad);
        _w = Scale(BaseW);
        _rowH = Scale(BaseRowH);
        _icon = Scale(BaseIcon);
        _radius = Scale(BaseRadius);
        _searchTop = _pad;
        _searchH = Scale(BaseSearchH);
        _dividerY = _searchTop + _searchH + Scale(10);
        _listTop = _dividerY + Scale(8);
        _footerH = Scale(BaseFooterH);
        _footerY = _listTop + _rowH * VisibleRows + Scale(4);
        _h = _footerY + _footerH + Scale(6);
    }

    int Scale(int v) => (int)Math.Round(v * _scale);

    static IntPtr MakeFont(int px, int weight, float scale) =>
        Theme.MakeFont(Theme.UiFont, px, weight, scale);

    void CreateFonts()
    {
        DeleteFonts();
        _fontMain = MakeFont(16, Win32.FW_SEMIBOLD, _scale);
        _fontSub = MakeFont(12, Win32.FW_NORMAL, _scale);
        _fontEdit = MakeFont(19, Win32.FW_NORMAL, _scale);
        _fontSmall = MakeFont(11, Win32.FW_NORMAL, _scale);
        _fontKey = MakeFont(11, Win32.FW_SEMIBOLD, _scale);
        if (_edit != IntPtr.Zero)
            Win32.SendMessageW(_edit, Win32.WM_SETFONT, _fontEdit, (IntPtr)1);
    }

    void DeleteFonts()
    {
        foreach (var f in new[] { _fontMain, _fontSub, _fontEdit, _fontSmall, _fontKey })
            if (f != IntPtr.Zero) Win32.DeleteObject(f);
        _fontMain = _fontSub = _fontEdit = _fontSmall = _fontKey = IntPtr.Zero;
    }

    void CreateBrushes()
    {
        _brushHover = Win32.CreateSolidBrush(Theme.Hover);
        _brushSel = Win32.CreateSolidBrush(Theme.SelBottom);
        _brushEditBg = Win32.CreateSolidBrush(Theme.Surface);
        _brushCap = Win32.CreateSolidBrush(Theme.KeyCapBg);
        _brushTrack = Win32.CreateSolidBrush(Theme.Divider);
        _brushThumb = Win32.CreateSolidBrush(Theme.Thumb);
        _brushBorder = Win32.CreateSolidBrush(Theme.SurfaceBorder);
    }

    // 注：只在 WM_DESTROY 调用一次，不必为此加缓存字段
    IntPtr[] Brushes => new[] { _brushHover, _brushSel, _brushEditBg, _brushCap, _brushTrack, _brushThumb, _brushBorder };

    // ================= 窗口过程 =================
    static IntPtr WndProcStatic(IntPtr h, uint msg, IntPtr w, IntPtr l)
    {
        var self = s_this;
        if (self == null) return Win32.DefWindowProcW(h, msg, w, l);
        return self.WndProc(h, msg, w, l);
    }

    IntPtr WndProc(IntPtr h, uint msg, IntPtr w, IntPtr l)
    {
        if (msg == s_taskbarCreated) { Tray.Readd(); return IntPtr.Zero; }
        switch (msg)
        {
            case Win32.WM_CREATE:
                OnCreate(h);
                return IntPtr.Zero;

            case Win32.WM_DPICHANGED:
            {
                CancelAnimation(reset: true);
                float dpi = (ushort)Win32.LOWORD(w);
                RecalcMetrics(dpi / 96f);
                CreateFonts();
                LayoutEdit();
                var rect = Marshal.PtrToStructure<Win32.RECT>(l);
                Win32.SetWindowPos(h, IntPtr.Zero, rect.L, rect.T, rect.Width, rect.Height,
                    Win32.SWP_NOZORDER | Win32.SWP_NOACTIVATE);
                return IntPtr.Zero;
            }

            case Win32.WM_ERASEBKGND:
                return (IntPtr)1;

            case Win32.WM_PAINT:
                OnPaint();
                return IntPtr.Zero;

            case Win32.WM_TIMER:
                if ((int)w == AnimTimerId)
                {
                    OnAnimTick();
                    return IntPtr.Zero;
                }
                break;

            case Win32.WM_CTLCOLOREDIT:
                // 注意：wParam 是 HDC，lParam 才是指控件句柄
                if (l == _edit)
                {
                    Win32.SetTextColor(w, (int)Theme.TextMain);
                    Win32.SetBkColor(w, (int)Theme.Surface);
                    return _brushEditBg;
                }
                break;

            case Win32.WM_ACTIVATE:
                if (Win32.LOWORD(w) == 0 && !PreviewMode) // WA_INACTIVE
                {
                    uint fgThread = Win32.GetWindowThreadProcessId(Win32.GetForegroundWindow(), out _);
                    if (fgThread != Win32.GetCurrentThreadId())
                        HideWin();
                }
                return IntPtr.Zero;

            case Win32.WM_HOTKEY:
                if ((int)w == 1) ToggleShow();
                return IntPtr.Zero;

            case Win32.WM_COMMAND:
                if (Win32.LOWORD(w) == EditId && Win32.HIWORD(w) == Win32.EN_CHANGE && !_suppressRequery)
                    Requery();
                return IntPtr.Zero;

            case Win32.WM_CLOSE:
                // 常驻启动器：Alt+F4 / 系统关闭只隐藏，不退出（退出走托盘菜单，否则热键+托盘全没了，
                // 用户会以为程序「自己消失了」）。
                HideWin();
                return IntPtr.Zero;

            case Win32.WM_APP_SHOW:
                ShowWin();
                return IntPtr.Zero;

            case Win32.WM_APP_SCAN_DONE:
                if (Win32.IsWindowVisible(h)) Requery();
                return IntPtr.Zero;

            case Win32.WM_APP_ICON_READY:
                // 后台提取完图标：并入 LRU 后重绘（图标不再在 UI 线程同步提取）
                if (_icons.Pump()) Win32.InvalidateRect(h, IntPtr.Zero, false);
                return IntPtr.Zero;

            case Win32.WM_APP_PICK_FOLDER:
                // 托盘「添加文件夹…」与调试入口：选目录 → 起名 → 写入 config.json
                Program.PickAndAddFolder(h);
                return IntPtr.Zero;

            case Win32.WM_APP_TRAY:
                Tray.HandleTrayMessage(l, h);
                return IntPtr.Zero;

            case Win32.WM_LBUTTONDOWN:
            {
                int row = HitRow(l);
                if (row >= 0 && row < _results.Length)
                {
                    _sel = row;
                    Win32.InvalidateRect(h, IntPtr.Zero, false);
                }
                return IntPtr.Zero;
            }

            case Win32.WM_LBUTTONUP:
            {
                int row = HitRow(l);
                if (row >= 0 && row < _results.Length && row == _sel)
                    LaunchSelected();
                return IntPtr.Zero;
            }

            case Win32.WM_RBUTTONUP:
            {
                int row = HitRow(l);
                if (row >= 0 && row < _results.Length)
                {
                    var pt = new Win32.POINT { X = Win32.LOWORD(l), Y = Win32.HIWORD(l) };
                    Win32.ClientToScreen(h, ref pt);
                    ItemMenu(row, pt.X, pt.Y);
                }
                return IntPtr.Zero;
            }

            case Win32.WM_CONTEXTMENU:
                if (w == h)
                {
                    if (l == new IntPtr(-1))
                    {
                        // 键盘呼出（Shift+F10 / 菜单键）：没有坐标，在选中行处弹出
                        if (_results.Length == 0) return IntPtr.Zero;
                        int selRow = Math.Clamp(_sel, 0, _results.Length - 1);
                        var kp = new Win32.POINT
                        {
                            X = _pad + Scale(40),
                            Y = _listTop + (Math.Clamp(selRow, _offset, _offset + VisibleRows - 1) - _offset) * _rowH + _rowH / 2,
                        };
                        Win32.ClientToScreen(h, ref kp);
                        ItemMenu(selRow, kp.X, kp.Y);
                        return IntPtr.Zero;
                    }
                    var pt = new Win32.POINT { X = Win32.LOWORD(l), Y = Win32.HIWORD(l) };
                    var client = pt;
                    Win32.ScreenToClient(h, ref client);
                    int row = HitRowAt(client.X, client.Y);
                    if (row >= 0 && row < _results.Length)
                        ItemMenu(row, pt.X, pt.Y);
                    return IntPtr.Zero;
                }
                break;

            case Win32.WM_MOUSEMOVE:
            {
                if (!_trackMouse)
                {
                    var tme = new Win32.TRACKMOUSEEVENT
                    {
                        cbSize = Marshal.SizeOf<Win32.TRACKMOUSEEVENT>(),
                        dwFlags = Win32.TME_LEAVE,
                        hwndTrack = h,
                    };
                    Win32.TrackMouseEvent(ref tme);
                    _trackMouse = true;
                }
                int hv = HitRow(l);
                if (hv != _hover)
                {
                    int old = _hover;
                    _hover = hv;
                    // 只重画变化的两行（悬停态只影响背景），不必重画整窗渐变
                    InvalidateRow(h, old);
                    InvalidateRow(h, hv);
                }
                return IntPtr.Zero;
            }

            case Win32.WM_MOUSELEAVE:
                _trackMouse = false;
                if (_hover != -1) { _hover = -1; Win32.InvalidateRect(h, IntPtr.Zero, false); }
                return IntPtr.Zero;

            case Win32.WM_MOUSEWHEEL:
            {
                int delta = Win32.HIWORD(w);
                int maxOffset = Math.Max(0, _results.Length - VisibleRows);
                int no = Math.Clamp(_offset - Math.Sign(delta) * 3, 0, maxOffset);
                if (no != _offset) { _offset = no; Win32.InvalidateRect(h, IntPtr.Zero, false); }
                return IntPtr.Zero;
            }

            case Win32.WM_DROPFILES:
                OnDropFiles(w);
                return IntPtr.Zero;

            case Win32.WM_QUERYENDSESSION:
                // 关机/注销时 ProcessExit 不保证执行，用量在此先落盘（坑 #8）
                Program.FlushUsage();
                break;

            case Win32.WM_DESTROY:
                CancelAnimation(reset: false);
                ReleaseBuffer();
                DeleteFonts();
                foreach (var b in Brushes)
                    if (b != IntPtr.Zero) Win32.DeleteObject(b);
                if (_appIcon != IntPtr.Zero) { Win32.DestroyIcon(_appIcon); _appIcon = IntPtr.Zero; }
                Win32.PostQuitMessage(0);
                return IntPtr.Zero;
        }
        return Win32.DefWindowProcW(h, msg, w, l);
    }

    void OnCreate(IntPtr h)
    {
        Hwnd = h;
        // WS_EX_LAYERED 窗口必须先设置 alpha 才会显示；默认完全不透明。
        Win32.SetLayeredWindowAttributes(h, 0, 255, Win32.LWA_ALPHA);
        uint dpi = Dpi.ForWindow(h);
        RecalcMetrics(dpi / 96f);
        // 窗口是按 96 DPI 尺寸创建的；高 DPI 下必须把窗口撑到重算后的尺寸，
        // 否则底部行/底栏被裁剪。WM_DPICHANGED 只在 DPI *变化* 时触发，首显不会补。
        Win32.SetWindowPos(h, IntPtr.Zero, 0, 0, _w, _h,
            Win32.SWP_NOMOVE | Win32.SWP_NOZORDER | Win32.SWP_NOACTIVATE);
        CreateFonts();
        CreateBrushes();

        // 窗口图标（Alt+Tab / 任务栏预览）：与托盘同一来源
        _appIcon = AppIcon.Load();
        if (_appIcon != IntPtr.Zero)
        {
            Win32.SendMessageW(h, Win32.WM_SETICON, IntPtr.Zero, _appIcon);   // ICON_SMALL
            Win32.SendMessageW(h, Win32.WM_SETICON, (IntPtr)1, _appIcon);      // ICON_BIG
        }

        IntPtr hinst = Win32.GetModuleHandleW(null);
        // 搜索框：胶囊形 EDIT，左侧留出放大镜图标
        _edit = Win32.CreateWindowExW(0, "EDIT", "",
            Win32.WS_CHILD | Win32.WS_VISIBLE | Win32.ES_LEFT | Win32.ES_AUTOHSCROLL,
            0, 0, 10, 10,
            h, (IntPtr)EditId, hinst, IntPtr.Zero);
        Win32.SetWindowSubclass(_edit, s_editProc, 1, IntPtr.Zero);
        Win32.SendMessageW(_edit, Win32.WM_SETFONT, _fontEdit, (IntPtr)1);
        IntPtr cue = Marshal.StringToHGlobalUni("搜索应用、文件或命令…");
        Win32.SendMessageW(_edit, Win32.EM_SETCUEBANNER, (IntPtr)1, cue);
        Marshal.FreeHGlobal(cue); // 系统已复制字符串，立即释放避免泄漏
        LayoutEdit();
        Win32.DragAcceptFiles(h, true);

        Theme.ApplyModernFrame(h);
    }

    // 搜索胶囊的外框矩形（与 EDIT 位置共享同一套几何）
    Win32.RECT SearchPill(int cx)
    {
        int l = _pad + Scale(30);
        int t = _searchTop + Scale(4);
        return new Win32.RECT { L = l, T = t, R = cx - _pad, B = _searchTop + _searchH - Scale(4) };
    }

    void LayoutEdit()
    {
        if (_edit == IntPtr.Zero) return;
        var outer = SearchPill(_w);
        int l = outer.L + Scale(14), w = outer.Width - Scale(28);
        // 单行 EDIT 不支持 EM_SETRECT（那是多行控件的接口），只能把控件本身摆正：
        // 文字在 EDIT 客户区里贴近顶部（约 3px），所以控件高度取行高、整体下移，
        // 让文字的视觉中心落在胶囊中心上（否则文字会明显偏上）。
        int h = Scale(30);
        int t = (outer.T + outer.B) / 2 - Scale(13);
        Win32.MoveWindow(_edit, l, t, w, h, true);
        // 文本左右内边距
        int mg = Scale(12);
        Win32.SendMessageW(_edit, Win32.EM_SETMARGINS,
            (IntPtr)(Win32.EC_LEFTMARGIN | Win32.EC_RIGHTMARGIN), (IntPtr)((mg << 16) | (mg & 0xFFFF)));
    }

    void OnDropFiles(IntPtr hDrop)
    {
        uint count = Win32.DragQueryFileW(hDrop, 0xFFFFFFFF, null, 0);
        var files = new List<string>((int)count);
        for (uint i = 0; i < count; i++)
        {
            // 先查所需长度，避免 >260 字符的长路径被截断
            uint len = Win32.DragQueryFileW(hDrop, i, null, 0);
            if (len == 0) continue;
            var sb = new StringBuilder((int)len + 1);
            if (Win32.DragQueryFileW(hDrop, i, sb, len + 1) > 0)
                files.Add(sb.ToString());
        }
        Win32.DragFinish(hDrop);
        if (files.Count > 0) _addFiles(files.ToArray());
    }

    int HitRow(IntPtr l) => HitRowAt(Win32.LOWORD(l), Win32.HIWORD(l));

    int HitRowAt(int x, int y)
    {
        if (y < _listTop || y >= _listTop + _rowH * VisibleRows) return -1;
        int row = (y - _listTop) / _rowH;
        return row >= 0 && row < VisibleRows ? _offset + row : -1;
    }

    // ================= 条目菜单 =================
    void ItemMenu(int idx, int sx, int sy)
    {
        var e = _results[idx];
        var m = Win32.CreatePopupMenu();
        if (e.IsWeb)
        {
            // 网站条目：没有「管理员运行」「所在位置」这些概念
            Win32.AppendMenuW(m, Win32.MF_STRING, (UIntPtr)1, "打开网页");
            Win32.AppendMenuW(m, Win32.MF_STRING, (UIntPtr)4, "复制网址");
            Win32.AppendMenuW(m, Win32.MF_SEPARATOR, UIntPtr.Zero, null);
            Win32.AppendMenuW(m, Win32.MF_STRING, (UIntPtr)6, "编辑网站…");
            Win32.AppendMenuW(m, Win32.MF_STRING, (UIntPtr)5, "删除网站");
        }
        else
        {
            Win32.AppendMenuW(m, Win32.MF_STRING, (UIntPtr)1, e.IsFolder ? "打开文件夹" : "打开");
            // 文件夹没有「管理员运行」这回事，置灰避免误解
            if (e.IsFolder)
                Win32.AppendMenuW(m, Win32.MF_STRING | Win32.MF_GRAYED, (UIntPtr)2, "以管理员身份运行");
            else
                Win32.AppendMenuW(m, Win32.MF_STRING, (UIntPtr)2, "以管理员身份运行");
            bool canReveal = e.IsFolder
                ? ParentDir(e.LaunchPath) != null
                : (e.RevealPath.Length > 0 && (File.Exists(e.RevealPath) || Directory.Exists(e.RevealPath)));
            Win32.AppendMenuW(m, Win32.MF_STRING | (canReveal ? 0u : Win32.MF_GRAYED), (UIntPtr)3, "打开所在位置");
            Win32.AppendMenuW(m, Win32.MF_STRING, (UIntPtr)4, "复制路径");
            if (e.Source == EntrySource.Custom)
            {
                Win32.AppendMenuW(m, Win32.MF_SEPARATOR, UIntPtr.Zero, null);
                Win32.AppendMenuW(m, Win32.MF_STRING, (UIntPtr)6, "重命名…");
                Win32.AppendMenuW(m, Win32.MF_STRING, (UIntPtr)5, "从启动器删除");
            }
        }
        Win32.SetForegroundWindow(Hwnd);
        int cmd = Win32.TrackPopupMenu(m, Win32.TPM_RETURNCMD | Win32.TPM_RIGHTBUTTON | Win32.TPM_NONOTIFY,
            sx, sy, 0, Hwnd, IntPtr.Zero);
        Win32.PostMessageW(Hwnd, Win32.WM_NULL, IntPtr.Zero, IntPtr.Zero);
        Win32.DestroyMenu(m);
        switch (cmd)
        {
            case 1: _onLaunch(e, false); break;
            case 2: _onLaunch(e, true); break;
            case 3:
                if (e.IsFolder)
                {
                    string? parent = ParentDir(e.LaunchPath);
                    if (parent != null) Launcher.OpenFolder(parent);
                }
                else Launcher.Reveal(e.RevealPath);
                break;
            case 4: Launcher.SetClipboardText(Hwnd, e.DisplayPath); break;
            case 5:
                if (e.IsWeb) Program.RemoveWebSite(e.LaunchPath);
                else RemoveCustom(e);
                break;
            case 6:
                if (e.IsWeb) Program.EditWebSite(e);
                else Program.RenameCustom(e);
                break;
        }
    }

    /// <summary>取父目录；根目录（如 C:\）与 UNC 共享根（\\server\share）没有父目录，返回 null。</summary>
    internal static string? ParentDir(string path)
    {
        try
        {
            string p = path.Trim().TrimEnd('\\');
            if (p.Length == 0) return null;
            if (p.StartsWith(@"\\", StringComparison.Ordinal))
            {
                // \\server\share\dir → \\server\share；\\server\share 本身没有父目录
                int sep = p.IndexOf('\\', 2);
                if (sep < 0) return null;
                int sep2 = p.IndexOf('\\', sep + 1);
                return sep2 < 0 ? null : p.Substring(0, sep2);
            }
            int i = p.LastIndexOf('\\');
            if (i <= 0) return null;
            string parent = p.Substring(0, i);
            // C:\foo 的父目录是 C:\，不是 C:（C: 表示「C 盘当前目录」，会打开错误位置）
            if (parent.Length == 2 && parent[1] == ':') return parent + "\\";
            return parent;
        }
        catch { return null; }
    }

    void RemoveCustom(Entry e)
    {
        lock (_cfg)
        {
            _cfg.Custom.RemoveAll(c =>
                c.Path.Equals(e.LaunchPath, StringComparison.OrdinalIgnoreCase) && c.Name == e.Name);
            ConfigStore.SaveConfig(_cfg);
        }
        _rescan();
    }

    /// <summary>只刷新第 idx 行（不在可视范围内则忽略）。</summary>
    void InvalidateRow(IntPtr h, int idx)
    {
        if (idx < 0 || idx < _offset || idx >= _offset + VisibleRows) return;
        int y = _listTop + (idx - _offset) * _rowH;
        var r = new Win32.RECT { L = _pad, T = y, R = _w - _pad, B = y + _rowH };
        Win32.InvalidateRectRect(h, ref r, false);
    }

    // ================= 绘制 =================
    void OnPaint()
    {
        IntPtr hdc = Win32.BeginPaint(Hwnd, out var ps);
        try
        {
            Win32.GetClientRect(Hwnd, out var rc);
            int cx = rc.Width, cy = rc.Height;
            if (cx <= 0 || cy <= 0) return;

            IntPtr mem = GetBufferDc(hdc, cx, cy);
            if (mem == IntPtr.Zero) return;

            DrawAll(mem, cx, cy);

            Win32.BitBlt(hdc, 0, 0, cx, cy, mem, 0, 0, Win32.SRCCOPY);
        }
        finally
        {
            Win32.EndPaint(Hwnd, ref ps);
        }
    }

    /// <summary>取双缓冲 DC（尺寸变化时重建；只在本窗口存活期间缓存）。</summary>
    IntPtr GetBufferDc(IntPtr hdc, int cx, int cy)
    {
        if (_memDC != IntPtr.Zero && _memW == cx && _memH == cy) return _memDC;
        ReleaseBuffer();
        _memDC = Win32.CreateCompatibleDC(hdc);
        _memBmp = Win32.CreateCompatibleBitmap(hdc, cx, cy);
        if (_memDC == IntPtr.Zero || _memBmp == IntPtr.Zero)
        {
            ReleaseBuffer();
            return IntPtr.Zero;
        }
        Win32.SelectObject(_memDC, _memBmp);
        _memW = cx;
        _memH = cy;
        return _memDC;
    }

    void ReleaseBuffer()
    {
        // 先删 DC（把位图从 DC 里摘下来）再删位图，否则位图仍被选中时无法释放
        if (_memDC != IntPtr.Zero) { Win32.DeleteDC(_memDC); _memDC = IntPtr.Zero; }
        if (_memBmp != IntPtr.Zero) { Win32.DeleteObject(_memBmp); _memBmp = IntPtr.Zero; }
        _memW = _memH = 0;
    }

    void DrawAll(IntPtr hdc, int cx, int cy)
    {
        var all = new Win32.RECT { L = 0, T = 0, R = cx, B = cy };
        Theme.GradientV(hdc, all, Theme.BgTop, Theme.BgBottom);
        Win32.SetBkMode(hdc, Win32.TRANSPARENT);

        DrawSearchBand(hdc, cx);
        DrawResults(hdc, cx);
        DrawFooter(hdc, cx);
    }

    // 顶部搜索区：放大镜 + 胶囊形搜索框（框体是 EDIT 子窗口，此处只画外圈与图标）
    void DrawSearchBand(IntPtr hdc, int cx)
    {
        // 放大镜
        int gs = Scale(17);
        int gx = _pad + Scale(6);
        int gy = _searchTop + (_searchH - gs) / 2;
        Theme.DrawMagnifier(hdc, gx, gy, gs, Theme.TextDim, Math.Max(1, Scale(2)));

        // 搜索框外框：1px 细边 + 圆角，内部由 EDIT 自己填充
        var outer = SearchPill(cx);
        int r = Scale(BaseSearchRadius);
        var inner = new Win32.RECT { L = outer.L + 1, T = outer.T + 1, R = outer.R - 1, B = outer.B - 1 };
        Theme.FillRoundSolid(hdc, outer, r, _brushBorder);
        Theme.FillRoundSolid(hdc, inner, Math.Max(2, r - 1), _brushEditBg);

        // 分隔线
        Theme.HLine(hdc, _pad + Scale(4), cx - _pad - Scale(4), _dividerY, Theme.Divider);
    }

    void DrawResults(IntPtr hdc, int cx)
    {
        if (_results.Length == 0)
        {
            Win32.SelectObject(hdc, _fontMain);
            Win32.SetTextColor(hdc, (int)Theme.TextSub);
            int y = _listTop + _rowH * 2;
            var r1 = new Win32.RECT { L = _pad, T = y, R = cx - _pad, B = y + Scale(26) };
            Win32.DrawTextW(hdc, "没有找到匹配的项目", -1, ref r1, Theme.AlignCenter);

            Win32.SelectObject(hdc, _fontSub);
            Win32.SetTextColor(hdc, (int)Theme.TextDim);
            var r2 = new Win32.RECT { L = _pad, T = y + Scale(28), R = cx - _pad, B = y + Scale(50) };
            Win32.DrawTextW(hdc, "试试拼音首字母（如 wx 找微信），或把程序拖进窗口添加", -1, ref r2, Theme.AlignCenter);
            return;
        }

        int rows = Math.Min(VisibleRows, _results.Length - _offset);
        for (int i = 0; i < rows; i++)
        {
            int idx = _offset + i;
            var e = _results[idx];
            bool selected = idx == _sel;
            bool hovered = !selected && idx == _hover;
            int y = _listTop + i * _rowH;
            var row = new Win32.RECT
            {
                L = _pad,
                T = y + Scale(2),
                R = cx - _pad - Scale(10),
                B = y + _rowH - Scale(2),
            };

            if (selected)
                Theme.FillRoundGradient(hdc, row, _radius, Theme.SelTop, Theme.SelBottom);
            else if (hovered)
                Theme.FillRoundSolid(hdc, row, _radius, _brushHover);

            // 图标：命中缓存直接画；未命中则排到后台线程提取（避免 WM_PAINT 里同步取图标卡住 UI）
            int iconX = row.L + Scale(12);
            int iconY = y + (_rowH - _icon) / 2;
            if (e.IsWeb)
            {
                // 网站条目没有本地文件，图标画一个地球
                Theme.DrawGlobe(hdc, iconX, iconY, _icon);
            }
            else if (_icons.TryGet(e, out IntPtr hIcon))
            {
                if (hIcon != IntPtr.Zero)
                    Win32.DrawIconEx(hdc, iconX, iconY, hIcon, _icon, _icon, 0, IntPtr.Zero, Win32.DI_NORMAL);
            }
            else
            {
                _icons.Request(e);
            }

            int textX = iconX + _icon + Scale(12);
            int textR = row.R - Scale(10);

            // 右侧标记（管理员 / 文件夹 / 网站），先算宽度再决定标题可用宽度
            if (e.RunAs || e.IsFolder || e.IsWeb)
            {
                Win32.SelectObject(hdc, _fontSmall);
                Win32.SetTextColor(hdc, (int)(selected ? Theme.TextOnSelSub : (e.IsFolder || e.IsWeb ? Theme.TextDim : Theme.Warn)));
                var rTag = new Win32.RECT { L = textR - Scale(52), T = y, R = textR, B = y + _rowH };
                Win32.DrawTextW(hdc, e.IsFolder ? "文件夹" : (e.IsWeb ? "网站" : "管理员"), -1, ref rTag, Theme.AlignRight);
                textR -= Scale(58);
            }

            // 主标题
            Win32.SelectObject(hdc, _fontMain);
            Win32.SetTextColor(hdc, (int)(selected ? Theme.TextOnSel : Theme.TextMain));
            var rName = new Win32.RECT { L = textX, T = y + Scale(8), R = textR, B = y + Scale(8) + Scale(22) };
            Win32.DrawTextW(hdc, e.Name, -1, ref rName, Theme.AlignLeft);

            // 副标题（路径 / AUMID）
            string sub = Shorten(e.DisplayPath, 76);
            if (sub.Length > 0)
            {
                Win32.SelectObject(hdc, _fontSub);
                Win32.SetTextColor(hdc, (int)(selected ? Theme.TextOnSelSub : Theme.TextSub));
                var rSub = new Win32.RECT { L = textX, T = y + Scale(29), R = textR, B = y + Scale(29) + Scale(16) };
                Win32.DrawTextW(hdc, sub, -1, ref rSub, Theme.AlignLeft);
            }
        }

        DrawScrollbar(hdc, cx);
    }

    // 右侧细滚动条（结果多于可视行时出现）
    void DrawScrollbar(IntPtr hdc, int cx)
    {
        if (_results.Length <= VisibleRows) return;
        int trackW = Scale(4);
        int x = cx - _pad - Scale(8);
        int top = _listTop + Scale(4);
        int h = _rowH * VisibleRows - Scale(8);
        var track = new Win32.RECT { L = x, T = top, R = x + trackW, B = top + h };
        Theme.FillRoundSolid(hdc, track, trackW, _brushTrack);

        int total = _results.Length;
        int thumbH = Math.Max(Scale(28), h * VisibleRows / total);
        int maxOffset = Math.Max(1, total - VisibleRows);
        int thumbY = top + (h - thumbH) * Math.Clamp(_offset, 0, maxOffset) / maxOffset;
        var thumb = new Win32.RECT { L = x, T = thumbY, R = x + trackW, B = thumbY + thumbH };
        Theme.FillRoundSolid(hdc, thumb, trackW, _brushThumb);
    }

    // 底部提示栏：快捷键说明 + 当前热键
    void DrawFooter(IntPtr hdc, int cx)
    {
        Theme.HLine(hdc, _pad + Scale(4), cx - _pad - Scale(4), _footerY, Theme.FooterLine);

        int capH = Scale(19);
        int capPad = Scale(6);
        int gap = Scale(6);
        int ty = _footerY + (_footerH - capH) / 2;
        int x = _pad + Scale(2);

        void Hint(string key, string label)
        {
            if (key.Length > 0)
            {
                x = Theme.DrawKeyCap(hdc, x, ty, capH, key, _fontKey, _brushCap, Theme.KeyCapText, capPad);
                x += gap;
            }
            Win32.SelectObject(hdc, _fontSmall);
            Win32.SetTextColor(hdc, (int)Theme.TextDim);
            var r = new Win32.RECT { L = x, T = _footerY, R = x + Scale(140), B = _footerY + _footerH };
            Win32.DrawTextW(hdc, label, -1, ref r, Theme.AlignLeft);
            x += Theme.MeasureText(hdc, _fontSmall, label) + Scale(14);
        }

        Hint("↑↓", "选择");
        Hint("Enter", "打开");
        Hint("Esc", "关闭");

        // 右侧：当前热键
        string hk = Program.Cfg.Hotkey;
        var rRight = new Win32.RECT { L = 0, T = _footerY, R = cx - _pad - Scale(2), B = _footerY + _footerH };
        Win32.SelectObject(hdc, _fontSmall);
        Win32.SetTextColor(hdc, (int)Theme.TextDim);
        Win32.DrawTextW(hdc, "呼出", -1, ref rRight, Theme.AlignRight);
        int hkW = Theme.MeasureText(hdc, _fontKey, hk) + capPad * 2;
        int hkX = rRight.R - Scale(32) - hkW;
        if (hkX > x)
            Theme.DrawKeyCap(hdc, hkX, ty, capH, hk, _fontKey, _brushCap, Theme.KeyCapText, capPad);
    }

    static string Shorten(string s, int max)
    {
        if (s.Length <= max) return s;
        int start = s.Length - (max - 2);
        if (s.Contains('\\'))
        {
            // 路径：从后面往前保留完整目录段，避免把词切断（如 “…\nsys 2022 R2” ）
            int sep = s.IndexOf('\\', start);
            if (sep > 0 && sep < s.Length - 1) return "…" + s.Substring(sep);
            return "…\\" + s.Substring(start).TrimStart('\\');
        }
        return "…" + s.Substring(start);
    }

    // ================= EDIT 子类化 =================
    /// <summary>启动器自己消费、且 EDIT 侧无任何语义的控制字符：一律吞掉，避免 EDIT 默认路径蜂鸣。</summary>
    static bool IsSilentKeyChar(int ch) =>
        ch == Win32.VK_ESCAPE || ch == 0x0D || ch == 0x0A || ch == 0x09;   // Esc / CR / LF / Tab

    static IntPtr EditProcStatic(IntPtr h, uint msg, IntPtr w, IntPtr l, IntPtr id, IntPtr data)
    {
        var self = s_this;
        if (self == null) return Win32.DefSubclassProc(h, msg, w, l);
        if (msg == Win32.WM_KEYDOWN)
        {
            int vk = (int)w & 0xFF;
            switch (vk)
            {
                case Win32.VK_UP: self.MoveSel(-1); return IntPtr.Zero;
                case Win32.VK_DOWN: self.MoveSel(1); return IntPtr.Zero;
                case Win32.VK_RETURN: self.LaunchSelected(); return IntPtr.Zero;
                case Win32.VK_ESCAPE: self.HideWin(); return IntPtr.Zero;
            }
        }
        // 上面吞掉的这些按键，TranslateMessage 仍会各派生一条 WM_CHAR 投给 EDIT（wParam 就是字符码）：
        // 27 = Esc、13/10 = Enter、9 = Tab。EDIT 对「它自己不用」的控制字符走默认路径 MessageBeep，
        // 于是按 Esc/Enter/Tab 都会「叮」一声（系统「默认提示音」）。只拦 WM_KEYDOWN 不够，必须一起吞。
        // 反向注意：0x01(^A)/0x03(^C)/0x16(^V)/0x18(^X)/0x1A(^Z)/0x08(退格) 是 EDIT 真正执行的编辑命令，
        // 它们本身不响（^X 只有在「无内容可剪」时才响，说明命令已执行），吞了会破坏编辑功能。
        if (msg == Win32.WM_CHAR)
        {
            int ch = (int)w;
            if (IsSilentKeyChar(ch)) return IntPtr.Zero;
            // Ctrl+X(0x18) 有选区时 EDIT 正常剪切且不响；没有选区可剪时才 MessageBeep 报「无效操作」。
            // 所以只在选区为空时吞掉这条 WM_CHAR：既不破坏剪切，也消掉这一声。
            if (ch == 0x18 && self.SelectionCollapsed()) return IntPtr.Zero;
        }
        return Win32.DefSubclassProc(h, msg, w, l);
    }
}
