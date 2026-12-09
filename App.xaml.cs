using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows;
using ModernKey.Config;
using ModernKey.Core;
using ModernKey.Hook;
using ModernKey.Models;
using ModernKey.Tray;

namespace ModernKey
{
    public partial class App : Application
    {
        private static Mutex _appMutex;
        private KeyboardHook _keyboardHook;
        private SystemTrayManager _trayManager;
        private VietnameseEngine _engine;
        private MacroManager _macroManager;
        private AppSettings _settings;
        private MainWindow _mainWindow;
        private StatusOsdWindow _statusOsdWindow;
        private VolumeOsdWindow _volumeOsdWindow;
        private AudioDeviceOsdWindow _audioDeviceOsdWindow;
        private ClipboardHistoryManager _clipboardHistory;
        private ClipboardListener _clipboardListener;
        private ClipboardWindow _clipboardWindow;
        private LiveTranslateOverlayWindow _liveTranslateWindow;
        private CaretIndicatorWindow _caretIndicatorWindow;
        private MacroQuickListWindow _macroQuickListWindow;
        private ComfortShortcutsWindow _comfortShortcutsWindow;

        public ClipboardHistoryManager ClipboardHistory => _clipboardHistory;
        public MacroManager MacroManager => _macroManager;

        public static AppSettings CurrentSettings => ((App)Current)?._settings;
        public static SystemTrayManager CurrentTrayManager => ((App)Current)?._trayManager;
        public static MacroManager CurrentMacroManager => ((App)Current)?._macroManager;


