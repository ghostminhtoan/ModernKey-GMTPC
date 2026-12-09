using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using ModernKey.Config;
using ModernKey.Core;
using ModernKey.Models;

namespace ModernKey.Hook
{
    public class KeyboardHook : IDisposable
    {
        private const int WH_KEYBOARD_LL = 13;
        private const int WH_MOUSE_LL = 14;

        private const int WM_KEYDOWN = 0x0100;
        private const int WM_KEYUP = 0x0101;
        private const int WM_SYSKEYDOWN = 0x0104;
        private const int WM_SYSKEYUP = 0x0105;

        private const int WM_LBUTTONDOWN = 0x0201;
        private const int WM_RBUTTONDOWN = 0x0204;
        private const int WM_MBUTTONDOWN = 0x0207;

        private delegate IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr SetWindowsHookEx(int idHook, HookProc lpfn, IntPtr hMod, uint dwThreadId);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool UnhookWindowsHookEx(IntPtr hhk);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

        [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        private static extern IntPtr GetModuleHandle(string lpModuleName);

        [DllImport("user32.dll")]
        private static extern short GetKeyState(int nVirtKey);

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        private static extern IntPtr GetKeyboardLayout(uint idThread);

        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

        [DllImport("user32.dll")]
        private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);

        [DllImport("user32.dll")]
        private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MONITORINFO
        {
            public uint cbSize;
            public RECT rcMonitor;
            public RECT rcWork;
            public uint dwFlags;
        }

        private const uint MONITOR_DEFAULTTONEAREST = 0x00000002;

        private static bool IsFullscreenWindow(IntPtr hWnd)
        {
            if (hWnd == IntPtr.Zero) return false;
            try
            {
                if (!GetWindowRect(hWnd, out RECT rect)) return false;
                IntPtr monitor = MonitorFromWindow(hWnd, MONITOR_DEFAULTTONEAREST);
                if (monitor == IntPtr.Zero) return false;
                var mi = new MONITORINFO { cbSize = (uint)Marshal.SizeOf(typeof(MONITORINFO)) };
                if (!GetMonitorInfo(monitor, ref mi)) return false;
                return rect.Left <= mi.rcMonitor.Left && rect.Top <= mi.rcMonitor.Top &&
                       rect.Right >= mi.rcMonitor.Right && rect.Bottom >= mi.rcMonitor.Bottom;
            }
            catch { return false; }
        }

        [DllImport("user32.dll")]
        private static extern int ToUnicodeEx(uint wVirtKey, uint wScanCode, byte[] lpKeyState,
            [Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pwszBuff, int cchBuff, uint wFlags, IntPtr dwhkl);

        [DllImport("user32.dll")]
        private static extern bool GetKeyboardState(byte[] lpKeyState);

        [DllImport("user32.dll")]
        private static extern uint GetDoubleClickTime();

        [DllImport("user32.dll")]
        private static extern short GetAsyncKeyState(int vKey);

        [DllImport("user32.dll")]
        private static extern short VkKeyScan(char ch);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr OpenProcess(uint processAccess, bool bInheritHandle, uint processId);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Auto)]
        private static extern bool QueryFullProcessImageName(IntPtr hProcess, int dwFlags, [Out] StringBuilder lpExeName, ref int lpdwSize);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CloseHandle(IntPtr hObject);

