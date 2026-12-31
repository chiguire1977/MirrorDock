// 手机投屏 V23 · 使用 build.ps1 编译
using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace ScrcpyToolbar
{
    static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            if(args.Length<2||!Bridge.Valid(args[0]))return;
            bool isNew;
            using (Mutex mutex = new Mutex(true, Prefs.Event("Toolbar_"+args[1]), out isNew))
            {
                if (!isNew)                               // 已经有一个在运行：通知它重新显示工具栏，然后退出
                {
                    IntPtr existing = Native.FindWindow(null, ToolbarForm.WindowTitle);
                    if (existing != IntPtr.Zero) Native.PostMessage(existing, ToolbarForm.WM_SHOW_TOOLBAR, IntPtr.Zero, IntPtr.Zero);
                    return;
                }
                try { Native.SetProcessDPIAware(); } catch { }
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                int pid = 0;
                if (args.Length > 1 && (!int.TryParse(args[1],out pid) || pid <= 0)) return;
                Application.Run(new ToolbarForm(args.Length > 0 ? args[0] : null, pid, args.Length>2 && args[2]=="off",args.Length>3 && args[3]=="rec"));
            }
        }
    }

    static class Native
    {
        [StructLayout(LayoutKind.Sequential)]
        public struct RECT { public int Left, Top, Right, Bottom; }

        [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
        [DllImport("user32.dll")] public static extern bool IsWindow(IntPtr hWnd);
        [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr hWnd);
        [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr hWnd);
        [DllImport("user32.dll")] public static extern bool IsZoomed(IntPtr hWnd);
        [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);
        [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hWnd);
        [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] public static extern uint MapVirtualKey(uint code, uint mapType);
        [DllImport("user32.dll")] public static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extraInfo);
        [DllImport("user32.dll")] public static extern short GetAsyncKeyState(int vk);
        [DllImport("user32.dll")] public static extern bool AddClipboardFormatListener(IntPtr hWnd);
        [DllImport("user32.dll")] public static extern uint GetClipboardSequenceNumber();
        [DllImport("user32.dll")] public static extern bool RemoveClipboardFormatListener(IntPtr hWnd);
        [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
        [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] static extern IntPtr SetWindowLongPtr64(IntPtr hWnd, int index, IntPtr value);
        [DllImport("user32.dll", EntryPoint = "SetWindowLongW")] static extern int SetWindowLong32(IntPtr hWnd, int index, int value);
        [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr hWnd, int attr, out RECT rect, int size);

        [DllImport("user32.dll")] public static extern bool GetClientRect(IntPtr hWnd, out RECT rect);
        [DllImport("gdi32.dll")] public static extern IntPtr CreateRoundRectRgn(int l, int t, int r, int b, int w, int h);
        [DllImport("gdi32.dll")] public static extern bool DeleteObject(IntPtr obj);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindow(string cls, string title);
        [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr hWnd, int msg, IntPtr w, IntPtr l);
        [DllImport("user32.dll")] public static extern int GetWindowLong(IntPtr hWnd, int index);

        public const uint SWP_NOSIZE = 0x0001, SWP_NOMOVE = 0x0002, SWP_NOZORDER = 0x0004, SWP_NOACTIVATE = 0x0010;
        public static readonly IntPtr HWND_TOPMOST = new IntPtr(-1), HWND_NOTOPMOST = new IntPtr(-2);

        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hWnd, int attr, ref int value, int size);

        // Win11：让窗口使用系统原生圆角（DWMWA_WINDOW_CORNER_PREFERENCE = DWMWCP_ROUND）；旧系统返回 false
        public static bool TryRoundCorners(IntPtr hWnd)
        {
            int pref = 2;
            try { return DwmSetWindowAttribute(hWnd, 33, ref pref, 4) == 0; } catch { return false; }
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr LoadKeyboardLayout(string klid, uint flags);
        [DllImport("user32.dll")] public static extern bool UnloadKeyboardLayout(IntPtr hkl);
        [DllImport("user32.dll")] public static extern IntPtr GetKeyboardLayout(uint threadId);
        [DllImport("user32.dll")] public static extern int GetKeyboardLayoutList(int count, [Out] IntPtr[] list);
        [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr hWnd, IntPtr processId);
        public const int WM_INPUTLANGCHANGEREQUEST = 0x0050;

        // 电脑输入法（微软拼音等）的中/英模式：通过窗口的默认 IME 窗口读写（跨进程可用）
        [DllImport("imm32.dll")] public static extern IntPtr ImmGetDefaultIMEWnd(IntPtr hWnd);
        [DllImport("user32.dll")] static extern IntPtr SendMessageTimeout(IntPtr hWnd, int msg, IntPtr w, IntPtr l, uint flags, uint timeout, out IntPtr result);
        public const int IMC_GETCONVERSIONMODE = 0x0001, IMC_SETCONVERSIONMODE = 0x0002;
        public static int ImeControl(IntPtr hWnd, int command, int value)
        {
            IntPtr ime = ImmGetDefaultIMEWnd(hWnd);
            if (ime == IntPtr.Zero) return -1;
            IntPtr result;
            if (SendMessageTimeout(ime, 0x0283 /* WM_IME_CONTROL */, (IntPtr)command, (IntPtr)value, 0x0002 /* SMTO_ABORTIFHUNG */, 100, out result) == IntPtr.Zero) return -1;
            return (int)(long)result;
        }

        // 低级键盘钩子：处理“投屏窗口里单击 Shift”，并把字符键直接投递给投屏窗口（绕过电脑输入法）
        public delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll")] public static extern IntPtr SetWindowsHookEx(int idHook, LowLevelKeyboardProc fn, IntPtr hMod, uint threadId);
        [DllImport("user32.dll")] public static extern bool UnhookWindowsHookEx(IntPtr hook);
        public delegate IntPtr LowLevelMouseProc(int nCode, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll", EntryPoint = "SetWindowsHookEx")] public static extern IntPtr SetMouseHook(int idHook, LowLevelMouseProc fn, IntPtr hMod, uint threadId);
        [StructLayout(LayoutKind.Sequential)] public struct MSLLHOOKSTRUCT { public int x, y; public uint mouseData, flags, time; public IntPtr extra; }
        [StructLayout(LayoutKind.Sequential)] public struct PT { public int x, y; }
        [DllImport("user32.dll")] public static extern IntPtr WindowFromPoint(PT p);
        [DllImport("user32.dll")] public static extern IntPtr GetAncestor(IntPtr hWnd, uint flags);
        [DllImport("user32.dll")] public static extern bool ScreenToClient(IntPtr hWnd, ref PT p);
        [DllImport("user32.dll")] public static extern IntPtr CallNextHookEx(IntPtr hook, int nCode, IntPtr wParam, IntPtr lParam);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr GetModuleHandle(string name);
        [StructLayout(LayoutKind.Sequential)]
        public struct KBDLLHOOKSTRUCT { public uint vkCode, scanCode, flags, time; public UIntPtr dwExtraInfo; }

        public static IntPtr LayoutOf(IntPtr hWnd)
        {
            return GetKeyboardLayout(GetWindowThreadProcessId(hWnd, IntPtr.Zero));
        }

        public static bool IsUsEnglish(IntPtr hkl)
        {
            return ((long)hkl & 0xFFFF) == 0x0409;
        }

        public static bool IsTopMost(IntPtr hWnd) { return (GetWindowLong(hWnd, -20) & 0x00000008) != 0; }   // WS_EX_TOPMOST

        // 设置 / 取消“始终在最上层”（不激活窗口）
        public static void SetTopMost(IntPtr hWnd, bool on)
        {
            SetWindowPos(hWnd, on ? HWND_TOPMOST : HWND_NOTOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
        }

        // 让工具栏“属于”投屏窗口：始终显示在它上面，随它最小化 / 还原
        public static void SetOwner(IntPtr hWnd, IntPtr owner)
        {
            if (IntPtr.Size == 8) SetWindowLongPtr64(hWnd, -8, owner);   // GWLP_HWNDPARENT
            else SetWindowLong32(hWnd, -8, owner.ToInt32());
        }

        // 取窗口可见边界（去掉 Win10/11 四周不可见的缩放边框）
        public static bool GetVisibleBounds(IntPtr hWnd, out RECT r)
        {
            try
            {
                if (DwmGetWindowAttribute(hWnd, 9, out r, Marshal.SizeOf(typeof(RECT))) == 0) return true;   // DWMWA_EXTENDED_FRAME_BOUNDS
            }
            catch { }
            return GetWindowRect(hWnd, out r);
        }
    }

    // 不显示焦点框、不抢焦点的按钮
    class NoFocusButton : Button
    {
        public NoFocusButton() { SetStyle(ControlStyles.Selectable, false); }
        protected override bool ShowFocusCues { get { return false; } }
    }

    partial class ToolbarForm : Form
    {
        public const string WindowTitle = "ScrcpyToolbarMain";
        public const int WM_SHOW_TOOLBAR = 0x8001;         // WM_APP + 1

        delegate void Act();
        enum BarLayout { Bottom, Side }

        const byte VK_LMENU = 0xA4, VK_LSHIFT = 0xA0;
        const uint KEYEVENTF_EXTENDEDKEY = 0x0001, KEYEVENTF_KEYUP = 0x0002;

        readonly float scale;

        readonly ToolTip tip = new ToolTip();
        readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
        readonly FlowLayoutPanel panel = new FlowLayoutPanel();
        readonly ContextMenuStrip more = new ContextMenuStrip();

        ToolStripMenuItem miScreen, miPanel, miLayout;
        Button btnPin;         // 只在右侧竖条布局里有
        bool pinned;
        bool collapsed;                   // 工具栏是否最小化（收起成一个小按钮）
        const int GapToWindow = 8;        // 工具栏和投屏窗口之间的间隔（按 96 DPI 计）
        int curBtnW;                      // 当前按钮宽度（底部条会根据投屏画面宽度自动调整）
        DateTime lastRoomFix = DateTime.MinValue;   // 上次为工具栏腾位置的时间（避免反复调整）

        // 投屏窗口里的中英文：电脑输入法保持英文模式（字母、Shift、Enter 都原样交给手机输入法）；
        // 单击 Shift 时不让电脑输入法切中/英，只让手机切。离开投屏窗口后恢复电脑输入法原来的模式。
        int savedImeConv = -1;                // 进入投屏窗口前，电脑输入法的模式
        bool imeForcedEnglish;                // 是否由本程序切成了英文模式
        IntPtr kbHook = IntPtr.Zero;
        Native.LowLevelKeyboardProc kbProc;   // 保存委托引用，防止被垃圾回收
        bool shiftHeld, shiftWithOtherKey;
        int shiftDownTick;
        static readonly UIntPtr InjectTag = new UIntPtr(0x53435442u);   // 本程序自己补发的按键（钩子里放行）
        // 图片互传（v17）
        readonly string adbSerial;            // 命令行给的设备地址（可为空）
        readonly int mirrorPid;              // 仅跟随本次投屏进程
        volatile bool clipHasImageOnly;       // 电脑剪贴板：有图片（或图片文件）且没有文字 → 投屏窗口里 Ctrl+V 改为发图到手机
        volatile bool imageBusy;              // 正在传图，避免重复点击
        bool ctrlVSwallowed;                  // 这次 Ctrl+V 的 V 已被拦下（抬起也拦下）
        // 长按拖动选字（v20）：按下左键后的长按判定期内过滤手抖，手机识别为长按 → 选中一个词，接着拖动就是扩展选区
        IntPtr msHook = IntPtr.Zero;
        Native.LowLevelMouseProc msProc;
        bool holding;                         // 按下后的长按判定期（过滤手抖）
        int holdStartTick;
        int holdDx, holdDy, holdX, holdY;     // 判定期内被吞掉的移动累计、按下点
        const int JitterPx = 4;               // 判定期内累计移动不超过这个距离（按 96 DPI 计）就当作手抖
        volatile int holdMs = 650;            // 手机长按时长 + 余量（启动时从手机读取）
        uint lastSentClipSeq;                 // 上次发图时的剪贴板序号（同一次复制 3 秒内不重复发）
        int lastSentTick;
        static readonly string[] ImageExts = { ".png", ".jpg", ".jpeg", ".bmp", ".gif", ".webp", ".heic" };
        readonly Dictionary<uint, bool> postedDown = new Dictionary<uint, bool>();   // 已直接投递“按下”的键（抬起也要投递，避免手机卡键）
        const int BottomButtons = 6, BottomSeparators = 1;   // 底部条的按钮数、分隔线数（要和 BuildLayout 保持一致）

        BarLayout layout;
        IntPtr target = IntPtr.Zero;
        int waitTicks;
        bool screenOff, panelOpen;
        bool roundedByDwm;                // Win11 系统圆角是否生效

        readonly bool recording;
        readonly ContextMenuStrip transfer = new ContextMenuStrip();
        public ToolbarForm(string serial, int pid, bool off, bool rec)
        {
            screenOff = off; recording = rec;
            adbSerial = string.IsNullOrEmpty(serial) ? null : serial.Trim();
            mirrorPid = pid;
            using (Graphics g = CreateGraphics()) scale = g.DpiX / 96f;
            InitTools();
            Text = WindowTitle;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            Location = new Point(-32000, -32000);          // 找到投屏窗口之前先放在屏幕外
            BackColor = Surface;
            tip.ShowAlways = true;

            panel.WrapContents = false;
            panel.AutoSize = true;
            panel.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            panel.BackColor = BackColor;
            Controls.Add(panel);
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;

            BuildMoreMenu();
            BuildLayout();

            #if TEST
            ReadLongPressTimeout();
#else
            InstallKeyboardHook();
#endif

            timer.Interval = 60;
            timer.Tick += OnTick;
            timer.Start();
        }

        // 点按钮时不抢焦点（WS_EX_NOACTIVATE），也不出现在任务栏 / Alt+Tab（WS_EX_TOOLWINDOW）
        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= 0x08000000 | 0x00000080;
                return cp;
            }
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            timer.Stop();StopTools();
            try { Native.RemoveClipboardFormatListener(Handle); } catch { }
            try
            {
                if (kbHook != IntPtr.Zero) Native.UnhookWindowsHookEx(kbHook);
                kbHook = IntPtr.Zero;
                if (msHook != IntPtr.Zero) Native.UnhookWindowsHookEx(msHook);
                msHook = IntPtr.Zero;
                if (imeForcedEnglish && savedImeConv > 0 && target != IntPtr.Zero && Native.IsWindow(target))
                    Native.ImeControl(target, Native.IMC_SETCONVERSIONMODE, savedImeConv);
            }
            catch { }
            transfer.Dispose(); more.Dispose();
            base.OnFormClosed(e);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_SHOW_TOOLBAR)                     // 再次运行“手机投屏”时：展开工具栏
            {
                Reveal();if (collapsed) RestoreToolbar();
                return;
            }
            if (m.Msg == 0x031D)                              // WM_CLIPBOARDUPDATE：电脑剪贴板变了
                {UpdateClipState();CaptureText();}
            base.WndProc(ref m);
        }

        // 最小化工具栏：收起成一个小按钮，点它再展开
        void MinimizeToolbar() { SetCollapsed(true); }
        void RestoreToolbar() { SetCollapsed(false); }

        void SetCollapsed(bool value)
        {
            collapsed = value;
            Persist(p=>p.collapsed=value);Reveal();
            BeginInvoke((MethodInvoker)delegate { BuildLayout(); });   // 等点击事件结束后再重建按钮
        }

        protected override void OnSizeChanged(EventArgs e)
        {
            base.OnSizeChanged(e);
            ApplyShape();
        }

        int S(int v) { return (int)Math.Round(v * scale); }

        // ---------------- 布局 ----------------
        sealed class Palette : ProfessionalColorTable
        {
            public bool Dark;
            Color Base {get{return Dark?Color.FromArgb(35,46,64):Color.White;}}
            public override Color MenuItemSelected { get {return Dark?Color.FromArgb(56,78,110):Color.FromArgb(226,240,255);} }
            public override Color MenuItemBorder { get {return Dark?Color.FromArgb(56,78,110):Color.FromArgb(226,240,255);} }
            public override Color ToolStripDropDownBackground { get {return Base;} }
            public override Color ImageMarginGradientBegin { get {return Base;} }
            public override Color ImageMarginGradientMiddle { get {return Base;} }
            public override Color ImageMarginGradientEnd { get {return Base;} }
            public override Color MenuBorder { get {return Color.FromArgb(176,197,222);} }
        }
        void SwitchRecord()
        {
            try {
#if TEST
                using(var ev=EventWaitHandle.OpenExisting("Local\\ScrcpyV23TestLauncherRecord"))ev.Set();
#else
                using(var ev=EventWaitHandle.OpenExisting("Local\\ScrcpyV21LauncherRecord"))ev.Set();
#endif
            }
            catch {ShowBarTip("请从 V23 启动器打开投屏后使用录屏");}
        }
        void BuildMoreMenu()
        {
            foreach(var m in new []{more,transfer}){
                m.ShowImageMargin=true;
                m.Renderer=new ToolStripProfessionalRenderer(new Palette{Dark=dark});
                m.Font=new Font("Microsoft YaHei UI",10f);
                m.ForeColor=Ink;
                m.ImageScalingSize=new Size(S(19),S(19));
                m.Padding=new Padding(S(5));
                m.Opened+=delegate{Native.TryRoundCorners(m.Handle);};
            }
            miScreen=MenuItem(more,"\uE7E8",screenOff?"点亮手机屏幕":"关闭手机屏幕",ToggleScreen);
            miPanel=MenuItem(more,"\uE91C","下拉通知栏",TogglePanel);
            MenuItem(more,"\uE77F","粘贴到手机",delegate{SendShortcut(Keys.V,false);});
            var images=MenuItem(more,"\uEB9F","图片互传",null);
            images.DropDown=new ToolStripDropDownMenu {Renderer=more.Renderer,Font=more.Font,ForeColor=more.ForeColor};
            foreach (var menu in new ToolStripDropDown[]{transfer,images.DropDown})
            {
                MenuItem(menu,"\uEB9F","手机相册",delegate{OpenTransfer("album");});
                MenuItem(menu,"\uE8B7","手机文件",delegate{OpenTransfer("files");});
                MenuItem(menu,"\uE77F","剪贴板历史",delegate{OpenTransfer("history");});
                MenuItem(menu,"\uE898","电脑图片发到手机",SendClipboardImageToPhone);
                MenuItem(menu,"\uE896","手机最新图片发到电脑",CopyLatestPhoneImageToPc);
            }
            more.Items.Add(new ToolStripSeparator());
            MenuItem(more,"\uE722","截图到电脑",Screenshot);
            MenuItem(more,"\uE714",recording?"停止录屏":"开始录屏",SwitchRecord);
            MenuItem(more,"\uE765","手机实体键盘设置",delegate { SendShortcut(Keys.K, false); });
            more.Items.Add(new ToolStripSeparator());
            MenuItem(more,"\uE713","投屏控制台",delegate{Prefs.Send("control");});
            MenuItem(more,"\uE890","隐藏投屏",delegate{Prefs.Send("hide");});
            miLayout=MenuItem(more,"\uE90E","",ToggleLayout);
            MenuItem(more,"\uE70D","收起工具栏",MinimizeToolbar);
        }
        ToolStripMenuItem MenuItem(ToolStripDropDown targetMenu,string glyph,string label,Act action)
        {
            var icon = new Bitmap(S(22),S(22));
            using (var g=Graphics.FromImage(icon))
            using (var f=new Font("Segoe MDL2 Assets",S(16),GraphicsUnit.Pixel))
            using (var ink=new SolidBrush(Ink))
                g.DrawString(glyph,f,ink,0,0);
            var mi=new ToolStripMenuItem(label,icon);
            mi.Padding=new Padding(S(4),S(7),S(6),S(7));
            if(action!=null)mi.Click+=delegate{action();};
            targetMenu.Items.Add(mi);return mi;
        }
        void Popup(Button b,ContextMenuStrip menu)
        {
            var at=b.PointToScreen(new Point(b.Width+S(12),0));
            Rectangle area=Screen.FromPoint(at).WorkingArea;
            Size sz=menu.GetPreferredSize(Size.Empty);
            if(at.X+sz.Width>area.Right)at.X=Left-sz.Width-S(6);
            at.Y=Math.Max(area.Top,Math.Min(at.Y-S(20),area.Bottom-sz.Height));
            menu.Show(at);
        }
        void BuildLayout()
        {
            panel.SuspendLayout();
            List<Control> old = new List<Control>();
            foreach (Control c in panel.Controls) old.Add(c);
            panel.Controls.Clear();
            foreach (Control c in old) c.Dispose();

            btnPin = null;
            curBtnW = (!collapsed && layout == BarLayout.Bottom) ? FitButtonWidth(BottomButtons, BottomSeparators) : S(38);

            if (collapsed)                                    // 最小化状态：只留一个“展开”按钮
            {
                panel.FlowDirection = FlowDirection.LeftToRight;
                panel.Padding = new Padding(S(2));
                if (layout == BarLayout.Side)
                {
                    AddButton("\uE700", "展开工具栏", RestoreToolbar);
                    Opacity = 1.0;
                }
                else
                {
                    AddButton("\uE70E", "展开工具栏", RestoreToolbar);
                    Opacity = 1.0;
                }
            }
            else if (layout == BarLayout.Side)
            {
                panel.FlowDirection = FlowDirection.TopDown;
                panel.Padding = new Padding(S(5),S(7),S(5),S(7));
                AddButton("\uE72B","返回（Alt+B）",delegate{SendShortcut(Keys.B,false);});
                AddButton("\uE80F","主页（Alt+H）",delegate{SendShortcut(Keys.H,false);});
                AddButton("\uE7C4","最近任务（Alt+S）",delegate{SendShortcut(Keys.S,false);});
                AddSeparator();
                btnPin=AddButton(pinned?"\uE842":"\uE718",PinTip(),TogglePin);
                AddButton("\uE722","截图到电脑",Screenshot);
                var video=AddButton("\uE714",recording?"停止录屏":"开始录屏",SwitchRecord);
                if(recording)video.ForeColor=dark?Color.Salmon:Color.Firebrick;
                Button pic=null, extra=null;
                pic=AddButton("\uEB9F","图片互传",delegate{Popup(pic,transfer);});
                extra=AddButton("\uE712","更多操作",delegate{Popup(extra,more);});
                extra.ForeColor=Color.FromArgb(0,93,216);
                extra.BackColor=Color.FromArgb(226,241,255);
                AddSeparator();
                AddButton("\uE76C","收起工具栏",MinimizeToolbar);
                Opacity = 1.0;
            }
            else
            {
                panel.FlowDirection = FlowDirection.LeftToRight;
                panel.Padding = new Padding(S(8), S(3), S(8), S(3));
                AddButton("\uE72B", "返回（Alt+B）", delegate { SendShortcut(Keys.B, false); });
                AddButton("\uE80F", "主页（Alt+H）", delegate { SendShortcut(Keys.H, false); });
                AddButton("\uE7C4", "最近任务（Alt+S）", delegate { SendShortcut(Keys.S, false); });
                AddSeparator();
                btnPin = AddButton(pinned ? "\uE842" : "\uE718", PinTip(), TogglePin);
                Button moreBtn = null;
                moreBtn = AddButton("\uE712", "更多：熄屏、下拉通知栏、粘贴、图片互传、键盘设置、工具栏位置", delegate { ShowMore(moreBtn); });
                AddButton("\uE921", "最小化工具栏（点小按钮可再展开）", MinimizeToolbar);
                Opacity = 1.0;
            }
            miLayout.Text = layout == BarLayout.Side ? "工具栏移到底部" : "工具栏移到右侧";
            bool footer = layout == BarLayout.Bottom && !collapsed;
            AutoSize = !footer;                               // 下方页脚：宽度跟投屏窗口一致；其它：按内容大小
            panel.ResumeLayout(true);
            PerformLayout();
            if (footer) FitFooter(); else panel.Location = new Point(0, 0);
            ApplyShape();
            if (target != IntPtr.Zero) DockToTarget();
        }

        Button AddButton(string glyph, string tooltip, Act action)
        {
            Button b = new NoFocusButton();
            b.Text = glyph;
            b.Font = new Font("Segoe MDL2 Assets", 12f);
            b.ForeColor = Ink;
            b.BackColor = BackColor;
            b.FlatStyle = FlatStyle.Flat;
            b.FlatAppearance.BorderSize = 0;
            b.FlatAppearance.MouseOverBackColor = dark?Color.FromArgb(52,72,99):Color.FromArgb(222,238,255);
            b.FlatAppearance.MouseDownBackColor = Color.FromArgb(168,213,255);
            b.Size = new Size(curBtnW > 0 ? curBtnW : S(38), S(layout==BarLayout.Side?42:36));
            b.Margin = new Padding(0);
            b.TabStop = false;
            b.UseMnemonic = false;
            b.Cursor = Cursors.Hand;
            tip.SetToolTip(b, tooltip);
            b.Click += delegate { action(); };
            panel.Controls.Add(b);
            return b;
        }

        // 底部条：按投屏画面宽度算按钮宽度（最宽 38、最窄 28，按 96 DPI 计）
        int FitButtonWidth(int buttons, int separators)
        {
            int ideal = S(38), min = S(28);
            Native.RECT r;
            if (target == IntPtr.Zero || !Native.GetVisibleBounds(target, out r)) return ideal;
            int sepW = Math.Max(1, S(1)) + S(8);
            int avail = (r.Right - r.Left) - S(16);         // 页脚和窗口一样宽，减去左右内边距
            int w = (avail - separators * sepW) / buttons;
            return Math.Max(min, Math.Min(ideal, w));
        }

        // 下方页脚：和投屏窗口一样宽，按钮居中
        void FitFooter()
        {
            int w = panel.Width;
            Native.RECT r;
            if (target != IntPtr.Zero && Native.GetVisibleBounds(target, out r)) w = Math.Max(panel.Width, r.Right - r.Left);
            if (ClientSize.Width != w || ClientSize.Height != panel.Height) ClientSize = new Size(w, panel.Height);
            int px = (w - panel.Width) / 2;
            if (panel.Left != px || panel.Top != 0) panel.Location = new Point(px, 0);
        }

        void AddSeparator()
        {
            Panel line = new Panel();
            line.BackColor = Color.FromArgb(214,226,240);
            if (panel.FlowDirection == FlowDirection.TopDown)
            {
                line.Size = new Size(S(28), Math.Max(1, S(1)));
                line.Margin = new Padding(S(5), S(4), S(5), S(4));
            }
            else
            {
                line.Size = new Size(Math.Max(1, S(1)), S(22));
                line.Margin = new Padding(S(4), S(7), S(4), S(7));
            }
            panel.Controls.Add(line);
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            roundedByDwm = Native.TryRoundCorners(Handle);    // Win11：系统原生圆角（边缘平滑）
            ApplyShape();
            try { Native.AddClipboardFormatListener(Handle); } catch { }   // 图片互传：监听电脑剪贴板变化
            UpdateClipState();
        }

        // 圆角：Win11 用系统圆角；旧系统用圆角区域
        void ApplyShape()
        {
            if (roundedByDwm || Width <= 0 || Height <= 0) { if (Region != null) Region = null; return; }
            IntPtr h = Native.CreateRoundRectRgn(0, 0, Width + 1, Height + 1, S(14), S(14));
            Region = Region.FromHrgn(h);
            Native.DeleteObject(h);
        }

        void ShowMore(Button b)
        {
            more.Show(b, new Point(0, 0), ToolStripDropDownDirection.AboveRight);
        }

        void ToggleLayout()
        {
            layout = layout == BarLayout.Side ? BarLayout.Bottom : BarLayout.Side;
            Persist(p=>p.bottom=layout==BarLayout.Bottom);Reveal();
            BeginInvoke((MethodInvoker)delegate { BuildLayout(); });   // 等点击事件结束后再重建按钮
        }

        // ---------------- 跟随投屏窗口 ----------------
        void OnTick(object sender, EventArgs e)
        {
            if (target != IntPtr.Zero && !Native.IsWindow(target)) { Close(); return; }   // 投屏窗口关了，工具栏也退出
            if (target == IntPtr.Zero)
            {
                target = FindScrcpyWindow();
                if (target == IntPtr.Zero)
                {
                    if (++waitTicks > (mirrorPid > 0 ? 50 : 1000)) Close();        // 约 60 秒还没等到投屏窗口，就退出
                    return;
                }
                Native.SetOwner(Handle, target);
                ApplyPin();                                   // 恢复上次的置顶状态
            }
            if(!ProcessTools()){timer.Interval=150;return;}
            timer.Interval = Native.GetForegroundWindow() == target || Control.MouseButtons != MouseButtons.None ? 60 : 150;   // 投屏窗口最小化时，系统会自动把工具栏一起收起
            if (layout == BarLayout.Bottom && !collapsed)
            {
                int want = FitButtonWidth(BottomButtons, BottomSeparators);
                if (Math.Abs(want - curBtnW) >= 2) BuildLayout();   // 投屏窗口大小变了：重新排按钮
            }
            DockToTarget();
            AutoHideBar();
#if TEST
            if(!File.Exists(Host.Here("Toolbar.png")) && Width>5 && Height>5)
                using(var b=new Bitmap(Width,Height)){DrawToBitmap(b,ClientRectangle);b.Save(Host.Here("Toolbar.png"));}
#endif
            KeepImeEnglishInTarget();
        }

        void TogglePin()
        {
            pinned = !pinned;
            Persist(p=>p.pin=pinned);
            ApplyPin();
        }

        void ApplyPin()
        {
            if (target != IntPtr.Zero && Native.IsWindow(target)) Native.SetTopMost(target, pinned);
            Native.SetTopMost(Handle, pinned);
            if (btnPin != null)
            {
                btnPin.ForeColor = pinned ? (dark?Color.LightSkyBlue:Color.FromArgb(0,93,216)) : Ink;
                btnPin.Text = pinned ? "\uE842" : "\uE718";
                tip.SetToolTip(btnPin, PinTip());
            }
        }

        string PinTip()
        {
            return pinned ? "取消固定" : "固定投屏界面（始终显示在最上层）";
        }

        // 找最新启动的、有窗口的 scrcpy 进程
        IntPtr FindScrcpyWindow()
        {
            if (mirrorPid > 0)
            {
                try
                {
                    using (var p = Process.GetProcessById(mirrorPid))
                        return p.ProcessName.Equals("scrcpy", StringComparison.OrdinalIgnoreCase) ? p.MainWindowHandle : IntPtr.Zero;
                }
                catch { return IntPtr.Zero; }
            }
            IntPtr best = IntPtr.Zero;
            DateTime bestTime = DateTime.MinValue;
            foreach (Process p in Process.GetProcessesByName("scrcpy"))
            {
                try
                {
                    IntPtr h = p.MainWindowHandle;
                    if (h == IntPtr.Zero) continue;
                    DateTime t;
                    try { t = p.StartTime; } catch { t = DateTime.MinValue.AddTicks(1); }
                    if (best == IntPtr.Zero || t > bestTime) { best = h; bestTime = t; }
                }
                catch { }
                finally { p.Dispose(); }
            }
            return best;
        }

        void DockToTarget()
        {
            Native.RECT r;
            if (!Native.GetVisibleBounds(target, out r)) return;
            Rectangle area = Screen.FromHandle(target).WorkingArea;
            int x, y;
            if (layout == BarLayout.Bottom)
            {
                if (!collapsed) FitFooter();
                x = r.Left + ((r.Right - r.Left) - Width) / 2;      // 和投屏窗口居中对齐（页脚与窗口同宽）
                y = r.Bottom + S(GapToWindow);                       // 在投屏窗口下方（窗口外面，保持间隔）
                if (y + Height > area.Bottom)                        // 下方放不下
                {
                    if (Native.IsZoomed(target))                     // 窗口最大化：没有“下方”了，只能放在屏幕底部
                        y = area.Bottom - Height;
                    else if (Control.MouseButtons == MouseButtons.None && (DateTime.Now - lastRoomFix).TotalMilliseconds > 800)
                    {
                        lastRoomFix = DateTime.Now;
                        MakeRoomBelow(r, area);                      // 松开鼠标后：把投屏窗口上移/缩小，给工具栏腾出位置
                        return;                                      // 下一轮再按新位置贴靠
                    }
                }
            }
            else
            {
                int gap = S(GapToWindow);
                x = r.Right + gap;                                   // 贴在投屏窗口右侧
                if (x + Width > area.Right) x = r.Left - Width - gap;    // 右边放不下就贴左侧
                if (x < area.Left) x = r.Right - Width;                  // 全屏时叠在窗口内侧右边
                y = r.Top;
                if (y + Height > area.Bottom) y = Math.Max(area.Top, area.Bottom - Height);
                if (y < area.Top) y = area.Top;
            }
            if (x != Left || y != Top)
                Native.SetWindowPos(Handle, IntPtr.Zero, x, y, 0, 0,
                    Native.SWP_NOSIZE | Native.SWP_NOZORDER | Native.SWP_NOACTIVATE);
        }

        // 把投屏窗口上移（太高时按比例缩小），让工具栏能完整放在窗口下方
        void MakeRoomBelow(Native.RECT r, Rectangle area)
        {
            int w = r.Right - r.Left, h = r.Bottom - r.Top;
            int maxH = area.Height - Height - S(GapToWindow);         // 给工具栏（含间隔）留出高度后，窗口最多这么高
            int newW = w, newH = h, newTop;
            if (h > maxH)
            {
                newH = maxH;
                newW = (int)Math.Round(w * (double)maxH / h);        // 按比例缩小，画面不变形
                newTop = area.Top;
            }
            else newTop = area.Bottom - Height - S(GapToWindow) - h;  // 只需要往上挪
            int newLeft = r.Left + (w - newW) / 2;
            Native.RECT wr;
            if (!Native.GetWindowRect(target, out wr)) return;
            int dl = r.Left - wr.Left, dt = r.Top - wr.Top, dr = wr.Right - r.Right, db = wr.Bottom - r.Bottom;   // 不可见边框
            Native.SetWindowPos(target, IntPtr.Zero, newLeft - dl, newTop - dt, newW + dl + dr, newH + dt + db,
                Native.SWP_NOZORDER | Native.SWP_NOACTIVATE);
        }

        // ---------------- 发送快捷键 ----------------
        // 先确保投屏窗口在前台，再发送 左Alt(+Shift)+键；投屏窗口不在前台时绝不发送，避免按到别的程序里
        bool SendShortcut(Keys key, bool withShift)
        {
            if (!BringTargetToFront())
            {
                ShowTip("请先点一下投屏窗口，再点这个按钮");
                return false;
            }
            byte vk = (byte)key;
            byte scan = (byte)Native.MapVirtualKey(vk, 0);
            bool ext = key == Keys.Up || key == Keys.Down || key == Keys.Left || key == Keys.Right;
            uint flags = ext ? KEYEVENTF_EXTENDEDKEY : 0;
            Native.keybd_event(VK_LMENU, 0x38, 0, UIntPtr.Zero);
            if (withShift) Native.keybd_event(VK_LSHIFT, 0x2A, 0, UIntPtr.Zero);
            Native.keybd_event(vk, scan, flags, UIntPtr.Zero);
            Native.keybd_event(vk, scan, flags | KEYEVENTF_KEYUP, UIntPtr.Zero);
            if (withShift) Native.keybd_event(VK_LSHIFT, 0x2A, KEYEVENTF_KEYUP, UIntPtr.Zero);
            Native.keybd_event(VK_LMENU, 0x38, KEYEVENTF_KEYUP, UIntPtr.Zero);
            return true;
        }

        bool BringTargetToFront()
        {
            if (target == IntPtr.Zero || !Native.IsWindow(target)) return false;
            if (Native.GetForegroundWindow() == target) return true;
            Native.SetForegroundWindow(target);
            for (int i = 0; i < 15; i++)
            {
                Thread.Sleep(20);
                if (Native.GetForegroundWindow() == target) return true;
            }
            return false;
        }

        string ScreenTip()
        {
            return screenOff ? "点亮手机屏幕（Alt+Shift+O）" : "关闭手机屏幕，投屏继续（Alt+O）";
        }

        void ToggleScreen()
        {
            bool turnOff = !screenOff;
            if (!SendShortcut(Keys.O, !turnOff)) return;             // 关：Alt+O；开：Alt+Shift+O
            screenOff = turnOff;

            miScreen.Text = screenOff ? "点亮手机屏幕" : "关闭手机屏幕（投屏继续）";
        }

        void TogglePanel()
        {
            if (!SendShortcut(Keys.N, panelOpen)) return;            // 展开：Alt+N；收起：Alt+Shift+N
            panelOpen = !panelOpen;
            miPanel.Text = panelOpen ? "收起通知栏" : "下拉通知栏";
        }

        void ShowTip(string text)
        {
            Point p = PointToClient(Cursor.Position);
            tip.Show(text, this, p.X + S(16), p.Y - S(28), 2500);
        }

        // 显示在工具栏旁边（由 Ctrl+V 或后台任务触发时，鼠标可能不在工具栏上）
        void ShowBarTip(string text)
        {
            if (IsDisposed || concealed || target==IntPtr.Zero || !Native.IsWindowVisible(target)) return;
            Reveal();
            tip.Show(text, this, S(8), -S(34), 4000);
        }

        void BarTipAsync(string text)
        {
            try { if (!IsDisposed) BeginInvoke((MethodInvoker)delegate { ShowBarTip(text); }); } catch { }
        }


    }
}