        public static void ShowAudioDeviceOsd(string deviceName)
        {
            try
            {
                var app = (App)Current;
                if (app != null && !app.Dispatcher.HasShutdownStarted)
                {
                    app.Dispatcher.BeginInvoke(new Action(() =>
                    {
                        app._audioDeviceOsdWindow?.ShowDevice(deviceName);
                    }));
                }
            }
            catch { }
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        private static extern bool SetDllDirectory(string lpPathName);

        [System.Runtime.InteropServices.DllImport("kernel32.dll")]
        private static extern bool AttachConsole(int dwProcessId);

        static App()
        {
            InitializePortableBinPaths();
        }

        private static void InitializePortableBinPaths()
        {
            try
            {
                string baseDir = Path.GetDirectoryName(typeof(App).Assembly.Location);
                if (string.IsNullOrEmpty(baseDir)) baseDir = AppDomain.CurrentDomain.BaseDirectory;

                string libDir = Path.Combine(baseDir, "lib");
                string libDirX64 = Path.Combine(libDir, "x64");
                string libDirX86 = Path.Combine(libDir, "x86");
                string portableBin = Path.Combine(baseDir, ".portable", "bin");
                string portableBinX64 = Path.Combine(portableBin, "x64");
                string portableBinX86 = Path.Combine(portableBin, "x86");
                string portableBinLib = Path.Combine(portableBin, "lib");
                string portableBinLibX64 = Path.Combine(portableBinLib, "x64");
                string portableBinLibX86 = Path.Combine(portableBinLib, "x86");

                // Tự giải nén toàn bộ lib vào .portable\bin\lib\ khi chạy 1 file .exe đơn độc (máy mới / folder test)
                EnsurePortableWebView2Libs(libDir, portableBinLib);

                // 1. Set Win32 DLL directory to lib or .portable\bin\lib
                if (Directory.Exists(libDir)) { SetDllDirectory(libDir); }
                else if (Directory.Exists(portableBinLib))
                {
                    string nativeDir = Environment.Is64BitProcess ? portableBinLibX64 : portableBinLibX86;
                    SetDllDirectory(Directory.Exists(nativeDir) ? nativeDir : portableBinLib);
                }
                else if (Directory.Exists(portableBin))
                {
                    string nativeDir = Environment.Is64BitProcess ? portableBinX64 : portableBinX86;
                    SetDllDirectory(Directory.Exists(nativeDir) ? nativeDir : portableBin);
                }

                // 2. Add lib / .portable\bin\lib directories to PATH environment variable for native DLLs
                string currentPath = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
                var pathsToAdd = new[] { libDir, libDirX64, libDirX86, portableBinLib, portableBinLibX64, portableBinLibX86, portableBin, portableBinX64, portableBinX86 }
                    .Where(Directory.Exists)
                    .ToList();

                if (pathsToAdd.Count > 0)
                {
                    string newPath = string.Join(";", pathsToAdd) + ";" + currentPath;
                    Environment.SetEnvironmentVariable("PATH", newPath);
                }

                // 3. Fallback AssemblyResolve for managed assemblies located in .portable\bin\lib
                AppDomain.CurrentDomain.AssemblyResolve += (sender, args) =>
                {
                    try
                    {
                        var assemblyName = new AssemblyName(args.Name).Name;
                        if (string.IsNullOrEmpty(assemblyName)) return null;

                        string[] searchDirs = new[]
                        {
                            libDir,
                            libDirX64,
                            libDirX86,
                            portableBinLib,
                            portableBinLibX64,
                            portableBinLibX86,
                            portableBin,
                            portableBinX64,
                            portableBinX86
                        };

                        foreach (var dir in searchDirs)
                        {
                            if (!Directory.Exists(dir)) continue;
                            string targetFile = Path.Combine(dir, assemblyName + ".dll");
                            if (File.Exists(targetFile))
                            {
                                return Assembly.LoadFrom(targetFile);
                            }
                        }
                    }
                    catch { }
                    return null;
                };
            }
            catch { }
        }

        private static void EnsurePortableWebView2Libs(string libDir, string portableBin)
        {
            try
            {
                string libWpf = Path.Combine(libDir, "Microsoft.Web.WebView2.Wpf.dll");
                string portableWpf = Path.Combine(portableBin, "Microsoft.Web.WebView2.Wpf.dll");
                string portableLoader = Path.Combine(portableBin, Environment.Is64BitProcess ? "x64" : "x86", "WebView2Loader.dll");
                if (File.Exists(libWpf) || (File.Exists(portableWpf) && File.Exists(portableLoader)))
                    return;

                using (Stream resStream = typeof(App).Assembly.GetManifestResourceStream("ModernKey.Resources.webview2_libs.zip"))
                {
                    if (resStream == null) return;
                    Directory.CreateDirectory(portableBin);
                    using (var archive = new System.IO.Compression.ZipArchive(resStream, System.IO.Compression.ZipArchiveMode.Read))
                    {
                        foreach (var entry in archive.Entries)
                        {
                            if (string.IsNullOrEmpty(entry.Name)) continue;
                            string destPath = Path.GetFullPath(Path.Combine(portableBin, entry.FullName));
                            string root = Path.GetFullPath(portableBin);
                            if (!destPath.StartsWith(root, StringComparison.OrdinalIgnoreCase)) continue;

                            string parent = Path.GetDirectoryName(destPath);
                            if (!string.IsNullOrEmpty(parent))
                                Directory.CreateDirectory(parent);

                            using (var entryStream = entry.Open())
                            using (var fs = new FileStream(destPath, FileMode.Create, FileAccess.Write, FileShare.None))
                            {
                                entryStream.CopyTo(fs);
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                try
                {
                    Directory.CreateDirectory(portableBin);
                    File.WriteAllText(Path.Combine(portableBin, "extract_error.txt"), ex.ToString());
                }
                catch { }
            }
        }

        protected override void OnStartup(StartupEventArgs e)
        {
            try
            {
                AppContext.SetSwitch("Switch.System.IO.UseLegacyPathHandling", false);
                AppContext.SetSwitch("Switch.System.IO.BlockLongPaths", false);
            }
            catch { }

            var cmdArgs = Environment.GetCommandLineArgs();
            if (cmdArgs != null && Array.IndexOf(cmdArgs, "--test") >= 0)
            {
                AttachConsole(-1);
                bool passed = EngineTester.RunAllTests(out string report);
                Console.WriteLine(report);
                try
                {
                    string outPath = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "test_report.txt");
                    System.IO.File.WriteAllText(outPath, report, Encoding.UTF8);
                }
                catch { }

                Environment.Exit(passed ? 0 : 1);
                return;
            }

            AppDomain.CurrentDomain.UnhandledException += (s, ev) =>
            {
                try
                {
                    string err = ev.ExceptionObject?.ToString();
                    string logPath = System.IO.Path.Combine(SettingsManager.GetConfigDirectory(), "crash_log.txt");
                    System.IO.File.WriteAllText(logPath, err ?? "Unknown unhandled exception", Encoding.UTF8);
                }
                catch { }
            };

            DispatcherUnhandledException += (s, ev) =>
            {
                try
                {
                    string err = ev.Exception?.ToString();
                    string logPath = System.IO.Path.Combine(SettingsManager.GetConfigDirectory(), "crash_log.txt");
                    System.IO.File.WriteAllText(logPath, err ?? "Unknown dispatcher exception", Encoding.UTF8);
                }
                catch { }
                ev.Handled = true;
            };

            const string mutexName = "GhostKeyVN_SingleInstance_Mutex";
            _appMutex = new Mutex(true, mutexName, out bool createdNew);
            if (!createdNew)
            {
                MessageBox.Show("GhostKeyVN đang chạy trên hệ thống!", "Thông báo",
                                MessageBoxButton.OK, MessageBoxImage.Information);
                Shutdown();
                return;
            }

            base.OnStartup(e);

            // Tối ưu độ trễ bộ gõ: Nâng Process Priority lên High để Hook Message Loop phản hồi tức thì
            try
            {
                Process.GetCurrentProcess().PriorityClass = ProcessPriorityClass.High;
            }
            catch { }

            // 0. Đảm bảo khởi tạo thư mục .portable riêng biệt cho folder chứa file exe
            SettingsManager.EnsurePortableDirectory();
            try
            {
                string clipDir = SettingsManager.GetDefaultClipboardDirectory();
                if (!Directory.Exists(clipDir)) Directory.CreateDirectory(clipDir);
            }
            catch { }

            // 1. Tải cấu hình, macro và từ điển sửa lỗi chính tả
            _settings = SettingsManager.LoadSettings();
            _settings.IsVietnamese = true; // Luôn đảm bảo bật Tiếng Việt [VI] khi mới mở app
            _macroManager = new MacroManager();
            _clipboardHistory = new ClipboardHistoryManager(_settings);
            SpellingCorrectionManager.Instance.InitializeDictionary();

            // 2. Khởi tạo Engine và Hook
            _engine = new VietnameseEngine(_settings, _macroManager);
            _keyboardHook = new KeyboardHook(_engine, _settings);
            _keyboardHook.Start();

            // 3. Khởi tạo Tray Icon, OSD & Clipboard Listener
            _trayManager = new SystemTrayManager(_settings, (tab) => ShowMainWindow(tab), ExitApplication, ShowClipboardWindow, QuickConvertClipboard, ShowComfortShortcutsWindow);
            _statusOsdWindow = new StatusOsdWindow();
            _volumeOsdWindow = new VolumeOsdWindow();
            _audioDeviceOsdWindow = new AudioDeviceOsdWindow();
            _clipboardListener = new ClipboardListener(_clipboardHistory, _settings);

            // 4. Kiểm tra xung đột với bộ gõ tiếng Việt khác đang chạy ngầm (OpenKey, UniKey, EVKey)
            try
            {
                int curPid = Process.GetCurrentProcess().Id;
                var conflict = Process.GetProcesses().FirstOrDefault(p =>
                {
                    try
                    {
                        if (p.Id == curPid) return false;
                        string n = p.ProcessName.ToLowerInvariant();
                        return (n.Contains("openkey") || n.Contains("unikey") || n.Contains("evkey")) && !n.Contains("modernkey") && !n.Contains("ghostkey");
                    }
                    catch { return false; }
                });

                if (conflict != null)
                {
                    Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, new Action(() =>
                    {
                        _statusOsdWindow?.ShowMessage($"⚠ Phát hiện {conflict.ProcessName} đang chạy, hãy tắt bớt để tránh đúp [VI]/[EN]!", "#FFAA00");
                    }));
                }
            }
            catch { }

            // Đồng bộ trạng thái khi phím tắt chuyển đổi chế độ V/E bất đồng bộ (Non-blocking Hook Thread)
            _keyboardHook.LanguageChanged += () =>
            {
                Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Normal, new Action(() =>
                {
                    _trayManager.UpdateTrayIcon();
                    _trayManager.BuildContextMenu();
                    if (_mainWindow != null && _mainWindow.IsLoaded && _mainWindow.IsVisible)
                    {
                        _mainWindow.RefreshState();
                    }
                    ShowStatusOsd(_settings.IsVietnamese);
                }));
            };

            // Phím tắt đổi Bảng mã (F3: Unicode, F4: Tùy chọn)
            _keyboardHook.CharsetChanged += (cs) =>
            {
                Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Normal, new Action(() =>
                {
                    SettingsManager.SaveSettings(_settings);
                    _trayManager.BuildContextMenu();
                    if (_mainWindow != null && _mainWindow.IsLoaded && _mainWindow.IsVisible)
                    {
                        _mainWindow.RefreshState();
                    }
                }));
            };

            // Phím tắt mở Bảng cài đặt (F5)
            _keyboardHook.OpenSettingsRequested += () =>
            {
                Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Normal, new Action(() =>
                {
                    ShowMainWindow();
                }));
            };

            // Phím tắt mở Bảng gõ tắt (F8)
            _keyboardHook.OpenMacroTableRequested += () =>
            {
                Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Normal, new Action(() =>
                {
                    ShowMainWindow();
                    _mainWindow?.SelectMacroTab();
                }));
            };