        private const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT
        {
            public int x;
            public int y;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MSLLHOOKSTRUCT
        {
            public POINT pt;
            public uint mouseData;
            public uint flags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct KBDLLHOOKSTRUCT
        {
            public uint vkCode;
            public uint scanCode;
            public uint flags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        private readonly VietnameseEngine _engine;
        private readonly AppSettings _settings;

        private HookProc _keyboardProc;
        private HookProc _mouseProc;
        private IntPtr _keyboardHookId = IntPtr.Zero;
        private IntPtr _mouseHookId = IntPtr.Zero;

        private static bool _isInjecting = false;

        // Mặt nạ phím Modifier chuẩn OpenKey C++ (Bitmask)
        private const int MASK_CTRL = 0x01;
        private const int MASK_SHIFT = 0x02;
        private const int MASK_ALT = 0x04;
        private const int MASK_WIN = 0x08;

        private int _modifierFlag = 0;
        private int _lastModifierFlag = 0;
        private bool _modifierHotKeyCancelled = false;

        private bool _ctrlDown = false;
        private bool _shiftDown = false;
        private bool _altDown = false;
        private bool _physicalAltDown = false;
        private bool _winDown = false;

        private void ResetModifierState()
        {
            _modifierFlag = 0;
            _lastModifierFlag = 0;
            _modifierHotKeyCancelled = false;
            _ctrlDown = false;
            _shiftDown = false;
            _altDown = false;
            _physicalAltDown = false;
            _winDown = false;
        }

        private int GetSwitchModifierMask()
        {
            string targetKeyStr = (_settings.SwitchKeyChar ?? "").Trim();
            // Nếu người dùng đã cấu hình phím ký tự (VD: Z, Space, CapsLock...), đây là phím nóng tổ hợp có ký tự,
            // tuyệt đối KHÔNG kích hoạt đổi ngôn ngữ thuần modifier khi nhả phím.
            if (!string.IsNullOrEmpty(targetKeyStr))
            {
                return 0;
            }

            bool hasAnyCustomMod = _settings.SwitchCtrl || _settings.SwitchAlt || _settings.SwitchWin || _settings.SwitchShift;
            if (hasAnyCustomMod)
            {
                int mask = 0;
                if (_settings.SwitchCtrl) mask |= MASK_CTRL;
                if (_settings.SwitchShift) mask |= MASK_SHIFT;
                if (_settings.SwitchAlt) mask |= MASK_ALT;
                if (_settings.SwitchWin) mask |= MASK_WIN;
                return mask;
            }

            if (_settings.SwitchMode == SwitchKeyMode.CtrlShift)
            {
                return MASK_CTRL | MASK_SHIFT;
            }
            if (_settings.SwitchMode == SwitchKeyMode.AltShift)
            {
                return MASK_ALT | MASK_SHIFT;
            }

            return 0;
        }

        private int GetGameModeModifierMask()
        {
            int mask = 0;
            if (_settings.GameModeCtrl) mask |= MASK_CTRL;
            if (_settings.GameModeShift) mask |= MASK_SHIFT;
            if (_settings.GameModeAlt) mask |= MASK_ALT;
            if (_settings.GameModeWin) mask |= MASK_WIN;
            return mask;
        }

        private int GetQuickTextModifierMask()
        {
            int mask = 0;
            if (_settings.QuickTextCtrl) mask |= MASK_CTRL;
            if (_settings.QuickTextShift) mask |= MASK_SHIFT;
            if (_settings.QuickTextAlt) mask |= MASK_ALT;
            if (_settings.QuickTextWin) mask |= MASK_WIN;
            return mask;
        }

        private bool IsMatchingGameModeHotkey(uint vkCode)
        {
            string keyStr = (_settings.GameModeKeyChar ?? "").Trim().ToUpperInvariant();
            if (string.IsNullOrEmpty(keyStr)) return false;

            bool ctrlOk = !_settings.GameModeCtrl || (_modifierFlag & MASK_CTRL) != 0 || (GetAsyncKeyState(0x11) & 0x8000) != 0;
            bool shiftOk = !_settings.GameModeShift || (_modifierFlag & MASK_SHIFT) != 0 || (GetAsyncKeyState(0x10) & 0x8000) != 0;
            bool altOk = !_settings.GameModeAlt || (_modifierFlag & MASK_ALT) != 0 || (GetAsyncKeyState(0x12) & 0x8000) != 0;
            bool winOk = !_settings.GameModeWin || (_modifierFlag & MASK_WIN) != 0 || (GetAsyncKeyState(0x5B) & 0x8000) != 0 || (GetAsyncKeyState(0x5C) & 0x8000) != 0;

            if (!ctrlOk || !shiftOk || !altOk || !winOk) return false;

            return MatchKeyString(vkCode, keyStr);
        }

        private bool IsMatchingQuickTextHotkey(uint vkCode)
        {
            string keyStr = (_settings.QuickTextKeyChar ?? "").Trim().ToUpperInvariant();
            if (string.IsNullOrEmpty(keyStr)) return false;

            bool ctrlOk = !_settings.QuickTextCtrl || (_modifierFlag & MASK_CTRL) != 0 || (GetAsyncKeyState(0x11) & 0x8000) != 0;
            bool shiftOk = !_settings.QuickTextShift || (_modifierFlag & MASK_SHIFT) != 0 || (GetAsyncKeyState(0x10) & 0x8000) != 0;
            bool altOk = !_settings.QuickTextAlt || (_modifierFlag & MASK_ALT) != 0 || (GetAsyncKeyState(0x12) & 0x8000) != 0;
            bool winOk = !_settings.QuickTextWin || (_modifierFlag & MASK_WIN) != 0 || (GetAsyncKeyState(0x5B) & 0x8000) != 0 || (GetAsyncKeyState(0x5C) & 0x8000) != 0;

            if (!ctrlOk || !shiftOk || !altOk || !winOk) return false;

            return MatchKeyString(vkCode, keyStr);
        }

        private bool IsMatchingSwitchLanguageHotkey(uint vkCode)
        {
            string targetKeyStr = (_settings.SwitchKeyChar ?? "").Trim().ToUpperInvariant();
            if (string.IsNullOrEmpty(targetKeyStr)) return false;

            // Phải có ít nhất 1 modifier được cấu hình để tránh nuốt phím gõ thông thường
            bool hasAnySwitchModifier = _settings.SwitchCtrl || _settings.SwitchAlt || _settings.SwitchWin || _settings.SwitchShift;
            if (!hasAnySwitchModifier) return false;

            // Khớp chính xác các modifier (kết hợp _modifierFlag và trạng thái phím cứng GetAsyncKeyState để không mất hotkey trong app fullscreen/game)
            bool ctrlDown = (_modifierFlag & MASK_CTRL) != 0 || _ctrlDown || (GetAsyncKeyState(0x11) & 0x8000) != 0 || (GetAsyncKeyState(0xA2) & 0x8000) != 0 || (GetAsyncKeyState(0xA3) & 0x8000) != 0;
            bool altDown = (_modifierFlag & MASK_ALT) != 0 || _altDown || (GetAsyncKeyState(0x12) & 0x8000) != 0 || (GetAsyncKeyState(0xA4) & 0x8000) != 0 || (GetAsyncKeyState(0xA5) & 0x8000) != 0;
            bool winDown = (_modifierFlag & MASK_WIN) != 0 || _winDown || (GetAsyncKeyState(0x5B) & 0x8000) != 0 || (GetAsyncKeyState(0x5C) & 0x8000) != 0;
            bool shiftDown = (_modifierFlag & MASK_SHIFT) != 0 || _shiftDown || (GetAsyncKeyState(0x10) & 0x8000) != 0 || (GetAsyncKeyState(0xA0) & 0x8000) != 0 || (GetAsyncKeyState(0xA1) & 0x8000) != 0;

            bool ctrlMatch = _settings.SwitchCtrl == ctrlDown;
            bool altMatch = _settings.SwitchAlt == altDown;
            bool winMatch = _settings.SwitchWin == winDown;
            bool shiftMatch = _settings.SwitchShift == shiftDown;

            if (!ctrlMatch || !altMatch || !winMatch || !shiftMatch) return false;

            return MatchKeyString(vkCode, targetKeyStr);
        }

        private static bool MatchKeyString(uint vkCode, string keyStr)
        {
            if (string.IsNullOrEmpty(keyStr)) return false;
            if (keyStr.StartsWith("F") && int.TryParse(keyStr.Substring(1), out int fNum) && fNum >= 1 && fNum <= 12)
            {
                return vkCode == (uint)(0x70 + fNum - 1);
            }
            if (keyStr == "SPACE" || keyStr == " ") return vkCode == 0x20;
            if (keyStr == "TAB") return vkCode == 0x09;
            if (keyStr == "ENTER") return vkCode == 0x0D;
            if (keyStr == "ESC" || keyStr == "ESCAPE") return vkCode == 0x1B;
            if (keyStr == "CAPSLOCK" || keyStr == "CAPS") return vkCode == 0x14;
            if (keyStr.Length == 1)
            {
                char c = keyStr[0];
                if (c >= 'A' && c <= 'Z') return vkCode == (uint)c;
                if (c >= '0' && c <= '9') return vkCode == (uint)c;
                short scan = VkKeyScan(c);
                if (scan != -1)
                {
                    return vkCode == (uint)(scan & 0xFF);
                }
            }
            return false;
        }

        private void SyncModifierState()
        {
            int flag = 0;
            if (((GetAsyncKeyState(0xA2) & 0x8000) != 0) || ((GetAsyncKeyState(0xA3) & 0x8000) != 0) || ((GetAsyncKeyState(0x11) & 0x8000) != 0))
                flag |= MASK_CTRL;
            if (((GetAsyncKeyState(0xA0) & 0x8000) != 0) || ((GetAsyncKeyState(0xA1) & 0x8000) != 0) || ((GetAsyncKeyState(0x10) & 0x8000) != 0))
                flag |= MASK_SHIFT;
            if (((GetAsyncKeyState(0xA4) & 0x8000) != 0) || ((GetAsyncKeyState(0xA5) & 0x8000) != 0) || ((GetAsyncKeyState(0x12) & 0x8000) != 0))
                flag |= MASK_ALT;
            if (((GetAsyncKeyState(0x5B) & 0x8000) != 0) || ((GetAsyncKeyState(0x5C) & 0x8000) != 0))
                flag |= MASK_WIN;

            _modifierFlag = flag;
            _ctrlDown = (flag & MASK_CTRL) != 0;
            _shiftDown = (flag & MASK_SHIFT) != 0;
            _altDown = (flag & MASK_ALT) != 0;
            _physicalAltDown = _altDown;
            _winDown = (flag & MASK_WIN) != 0;
        }

        private uint _lastDoubleShiftKey = 0;
        private int _lastDoubleShiftTime = 0;

        public event Action LanguageChanged;
        public event Action<bool> VietnameseStateToggled;
        public event Action<Charset> CharsetChanged;
        public event Action OpenSettingsRequested;
        public event Action OpenMacroTableRequested;
        public event Action ToggleMacroRequested;
        public event Action ResetHookRequested;
        public event Action OpenClipboardRequested;
        public event Action OpenClipboardFavoriteRequested;
        public event Action ToggleLiveTranslateRequested;
        public Func<int, uint, bool> CheckClipboardShortcutRequested;
        public event Action OpenTextTransformRequested;
        public event Action<string> OpenMacroQuickListRequested;
        public event Action OpenComfortShortcutsRequested;
        public static event Action<InputMethod> InputMethodChanged;
        public static event Action<bool> GameModeChanged;

        public void ToggleGameMode()
        {
            _settings.GameModeEnabled = !_settings.GameModeEnabled;
            _engine.Reset();
            ResetModifierState();
            SyncModifierState();
            GameModeChanged?.Invoke(_settings.GameModeEnabled);
        }

        public void SetGameMode(bool enable)
        {
            _settings.GameModeEnabled = enable;
            _engine.Reset();
            ResetModifierState();
            SyncModifierState();
            GameModeChanged?.Invoke(_settings.GameModeEnabled);
        }

        [DllImport("user32.dll")]
        private static extern IntPtr SetWinEventHook(uint eventMin, uint eventMax, IntPtr hmodWinEventProc, WinEventDelegate lpfnWinEventProc, uint idProcess, uint idThread, uint dwFlags);

        [DllImport("user32.dll")]
        private static extern bool UnhookWinEvent(IntPtr hWinEventHook);

        private delegate void WinEventDelegate(IntPtr hWinEventHook, uint eventType, IntPtr hwnd, int idObject, int idChild, uint dwEventThread, uint dwmsEventTime);

        private const uint EVENT_SYSTEM_FOREGROUND = 0x0003;
        private const uint WINEVENT_OUTOFCONTEXT = 0x0000;
        private const uint WINEVENT_SKIPOWNPROCESS = 0x0002;

        private WinEventDelegate _winEventProc;
        private IntPtr _winEventHookId = IntPtr.Zero;

        // Lưu vết trạng thái ngôn ngữ gõ [VI/EN] theo từng tiến trình (chuẩn OpenKey C++ Smart Switch Key)
        private static readonly Dictionary<string, bool> _appLanguageMap = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        private static string _currentAppExeName = string.Empty;
        private static IntPtr _cachedForegroundHwnd = IntPtr.Zero;
        private static IntPtr _cachedKeyboardLayout = IntPtr.Zero;

        private static bool _isFirstForegroundCheck = true;
        private static readonly HashSet<string> _defaultExcludedApps = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            // Terminals và IDEs
            "cmd.exe", "powershell.exe", "pwsh.exe", "windowsterminal.exe", "wt.exe",
            "mintty.exe", "bash.exe", "git-bash.exe", "conhost.exe", "alacritty.exe", "wezterm-gui.exe",
            "code.exe", "devenv.exe", "clion64.exe", "idea64.exe", "pycharm64.exe",
            "webstorm64.exe", "rider64.exe", "sublime_text.exe",
            
            // Games và ứng dụng đa phương tiện
            "steam.exe", "epicgameslauncher.exe", "league of legends.exe", "valorant.exe",
            "csgo.exe", "cs2.exe", "dota2.exe", "gta5.exe", "overwatch.exe",
            "rainbow six siege.exe", "apex legends.exe", "fortnite.exe", "minecraft.exe",
            "pubg.exe", "call of duty modernwarfare.exe", "call of duty warzone.exe",
            "battlefield 1.exe", "battlefield v.exe", "battlefield 2042.exe",
            "need for speed heat.exe", "need for speed most wanted.exe",
            "assassins creed.exe", "watch dogs.exe",
            "fifa.exe", "pes.exe", "efootball.exe",
            "resident evil.exe", "darksiders.exe", "hellblade.exe",
            "cyberpunk 2077.exe", "the witcher 3.exe", "elden ring.exe",
            "baldur s gate 3.exe", "divinity original sin 2.exe",
            "pubg battlegrounds.exe", "apex legends.exe",
            "rocket league.exe", "tf2.exe", "cs source.exe", "cs1.6.exe"
        };

        private static readonly Dictionary<uint, string> _pidExeNameCache = new Dictionary<uint, string>();

        private string GetExeNameFromWindow(IntPtr hWnd)
        {
            if (hWnd == IntPtr.Zero) return string.Empty;
            try
            {
                GetWindowThreadProcessId(hWnd, out uint pid);
                if (pid == 0) return string.Empty;

                if (_pidExeNameCache.TryGetValue(pid, out string cachedName))
                {
                    return cachedName;
                }

                IntPtr hProcess = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
                if (hProcess != IntPtr.Zero)
                {
                    try
                    {
                        var sb = new StringBuilder(1024);
                        int size = sb.Capacity;
                        if (QueryFullProcessImageName(hProcess, 0, sb, ref size))
                        {
                            string fullPath = sb.ToString();
                            string fileName = System.IO.Path.GetFileName(fullPath)?.ToLowerInvariant() ?? string.Empty;
                            if (!string.IsNullOrEmpty(fileName))
                            {
                                if (_pidExeNameCache.Count > 200) _pidExeNameCache.Clear();
                                _pidExeNameCache[pid] = fileName;
                                return fileName;
                            }
                        }
                    }
                    finally
                    {
                        CloseHandle(hProcess);
                    }
                }

                // Nếu không mở được process (tiến trình Game có Anti-Cheat hoặc elevated),
                // TUYỆT ĐỐI KHÔNG DÙNG Process.GetProcessById vì nó quét toàn bộ hệ thống làm treo máy/lag game!
                _pidExeNameCache[pid] = "unknown.exe";
                return "unknown.exe";
            }
            catch
            {
                return string.Empty;
            }
        }

        private void TriggerLanguageSwitch()
        {
            _settings.IsVietnamese = !_settings.IsVietnamese;
            _engine.Reset();

            if (_settings.AutoExcludeEnabled && !string.IsNullOrEmpty(_currentAppExeName))
            {
                _appLanguageMap[_currentAppExeName] = _settings.IsVietnamese;
            }

            if (_settings.SwitchBeep)
            {
                try
                {
                    SoundManager.PlayBeep(_settings.IsVietnamese ? 1000 : 600, 70);
                }
                catch { }
            }
            LanguageChanged?.Invoke();
        }

        /// <summary>
        /// Phát âm Beep đa âm sắc (arpeggio chime) đặc trưng riêng biệt cho từng kiểu gõ khi chuyển đổi,
        /// hoàn toàn khác biệt với âm đơn 600Hz/1000Hz của EN-VI. Chạy bất đồng bộ qua Task.Run để không trễ hook.
        /// </summary>
        public static void PlayInputMethodBeep(InputMethod method)
        {
            System.Threading.Tasks.Task.Run(() =>
            {
                try
                {
                    switch (method)
                    {
                        case InputMethod.Telex:
                            // Âm sắc thanh thoát, chuỗi 2 âm đi lên (1300Hz 45ms -> 1650Hz 55ms)
                            SoundManager.PlayBeep(1300, 45);
                            SoundManager.PlayBeep(1650, 55);
                            break;
                        case InputMethod.Vni:
                            // Âm sắc đầm chắc, âm đôi trầm bổng (800Hz 45ms -> 1100Hz 55ms)
                            SoundManager.PlayBeep(800, 45);
                            SoundManager.PlayBeep(1100, 55);
                            break;
                        case InputMethod.SimpleTelex:
                            // Âm sắc cao vút, âm đôi nhanh (1400Hz 40ms -> 1850Hz 55ms)
                            SoundManager.PlayBeep(1400, 40);
                            SoundManager.PlayBeep(1850, 55);
                            break;
                        case InputMethod.TuBinhTran:
                            // Âm sắc tốc ký, 3 nốt arpeggio ngắn (1200Hz 35ms -> 1500Hz 35ms -> 1900Hz 45ms)
                            SoundManager.PlayBeep(1200, 35);
                            SoundManager.PlayBeep(1500, 35);
                            SoundManager.PlayBeep(1900, 45);
                            break;
                        default:
                            // Các kiểu khác (1100Hz 45ms -> 1450Hz 55ms)
                            SoundManager.PlayBeep(1100, 45);
                            SoundManager.PlayBeep(1450, 55);
                            break;
                    }
                }
                catch { }
            });
        }

        private void OnForegroundWindowChanged(IntPtr hWnd)
        {
            if (MacroQuickListWindow.IsQuickListOpen)
            {
                MacroQuickListWindow.Instance?.CloseQuickList();
            }

            ResetModifierState();
            if (hWnd == IntPtr.Zero) return;

            _cachedForegroundHwnd = hWnd;
            uint currentThreadId = GetWindowThreadProcessId(hWnd, out _);
            if (currentThreadId != 0)
            {
                _cachedKeyboardLayout = GetKeyboardLayout(currentThreadId);
            }

            string exe = GetExeNameFromWindow(hWnd);
            if (string.IsNullOrEmpty(exe) || exe.Equals("explorer.exe", StringComparison.OrdinalIgnoreCase))
                return;

            _currentAppExeName = exe;

            if (_settings.AutoExcludeEnabled)
            {
                if (_appLanguageMap.TryGetValue(exe, out bool savedLangState))
                {
                    if (_settings.IsVietnamese != savedLangState)
                    {
                        _settings.IsVietnamese = savedLangState;
                        _engine.Reset();
                        LanguageChanged?.Invoke();
                    }
                }
                else
                {
                    // Lần đầu mở app: nếu là sự kiện đầu tiên khi vừa khởi chạy ứng dụng, luôn giữ Tiếng Việt [VI] mặc định
                    bool isDefaultExclude = !_isFirstForegroundCheck && (_defaultExcludedApps.Contains(exe) || IsFullscreenWindow(hWnd));
                    _isFirstForegroundCheck = false;

                    bool initialLang = isDefaultExclude ? false : _settings.IsVietnamese;
                    _appLanguageMap[exe] = initialLang;

                    if (_settings.IsVietnamese != initialLang)
                    {
                        _settings.IsVietnamese = initialLang;
                        _engine.Reset();
                        LanguageChanged?.Invoke();
                    }
                }
            }
        }

        private void WinEventCallback(IntPtr hWinEventHook, uint eventType, IntPtr hwnd, int idObject, int idChild, uint dwEventThread, uint dwmsEventTime)
        {
            if (eventType == EVENT_SYSTEM_FOREGROUND)
            {
                OnForegroundWindowChanged(hwnd);
            }
        }

        public KeyboardHook(VietnameseEngine engine, AppSettings settings)
        {
            _engine = engine;
            _settings = settings;
        }

        public void Start()
        {
            if (_keyboardHookId == IntPtr.Zero)
            {
                _keyboardProc = KeyboardHookCallback;
                using (var curProcess = Process.GetCurrentProcess())
                using (var curModule = curProcess.MainModule)
                {
                    _keyboardHookId = SetWindowsHookEx(WH_KEYBOARD_LL, _keyboardProc, GetModuleHandle(curModule.ModuleName), 0);
                }
            }

            if (_mouseHookId == IntPtr.Zero)
            {
                _mouseProc = MouseHookCallback;
                using (var curProcess = Process.GetCurrentProcess())
                using (var curModule = curProcess.MainModule)
                {
                    _mouseHookId = SetWindowsHookEx(WH_MOUSE_LL, _mouseProc, GetModuleHandle(curModule.ModuleName), 0);
                }
            }

            if (_winEventHookId == IntPtr.Zero)
            {
                _winEventProc = WinEventCallback;
                _winEventHookId = SetWinEventHook(EVENT_SYSTEM_FOREGROUND, EVENT_SYSTEM_FOREGROUND, IntPtr.Zero, _winEventProc, 0, 0, WINEVENT_OUTOFCONTEXT | WINEVENT_SKIPOWNPROCESS);
            }

            try
            {
                IntPtr fg = GetForegroundWindow();
                if (fg != IntPtr.Zero)
                {
                    _cachedForegroundHwnd = fg;
                    uint tid = GetWindowThreadProcessId(fg, out _);
                    if (tid != 0) _cachedKeyboardLayout = GetKeyboardLayout(tid);
                }
            }
            catch { }
        }

        public void Stop()
        {
            if (_keyboardHookId != IntPtr.Zero)
            {
                UnhookWindowsHookEx(_keyboardHookId);
                _keyboardHookId = IntPtr.Zero;
            }

            if (_mouseHookId != IntPtr.Zero)
            {
                UnhookWindowsHookEx(_mouseHookId);
                _mouseHookId = IntPtr.Zero;
            }

            if (_winEventHookId != IntPtr.Zero)
            {
                UnhookWinEvent(_winEventHookId);
                _winEventHookId = IntPtr.Zero;
            }
        }

        private IntPtr MouseHookCallback(int nCode, IntPtr wParam, IntPtr lParam)
        {
            if (nCode >= 0)
            {
                int msg = (int)wParam;
                // Bỏ qua ngay lập tức mọi thông điệp di chuyển và cuộn chuột (chiếm 99.999% sự kiện chuột trong game)
                if (msg == 0x0200 /* WM_MOUSEMOVE */ || msg == 0x020A /* WM_MOUSEWHEEL */ || msg == 0x020E /* WM_MOUSEHWHEEL */)
                {
                    return CallNextHookEx(_mouseHookId, nCode, wParam, lParam);
                }

                if (msg == WM_LBUTTONDOWN || msg == WM_RBUTTONDOWN || msg == WM_MBUTTONDOWN)
                {
                    if (MacroQuickListWindow.IsQuickListOpen)
                    {
                        try
                        {
                            var mouseInfo = (MSLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(MSLLHOOKSTRUCT));
                            if (MacroQuickListWindow.Instance != null && !MacroQuickListWindow.Instance.IsPointInside(mouseInfo.pt.x, mouseInfo.pt.y))
                            {
                                MacroQuickListWindow.Instance.CloseQuickList();
                            }
                        }
                        catch { }
                    }

                    try
                    {
                        // Chỉ cần reset bộ gõ khi đang có ký tự gõ dở dang
                        if (_engine != null && _engine.HasPendingWord)
                        {
                            _engine.Reset();
                        }
                        _engine?.ResetSentenceStatus();
                        ResetModifierState();
                    }
                    catch { }
                }
            }
            return CallNextHookEx(_mouseHookId, nCode, wParam, lParam);
        }

        private IntPtr KeyboardHookCallback(int nCode, IntPtr wParam, IntPtr lParam)
        {
            if (nCode >= 0)
            {
                var hookStruct = (KBDLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(KBDLLHOOKSTRUCT));

                // 1. Tuyệt đối bỏ qua các phím do chính KeySender bơm vào
                if (_isInjecting || hookStruct.dwExtraInfo == KeySender.INJECTED_SIGNATURE)
                {
                    return CallNextHookEx(_keyboardHookId, nCode, wParam, lParam);
                }

                // LƯU Ý: WinEventHook (EVENT_SYSTEM_FOREGROUND) đã tự động theo dõi việc đổi cửa sổ ứng dụng
                // một cách chuẩn xác từ hệ điều hành. KHÔNG gọi GetForegroundWindow() trên mọi lần bấm phím để tránh làm chậm game!

                int msg = wParam.ToInt32();
                if (msg == WM_KEYDOWN || msg == WM_SYSKEYDOWN)
                {
                    uint vkCode = hookStruct.vkCode;
                    uint scanCode = hookStruct.scanCode;

                    // 0. Toggle Game Mode nhanh (bắt trước khi bypass để luôn toggle được kể cả khi Game Mode đang bật)
                    if (IsMatchingGameModeHotkey(vkCode))
                    {
                        ToggleGameMode();
                        return (IntPtr)1;
                    }

                    // Nếu Game Mode đang kích hoạt: bypass tức thì 0ms, không xử lý bất kỳ logic nào
                    if (_settings.GameModeEnabled)
                    {
                        return CallNextHookEx(_keyboardHookId, nCode, wParam, lParam);
                    }

                    // 17. Phát âm thanh click phím cơ Cyberpunk nếu được bật (non-blocking)
                    if (_settings.EnableKeySound)
                    {
                        SoundManager.PlayKeyClick();
                    }

                    // 18. Phím bị Block hoặc Replace theo Comfort Keys Pro (Bắt trước modifier để chặn/thay thế cả phím đơn như LeftWin, Apps, Pause...)
                    ComfortShortcutManager.Instance.GetActiveRemappedModifiers(out bool remCtrl, out bool remAlt, out bool remShift, out bool remWin);
                    bool isComfortCtrl = (_modifierFlag & MASK_CTRL) != 0 || _ctrlDown || remCtrl || ((GetAsyncKeyState(0x11) & 0x8000) != 0);
                    bool isComfortAlt = (_modifierFlag & MASK_ALT) != 0 || _altDown || remAlt || ((GetAsyncKeyState(0x12) & 0x8000) != 0);
                    bool isComfortShift = (_modifierFlag & MASK_SHIFT) != 0 || _shiftDown || remShift || ((GetAsyncKeyState(0x10) & 0x8000) != 0);
                    bool isComfortWin = (_modifierFlag & MASK_WIN) != 0 || _winDown || remWin || (GetAsyncKeyState(0x5B) & 0x8000) != 0 || (GetAsyncKeyState(0x5C) & 0x8000) != 0;

                    if (ComfortShortcutManager.Instance.TryHandleBlockOrReplaceKeyDown(vkCode, isComfortCtrl, isComfortAlt, isComfortShift, isComfortWin))
                    {
                        _lastModifierFlag = 0;
                        _modifierHotKeyCancelled = true;
                        _engine?.Reset();
                        return (IntPtr)1;
                    }

                    bool isModifierKey = (vkCode == 0x11 || vkCode == 0xA2 || vkCode == 0xA3 || // Ctrl
                                          vkCode == 0x10 || vkCode == 0xA0 || vkCode == 0xA1 || // Shift
                                          vkCode == 0x12 || vkCode == 0xA4 || vkCode == 0xA5 || // Alt
                                          vkCode == 0x5B || vkCode == 0x5C);                     // Win

                    if (isModifierKey)
                    {
                        // Đồng bộ trạng thái modifier phần cứng trước để tránh kẹt bit ma sau Alt+Tab / Fullscreen
                        int prevFlagBeforeSync = _modifierFlag;
                        SyncModifierState();
                        int currentModBit = (vkCode == 0x11 || vkCode == 0xA2 || vkCode == 0xA3) ? MASK_CTRL :
                                            (vkCode == 0x10 || vkCode == 0xA0 || vkCode == 0xA1) ? MASK_SHIFT :
                                            (vkCode == 0x12 || vkCode == 0xA4 || vkCode == 0xA5) ? MASK_ALT : MASK_WIN;
                        if ((_modifierFlag & ~currentModBit) == 0 && (prevFlagBeforeSync & ~currentModBit) == 0)
                        {
                            _modifierHotKeyCancelled = false;
                            _lastModifierFlag = 0;
                        }

                        if (vkCode == 0x11 || vkCode == 0xA2 || vkCode == 0xA3)
                        {
                            _modifierFlag |= MASK_CTRL;
                            _engine.Reset(); // Bấm phím Ctrl lập tức reset engine để ký tự sau là ký tự đầu tiên
                        }
                        else if (vkCode == 0x10 || vkCode == 0xA0 || vkCode == 0xA1) _modifierFlag |= MASK_SHIFT;
                        else if (vkCode == 0x12 || vkCode == 0xA4 || vkCode == 0xA5) _modifierFlag |= MASK_ALT;
                        else if (vkCode == 0x5B || vkCode == 0x5C) _modifierFlag |= MASK_WIN;

                        int targetSwitchMask = GetSwitchModifierMask();
                        if (targetSwitchMask != 0 && (_modifierFlag & ~targetSwitchMask) != 0)
                        {
                            _modifierHotKeyCancelled = true;
                            _lastModifierFlag = 0;
                        }

                        if (!_modifierHotKeyCancelled && (_lastModifierFlag == 0 || _lastModifierFlag < _modifierFlag))
                        {
                            _lastModifierFlag = _modifierFlag;
                        }

                        _ctrlDown = (_modifierFlag & MASK_CTRL) != 0;
                        _shiftDown = (_modifierFlag & MASK_SHIFT) != 0;
                        _altDown = (_modifierFlag & MASK_ALT) != 0;
                        _physicalAltDown = _altDown;
                        _winDown = (_modifierFlag & MASK_WIN) != 0;

                        return CallNextHookEx(_keyboardHookId, nCode, wParam, lParam);
                    }

                    // Nếu là phím thường (không phải modifier)
                    _lastModifierFlag = 0;
            _modifierHotKeyCancelled = true; // Hủy ngay phiên modifier hotkey chuẩn OpenKey C++
                    _lastDoubleShiftKey = 0;

                    // Self-healing: Tự đồng bộ lại cờ modifier từ bàn phím phần cứng khi gõ phím thường chuẩn OpenKey C++
                    SyncModifierState();

                    // 4. Phím chuyển chế độ gõ có ký tự đi kèm (Ctrl/Alt/Win/Shift + KeyChar / Space / CapsLock / F-key)
                    if (IsMatchingSwitchLanguageHotkey(vkCode))
                    {
                        TriggerLanguageSwitch();
                        if ((_modifierFlag & (MASK_ALT | MASK_WIN)) != 0)
                        {
                            KeySender.SuppressAltMenuActivation();
                        }
                        return (IntPtr)1; // Nuốt phím chuyển
                    }

                    // 5. Phím CapsLock
                    if (vkCode == 0x14)
                    {
                        ComfortShortcutManager.Instance.GetActiveRemappedModifiers(out remCtrl, out remAlt, out remShift, out remWin);
                        isComfortCtrl = (_modifierFlag & MASK_CTRL) != 0 || _ctrlDown || remCtrl || ((GetAsyncKeyState(0x11) & 0x8000) != 0);
                        isComfortAlt = (_modifierFlag & MASK_ALT) != 0 || _altDown || remAlt || ((GetAsyncKeyState(0x12) & 0x8000) != 0);
                        isComfortShift = (_modifierFlag & MASK_SHIFT) != 0 || _shiftDown || remShift || ((GetAsyncKeyState(0x10) & 0x8000) != 0);
                        isComfortWin = (_modifierFlag & MASK_WIN) != 0 || _winDown || remWin || (GetAsyncKeyState(0x5B) & 0x8000) != 0 || (GetAsyncKeyState(0x5C) & 0x8000) != 0;

                        // 5.1. Phím tắt mở/toggle nhanh Phím tắt Comfort: Windows + CapsLock
                        if (isComfortWin || (_modifierFlag & MASK_WIN) != 0 || (GetAsyncKeyState(0x5B) & 0x8000) != 0 || (GetAsyncKeyState(0x5C) & 0x8000) != 0)
                        {
                            KeySender.SuppressAltMenuActivation();
                            _engine.Reset();
                            OpenComfortShortcutsRequested?.Invoke();
                            return (IntPtr)1;
                        }

                        // 5.2. Kiểm tra nếu CapsLock nằm trong bảng phím tắt Comfort Shortcuts tùy chỉnh (Ctrl+Caps, Alt+Caps, Shift+Caps...)
                        if (isComfortCtrl || isComfortAlt || isComfortShift)
                        {
                            if (ComfortShortcutManager.Instance.TryExecuteMatchingShortcut(vkCode, isComfortCtrl, isComfortAlt, isComfortShift, isComfortWin))
                            {
                                KeySender.SuppressAltMenuActivation();
                                _engine.Reset();
                                return (IntPtr)1;
                            }
                        }

                        _engine.Reset();
                        return CallNextHookEx(_keyboardHookId, nCode, wParam, lParam);
                    }

                    // 6.0. Phím tắt toàn cục Comfort Keys Pro (Đợt 1 đến Đợt 5: Run program, Open URL, Paste text, Macro, Audio, Monitor, Window control)
                    ComfortShortcutManager.Instance.GetActiveRemappedModifiers(out remCtrl, out remAlt, out remShift, out remWin);
                    isComfortCtrl = (_modifierFlag & MASK_CTRL) != 0 || _ctrlDown || remCtrl || ((GetAsyncKeyState(0x11) & 0x8000) != 0);
                    isComfortAlt = (_modifierFlag & MASK_ALT) != 0 || _altDown || remAlt || ((GetAsyncKeyState(0x12) & 0x8000) != 0);
                    isComfortShift = (_modifierFlag & MASK_SHIFT) != 0 || _shiftDown || remShift || ((GetAsyncKeyState(0x10) & 0x8000) != 0);
                    isComfortWin = (_modifierFlag & MASK_WIN) != 0 || _winDown || remWin || (GetAsyncKeyState(0x5B) & 0x8000) != 0 || (GetAsyncKeyState(0x5C) & 0x8000) != 0;

                    if (isComfortCtrl || isComfortAlt || isComfortWin || isComfortShift || (vkCode >= 0x70 && vkCode <= 0x7B))
                    {
                        if (ComfortShortcutManager.Instance.TryExecuteMatchingShortcut(vkCode, isComfortCtrl, isComfortAlt, isComfortShift, isComfortWin))
                        {
                            KeySender.SuppressAltMenuActivation();
                            _engine.Reset();
                            return (IntPtr)1;
                        }
                    }

                    // 6. Phím Numpad (VK_NUMPAD0..VK_NUMPAD9, Multiply, Add, Separator, Subtract, Decimal, Divide: 0x60..0x6F)
                    if (vkCode >= 0x60 && vkCode <= 0x6F)
                    {
                        _engine.Reset();
                        return CallNextHookEx(_keyboardHookId, nCode, wParam, lParam);
                    }

                    // 6.5. Phím tắt mở/toggle nhanh Clipboard History HUD: Win+Space (Quick Clipboard / Macro), Win+Ins (chuẩn Comfort Keys) hoặc Ctrl+Alt+V
                    if (((isComfortWin || (_modifierFlag & MASK_WIN) != 0 || (GetAsyncKeyState(0x5B) & 0x8000) != 0 || (GetAsyncKeyState(0x5C) & 0x8000) != 0) && (vkCode == 0x20 || vkCode == 0x2D)) ||
                        (((_modifierFlag & (MASK_CTRL | MASK_ALT)) == (MASK_CTRL | MASK_ALT)) && vkCode == 0x56))
                    {
                        KeySender.SuppressAltMenuActivation();
                        _engine.Reset();
                        if (vkCode == 0x20)
                        {
                            OpenMacroQuickListRequested?.Invoke(string.Empty);
                        }
                        else
                        {
                            OpenClipboardRequested?.Invoke();
                        }
                        return (IntPtr)1;
                    }

                    // 6.5b. Phím tắt mở/toggle nhanh Phím tắt Comfort: Windows + CapsLock
                    if ((isComfortWin || (_modifierFlag & MASK_WIN) != 0 || (GetAsyncKeyState(0x5B) & 0x8000) != 0 || (GetAsyncKeyState(0x5C) & 0x8000) != 0) &&
                        vkCode == 0x14)
                    {
                        KeySender.SuppressAltMenuActivation();
                        _engine.Reset();
                        OpenComfortShortcutsRequested?.Invoke();
                        return (IntPtr)1;
                    }

                    // 6.5c. Xử lý điều hướng và lọc phím khi Quick-List Macro đang mở (Chuẩn Comfort Keys Pro không cướp focus)
                    if (MacroQuickListWindow.IsQuickListOpen)
                    {
                        // Phím điều hướng mũi tên Lên / Xuống / PgUp / PgDn
                        if (vkCode == 0x28) // VK_DOWN
                        {
                            MacroQuickListWindow.Instance?.SelectNext();
                            return (IntPtr)1;
                        }
                        if (vkCode == 0x26) // VK_UP
                        {
                            MacroQuickListWindow.Instance?.SelectPrevious();
                            return (IntPtr)1;
                        }
                        if (vkCode == 0x22) // VK_NEXT (Page Down)
                        {
                            MacroQuickListWindow.Instance?.SelectNextPage();
                            return (IntPtr)1;
                        }
                        if (vkCode == 0x21) // VK_PRIOR (Page Up)
                        {
                            MacroQuickListWindow.Instance?.SelectPreviousPage();
                            return (IntPtr)1;
                        }

                        // Phím Enter hoặc Tab để bung macro
                        if (vkCode == 0x0D || vkCode == 0x09)
                        {
                            bool quickShift = ((_modifierFlag & MASK_SHIFT) != 0) || _shiftDown || ((GetAsyncKeyState(0x10) & 0x8000) != 0);
                            _engine.Reset();
                            if (quickShift)
                            {
                                MacroQuickListWindow.Instance?.ExecuteSequenceKey();
                            }
                            else
                            {
                                MacroQuickListWindow.Instance?.ExecutePaste();
                            }
                            return (IntPtr)1;
                        }

                        // Phím Escape để hủy popup
                        if (vkCode == 0x1B)
                        {
                            MacroQuickListWindow.Instance?.CloseQuickList();
                            return (IntPtr)1;
                        }

                        // Phím điều hướng ngang (Left/Right/Home/End) -> Người dùng rời khỏi vị trí gõ từ hiện tại
                        if (vkCode == 0x25 || vkCode == 0x27 || vkCode == 0x24 || vkCode == 0x23)
                        {
                            MacroQuickListWindow.Instance?.CloseQuickList();
                            return CallNextHookEx(_keyboardHookId, nCode, wParam, lParam);
                        }

                        // Phím Backspace
                        if (vkCode == 0x08)
                        {
                            MacroQuickListWindow.Instance?.HandleBackspace();
                            // Không nuốt phím: để Windows xóa ký tự trong văn bản
                        }
                        else
                        {
                            // Ký tự chữ cái, chữ số, ký hiệu
                            char quickChar = ConvertVkToChar(vkCode, scanCode);
                            if (quickChar >= 32 && quickChar != 127)
                            {
                                if (quickChar == ' ')
                                {
                                    // Nhấn dấu cách mà không chọn macro -> đóng quick-list
                                    MacroQuickListWindow.Instance?.CloseQuickList();
                                }
                                else
                                {
                                    MacroQuickListWindow.Instance?.HandleCharTyped(quickChar);
                                }
                            }
                        }
                    }

                    // 6.6. Phím tắt mở/toggle nhanh Clipboard Favorite HUD: Alt+Insert (chuẩn Comfort Keys Pro)
                    if ((_modifierFlag & MASK_ALT) != 0 && (_modifierFlag & (MASK_CTRL | MASK_WIN | MASK_SHIFT)) == 0 && vkCode == 0x2D)
                    {
                        KeySender.SuppressAltMenuActivation();
                        _engine.Reset();
                        OpenClipboardFavoriteRequested?.Invoke();
                        return (IntPtr)1;
                    }

                    // 6.8. Phím tắt mở Quick Text Transform Toolbar (Feature 13 - hỗ trợ phím tùy chỉnh)
                    if (_settings.QuickTextTransformEnabled && IsMatchingQuickTextHotkey(vkCode))
                    {
                        KeySender.SuppressAltMenuActivation();
                        _engine.Reset();
                        OpenTextTransformRequested?.Invoke();
                        return (IntPtr)1;
                    }

                    // 6.9. Phím tắt bật/tắt Live Screen Translator (Ctrl+Alt+T)
                    if ((_modifierFlag & MASK_CTRL) != 0 && (_modifierFlag & MASK_ALT) != 0 && (_modifierFlag & (MASK_WIN | MASK_SHIFT)) == 0 && vkCode == 0x54)
                    {
                        KeySender.SuppressAltMenuActivation();
                        _engine.Reset();
                        ToggleLiveTranslateRequested?.Invoke();
                        return (IntPtr)1;
                    }

                    // 6.7. Kiểm tra phím tắt dán nhanh cho các mục Clipboard cá nhân hóa (Chuẩn Comfort Keys Pro)
                    if (CheckClipboardShortcutRequested != null && ((_modifierFlag & (MASK_CTRL | MASK_ALT | MASK_WIN)) != 0 || (vkCode >= 0x70 && vkCode <= 0x7B)))
                    {
                        int winMod = 0;
                        if ((_modifierFlag & MASK_ALT) != 0) winMod |= 1;
                        if ((_modifierFlag & MASK_CTRL) != 0) winMod |= 2;
                        if ((_modifierFlag & MASK_SHIFT) != 0) winMod |= 4;
                        if ((_modifierFlag & MASK_WIN) != 0) winMod |= 8;

                        if (CheckClipboardShortcutRequested(winMod, vkCode))
                        {
                            KeySender.SuppressAltMenuActivation();
                            _engine.Reset();
                            return (IntPtr)1; // Nuốt phím khi đã thực hiện dán mục clipboard
                        }
                    }

                    // 7. Tab Phím tắt (F1-F12 kết hợp Modifier tùy chọn chuẩn OpenKey C++)
                    if (vkCode >= 0x70 && vkCode <= 0x7B)
                    {
                        int currentMod = 0;
                        if ((_modifierFlag & MASK_CTRL) != 0 || (GetKeyState(0x11) & 0x8000) != 0) currentMod |= 0x01;
                        if ((_modifierFlag & MASK_SHIFT) != 0 || (GetKeyState(0x10) & 0x8000) != 0) currentMod |= 0x02;
                        if ((_modifierFlag & MASK_ALT) != 0 || (GetKeyState(0x12) & 0x8000) != 0) currentMod |= 0x04;
                        if ((_modifierFlag & MASK_WIN) != 0 || (GetKeyState(0x5B) & 0x8000) != 0 || (GetKeyState(0x5C) & 0x8000) != 0) currentMod |= 0x08;

                        bool modifierMatches = (_settings.ShortcutModifier == 0)
                            ? (currentMod == 0)
                            : ((currentMod & _settings.ShortcutModifier) == _settings.ShortcutModifier);

                        if (modifierMatches)
                        {
                            int fIndex = (int)(vkCode - 0x70 + 1); // F1=1..F12=12
                            if ((_settings.ShortcutEnableMask & (1 << fIndex)) != 0)
                            {
                                if ((currentMod & (MASK_ALT | MASK_WIN)) != 0)
                                {
                                    KeySender.SuppressAltMenuActivation();
                                }
                                _engine.Reset();

                                switch (fIndex)
                                {
                                    case 1: // F1: Bật TV
                                        _settings.IsVietnamese = true;
                                        VietnameseStateToggled?.Invoke(true);
                                        LanguageChanged?.Invoke();
                                        return (IntPtr)1;

                                    case 2: // F2: Tắt TV
                                        _settings.IsVietnamese = false;
                                        VietnameseStateToggled?.Invoke(false);
                                        LanguageChanged?.Invoke();
                                        return (IntPtr)1;

                                    case 3: // F3: Chuyển bảng mã Unicode
                                        _settings.CurrentCharset = Charset.Unicode;
                                        CharsetChanged?.Invoke(Charset.Unicode);
                                        return (IntPtr)1;

                                    case 4: // F4: Chuyển bảng mã tùy chọn (ShortcutF4Charset)
                                        _settings.CurrentCharset = _settings.ShortcutF4Charset;
                                        CharsetChanged?.Invoke(_settings.ShortcutF4Charset);
                                        return (IntPtr)1;

                                    case 5: // F5: Mở bảng cài đặt
                                        OpenSettingsRequested?.Invoke();
                                        return (IntPtr)1;

                                    case 6: // F6: Kiểu gõ 1 (ShortcutF6InputMethod - Mặc định Telex)
                                        _settings.CurrentInputMethod = _settings.ShortcutF6InputMethod;
                                        InputMethodChanged?.Invoke(_settings.ShortcutF6InputMethod);
                                        if (_settings.SwitchBeep)
                                        {
                                            PlayInputMethodBeep(_settings.ShortcutF6InputMethod);
                                        }
                                        return (IntPtr)1;

                                    case 7: // F7: Kiểu gõ 2 (ShortcutF7InputMethod - Mặc định VNI)
                                        _settings.CurrentInputMethod = _settings.ShortcutF7InputMethod;
                                        InputMethodChanged?.Invoke(_settings.ShortcutF7InputMethod);
                                        if (_settings.SwitchBeep)
                                        {
                                            PlayInputMethodBeep(_settings.ShortcutF7InputMethod);
                                        }
                                        return (IntPtr)1;

                                    case 8: // F8: Mở bảng gõ tắt
                                        OpenMacroTableRequested?.Invoke();
                                        return (IntPtr)1;

                                    case 9: // F9: Bật / Tắt gõ tắt
                                        _settings.UseMacro = !_settings.UseMacro;
                                        ToggleMacroRequested?.Invoke();
                                        return (IntPtr)1;

                                    case 11: // F11: Chuyển đổi thông minh / Loại trừ app
                                        _settings.AutoExcludeEnabled = !_settings.AutoExcludeEnabled;
                                        IntPtr fgHwnd = GetForegroundWindow();
                                        if (fgHwnd != IntPtr.Zero) OnForegroundWindowChanged(fgHwnd);
                                        if (_settings.SwitchBeep)
                                        {
                                            try { SoundManager.PlayBeep(_settings.AutoExcludeEnabled ? 900 : 500, 70); } catch { }
                                        }
                                        return (IntPtr)1;

                                    case 12: // F12: Reset ModernKey / Hook
                                        ResetHookRequested?.Invoke();
                                        if (_settings.SwitchBeep)
                                        {
                                            try { SoundManager.PlayBeep(800, 70); SoundManager.PlayBeep(1200, 70); } catch { }
                                        }
                                        return (IntPtr)1;
                                }
                            }
                        }
                    }

                    // 8. Phím điều hướng và chức năng (Arrows, Home, End, PgUp, PgDn, Esc, Del, Tab)
                    if (vkCode == 0x1B) // ESC: Hoàn tác dấu tiếng Việt hoặc reset engine
                    {
                        if (_settings.EscKeyUndo && _engine.HandleEscUndo(out int bc, out string rep))
                        {
                            if (bc > 0 || !string.IsNullOrEmpty(rep))
                            {
                                _isInjecting = true;
                                try
                                {
                                    KeySender.SendReplaceText(bc, rep, _settings.FixRecommendBrowser, _settings.SendViaClipboard, 0);
                                }
                                finally
                                {
                                    _isInjecting = false;
                                }
                                return (IntPtr)1; // Nuốt phím Esc khi đã hoàn tác dấu để tránh hủy form/cửa sổ
                            }
                        }

                        _engine.Reset();
                        _lastDoubleShiftKey = 0;
                        _lastDoubleShiftTime = 0;
                        return CallNextHookEx(_keyboardHookId, nCode, wParam, lParam);
                    }

                    if ((vkCode >= 0x21 && vkCode <= 0x28) || vkCode == 0x2E || vkCode == 0x09 ||
                        (vkCode >= 0x70 && vkCode <= 0x7B))
                    {
                        _engine.Reset();
                        _lastDoubleShiftKey = 0;
                        _lastDoubleShiftTime = 0;
                        return CallNextHookEx(_keyboardHookId, nCode, wParam, lParam);
                    }

                    // 9. Bỏ qua phím tắt hệ thống (Ctrl+C, Ctrl+V, Alt+Tab, Win+R...)
                    if ((_modifierFlag & (MASK_CTRL | MASK_ALT | MASK_WIN)) != 0)
                    {
                        _engine.Reset();
                        _lastDoubleShiftKey = 0;
                        _lastDoubleShiftTime = 0;
                        return CallNextHookEx(_keyboardHookId, nCode, wParam, lParam);
                    }

                    char ch = ConvertVkToChar(vkCode, scanCode);

                    bool oldState = _settings.IsVietnamese;

                    bool isShift = ((_modifierFlag & MASK_SHIFT) != 0) || _shiftDown || ((GetAsyncKeyState(0x10) & 0x8000) != 0);
                    bool isCtrl = (_modifierFlag & MASK_CTRL) != 0;
                    bool isAlt = (_modifierFlag & MASK_ALT) != 0;
                    bool isCaps = (GetKeyState(0x14) & 0x0001) != 0;

                    if (_engine.ProcessKey(ch, (int)vkCode, isShift, isCaps, isCtrl, isAlt,
                                           out int backspaceCount, out string newString, out int trailingVkCode))
                    {
                        if (backspaceCount > 0 || !string.IsNullOrEmpty(newString) || trailingVkCode != 0)
                        {
                            _isInjecting = true;
                            try
                            {
                                KeySender.SendReplaceText(backspaceCount, newString, _settings.FixRecommendBrowser, _settings.SendViaClipboard, trailingVkCode);
                            }
                            finally
                            {
                                _isInjecting = false;
                            }
                        }

                        // Nuốt phím vừa gõ vì Engine đã xử lý
                        return (IntPtr)1;
                    }

                    // Nếu trạng thái ngôn ngữ thay đổi bởi phím tắt
                    if (oldState != _settings.IsVietnamese)
                    {
                        LanguageChanged?.Invoke();
                    }
                }
                else if (msg == WM_KEYUP || msg == WM_SYSKEYUP)
                {
                    uint vkCode = hookStruct.vkCode;

                    // Nhả phím bị Block hoặc phím đích được Replace
                    if (ComfortShortcutManager.Instance.TryHandleBlockOrReplaceKeyUp(vkCode))
                    {
                        return (IntPtr)1;
                    }

                    // Nhả phím CapsLock hoặc Space khi đang giữ Win (nuốt sự kiện nhả phím sau Win+CapsLock / Win+Space)
                    if ((vkCode == 0x14 || vkCode == 0x20) && ((_modifierFlag & MASK_WIN) != 0 || _winDown || (GetAsyncKeyState(0x5B) & 0x8000) != 0 || (GetAsyncKeyState(0x5C) & 0x8000) != 0))
                    {
                        return (IntPtr)1;
                    }

                    bool isModifierKey = (vkCode == 0x11 || vkCode == 0xA2 || vkCode == 0xA3 || // Ctrl
                                          vkCode == 0x10 || vkCode == 0xA0 || vkCode == 0xA1 || // Shift
                                          vkCode == 0x12 || vkCode == 0xA4 || vkCode == 0xA5 || // Alt
                                          vkCode == 0x5B || vkCode == 0x5C);                     // Win

                    if (isModifierKey)
                    {
                        int prevLastFlag = _lastModifierFlag;

                        if (vkCode == 0x11 || vkCode == 0xA2 || vkCode == 0xA3)
                        {
                            _modifierFlag &= ~MASK_CTRL;
                            _engine.Reset(); // Reset bộ gõ khi nhả Ctrl
                        }
                        else if (vkCode == 0x10 || vkCode == 0xA0 || vkCode == 0xA1)
                        {
                            _modifierFlag &= ~MASK_SHIFT;

                            if (_settings.UseMacro)
                            {
                                uint shiftCode = (vkCode == 0x10) ? 0xA0 : vkCode;
                                bool canTriggerL = (shiftCode == 0xA0 && (_settings.MacroTriggerMask & 0x04) != 0);
                                bool canTriggerR = (shiftCode == 0xA1 && (_settings.MacroTriggerMask & 0x08) != 0);

                                if (canTriggerL || canTriggerR)
                                {
                                    int now = Environment.TickCount;
                                    uint doubleTime = GetDoubleClickTime();
                                    if (doubleTime < 300) doubleTime = 300;
                                    if (doubleTime > 600) doubleTime = 600;

                                    if (_lastDoubleShiftKey == shiftCode && (now - _lastDoubleShiftTime) <= (int)doubleTime)
                                    {
                                        _lastDoubleShiftKey = 0;
                                        _lastDoubleShiftTime = 0;

                                        if (_engine.TryTriggerMacroDirect(out int bc, out string rep))
                                        {
                                            if (bc > 0 || !string.IsNullOrEmpty(rep))
                                            {
                                                int backspaceCount = bc;
                                                string replacement = rep;
                                                bool fixBrowser = _settings.FixRecommendBrowser;
                                                bool sendViaClip = _settings.SendViaClipboard;

                                                ThreadPool.QueueUserWorkItem(_ =>
                                                {
                                                    Thread.Sleep(30);
                                                    _isInjecting = true;
                                                    try
                                                    {
                                                        KeySender.SendReplaceText(backspaceCount, replacement, fixBrowser, sendViaClip);
                                                    }
                                                    finally
                                                    {
                                                        _isInjecting = false;
                                                    }
                                                });
                                            }
                                        }
                                    }
                                    else
                                    {
                                        _lastDoubleShiftKey = shiftCode;
                                        _lastDoubleShiftTime = now;
                                    }
                                }
                                else
                                {
                                    _lastDoubleShiftKey = 0;
                                }
                            }
                        }
                        else if (vkCode == 0x12 || vkCode == 0xA4 || vkCode == 0xA5)
                        {
                            _modifierFlag &= ~MASK_ALT;
                        }
                        else if (vkCode == 0x5B || vkCode == 0x5C)
                        {
                            _modifierFlag &= ~MASK_WIN;
                        }

                        _ctrlDown = (_modifierFlag & MASK_CTRL) != 0;
                        _shiftDown = (_modifierFlag & MASK_SHIFT) != 0;
                        _altDown = (_modifierFlag & MASK_ALT) != 0;
                        _physicalAltDown = _altDown;
                        _winDown = (_modifierFlag & MASK_WIN) != 0;

                        // Kiểm tra phím chuyển E/V thuần Modifier khi nhả phím chuẩn OpenKey C++
                        if (!_modifierHotKeyCancelled && prevLastFlag > _modifierFlag)
                        {
                            int targetSwitchMask = GetSwitchModifierMask();
                            if (targetSwitchMask != 0 && prevLastFlag == targetSwitchMask)
                            {
                                TriggerLanguageSwitch();
                            }

                            // Toggle Game Mode thuần Modifier khi nhả phím (nếu không cấu hình phím ký tự)
                            int gmMask = GetGameModeModifierMask();
                            if (gmMask != 0 && string.IsNullOrWhiteSpace(_settings.GameModeKeyChar) && prevLastFlag == gmMask)
                            {
                                ToggleGameMode();
                            }

                            // Toggle Quick Text thuần Modifier khi nhả phím (nếu không cấu hình phím ký tự)
                            int qtMask = GetQuickTextModifierMask();
                            if (qtMask != 0 && string.IsNullOrWhiteSpace(_settings.QuickTextKeyChar) && prevLastFlag == qtMask)
                            {
                                OpenTextTransformRequested?.Invoke();
                            }

                            // Cập nhật lại _lastModifierFlag về trạng thái _modifierFlag hiện tại chuẩn OpenKey C++
                            _lastModifierFlag = _modifierFlag;
                        }

                        if (_modifierFlag == 0)
                        {
                            _lastModifierFlag = 0;
            _modifierHotKeyCancelled = false;
                        }

                        return CallNextHookEx(_keyboardHookId, nCode, wParam, lParam);
                    }
                }
            }

            return CallNextHookEx(_keyboardHookId, nCode, wParam, lParam);
        }

        private static readonly byte[] _cachedKeyStates = new byte[256];
        private static readonly StringBuilder _cachedCharBuffer = new StringBuilder(16);

        private char ConvertVkToChar(uint vkCode, uint scanCode)
        {
            GetKeyboardState(_cachedKeyStates);

            bool shiftActive = _shiftDown || ((_modifierFlag & MASK_SHIFT) != 0) || ((GetAsyncKeyState(0x10) & 0x8000) != 0);
            _cachedKeyStates[0x10] = (byte)(shiftActive ? 0x80 : 0);
            _cachedKeyStates[0xA0] = (byte)(shiftActive ? 0x80 : 0);
            _cachedKeyStates[0xA1] = (byte)(shiftActive ? 0x80 : 0);
            bool ctrlActive = _ctrlDown || ((_modifierFlag & MASK_CTRL) != 0) || ((GetAsyncKeyState(0x11) & 0x8000) != 0);
            _cachedKeyStates[0x11] = (byte)(ctrlActive ? 0x80 : 0);
            _cachedKeyStates[0xA2] = (byte)(ctrlActive ? 0x80 : 0);
            _cachedKeyStates[0xA3] = (byte)(ctrlActive ? 0x80 : 0);
            bool altActive = _altDown || ((_modifierFlag & MASK_ALT) != 0) || ((GetAsyncKeyState(0x12) & 0x8000) != 0);
            _cachedKeyStates[0x12] = (byte)(altActive ? 0x80 : 0);
            _cachedKeyStates[0xA4] = (byte)(altActive ? 0x80 : 0);
            _cachedKeyStates[0xA5] = (byte)(altActive ? 0x80 : 0);
            _cachedKeyStates[0x14] = (byte)((GetKeyState(0x14) & 0x0001) != 0 ? 0x01 : 0);

            IntPtr layout = _cachedKeyboardLayout;
            if (layout == IntPtr.Zero)
            {
                IntPtr hWnd = _cachedForegroundHwnd != IntPtr.Zero ? _cachedForegroundHwnd : GetForegroundWindow();
                uint threadId = GetWindowThreadProcessId(hWnd, out _);
                if (threadId != 0)
                {
                    layout = GetKeyboardLayout(threadId);
                    _cachedKeyboardLayout = layout;
                }
            }

            _cachedCharBuffer.Clear();
            int rc = ToUnicodeEx(vkCode, scanCode, _cachedKeyStates, _cachedCharBuffer, _cachedCharBuffer.Capacity, 0, layout);
            if (rc > 0 && _cachedCharBuffer.Length > 0)
            {
                return _cachedCharBuffer[0];
            }
            return (char)0;
        }

        public void Dispose()
        {
            Stop();
        }
    }
}
