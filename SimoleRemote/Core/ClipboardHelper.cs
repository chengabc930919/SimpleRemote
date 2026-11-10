using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

namespace SimpleRemote.Core
{
    /// <summary>
    /// 剪贴板写入（**直接用 Win32 剪贴板 API**，不走 WPF / OLE）。
    ///
    /// 【为什么要绕开 Clipboard.SetDataObject】
    /// WPF 的 `Clipboard.SetDataObject(text, true)` 最终走 OLE：
    ///   OleSetClipboard → OleFlushClipboard → OleIsCurrentClipboard …
    /// 其中任意一步拿不到剪贴板就抛 `COMException 0x800401D0 (CLIPBRD_E_CANT_OPEN)`。
    /// 剪贴板是**全局独占**资源：只要有别的程序（剪贴板管理器、输入法、远程工具、
    /// 甚至我们自己刚写过的延迟渲染数据）正开着它，就会失败。
    /// OLE 那条路有几个对我们无意义的内部重试与状态查询，失败时既慢又抛得很难看。
    ///
    /// 现在改用最底层的四步，行为完全可控：
    ///   OpenClipboard(NULL) → EmptyClipboard() → SetClipboardData(CF_UNICODETEXT, hMem) → CloseClipboard()
    /// 拿不到就短等再试（共约 150ms 上限），**失败也不报错、不抛异常**，只记一行 Debug 日志。
    /// </summary>
    public static class ClipboardHelper
    {
        private const int CF_UNICODETEXT = 13;
        private const uint GMEM_MOVEABLE = 0x0002;
        private const uint GMEM_ZEROINIT = 0x0040;

        /// <summary>最后一次失败的原因（仅供日志，不再当作错误弹给用户）</summary>
        public static string LastError { get; private set; }

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool OpenClipboard(IntPtr hWndNewOwner);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool CloseClipboard();

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool EmptyClipboard();

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr SetClipboardData(int uFormat, IntPtr hMem);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr GetClipboardData(int uFormat);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool IsClipboardFormatAvailable(int format);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr GlobalAlloc(uint uFlags, UIntPtr dwBytes);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr GlobalLock(IntPtr hMem);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GlobalUnlock(IntPtr hMem);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr GlobalFree(IntPtr hMem);

        /// <summary>
        /// 写入文本。最多重试约 150ms；失败返回 false（调用方**不要**当成错误弹给用户）。
        /// </summary>
        public static bool SetText(string text)
        {
            if (text == null) text = string.Empty;

            LastError = null;

            //Unicode 文本 + 结尾 \0
            byte[] payload = System.Text.Encoding.Unicode.GetBytes(text + "\0");

            for (int attempt = 0; attempt < 10; attempt++)
            {
                if (attempt > 0) Thread.Sleep(15);

                if (!OpenClipboard(IntPtr.Zero))
                {
                    int err = Marshal.GetLastWin32Error();
                    LastError = "OpenClipboard 失败，Win32 错误码 " + err + "（剪贴板正被其他程序使用）";
                    continue;
                }

                try
                {
                    if (!EmptyClipboard())
                    {
                        LastError = "EmptyClipboard 失败，Win32 错误码 " + Marshal.GetLastWin32Error();
                        continue;
                    }

                    IntPtr hMem = GlobalAlloc(GMEM_MOVEABLE | GMEM_ZEROINIT, (UIntPtr)payload.Length);
                    if (hMem == IntPtr.Zero)
                    {
                        LastError = "GlobalAlloc 失败，Win32 错误码 " + Marshal.GetLastWin32Error();
                        continue;
                    }

                    IntPtr target = GlobalLock(hMem);
                    if (target == IntPtr.Zero)
                    {
                        LastError = "GlobalLock 失败，Win32 错误码 " + Marshal.GetLastWin32Error();
                        GlobalFree(hMem);
                        continue;
                    }

                    Marshal.Copy(payload, 0, target, payload.Length);
                    GlobalUnlock(hMem);

                    //SetClipboardData 成功后内存归系统所有，**不能**再 GlobalFree
                    if (SetClipboardData(CF_UNICODETEXT, hMem) == IntPtr.Zero)
                    {
                        LastError = "SetClipboardData 失败，Win32 错误码 " + Marshal.GetLastWin32Error();
                        GlobalFree(hMem);
                        continue;
                    }

                    LastError = null;
                    return true;
                }
                finally
                {
                    CloseClipboard();
                }
            }

            Debug.WriteLine("[剪贴板] 写入最终失败（按静默处理，不打扰用户）：" + LastError);
            return false;
        }

        /// <summary>读文本；没有文本或读不到都返回 null。</summary>
        public static string GetText()
        {
            for (int attempt = 0; attempt < 5; attempt++)
            {
                if (attempt > 0) Thread.Sleep(15);

                if (!IsClipboardFormatAvailable(CF_UNICODETEXT)) return null;
                if (!OpenClipboard(IntPtr.Zero)) continue;

                try
                {
                    IntPtr handle = GetClipboardData(CF_UNICODETEXT);
                    if (handle == IntPtr.Zero) return null;

                    IntPtr pointer = GlobalLock(handle);
                    if (pointer == IntPtr.Zero) return null;

                    try
                    {
                        return Marshal.PtrToStringUni(pointer);
                    }
                    finally
                    {
                        GlobalUnlock(handle);
                    }
                }
                finally
                {
                    CloseClipboard();
                }
            }

            return null;
        }
    }
}
