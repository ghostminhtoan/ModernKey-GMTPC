using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace ModernKey.Hook
{
    public static class KeySender
    {
        private const int INPUT_KEYBOARD = 1;
        private const uint KEYEVENTF_EXTENDEDKEY = 0x0001;
        private const uint KEYEVENTF_KEYUP = 0x0002;
        private const uint KEYEVENTF_UNICODE = 0x0004;

        private const byte VK_BACK = 0x08;
        private const byte VK_TAB = 0x09;
        private const byte VK_RETURN = 0x0D;
        private const byte VK_SHIFT = 0x10;
        private const byte VK_CONTROL = 0x11;
        private const byte VK_V = 0x56;
        private const byte VK_INSERT = 0x2D;
        private const byte VK_LSHIFT = 0xA0;

        private const uint CF_TEXT = 1;
        private const uint CF_BITMAP = 2;
        private const uint CF_DIB = 8;
        private const uint CF_UNICODETEXT = 13;
        private const uint CF_DIBV5 = 17;

        private const uint GMEM_MOVEABLE = 0x0002;

        public const uint WM_CUT = 0x0300;
        public const uint WM_COPY = 0x0301;
        public const uint WM_PASTE = 0x0302;
        public const uint SCI_GETSELECTIONSTART = 2143;
        public const uint SCI_GETSELECTIONEND = 2145;
        public const uint SCI_CUT = 2177;   // Scintilla Direct Cut
        public const uint SCI_COPY = 2178;  // Scintilla Direct Copy
        public const uint SCI_PASTE = 2179; // Scintilla (Notepad++, Code Editor) Direct Paste
        public const uint SCI_SETSEL = 2160; // Scintilla Set Selection (anchor, currentPos)

        public static readonly IntPtr INJECTED_SIGNATURE = (IntPtr)0x4D4F444B; // "MODK"

        #region Win32 P/Invoke

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct GUITHREADINFO
        {
            public int cbSize;
            public int flags;
            public IntPtr hwndActive;
            public IntPtr hwndFocus;
            public IntPtr hwndCapture;
            public IntPtr hwndMenuOwner;
            public IntPtr hwndMoveSize;
            public IntPtr hwndCaret;
            public RECT rcCaret;
        }

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool GetGUIThreadInfo(uint idThread, ref GUITHREADINFO lpgui);

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool PostMessage(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr SendMessage(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr FindWindowEx(IntPtr hwndParent, IntPtr hwndChildAfter, string lpszClass, string lpszWindow);

        [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Auto)]
        private static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

        [DllImport("user32.dll")]
        private static extern uint MapVirtualKey(uint uCode, uint uMapType);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool OpenClipboard(IntPtr hWndNewOwner);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool CloseClipboard();

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool EmptyClipboard();

        [DllImport("user32.dll")]
        private static extern uint EnumClipboardFormats(uint format);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr GetClipboardData(uint format);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr SetClipboardData(uint format, IntPtr hMem);

        [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Auto)]
        private static extern uint RegisterClipboardFormat(string lpszFormat);

        [DllImport("user32.dll")]
        private static extern short GetKeyState(int nVirtKey);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern UIntPtr GlobalSize(IntPtr hMem);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr GlobalLock(IntPtr hMem);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GlobalUnlock(IntPtr hMem);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr GlobalAlloc(uint uFlags, UIntPtr dwBytes);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr GlobalFree(IntPtr hMem);

        [StructLayout(LayoutKind.Sequential)]
        private struct MOUSEINPUT
        {
            public int dx;
            public int dy;
            public uint mouseData;
            public uint dwFlags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct KEYBDINPUT
        {
            public ushort wVk;
            public ushort wScan;
            public uint dwFlags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct HARDWAREINPUT
        {
            public uint uMsg;
            public ushort wParamL;
            public ushort wParamH;
        }

        [StructLayout(LayoutKind.Explicit)]
        private struct INPUTUNION
        {
            [FieldOffset(0)]
            public MOUSEINPUT mi;
            [FieldOffset(0)]
            public KEYBDINPUT ki;
            [FieldOffset(0)]
            public HARDWAREINPUT hi;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct INPUT
        {
            public int type;
            public INPUTUNION u;
        }

        [DllImport("user32.dll", SetLastError = true)]
        private static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

        #endregion

        #region Native Clipboard Snapshot & Exclude Formats

        private static uint _cfExclude1 = 0;
        private static uint _cfExclude2 = 0;
        private static uint _cfExclude3 = 0;
        private static uint _cfExclude4 = 0;

        private static void EnsureExcludeFormats()
        {
            if (_cfExclude1 == 0)
            {
                try
                {
                    _cfExclude1 = RegisterClipboardFormat("CanIncludeInClipboardHistory");
                    _cfExclude2 = RegisterClipboardFormat("CanUploadToCloudStore");
                    _cfExclude3 = RegisterClipboardFormat("Clipboard Viewer Ignore");
                    _cfExclude4 = RegisterClipboardFormat("ExcludeClipboardContentFromMonitorProcessing");
                }
                catch { }
            }
        }

        private static void SetClipboardFlag(uint format)
        {
            if (format == 0) return;
            IntPtr hMem = GlobalAlloc(GMEM_MOVEABLE, (UIntPtr)sizeof(uint));
            if (hMem != IntPtr.Zero)
            {
                IntPtr ptr = GlobalLock(hMem);
                if (ptr != IntPtr.Zero)
                {
                    Marshal.WriteInt32(ptr, 0);
                    GlobalUnlock(hMem);
                    if (SetClipboardData(format, hMem) == IntPtr.Zero)
                    {
                        GlobalFree(hMem);
                    }
                }
                else
                {
                    GlobalFree(hMem);
                }
            }
        }

        public sealed class ClipboardFormatItem
        {
            public uint Format;
            public byte[] Data;
        }

        private static readonly object _clipLock = new object();
        private static List<ClipboardFormatItem> _activeBackupSnapshot = null;
        private static bool _hasActiveBackup = false;
        private static bool _activeBackupHadImage = false;
        private static Timer _restoreTimer = null;

        public static volatile bool SuppressClipboardMonitoring = false;
        public static bool IsInternalClipboardActive => _hasActiveBackup;

        public static List<ClipboardFormatItem> NativeBackupClipboard(out bool hasImage)
        {
            EnsureExcludeFormats();
            hasImage = false;
            var list = new List<ClipboardFormatItem>();

            for (int retry = 0; retry < 10; retry++)
            {
                if (OpenClipboard(IntPtr.Zero))
                {
                    try
                    {
                        uint fmt = 0;
                        while ((fmt = EnumClipboardFormats(fmt)) != 0)
                        {
                            if (fmt == CF_DIB || fmt == CF_DIBV5 || fmt == CF_BITMAP)
                            {
                                hasImage = true;
                            }

                            // Bỏ qua các cờ Exclude Clipboard Monitor
                            if (fmt == _cfExclude1 || fmt == _cfExclude2 || fmt == _cfExclude3 || fmt == _cfExclude4)
                                continue;

                            // Bỏ qua các GDI handle (không phải HGLOBAL byte stream)
                            if (fmt == 2 || fmt == 3 || fmt == 9 || fmt == 14)
                                continue;

                            IntPtr hData = GetClipboardData(fmt);
                            if (hData == IntPtr.Zero) continue;

                            UIntPtr size = GlobalSize(hData);
                            if (size == UIntPtr.Zero) continue;

                            IntPtr ptr = GlobalLock(hData);
                            if (ptr == IntPtr.Zero) continue;

                            try
                            {
                                int len = (int)size;
                                byte[] buf = new byte[len];
                                Marshal.Copy(ptr, buf, 0, len);
                                list.Add(new ClipboardFormatItem { Format = fmt, Data = buf });
                            }
                            finally
                            {
                                GlobalUnlock(hData);
                            }
                        }
                        return list;
                    }
                    finally
                    {
                        CloseClipboard();
                    }
                }
                Thread.Sleep(5);
            }

            return list;
        }

        public static bool NativeSetClipboardText(string text)
        {
            EnsureExcludeFormats();

            for (int retry = 0; retry < 15; retry++)
            {
                if (OpenClipboard(IntPtr.Zero))
                {
                    try
                    {
                        EmptyClipboard();

                        byte[] bytes = Encoding.Unicode.GetBytes(text + "\0");
                        IntPtr hMem = GlobalAlloc(GMEM_MOVEABLE, (UIntPtr)bytes.Length);
                        if (hMem != IntPtr.Zero)
                        {
                            IntPtr ptr = GlobalLock(hMem);
                            if (ptr != IntPtr.Zero)
                            {
                                Marshal.Copy(bytes, 0, ptr, bytes.Length);
                                GlobalUnlock(hMem);
                                if (SetClipboardData(CF_UNICODETEXT, hMem) != IntPtr.Zero)
                                {
                                    // Đặt các cờ loại trừ để Comfort Clipboard, Ditto, Windows 10/11 Clipboard History
                                    // không mở/khóa clipboard và không lưu rác vào lịch sử
                                    SetClipboardFlag(_cfExclude1);
                                    SetClipboardFlag(_cfExclude2);
                                    SetClipboardFlag(_cfExclude3);
                                    SetClipboardFlag(_cfExclude4);
                                    return true;
                                }
                            }
                            GlobalFree(hMem);
                        }
                        return false;
                    }
                    finally
                    {
                        CloseClipboard();
                    }
                }
                Thread.Sleep(5);
            }
            return false;
        }

        public static string NativeGetClipboardText()
        {
            for (int retry = 0; retry < 5; retry++)
            {
                if (OpenClipboard(IntPtr.Zero))
                {
                    try
                    {
                        IntPtr hData = GetClipboardData(CF_UNICODETEXT);
                        if (hData != IntPtr.Zero)
                        {
                            IntPtr ptr = GlobalLock(hData);
                            if (ptr != IntPtr.Zero)
                            {
                                try
                                {
                                    return Marshal.PtrToStringUni(ptr);
                                }
                                finally
                                {
                                    GlobalUnlock(hData);
                                }
                            }
                        }
                        return null;
                    }
                    finally
                    {
                        CloseClipboard();
                    }
                }
                Thread.Sleep(5);
            }
            return null;
        }

        public static bool NativeRestoreClipboard(List<ClipboardFormatItem> items)
        {
            for (int retry = 0; retry < 15; retry++)
            {
                if (OpenClipboard(IntPtr.Zero))
                {
                    try
                    {
                        EmptyClipboard();

                        if (items != null && items.Count > 0)
                        {
                            foreach (var item in items)
                            {
                                IntPtr hMem = GlobalAlloc(GMEM_MOVEABLE, (UIntPtr)item.Data.Length);
                                if (hMem != IntPtr.Zero)
                                {
                                    IntPtr ptr = GlobalLock(hMem);
                                    if (ptr != IntPtr.Zero)
                                    {
                                        Marshal.Copy(item.Data, 0, ptr, item.Data.Length);
                                        GlobalUnlock(hMem);
                                        if (SetClipboardData(item.Format, hMem) == IntPtr.Zero)
                                        {
                                            GlobalFree(hMem);
                                        }
                                    }
                                    else
                                    {
                                        GlobalFree(hMem);
                                    }
                                }
                            }
                        }
                        SetClipboardFlag(_cfExclude1);
                        SetClipboardFlag(_cfExclude2);
                        SetClipboardFlag(_cfExclude3);
                        SetClipboardFlag(_cfExclude4);
                        return true;
                    }
                    finally
                    {
                        CloseClipboard();
                    }
                }
                Thread.Sleep(10);
            }
            return false;
        }

        #endregion

        public static void SendBackspaces(int count)
        {
            if (count <= 0) return;

            INPUT[] inputs = new INPUT[count * 2];
            for (int i = 0; i < count; i++)
            {
                inputs[i * 2] = CreateKeyInput(VK_BACK, 0);
                inputs[i * 2 + 1] = CreateKeyInput(VK_BACK, KEYEVENTF_KEYUP);
            }

            SendInput((uint)inputs.Length, inputs, Marshal.SizeOf(typeof(INPUT)));
        }

        /// <summary>
        /// Giải phóng toàn bộ phím Modifier (Shift, Ctrl, Alt, Win) chuẩn OpenKey C++.
        /// Đồng thời gửi phím MaskKey (0xE8) để ngăn chặn triệt để Menu Bar (khi nhấn Alt) hoặc Start Menu (khi nhấn Win).
        /// </summary>
        public static void ReleaseAllModifiers()
        {
            SendMaskKey();
            INPUT[] cleanModifiers = new INPUT[11];
            cleanModifiers[0] = CreateKeyInput(0xA0, KEYEVENTF_KEYUP); // VK_LSHIFT
            cleanModifiers[1] = CreateKeyInput(0xA1, KEYEVENTF_KEYUP); // VK_RSHIFT
            cleanModifiers[2] = CreateKeyInput(0x10, KEYEVENTF_KEYUP); // VK_SHIFT
            cleanModifiers[3] = CreateKeyInput(0xA2, KEYEVENTF_KEYUP); // VK_LCONTROL
            cleanModifiers[4] = CreateKeyInput(0xA3, KEYEVENTF_KEYUP | KEYEVENTF_EXTENDEDKEY); // VK_RCONTROL
            cleanModifiers[5] = CreateKeyInput(0x11, KEYEVENTF_KEYUP); // VK_CONTROL
            cleanModifiers[6] = CreateKeyInput(0xA4, KEYEVENTF_KEYUP); // VK_LMENU
            cleanModifiers[7] = CreateKeyInput(0xA5, KEYEVENTF_KEYUP | KEYEVENTF_EXTENDEDKEY); // VK_RMENU
            cleanModifiers[8] = CreateKeyInput(0x12, KEYEVENTF_KEYUP); // VK_MENU
            cleanModifiers[9] = CreateKeyInput(0x5B, KEYEVENTF_KEYUP | KEYEVENTF_EXTENDEDKEY); // VK_LWIN
            cleanModifiers[10] = CreateKeyInput(0x5C, KEYEVENTF_KEYUP | KEYEVENTF_EXTENDEDKEY); // VK_RWIN
            SendInput((uint)cleanModifiers.Length, cleanModifiers, Marshal.SizeOf(typeof(INPUT)));
        }

        /// <summary>
        /// Gửi phím che mặt nạ (Mask Key 0xE8) chuẩn AutoHotkey / Microsoft PowerToys để triệt tiêu hoàn toàn
        /// việc kích hoạt Menu Bar / Start Menu khi dùng các tổ hợp phím có Alt / Win.
        /// Tuyệt đối KHÔNG gửi KEYUP giả lập của Alt khi phím Alt vật lý chưa nhả, để tránh kẹt phím!
        /// </summary>
        public static void SuppressAltMenuActivation()
        {
            SendMaskKey();
        }

        public static void SendMaskKey()
        {
            INPUT[] inputs = new INPUT[2];
            inputs[0] = CreateKeyInput(0xE8, 0);
            inputs[1] = CreateKeyInput(0xE8, KEYEVENTF_KEYUP);
            SendInput(2, inputs, Marshal.SizeOf(typeof(INPUT)));
        }

        public static void SendKeyCode(ushort vkCode)
        {
            INPUT[] inputs = new INPUT[2];
            inputs[0] = CreateKeyInput(vkCode, 0);
            inputs[1] = CreateKeyInput(vkCode, KEYEVENTF_KEYUP);
            SendInput(2, inputs, Marshal.SizeOf(typeof(INPUT)));
        }

        /// <summary>
        /// Gửi phím thay thế nguyên tử (Atomic Replace):
        /// Kết hợp Hủy Autocomplete Selection + Backspaces + Ký tự mới trong 1 lệnh SendInput duy nhất.
        /// Tự động gửi phím vật lý thực sự (VK_SPACE / VK_RETURN) chuẩn OpenKey C++ để kích hoạt tìm kiếm hoặc vào web trên Omnibox trình duyệt.
        /// </summary>
        public static void SendReplaceText(int backspaceCount, string newString, bool fixBrowser, bool forceClipboard, int trailingVkCode = 0)
        {
            if (backspaceCount <= 0 && string.IsNullOrEmpty(newString) && trailingVkCode == 0) return;

            // Nếu chuỗi dài hoặc bắt buộc qua clipboard (Macro dài, emoji ngoài BMP...)
            if (!string.IsNullOrEmpty(newString) && ShouldUseClipboard(newString, forceClipboard))
            {
                if (backspaceCount > 0)
                {
                    SendBackspaces(backspaceCount);
                    Thread.Sleep(10);
                }
                SendViaClipboardPaste(newString);

                // Gửi phím vật lý thực sự (Space / Return) sau khi paste hoàn tất chuẩn OpenKey C++
                if (trailingVkCode != 0)
                {
                    ReleaseAllModifiers();
                    if (trailingVkCode == 0x0D) // VK_RETURN
                    {
                        Thread.Sleep(25);
                        SendKeyCode(0x0D);
                    }
                    else if (trailingVkCode == 0x20) // VK_SPACE
                    {
                        Thread.Sleep(10);
                        SendKeyCode(0x20);
                    }
                    else
                    {
                        Thread.Sleep(5);
                        SendKeyCode((ushort)trailingVkCode);
                    }
                }
                return;
            }

            int totalBs = backspaceCount;
            int textLen = string.IsNullOrEmpty(newString) ? 0 : newString.Length;
            int trailingInputs = (trailingVkCode != 0) ? 2 : 0;

            // Khi bật fixBrowser và có Backspace, tách nhịp gửi Backspace và nhịp gửi chữ Unicode (cách 1ms)
            // để Chromium / Facebook Messenger (Lexical) xử lý xong xóa ký tự trước khi chèn ký tự mới.
            if (fixBrowser && totalBs > 0 && (textLen > 0 || trailingInputs > 0))
            {
                INPUT[] bsInputs = new INPUT[totalBs * 2];
                int bIdx = 0;
                for (int i = 0; i < totalBs; i++)
                {
                    bsInputs[bIdx++] = CreateKeyInput(VK_BACK, 0);
                    bsInputs[bIdx++] = CreateKeyInput(VK_BACK, KEYEVENTF_KEYUP);
                }
                SendInput((uint)bsInputs.Length, bsInputs, Marshal.SizeOf(typeof(INPUT)));
                Thread.Sleep(1);

                INPUT[] charInputs = new INPUT[(textLen * 2) + trailingInputs];
                int cIdx = 0;
                for (int i = 0; i < textLen; i++)
                {
                    char ch = newString[i];
                    charInputs[cIdx++] = CreateUnicodeInput(ch, 0);
                    charInputs[cIdx++] = CreateUnicodeInput(ch, KEYEVENTF_KEYUP);
                }
                if (trailingVkCode != 0)
                {
                    charInputs[cIdx++] = CreateKeyInput((ushort)trailingVkCode, 0);
                    charInputs[cIdx++] = CreateKeyInput((ushort)trailingVkCode, KEYEVENTF_KEYUP);
                }
                SendInput((uint)charInputs.Length, charInputs, Marshal.SizeOf(typeof(INPUT)));
                return;
            }

            int totalInputs = (totalBs * 2) + (textLen * 2) + trailingInputs;
            if (totalInputs <= 0) return;

            INPUT[] inputs = new INPUT[totalInputs];
            int idx = 0;

            // 1. Gửi Backspace để xóa đúng số lượng ký tự cũ
            for (int i = 0; i < totalBs; i++)
            {
                inputs[idx++] = CreateKeyInput(VK_BACK, 0);
                inputs[idx++] = CreateKeyInput(VK_BACK, KEYEVENTF_KEYUP);
            }

            // 2. Gửi chuỗi ký tự Unicode mới
            if (textLen > 0)
            {
                for (int i = 0; i < textLen; i++)
                {
                    char ch = newString[i];
                    inputs[idx++] = CreateUnicodeInput(ch, 0);
                    inputs[idx++] = CreateUnicodeInput(ch, KEYEVENTF_KEYUP);
                }
            }

            // 3. Gửi phím vật lý thực sự (Space / Return)
            if (trailingVkCode != 0)
            {
                inputs[idx++] = CreateKeyInput((ushort)trailingVkCode, 0);
                inputs[idx++] = CreateKeyInput((ushort)trailingVkCode, KEYEVENTF_KEYUP);
            }

            // Đẩy vào Message Queue của Windows
            SendInput((uint)inputs.Length, inputs, Marshal.SizeOf(typeof(INPUT)));
        }

        public static bool ShouldUseClipboard(string text, bool forceClipboard)
        {
            if (string.IsNullOrEmpty(text)) return false;
            if (forceClipboard) return true;
            // Chuẩn OpenKey C++: Chỉ dùng clipboard khi có xuống dòng (multiline) hoặc văn bản cực kỳ dài (>= 300 ký tự)
            if (text.IndexOf('\n') >= 0 || text.IndexOf('\r') >= 0) return true;
            if (text.Length >= 300) return true;

            // Ký tự ngoài BMP (như emoji 😏 U+1F60F, surrogate pair)
            for (int i = 0; i < text.Length; i++)
            {
                if (char.IsSurrogate(text[i])) return true;
            }
            return false;
        }

        public static void SendTextSmart(string text, bool forceClipboard, IntPtr targetHwnd = default)
        {
            if (string.IsNullOrEmpty(text)) return;

            if (ShouldUseClipboard(text, forceClipboard))
            {
                SendViaClipboardPaste(text, targetHwnd);
            }
            else
            {
                SendUnicodeString(text);
            }
        }

        public static void SendUnicodeString(string text)
        {
            if (string.IsNullOrEmpty(text)) return;

            INPUT[] inputs = new INPUT[text.Length * 2];
            for (int i = 0; i < text.Length; i++)
            {
                char ch = text[i];
                inputs[i * 2] = CreateUnicodeInput(ch, 0);
                inputs[i * 2 + 1] = CreateUnicodeInput(ch, KEYEVENTF_KEYUP);
            }

            SendInput((uint)inputs.Length, inputs, Marshal.SizeOf(typeof(INPUT)));
        }

        public static void SendKeystrokeSequence(string text)
        {
            if (string.IsNullOrEmpty(text)) return;

            ReleaseAllModifiers();
            Thread.Sleep(20);

            for (int i = 0; i < text.Length; i++)
            {
                char ch = text[i];
                if (ch == '\r')
                {
                    if (i + 1 < text.Length && text[i + 1] == '\n')
                    {
                        continue; // Skip \r in \r\n, handle on \n
                    }
                    INPUT[] retInput = new INPUT[]
                    {
                        CreateKeyInput(VK_RETURN, 0),
                        CreateKeyInput(VK_RETURN, KEYEVENTF_KEYUP)
                    };
                    SendInput(2, retInput, Marshal.SizeOf(typeof(INPUT)));
                }
                else if (ch == '\n')
                {
                    INPUT[] retInput = new INPUT[]
                    {
                        CreateKeyInput(VK_RETURN, 0),
                        CreateKeyInput(VK_RETURN, KEYEVENTF_KEYUP)
                    };
                    SendInput(2, retInput, Marshal.SizeOf(typeof(INPUT)));
                }
                else if (ch == '\t')
                {
                    INPUT[] tabInput = new INPUT[]
                    {
                        CreateKeyInput(VK_TAB, 0),
                        CreateKeyInput(VK_TAB, KEYEVENTF_KEYUP)
                    };
                    SendInput(2, tabInput, Marshal.SizeOf(typeof(INPUT)));
                }
                else
                {
                    INPUT[] charInput = new INPUT[]
                    {
                        CreateUnicodeInput(ch, 0),
                        CreateUnicodeInput(ch, KEYEVENTF_KEYUP)
                    };
                    SendInput(2, charInput, Marshal.SizeOf(typeof(INPUT)));
                }

                if (text.Length > 1)
                {
                    Thread.Sleep(2);
                }
            }
        }

        public static void SendViaClipboardPaste(string text, IntPtr targetHwnd = default)
        {
            if (string.IsNullOrEmpty(text)) return;

            bool hadImage = false;
            lock (_clipLock)
            {
                if (!_hasActiveBackup)
                {
                    _activeBackupSnapshot = NativeBackupClipboard(out _activeBackupHadImage);
                    _hasActiveBackup = true;
                }

                hadImage = _activeBackupHadImage;

                if (_restoreTimer != null)
                {
                    _restoreTimer.Dispose();
                    _restoreTimer = null;
                }
            }

            // 1. Gán chuỗi gõ tắt vào clipboard bằng native Win32 API kèm các cờ Exclude Clipboard Viewer
            bool setSuccess = NativeSetClipboardText(text);
            if (!setSuccess)
            {
                // Fallback nếu clipboard bị app khác lock hoàn toàn
                SendUnicodeString(text);
                return;
            }

            // 2. Dynamic wait: Đảm bảo clipboard kernel đã cập nhật đúng text macro trước khi paste (chuẩn OpenKey C++)
            for (int retry = 0; retry < 10; retry++)
            {
                string cur = NativeGetClipboardText();
                if (cur == text) break;
                Thread.Sleep(5);
            }

            // 3. Đảm bảo clipboard đang rảnh hoàn toàn (không bị ứng dụng clipboard manager ngoài nào mở khóa)
            for (int retry = 0; retry < 20; retry++)
            {
                if (OpenClipboard(IntPtr.Zero))
                {
                    CloseClipboard();
                    break;
                }
                Thread.Sleep(10);
            }

            // 4. Giải phóng triệt để toàn bộ modifier keys (LShift, RShift, Ctrl, Alt) chuẩn OpenKey C++
            ReleaseAllModifiers();

            // Đợi clipboard ổn định
            Thread.Sleep(hadImage ? 60 : 25);

            // 5. Xác định cửa sổ mục tiêu (Target HWND / Focused Child HWND) và phát hiện Scintilla
            bool isScintilla = DetectTargetScintilla(targetHwnd, out IntPtr hFocus);

            // 6. Gửi lệnh dán duy nhất một lần:
            // Đối với Scintilla (Notepad++, Code Editor): Gửi lệnh SCI_PASTE trực tiếp đồng bộ để dán chính xác 1 lần, tránh lặp
            if (isScintilla)
            {
                SendMessage(hFocus, SCI_PASTE, IntPtr.Zero, IntPtr.Zero);
            }
            else
            {
                // Ứng dụng thông thường: Gửi lệnh Ctrl+V NGUYÊN TỬ kèm Hardware Scan Codes (0x1D cho Ctrl, 0x2F cho V)
                INPUT[] ctrlV = new INPUT[4];
                ctrlV[0] = CreateKeyInput(VK_CONTROL, 0, 0x1D);
                ctrlV[1] = CreateKeyInput(VK_V, 0, 0x2F);
                ctrlV[2] = CreateKeyInput(VK_V, KEYEVENTF_KEYUP, 0x2F);
                ctrlV[3] = CreateKeyInput(VK_CONTROL, KEYEVENTF_KEYUP, 0x1D);
                SendInput(4, ctrlV, Marshal.SizeOf(typeof(INPUT)));
            }

            // 7. Lên lịch phục hồi lại clipboard ban đầu
            // Delay 800ms cho văn bản và 1500ms cho hình ảnh để đảm bảo ứng dụng đích hoàn tất paste trước khi khôi phục
            int delayMs = hadImage ? 1500 : 800;

            lock (_clipLock)
            {
                _restoreTimer = new Timer(_ =>
                {
                    List<ClipboardFormatItem> toRestore = null;
                    bool hadBackup = false;

                    lock (_clipLock)
                    {
                        toRestore = _activeBackupSnapshot;
                        hadBackup = _hasActiveBackup;

                        _activeBackupSnapshot = null;
                        _hasActiveBackup = false;
                        _activeBackupHadImage = false;

                        if (_restoreTimer != null)
                        {
                            _restoreTimer.Dispose();
                            _restoreTimer = null;
                        }
                    }

                    if (hadBackup)
                    {
                        NativeRestoreClipboard(toRestore);
                    }
                }, null, delayMs, Timeout.Infinite);
            }
        }

        public static void SendCtrlVPaste()
        {
            ReleaseAllModifiers();
            Thread.Sleep(15);
            INPUT[] ctrlV = new INPUT[4];
            ctrlV[0] = CreateKeyInput(VK_CONTROL, 0, 0x1D);
            ctrlV[1] = CreateKeyInput(VK_V, 0, 0x2F);
            ctrlV[2] = CreateKeyInput(VK_V, KEYEVENTF_KEYUP, 0x2F);
            ctrlV[3] = CreateKeyInput(VK_CONTROL, KEYEVENTF_KEYUP, 0x1D);
            SendInput(4, ctrlV, Marshal.SizeOf(typeof(INPUT)));
        }

        private static INPUT CreateKeyInput(ushort vk, uint flags, ushort scan = 0)
        {
            if (scan == 0 && vk != 0 && (flags & KEYEVENTF_UNICODE) == 0)
            {
                scan = (ushort)MapVirtualKey(vk, 0);
            }

            return new INPUT
            {
                type = INPUT_KEYBOARD,
                u = new INPUTUNION
                {
                    ki = new KEYBDINPUT
                    {
                        wVk = vk,
                        wScan = scan,
                        dwFlags = flags,
                        time = 0,
                        dwExtraInfo = INJECTED_SIGNATURE
                    }
                }
            };
        }

        private static INPUT CreateUnicodeInput(char ch, uint flags)
        {
            return new INPUT
            {
                type = INPUT_KEYBOARD,
                u = new INPUTUNION
                {
                    ki = new KEYBDINPUT
                    {
                        wVk = 0,
                        wScan = (ushort)ch,
                        dwFlags = KEYEVENTF_UNICODE | flags,
                        time = 0,
                        dwExtraInfo = INJECTED_SIGNATURE
                    }
                }
            };
        }

        /// <summary>
        /// Phát hiện điều khiển Scintilla (Notepad++, SciTE, Code Editors...) phục vụ gửi thông điệp nội bộ chính xác.
        /// </summary>
        public static bool DetectTargetScintilla(IntPtr targetHwnd, out IntPtr hFocus)
        {
            IntPtr hForeground = targetHwnd != IntPtr.Zero ? targetHwnd : GetForegroundWindow();
            hFocus = hForeground;
            string className = string.Empty;

            if (hForeground != IntPtr.Zero)
            {
                uint threadId = GetWindowThreadProcessId(hForeground, out _);
                var gui = new GUITHREADINFO();
                gui.cbSize = Marshal.SizeOf(typeof(GUITHREADINFO));
                if (GetGUIThreadInfo(threadId, ref gui) && gui.hwndFocus != IntPtr.Zero)
                {
                    hFocus = gui.hwndFocus;
                }
                StringBuilder sb = new StringBuilder(256);
                if (GetClassName(hFocus, sb, 256) > 0)
                {
                    className = sb.ToString();
                }
            }

            if (!string.IsNullOrEmpty(className) &&
                className.IndexOf("Scintilla", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return true;
            }

            if (hForeground != IntPtr.Zero)
            {
                IntPtr hSci = FindWindowEx(hForeground, IntPtr.Zero, "Scintilla", null);
                if (hSci != IntPtr.Zero)
                {
                    hFocus = hSci;
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Chờ clipboard rảnh (không bị khoá bởi ứng dụng khác hay Clipboard History) trước khi thực hiện thao tác.
        /// </summary>
        private static bool WaitForClipboardReady(int maxWaitMs = 60)
        {
            int elapsed = 0;
            while (elapsed < maxWaitMs)
            {
                if (OpenClipboard(IntPtr.Zero))
                {
                    CloseClipboard();
                    return true;
                }
                Thread.Sleep(5);
                elapsed += 5;
            }
            return false;
        }

        /// <summary>
        /// Khôi phục clipboard ban đầu ngay tức thì, đồng bộ và giải phóng timer cũ.
        /// </summary>
        public static void RestoreClipboardImmediate()
        {
            List<ClipboardFormatItem> toRestore = null;
            bool hadBackup = false;

            lock (_clipLock)
            {
                toRestore = _activeBackupSnapshot;
                hadBackup = _hasActiveBackup;

                _activeBackupSnapshot = null;
                _hasActiveBackup = false;
                _activeBackupHadImage = false;

                if (_restoreTimer != null)
                {
                    _restoreTimer.Dispose();
                    _restoreTimer = null;
                }
            }

            if (hadBackup)
            {
                NativeRestoreClipboard(toRestore);
            }
        }

        /// <summary>
        /// Cắt văn bản đang chọn (hoặc tự động chọn từ tại con trỏ), biến đổi theo hàm transformFunc,
        /// dán đè lại và phục hồi hoàn toàn clipboard ban đầu của người dùng.
        /// Cơ chế phòng vệ 3 lớp:
        /// 1. Tự động nhận diện Scintilla (Notepad++, Code Editor) với thông điệp SCI nội bộ.
        /// 2. Thử Cut (Ctrl+X); nếu ứng dụng không hỗ trợ Cut (read-only, web, PDF) thì tự động fallback sang Copy (Ctrl+C).
        /// 3. Nếu người dùng chưa bôi đen mà chỉ nhấp chuột vào từ: tự động chọn từ hiện tại.
        /// 4. Duy trì vùng chọn sau khi paste (SCI_SETSEL hoặc Shift+Left) để có thể đổi case liên tiếp.
        /// 5. Khôi phục an toàn clipboard gốc bằng Timer đồng bộ (800ms) thay vì xóa gấp sau 70ms làm mất paste.
        /// </summary>
        public static bool CutTransformAndPaste(Func<string, string> transformFunc)
        {
            if (transformFunc == null) return false;

            // 1. Quản lý snapshot clipboard an toàn với _clipLock:
            // Nếu có lần Change Case hoặc gõ tắt trước đó đang chờ restore, hủy timer cũ ngay lập tức
            // và giữ nguyên snapshot gốc ban đầu của người dùng!
            lock (_clipLock)
            {
                if (_restoreTimer != null)
                {
                    _restoreTimer.Dispose();
                    _restoreTimer = null;
                }

                if (!_hasActiveBackup)
                {
                    _activeBackupSnapshot = NativeBackupClipboard(out _activeBackupHadImage);
                    _hasActiveBackup = true;
                }
            }

            SuppressClipboardMonitoring = true;

            try
            {
                // 2. Nhận diện cửa sổ đích (đặc trị Scintilla như Notepad++)
                bool isScintilla = DetectTargetScintilla(IntPtr.Zero, out IntPtr hFocus);
                long selStart = 0;
                long selEnd = 0;

                if (isScintilla)
                {
                    selStart = SendMessage(hFocus, SCI_GETSELECTIONSTART, IntPtr.Zero, IntPtr.Zero).ToInt64();
                    selEnd = SendMessage(hFocus, SCI_GETSELECTIONEND, IntPtr.Zero, IntPtr.Zero).ToInt64();
                    if (selStart == selEnd)
                    {
                        // Chưa bôi đen trong Scintilla: Tự động chọn từ tại vị trí con trỏ hiện tại
                        long currentPos = SendMessage(hFocus, 2008 /* SCI_GETCURRENTPOS */, IntPtr.Zero, IntPtr.Zero).ToInt64();
                        long wordStart = SendMessage(hFocus, 2266 /* SCI_WORDSTARTPOSITION */, (IntPtr)currentPos, (IntPtr)1).ToInt64();
                        long wordEnd = SendMessage(hFocus, 2267 /* SCI_WORDENDPOSITION */, (IntPtr)currentPos, (IntPtr)1).ToInt64();
                        if (wordEnd > wordStart)
                        {
                            SendMessage(hFocus, SCI_SETSEL, (IntPtr)wordStart, (IntPtr)wordEnd);
                            selStart = wordStart;
                            selEnd = wordEnd;
                        }
                    }
                }

                // 3. Giải phóng phím Modifier và gửi MaskKey
                ReleaseAllModifiers();
                Thread.Sleep(20);

                // Làm rỗng clipboard trước khi Cut/Copy để nhận diện chính xác dữ liệu vừa lấy ra
                for (int r = 0; r < 15; r++)
                {
                    if (OpenClipboard(IntPtr.Zero))
                    {
                        EmptyClipboard();
                        CloseClipboard();
                        break;
                    }
                    Thread.Sleep(5);
                }

                WaitForClipboardReady(50);

                // 4. Thực hiện lấy văn bản (Lớp 1: Cut, Lớp 2: Copy fallback, Lớp 3: Tự động chọn từ)
                string cutText = null;

                if (isScintilla)
                {
                    // Với Scintilla (Notepad++): Gửi thông điệp nội bộ SCI_CUT đồng bộ
                    SendMessage(hFocus, SCI_CUT, IntPtr.Zero, IntPtr.Zero);
                    for (int retry = 0; retry < 25; retry++)
                    {
                        Thread.Sleep(10);
                        string clip = NativeGetClipboardText();
                        if (!string.IsNullOrEmpty(clip))
                        {
                            cutText = clip;
                            break;
                        }
                    }
                }
                else
                {
                    // Lớp 1: Gửi lệnh Cut (Ctrl+X)
                    ReleaseAllModifiers();
                    Thread.Sleep(10);

                    INPUT[] ctrlX = new INPUT[4];
                    ctrlX[0] = CreateKeyInput(VK_CONTROL, 0, 0x1D);
                    ctrlX[1] = CreateKeyInput(0x58 /* VK_X */, 0, 0x2D);
                    ctrlX[2] = CreateKeyInput(0x58, KEYEVENTF_KEYUP, 0x2D);
                    ctrlX[3] = CreateKeyInput(VK_CONTROL, KEYEVENTF_KEYUP, 0x1D);
                    SendInput(4, ctrlX, Marshal.SizeOf(typeof(INPUT)));

                    for (int retry = 0; retry < 25; retry++)
                    {
                        Thread.Sleep(15);
                        string clip = NativeGetClipboardText();
                        if (!string.IsNullOrEmpty(clip))
                        {
                            cutText = clip;
                            break;
                        }
                    }

                    // Lớp 2: Nếu Cut không lấy được gì (trang web read-only, PDF, hoặc app chặn Cut): Thử Copy (Ctrl+C)
                    if (string.IsNullOrEmpty(cutText))
                    {
                        ReleaseAllModifiers();
                        Thread.Sleep(10);

                        INPUT[] ctrlC = new INPUT[4];
                        ctrlC[0] = CreateKeyInput(VK_CONTROL, 0, 0x1D);
                        ctrlC[1] = CreateKeyInput(0x43 /* VK_C */, 0, 0x2E);
                        ctrlC[2] = CreateKeyInput(0x43, KEYEVENTF_KEYUP, 0x2E);
                        ctrlC[3] = CreateKeyInput(VK_CONTROL, KEYEVENTF_KEYUP, 0x1D);
                        SendInput(4, ctrlC, Marshal.SizeOf(typeof(INPUT)));

                        for (int retry = 0; retry < 20; retry++)
                        {
                            Thread.Sleep(15);
                            string clip = NativeGetClipboardText();
                            if (!string.IsNullOrEmpty(clip))
                            {
                                cutText = clip;
                                break;
                            }
                        }
                    }

                    // Lớp 3: Nếu vẫn chưa có gì (người dùng chưa bôi đen mà chỉ đặt con trỏ tại từ):
                    // Thử tự động chọn từ hiện tại bằng Ctrl+Shift+Left
                    if (string.IsNullOrEmpty(cutText))
                    {
                        ReleaseAllModifiers();
                        Thread.Sleep(10);

                        INPUT[] selWord = new INPUT[6];
                        selWord[0] = CreateKeyInput(VK_CONTROL, 0, 0x1D);
                        selWord[1] = CreateKeyInput(VK_SHIFT, 0, 0x2A);
                        selWord[2] = CreateKeyInput(0x25 /* VK_LEFT */, 0, 0x4B);
                        selWord[3] = CreateKeyInput(0x25 /* VK_LEFT */, KEYEVENTF_KEYUP, 0x4B);
                        selWord[4] = CreateKeyInput(VK_SHIFT, KEYEVENTF_KEYUP, 0x2A);
                        selWord[5] = CreateKeyInput(VK_CONTROL, KEYEVENTF_KEYUP, 0x1D);
                        SendInput(6, selWord, Marshal.SizeOf(typeof(INPUT)));
                        Thread.Sleep(25);

                        // Thử Cut lại từ vừa chọn
                        SendInput(4, ctrlX, Marshal.SizeOf(typeof(INPUT)));
                        for (int retry = 0; retry < 15; retry++)
                        {
                            Thread.Sleep(15);
                            string clip = NativeGetClipboardText();
                            if (!string.IsNullOrEmpty(clip))
                            {
                                cutText = clip;
                                break;
                            }
                        }
                    }
                }

                // Nếu không có bất kỳ văn bản nào được trích xuất
                if (string.IsNullOrEmpty(cutText))
                {
                    RestoreClipboardImmediate();
                    return false;
                }

                // 5. Biến đổi văn bản theo hàm xử lý
                string transformed = transformFunc(cutText);
                if (string.IsNullOrEmpty(transformed))
                {
                    transformed = cutText;
                }

                // 6. Đảm bảo clipboard rảnh và gán văn bản mới vào clipboard
                WaitForClipboardReady(50);
                NativeSetClipboardText(transformed);

                for (int retry = 0; retry < 15; retry++)
                {
                    string cur = NativeGetClipboardText();
                    if (cur == transformed) break;
                    Thread.Sleep(10);
                }

                // 7. Thực hiện lệnh Paste
                if (isScintilla)
                {
                    // Với Scintilla (Notepad++): Dán trực tiếp đồng bộ bằng thông điệp SCI_PASTE
                    SendMessage(hFocus, SCI_PASTE, IntPtr.Zero, IntPtr.Zero);
                    Thread.Sleep(20);
                    // Duy trì vùng chọn trong Scintilla để người dùng có thể bấm tiếp Change Case
                    SendMessage(hFocus, SCI_SETSEL, (IntPtr)selStart, (IntPtr)(selStart + transformed.Length));
                }
                else
                {
                    ReleaseAllModifiers();
                    Thread.Sleep(20);

                    INPUT[] ctrlV = new INPUT[4];
                    ctrlV[0] = CreateKeyInput(VK_CONTROL, 0, 0x1D);
                    ctrlV[1] = CreateKeyInput(VK_V, 0, 0x2F);
                    ctrlV[2] = CreateKeyInput(VK_V, KEYEVENTF_KEYUP, 0x2F);
                    ctrlV[3] = CreateKeyInput(VK_CONTROL, KEYEVENTF_KEYUP, 0x1D);
                    SendInput(4, ctrlV, Marshal.SizeOf(typeof(INPUT)));
                    Thread.Sleep(50);

                    // Bôi đen lại văn bản vừa paste chuẩn OpenKey C++ để người dùng có thể đổi case liên tiếp
                    int len = transformed.Length;
                    if (len > 0 && len <= 120 && !transformed.Contains("\n") && !transformed.Contains("\r"))
                    {
                        INPUT[] reselect = new INPUT[len * 2 + 2];
                        reselect[0] = CreateKeyInput(VK_SHIFT, 0, 0x2A);
                        for (int i = 0; i < len; i++)
                        {
                            reselect[1 + i * 2] = CreateKeyInput(0x25 /* VK_LEFT */, 0, 0x4B);
                            reselect[2 + i * 2] = CreateKeyInput(0x25 /* VK_LEFT */, KEYEVENTF_KEYUP, 0x4B);
                        }
                        reselect[reselect.Length - 1] = CreateKeyInput(VK_SHIFT, KEYEVENTF_KEYUP, 0x2A);
                        SendInput((uint)reselect.Length, reselect, Marshal.SizeOf(typeof(INPUT)));
                    }
                }

                // 8. Lên lịch phục hồi lại clipboard ban đầu của người dùng sau khi ứng dụng đích hoàn tất paste
                // Đảm bảo không xóa gấp sau 70ms làm mất paste trong Word, Chrome, VS Code hay terminal.
                int delayMs = _activeBackupHadImage ? 1500 : 800;
                lock (_clipLock)
                {
                    _restoreTimer = new Timer(_ =>
                    {
                        List<ClipboardFormatItem> toRestore = null;
                        bool hadBackup = false;

                        lock (_clipLock)
                        {
                            toRestore = _activeBackupSnapshot;
                            hadBackup = _hasActiveBackup;

                            _activeBackupSnapshot = null;
                            _hasActiveBackup = false;
                            _activeBackupHadImage = false;

                            if (_restoreTimer != null)
                            {
                                _restoreTimer.Dispose();
                                _restoreTimer = null;
                            }
                        }

                        if (hadBackup)
                        {
                            NativeRestoreClipboard(toRestore);
                        }
                    }, null, delayMs, Timeout.Infinite);
                }

                return true;
            }
            catch
            {
                RestoreClipboardImmediate();
                return false;
            }
            finally
            {
                SuppressClipboardMonitoring = false;
            }
        }
    }
}