            // Phím tắt Bật/Tắt gõ tắt (F9)
            _keyboardHook.ToggleMacroRequested += () =>
            {
                Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Normal, new Action(() =>
                {
                    SettingsManager.SaveSettings(_settings);
                    if (_mainWindow != null && _mainWindow.IsLoaded && _mainWindow.IsVisible)
                    {
                        _mainWindow.RefreshState();
                    }
                }));
            };

            // Phím tắt Reset engine / hook (F12)
            _keyboardHook.ResetHookRequested += () =>
            {
                Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Normal, new Action(() =>
                {
                    _engine.Reset();
                    _keyboardHook.Stop();
                    _keyboardHook.Start();
                    _trayManager.UpdateTrayIcon();
                }));
            };

            // Phím tắt Toggle Bảng Lịch sử Clipboard (Win+Ins / Ctrl+Alt+V)
            _keyboardHook.OpenClipboardRequested += () =>
            {
                Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Normal, new Action(() =>
                {
                    ToggleClipboardHistory();
                }));
            };

            // Phím tắt Toggle Bảng Yêu thích Clipboard (Alt+Ins chuẩn Comfort Keys Pro)
            _keyboardHook.OpenClipboardFavoriteRequested += () =>
            {
                Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Normal, new Action(() =>
                {
                    ToggleClipboardFavorites();
                }));
            };

            // Phím tắt Toggle Live Screen Translator (Ctrl+Alt+T)
            _keyboardHook.ToggleLiveTranslateRequested += () =>
            {
                Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Normal, new Action(ToggleLiveTranslate));
            };

            // Phím tắt dán nhanh mục Clipboard cá nhân hóa (Chuẩn Comfort Keys Pro)
            _keyboardHook.CheckClipboardShortcutRequested = (mod, vk) =>
            {
                return TryPasteClipboardItemByShortcut(mod, vk);
            };

            // Phím tắt Quick Text Transform (Win+Alt+T / Ctrl+Shift+T)
            _keyboardHook.OpenTextTransformRequested += () =>
            {
                Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Normal, new Action(() =>
                {
                    ShowTextTransformWindow();
                }));
            };

            // Phím tắt mở nhanh Quick-List Macro / Bảng clipboard nhanh khi đang gõ (Windows + Space)
            _keyboardHook.OpenMacroQuickListRequested += (pendingWord) =>
            {
                Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Normal, new Action(() =>
                {
                    ToggleMacroQuickList(pendingWord);
                }));
            };

            // Phím tắt mở nhanh Phím tắt Comfort (Windows + CapsLock)
            _keyboardHook.OpenComfortShortcutsRequested += () =>
            {
                Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Normal, new Action(() =>
                {
                    ShowComfortShortcutsWindow();
                }));
            };

            // Game Mode Zero-Latency Toggle (Ctrl+Shift+F11)
            KeyboardHook.GameModeChanged += (enabled) =>
            {
                Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Normal, new Action(() =>
                {
                    _statusOsdWindow?.ShowMessage(enabled ? "🎮 GAME MODE: BẬT (Zero-Latency 0ms)" : "⌨️ GAME MODE: TẮT (Gõ tiếng Việt)", enabled ? "#00FF66" : "#FF007F");
                }));
            };

            // Lắng nghe sự kiện đổi kiểu gõ từ phím F6/F7
            KeyboardHook.InputMethodChanged += (im) =>
            {
                Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Normal, new Action(() =>
                {
                    string imName = im == InputMethod.TuBinhTran ? "Tư Bình Trần" : (im == InputMethod.Telex ? "Telex" : (im == InputMethod.Vni ? "VNI" : im.ToString()));
                    _statusOsdWindow?.ShowMessage($"Kiểu gõ: {imName}", "#00F0FF");
                    _trayManager?.UpdateTrayIcon();
                    if (_mainWindow != null && _mainWindow.IsLoaded)
                    {
                        _mainWindow.RefreshState();
                    }
                }));
            };

            // Lắng nghe đồng bộ cấu hình từ bên ngoài (P2P / Local Folder Sync)
            SettingsManager.OnExternalSyncUpdate += () =>
            {
                Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Normal, new Action(() =>
                {
                    _settings = SettingsManager.LoadSettings();
                    _macroManager?.Load();
                    if (_mainWindow != null && _mainWindow.IsLoaded && _mainWindow.IsVisible)
                    {
                        _mainWindow.RefreshState();
                    }
                    _statusOsdWindow?.ShowMessage("P2P CONFIG SYNCED", "#00F0FF");
                }));
            };

            if (!string.IsNullOrEmpty(_settings.SyncFolderPath))
            {
                SettingsManager.SetupSyncWatcher(_settings.SyncFolderPath);
            }

            _trayManager.StateChanged += () =>
            {
                Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Normal, new Action(() =>
                {
                    if (_mainWindow != null && _mainWindow.IsLoaded && _mainWindow.IsVisible)
                    {
                        _mainWindow.RefreshState();
                    }
                }));
            };

            // 4. Khởi tạo MainWindow theo nhu cầu (Lazy loading giúp app siêu nhẹ khi khởi động khay hệ thống)
            if (_settings.OpenDialogOnStartup)
            {
                ShowMainWindow();
            }
            else
            {
                // Trì hoãn dọn dẹp bộ nhớ sau 4 giây khi engine và hook đã ổn định,
                // tuyệt đối không dọn ngay lập tức lúc 0s để tránh làm nghẽn I/O trên đĩa HDD!
                RequestMemoryCleanup(4);
            }
        }

        [DllImport("psapi.dll")]
        private static extern bool EmptyWorkingSet(IntPtr hProcess);

        private static System.Windows.Threading.DispatcherTimer _trimTimer = null;

        public static void RequestMemoryCleanup(int delaySeconds = 2)
        {
            try
            {
                if (Application.Current?.Dispatcher == null) return;

                Application.Current.Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (_trimTimer == null)
                    {
                        _trimTimer = new System.Windows.Threading.DispatcherTimer();
                        _trimTimer.Tick += (s, ev) =>
                        {
                            _trimTimer.Stop();
                            TrimWorkingSet();
                        };
                    }
                    _trimTimer.Stop();
                    _trimTimer.Interval = TimeSpan.FromSeconds(Math.Max(1, delaySeconds));
                    _trimTimer.Start();
                }));
            }
            catch
            {
                TrimWorkingSet();
            }
        }

        public static void TrimWorkingSet()
        {
            try
            {
                ThreadPool.QueueUserWorkItem(_ =>
                {
                    try
                    {
                        GC.Collect(1, GCCollectionMode.Optimized, false);
                        EmptyWorkingSet(Process.GetCurrentProcess().Handle);
                    }
                    catch { }
                });
            }
            catch { }
        }

        public void ShowMainWindow()
        {
            ShowMainWindow(-1);
        }

        public void ShowMainWindow(int tabIndex)
        {
            ShowMainWindow(tabIndex, null, null);
        }

        public void ShowMainWindow(int tabIndex, string aiServiceUrl, string pasteContent)
        {
            ShowMainWindow(tabIndex, aiServiceUrl, pasteContent, false);
        }

        public void ShowMainWindow(int tabIndex, string aiServiceUrl, string pasteContent, bool isImage)
        {
            if (Dispatcher != null && !Dispatcher.CheckAccess())
            {
                Dispatcher.BeginInvoke(new Action(() => ShowMainWindow(tabIndex, aiServiceUrl, pasteContent, isImage)));
                return;
            }

            try
            {
                if (_mainWindow == null)
                {
                    _mainWindow = new MainWindow(_settings, _macroManager, _trayManager);
                }

                _mainWindow.RefreshState();

                if (tabIndex >= 0)
                {
                    _mainWindow.SelectTab(tabIndex);
                }

                if (!string.IsNullOrEmpty(aiServiceUrl))
                {
                    _mainWindow.ActivateAiServiceFromExternal(aiServiceUrl, pasteContent, isImage);
                }

                if (_mainWindow.WindowState == WindowState.Minimized)
                {
                    _mainWindow.WindowState = WindowState.Normal;
                }
                _mainWindow.Show();
                _mainWindow.Activate();
            }
            catch (Exception ex)
            {
                Debug.WriteLine("ShowMainWindow error: " + ex.Message);
            }
        }

        public void ShowClipboardWindow()
        {
            ShowClipboardWindow(null);
        }

        public void ShowClipboardWindow(string mode)
        {
            try
            {
                if (_clipboardWindow == null)
                {
                    _clipboardWindow = new ClipboardWindow(_clipboardHistory, _settings);
                }
                _clipboardWindow.ShowHud(IntPtr.Zero, mode);
            }
            catch (Exception ex)
            {
                Debug.WriteLine("ShowClipboardWindow error: " + ex.Message);
                try
                {
                    _clipboardWindow = new ClipboardWindow(_clipboardHistory, _settings);
                    _clipboardWindow.ShowHud(IntPtr.Zero, mode);
                }
                catch (Exception ex2)
                {
                    Debug.WriteLine("ShowClipboardWindow retry error: " + ex2.Message);
                }
            }
        }

        public void ToggleLiveTranslate()
        {
            if (_liveTranslateWindow != null && _liveTranslateWindow.IsLoaded)
            {
                if (_liveTranslateWindow.IsVisible)
                {
                    _liveTranslateWindow.Close();
                    _liveTranslateWindow = null;
                    return;
                }
            }

            _liveTranslateWindow = new LiveTranslateOverlayWindow();
            _liveTranslateWindow.Closed += (s, e) => _liveTranslateWindow = null;
            _liveTranslateWindow.Show();
            _liveTranslateWindow.Activate();
        }

        public void ToggleClipboardHistory()
        {
            try
            {
                if (_clipboardWindow != null && _clipboardWindow.IsVisible && _clipboardWindow.WindowState != WindowState.Minimized && _clipboardWindow.CurrentMode == "HISTORY")
                {
                    _clipboardWindow.Hide();
                    return;
                }

                if (_clipboardWindow == null)
                {
                    _clipboardWindow = new ClipboardWindow(_clipboardHistory, _settings);
                }
                _clipboardWindow.ShowHud(IntPtr.Zero, "HISTORY");
            }
            catch (Exception ex)
            {
                Debug.WriteLine("ToggleClipboardHistory error: " + ex.Message);
            }
        }

        public void ToggleClipboardFavorites()
        {
            try
            {
                if (_clipboardWindow != null && _clipboardWindow.IsVisible && _clipboardWindow.WindowState != WindowState.Minimized && _clipboardWindow.CurrentMode == "FAVORITES")
                {
                    _clipboardWindow.Hide();
                    return;
                }

                if (_clipboardWindow == null)
                {
                    _clipboardWindow = new ClipboardWindow(_clipboardHistory, _settings);
                }
                _clipboardWindow.ShowHud(IntPtr.Zero, "FAVORITES");
            }
            catch (Exception ex)
            {
                Debug.WriteLine("ToggleClipboardFavorites error: " + ex.Message);
            }
        }

        public void ShowComfortShortcutsWindow()
        {
            try
            {
                if (_comfortShortcutsWindow == null || !_comfortShortcutsWindow.IsLoaded)
                {
                    _comfortShortcutsWindow = new ComfortShortcutsWindow(_settings);
                }
                _comfortShortcutsWindow.Show();
                if (_comfortShortcutsWindow.WindowState == WindowState.Minimized)
                {
                    _comfortShortcutsWindow.WindowState = WindowState.Normal;
                }
                _comfortShortcutsWindow.Activate();
            }
            catch (Exception ex)
            {
                Debug.WriteLine("ShowComfortShortcutsWindow error: " + ex.Message);
                _comfortShortcutsWindow = new ComfortShortcutsWindow(_settings);
                _comfortShortcutsWindow.Show();
                _comfortShortcutsWindow.Activate();
            }
        }

        public void ShowStatusOsd(bool isVietnamese)
        {
            if (_settings == null) return;
            if (_settings.EnableCaretIndicator)
            {
                if (_caretIndicatorWindow == null)
                {
                    _caretIndicatorWindow = new CaretIndicatorWindow();
                }
                _caretIndicatorWindow.ShowIndicator(isVietnamese);
            }
            else if (_settings.EnableStatusOsd)
            {
                _statusOsdWindow?.ShowStatus(isVietnamese);
            }
        }

        private bool TryPasteClipboardItemByShortcut(int mod, uint vk)
        {
            if (_clipboardHistory == null) return false;

            ClipboardItem match = null;
            lock (_clipboardHistory)
            {
                // 1. Ưu tiên tìm trong danh sách Yêu thích
                match = _clipboardHistory.FavoriteItems.FirstOrDefault(x => x.ShortcutModifiers == mod && x.ShortcutVk == vk);
                // 2. Nếu không có trong Yêu thích, tìm trong Lịch sử
                if (match == null)
                {
                    match = _clipboardHistory.Items.FirstOrDefault(x => x.ShortcutModifiers == mod && x.ShortcutVk == vk);
                }
            }

            if (match != null)
            {
                PasteItemDirectly(match);
                return true;
            }

            return false;
        }

        public void PasteItemDirectly(ClipboardItem item)
        {
            if (item == null) return;

            ThreadPool.QueueUserWorkItem(_ =>
            {
                Thread.Sleep(30);

                if (item.ContentType == ClipboardContentType.Text)
                {
                    Dispatcher.Invoke(() =>
                    {
                        try
                        {
                            KeySender.SuppressClipboardMonitoring = true;
                            Clipboard.SetText(item.TextContent ?? string.Empty);
                        }
                        catch { }
                    });

                    Thread.Sleep(40);
                    KeySender.SendCtrlVPaste();

                    ThreadPool.QueueUserWorkItem(__ =>
                    {
                        Thread.Sleep(500);
                        KeySender.SuppressClipboardMonitoring = false;
                    });
                    return;
                }

                if (item.ContentType == ClipboardContentType.Image)
                {
                    Dispatcher.Invoke(() =>
                    {
                        try
                        {
                            KeySender.SuppressClipboardMonitoring = true;
                            string path = ClipboardItem.ResolvePath(item.ImagePath);
                            if (!string.IsNullOrEmpty(path) && File.Exists(path))
                            {
                                using (var img = System.Drawing.Image.FromFile(path))
                                {
                                    System.Windows.Forms.Clipboard.SetImage(img);
                                }
                            }
                        }
                        catch { }
                    });

                    Thread.Sleep(50);
                    KeySender.SendCtrlVPaste();

                    ThreadPool.QueueUserWorkItem(__ =>
                    {
                        Thread.Sleep(500);
                        KeySender.SuppressClipboardMonitoring = false;
                    });
                    return;
                }

                if (item.ContentType == ClipboardContentType.Files)
                {
                    Dispatcher.Invoke(() =>
                    {
                        try
                        {
                            KeySender.SuppressClipboardMonitoring = true;
                            var files = item.FilePaths;
                            if (files.Count > 0)
                            {
                                var coll = new System.Collections.Specialized.StringCollection();
                                coll.AddRange(files.ToArray());
                                Clipboard.SetFileDropList(coll);
                            }
                        }
                        catch { }
                    });

                    Thread.Sleep(50);
                    KeySender.SendCtrlVPaste();

                    ThreadPool.QueueUserWorkItem(__ =>
                    {
                        Thread.Sleep(500);
                        KeySender.SuppressClipboardMonitoring = false;
                    });
                    return;
                }
            });
        }

        public void ShowTextTransformWindow()
        {
            try
            {
                string text = "";
                if (Clipboard.ContainsText())
                {
                    text = Clipboard.GetText();
                }

                var wnd = new TextTransformWindow(text);
                wnd.Show();
                wnd.Activate();
            }
            catch (Exception ex)
            {
                Debug.WriteLine("ShowTextTransformWindow error: " + ex.Message);
            }
        }

        public void ToggleMacroQuickList(string pendingWord = null)
        {
            try
            {
                if (_macroQuickListWindow != null && _macroQuickListWindow.IsVisible && _macroQuickListWindow.WindowState != WindowState.Minimized)
                {
                    _macroQuickListWindow.CloseQuickList();
                    return;
                }

                if (_macroQuickListWindow == null)
                {
                    _macroQuickListWindow = new MacroQuickListWindow(_macroManager, _settings);
                }
                _macroQuickListWindow.ShowQuickList(pendingWord);
            }
            catch (Exception ex)
            {
                Debug.WriteLine("ToggleMacroQuickList error: " + ex.Message);
            }
        }

        public void QuickConvertClipboard()
        {
            try
            {
                if (Clipboard.ContainsText())
                {
                    string text = Clipboard.GetText();
                    var src = Charset.Unicode;
                    var dst = Charset.TCVN3;
                    string converted = CharsetConverter.Convert(text, src, dst);
                    KeySender.SuppressClipboardMonitoring = true;
                    Clipboard.SetText(converted);
                    ThreadPool.QueueUserWorkItem(_ =>
                    {
                        Thread.Sleep(300);
                        KeySender.SuppressClipboardMonitoring = false;
                    });
                    _statusOsdWindow?.ShowMessage("✓ Đã chuyển mã Clipboard (Unicode ➔ TCVN3)", "#00FF66");
                }
                else
                {
                    _statusOsdWindow?.ShowMessage("Clipboard không có văn bản", "#FFAA00");
                }
            }
            catch (Exception ex)
            {
                _statusOsdWindow?.ShowMessage("Lỗi chuyển mã: " + ex.Message, "#FF0055");
            }
        }

        public void ExitApplication()
        {
            try
            {
                SettingsManager.StopSyncWatcher();
                SoundManager.Cleanup();
                VolumeController.Cleanup();
                try { _caretIndicatorWindow?.Close(); } catch { }
                try { _keyboardHook?.Dispose(); } catch { }
                try { _clipboardListener?.Dispose(); } catch { }
                try { _clipboardHistory?.SaveAllNow(); } catch { }
                try { _trayManager?.Dispose(); } catch { }
                try { _statusOsdWindow?.Close(); } catch { }
                try { _volumeOsdWindow?.Close(); } catch { }
                try { _audioDeviceOsdWindow?.Close(); } catch { }
                try { _clipboardWindow?.Close(); } catch { }
                try { _macroQuickListWindow?.Close(); } catch { }
                try { _comfortShortcutsWindow?.Close(); } catch { }
                try { _mainWindow?.Close(); } catch { }
                try { _appMutex?.ReleaseMutex(); } catch { }
                try { _appMutex?.Dispose(); } catch { }
            }
            catch { }
            finally
            {
                try { Shutdown(); } catch { }
                // Đảm bảo thoát hoàn toàn 100%, không bị kẹt bởi bất kỳ thread ngầm nào
                Environment.Exit(0);
            }
        }

        protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
        {
            try
            {
                _clipboardHistory?.SaveAllNow();
            }
            catch { }
            base.OnSessionEnding(e);
        }

        protected override void OnExit(ExitEventArgs e)
        {
            try
            {
                SettingsManager.StopSyncWatcher();
                SoundManager.Cleanup();
                try { _caretIndicatorWindow?.Close(); } catch { }
                try { _keyboardHook?.Dispose(); } catch { }
                try { _clipboardListener?.Dispose(); } catch { }
                try { _clipboardHistory?.SaveAllNow(); } catch { }
                try { _trayManager?.Dispose(); } catch { }
            }
            catch { }
            base.OnExit(e);
        }
    }
}
