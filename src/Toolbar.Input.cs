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
    partial class ToolbarForm
    {
        void InstallKeyboardHook()
        {
            try
            {
                kbProc = KeyboardHook;
                kbHook = Native.SetWindowsHookEx(13 /* WH_KEYBOARD_LL */, kbProc, Native.GetModuleHandle(null), 0);
            }
            catch { kbHook = IntPtr.Zero; }
            try
            {
                msProc = MouseHook;
                msHook = Native.SetMouseHook(14 /* WH_MOUSE_LL */, msProc, Native.GetModuleHandle(null), 0);
            }
            catch { msHook = IntPtr.Zero; }
            ReadLongPressTimeout();
        }

        // ---------------- 长按拖动选中文字（v20，始终生效） ----------------
        // scrcpy 把鼠标左键当手指发给手机：直接拖动 = 滑动页面；安卓选字要“长按住不动，再拖动”。
        // 在投屏画面里按下左键后的 holdMs 毫秒内，累计移动不超过 JitterPx 的手抖被吞掉（手指保持不动），手机识别为长按并选中一个词；超过则立即放行 = 正常滑动。
        // 之后的拖动（手指不抬起）就扩展选区；松开后手机弹出“复制 / 全选…”，复制的文字 scrcpy 会自动同步到电脑剪贴板。
        // 在这段时间内就松开 = 普通点击，照常可以点按钮。
        IntPtr MouseHook(int nCode, IntPtr wParam, IntPtr lParam)
        {
            try
            {
                if (nCode >= 0 && target != IntPtr.Zero)
                {
                    int msg = (int)wParam;
                    if (msg == 0x0202) holding = false;                               // WM_LBUTTONUP
                    else if (msg == 0x0201)                                            // WM_LBUTTONDOWN
                    {
                        Native.MSLLHOOKSTRUCT m = (Native.MSLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(Native.MSLLHOOKSTRUCT));
                        holding = (m.flags & 0x01u) == 0 && Native.GetForegroundWindow() == target && InTargetClient(m.x, m.y);
                        holdStartTick = Environment.TickCount;
                        holdDx = 0; holdDy = 0; holdX = m.x; holdY = m.y;
                    }
                    else if (msg == 0x0200 && holding)                                 // WM_MOUSEMOVE
                    {
                        if (unchecked(Environment.TickCount - holdStartTick) >= holdMs) holding = false;   // 长按已成立：之后的拖动 = 扩展选区
                        else
                        {
                            Native.MSLLHOOKSTRUCT m = (Native.MSLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(Native.MSLLHOOKSTRUCT));
                            holdDx += m.x - holdX; holdDy += m.y - holdY;                 // 被吞掉的移动不会移动光标，所以每次都是相对按下点的增量
                            int lim = S(JitterPx);
                            if (holdDx * holdDx + holdDy * holdDy <= lim * lim) return (IntPtr)1;   // 手抖：不生效，手机继续判定长按
                            holding = false;                                           // 明显拖动：正常滑动
                        }
                    }
                }
            }
            catch { }
            return Native.CallNextHookEx(msHook, nCode, wParam, lParam);
        }

        bool InTargetClient(int x, int y)
        {
            Native.PT p; p.x = x; p.y = y;
            IntPtr w = Native.WindowFromPoint(p);
            if (w == IntPtr.Zero || Native.GetAncestor(w, 2 /* GA_ROOT */) != target) return false;
            Native.RECT rc;
            if (!Native.ScreenToClient(target, ref p) || !Native.GetClientRect(target, out rc)) return false;
            return p.x >= 0 && p.y >= 0 && p.x < rc.Right && p.y < rc.Bottom;
        }

        // 手机的“长按时长”（设置 → 无障碍里可改，默认 400~500 毫秒），再加 200 毫秒余量
        void ReadLongPressTimeout()
        {
            new Thread(delegate ()
            {
                try
                {
                    string outp; int v;
                    RunAdb("shell settings get secure long_press_timeout", 8000, out outp);
                    if (int.TryParse((outp ?? "").Trim(), out v) && v >= 200 && v <= 3000) holdMs = v + 200;
                }
                catch { }
            }) { IsBackground = true }.Start();
        }

        // 投屏窗口在前台时单击 Shift（按下再松开，中间没按别的键，600 毫秒以内）：
        // 1) 给手机补一个空格 → 手机收到 Shift+空格，Gboard 切换中/英（会弹出“中文 / Alphabet”提示）；
        // 2) 再补一个“空键”（vkE8，键盘上不存在，不会传到手机）后松开 Shift，
        //    电脑输入法把这次 Shift 当成组合键，不切换中/英。
        // 另外：字符键（字母、数字、标点、空格、回车、退格、方向键等）直接投递给投屏窗口。
        //    新版微软拼音（TSF）即使处于英文模式也会先截获字符键，scrcpy（SDL）收到的是“已被输入法处理”的键并丢弃，
        //    表现为手机打不出字；Shift 等修饰键不受影响，所以单击 Shift 仍能切换。直接投递的键不经过电脑输入法。
        IntPtr KeyboardHook(int nCode, IntPtr wParam, IntPtr lParam)
        {
            try
            {
                if (nCode >= 0 && target != IntPtr.Zero)
                {
                    Native.KBDLLHOOKSTRUCT k = (Native.KBDLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(Native.KBDLLHOOKSTRUCT));
                    int msg = (int)wParam;
                    bool down = msg == 0x0100 || msg == 0x0104, up = msg == 0x0101 || msg == 0x0105;
                    // Ctrl+V 被改成“发图到手机”时，V 的抬起也拦下
                    if (up && ctrlVSwallowed && k.vkCode == 0x56) { ctrlVSwallowed = false; return (IntPtr)1; }
                    // 投屏窗口里 Ctrl+V，且电脑剪贴板只有图片：scrcpy 只会同步文字，这里改为把图片发到手机相册
                    if (down && k.vkCode == 0x56 && k.dwExtraInfo != InjectTag && clipHasImageOnly && Native.GetForegroundWindow() == target &&
                        Native.GetAsyncKeyState(0x11) < 0 && Native.GetAsyncKeyState(0x12) >= 0 && Native.GetAsyncKeyState(0x10) >= 0 &&
                        Native.GetAsyncKeyState(0x5B) >= 0 && Native.GetAsyncKeyState(0x5C) >= 0)
                    {
                        if (!ctrlVSwallowed) BeginInvoke((MethodInvoker)SendClipboardImageToPhone);   // 长按不重复发
                        ctrlVSwallowed = true;
                        return (IntPtr)1;
                    }
                    // 之前直接投递过“按下”的键：抬起同样投递（即使此时已切到别的窗口），保证手机那边成对
                    if (up && k.dwExtraInfo != InjectTag && postedDown.ContainsKey(k.vkCode))
                    {
                        postedDown.Remove(k.vkCode);
                        PostKeyToTarget(k, false, false);
                        return (IntPtr)1;
                    }
                    if (k.dwExtraInfo != InjectTag && Native.GetForegroundWindow() == target)
                    {
                        bool isShift = k.vkCode == 0xA0 || k.vkCode == 0xA1 || k.vkCode == 0x10;
                        if (isShift)
                        {
                            if (down)
                            {
                                if (!shiftHeld) { shiftHeld = true; shiftWithOtherKey = false; shiftDownTick = Environment.TickCount; }
                            }
                            else if (up)
                            {
                                bool lone = shiftHeld && !shiftWithOtherKey;
                                shiftHeld = false;
                                if (lone)
                                {
                                    uint upFlags = 0x0002u | ((k.flags & 0x01u) != 0 ? 0x0001u : 0u);   // KEYEVENTF_KEYUP (+ EXTENDEDKEY)
                                    if (unchecked(Environment.TickCount - shiftDownTick) < 600)
                                    {
                                        // 手机上的 Gboard 接实体键盘时，切换中/英的键是 Shift+空格（单击 Shift 它不认）。
                                        // 趁 Shift 还按着，把一个空格直接投递给投屏窗口：手机收到 Shift+空格 → 切换中/英；
                                        // 这个空格不经过电脑输入法，所以电脑那边不会切全角/半角。
                                        Native.PostMessage(target, 0x0100 /* WM_KEYDOWN */, (IntPtr)0x20, new IntPtr(0x00390001L));
                                        Native.PostMessage(target, 0x0101 /* WM_KEYUP */, (IntPtr)0x20, new IntPtr(0xC0390001L));
                                    }
                                    Native.keybd_event(0xE8, 0, 0, InjectTag);
                                    Native.keybd_event(0xE8, 0, 0x0002, InjectTag);
                                    Native.keybd_event((byte)k.vkCode, (byte)k.scanCode, upFlags, InjectTag);
                                    return (IntPtr)1;                  // 原来的 Shift 抬起不再往下传（上面已经补发）
                                }
                            }
                        }
                        else
                        {
                            if (down && shiftHeld) shiftWithOtherKey = true;
                            if (down && ShouldPostDirectly(k))
                            {
                                bool repeat = postedDown.ContainsKey(k.vkCode);
                                postedDown[k.vkCode] = true;
                                PostKeyToTarget(k, true, repeat);
                                return (IntPtr)1;              // 不再往下传：电脑输入法收不到这个键
                            }
                        }
                    }
                    else if (Native.GetForegroundWindow() != target) shiftHeld = false;
                }
            }
            catch { }
            return Native.CallNextHookEx(kbHook, nCode, wParam, lParam);
        }

        // 哪些键直接投递：字符键和编辑键，且没有按住 Ctrl / Alt / Win（组合键、系统快捷键、工具栏按钮发的 Alt+键 都照常走）。
        // 修饰键、CapsLock、F1–F24、媒体键、PrintScreen 等不动。
        static bool ShouldPostDirectly(Native.KBDLLHOOKSTRUCT k)
        {
            if ((k.flags & 0x20u) != 0) return false;                               // LLKHF_ALTDOWN
            if (Native.GetAsyncKeyState(0x11) < 0 || Native.GetAsyncKeyState(0x12) < 0 ||
                Native.GetAsyncKeyState(0x5B) < 0 || Native.GetAsyncKeyState(0x5C) < 0) return false;   // Ctrl / Alt / 左右 Win
            uint vk = k.vkCode;
            if (vk == 0x08 || vk == 0x09 || vk == 0x0D || vk == 0x1B) return true;   // 退格、Tab、回车、Esc
            if (vk >= 0x20 && vk <= 0x2E && vk != 0x2C && vk != 0x29 && vk != 0x2A && vk != 0x2B) return true;   // 空格、翻页、Home/End、方向键、Insert/Delete
            if (vk >= 0x30 && vk <= 0x39) return true;                               // 数字
            if (vk >= 0x41 && vk <= 0x5A) return true;                               // 字母
            if (vk >= 0x60 && vk <= 0x6F) return true;                               // 小键盘
            if ((vk >= 0xBA && vk <= 0xC0) || (vk >= 0xDB && vk <= 0xDF) || vk == 0xE2) return true;   // 标点
            return false;
        }

        // 把一个键的按下 / 抬起直接投递给投屏窗口（lParam 按系统格式：扫描码、扩展键、上一状态、转换状态）
        void PostKeyToTarget(Native.KBDLLHOOKSTRUCT k, bool isDown, bool repeat)
        {
            long lp = 1L | ((long)(k.scanCode & 0xFF) << 16);
            if ((k.flags & 0x01u) != 0) lp |= 1L << 24;                              // LLKHF_EXTENDED（方向键、Home/End 等）
            if (isDown) { if (repeat) lp |= 1L << 30; }
            else lp |= (1L << 30) | (1L << 31);
            Native.PostMessage(target, isDown ? 0x0100 /* WM_KEYDOWN */ : 0x0101 /* WM_KEYUP */, (IntPtr)(int)k.vkCode, new IntPtr(lp));
        }

        // 投屏窗口在前台：电脑输入法保持英文模式（否则中文模式下字母会被电脑输入法吃掉，手机收不到）；
        // 离开投屏窗口：把电脑输入法恢复成进入前的模式。
        void KeepImeEnglishInTarget()
        {
            bool targetFg = Native.GetForegroundWindow() == target;
            if (targetFg)
            {
                int conv = Native.ImeControl(target, Native.IMC_GETCONVERSIONMODE, 0);
                if (conv < 0) return;
                if (!imeForcedEnglish) { savedImeConv = conv; imeForcedEnglish = true; }
                if (conv != 0) Native.ImeControl(target, Native.IMC_SETCONVERSIONMODE, 0);   // 中文模式 / 全角 → 英文半角
            }
            else if (imeForcedEnglish)
            {
                imeForcedEnglish = false;
                if (savedImeConv > 0)
                    Native.ImeControl(target, Native.IMC_SETCONVERSIONMODE, savedImeConv);
            }
        }


    }
}
