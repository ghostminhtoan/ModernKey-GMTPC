using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using Key = System.Windows.Input.Key;
using Keyboard = System.Windows.Input.Keyboard;
using System.Threading.Tasks;
using ModernKey.Config;
using ModernKey.Core;
using ModernKey.Hook;
using ModernKey.Models;
using ModernKey.Services;
using ModernKey.Tray;

namespace ModernKey
{
    public partial class MainWindow : Window
    {
        private AppSettings _settings;
        private readonly MacroManager _macroManager;
        private readonly SystemTrayManager _trayManager;
        private bool _isRealExit = false;
        private bool _isUpdatingUi = false;
        private readonly System.Windows.Threading.DispatcherTimer _statsTimer;
        private System.Windows.Threading.DispatcherTimer _autoSyncDebounceTimer;

        private readonly SolidColorBrush _brushPink = new SolidColorBrush(Color.FromRgb(0xFF, 0x00, 0x55));
        private readonly SolidColorBrush _brushPinkBg = new SolidColorBrush(Color.FromRgb(0x2B, 0x09, 0x14));
        private readonly SolidColorBrush _brushCyan = new SolidColorBrush(Color.FromRgb(0x00, 0xF0, 0xFF));
        private readonly SolidColorBrush _brushCyanBg = new SolidColorBrush(Color.FromRgb(0x0C, 0x20, 0x28));

        public MainWindow(AppSettings settings, MacroManager macroManager, SystemTrayManager trayManager)
        {
            _settings = settings ?? new AppSettings();
            _macroManager = macroManager ?? new MacroManager();
            _trayManager = trayManager;
            _isUpdatingUi = true; // Khóa toàn bộ event handlers trong suốt quá trình dựng UI ban đầu

            InitializeComponent();
            if (SettingsManager.IsPortableMode())
            {
                Title = "GhostKeyVN [Portable]";
            }
            InitializeControls();
            RefreshState();

            try
            {
                var buildTime = System.IO.File.GetLastWriteTime(System.Reflection.Assembly.GetExecutingAssembly().Location);
                TxtBuildTime.Text = buildTime.ToString("yyyy-MM-dd hh.mm.ss tt dddd", new System.Globalization.CultureInfo("en-US"));
            }
            catch { }

            _statsTimer = new System.Windows.Threading.DispatcherTimer
            {
                Interval = TimeSpan.FromSeconds(1)
            };
            _statsTimer.Tick += (s, e) =>
            {
                if (IsVisible && MainTabControl?.SelectedIndex == 6)
                {
                    RenderTypingStats();
                }
            };
            _statsTimer.Start();

            if (MainTabControl != null)
            {
                MainTabControl.SelectionChanged += (s, e) =>
                {
                    if (e.Source == MainTabControl)
                    {
                        if (MainTabControl.SelectedIndex == 6)
                        {
                            RenderTypingStats();
                        }
                        else if (MainTabControl.SelectedIndex == 7) // Tab AI Workspace
                        {
                            EnsureAiWorkspaceInitialized();
                        }
                    }
                };
            }

            _isUpdatingUi = false; // Mở khóa sau khi UI đã sẵn sàng hoàn toàn

            // Cấu hình Google Auth Service
            GoogleAuthService.Instance.CustomClientId = _settings.GoogleCustomClientId;
            GoogleAuthService.Instance.CustomClientSecret = _settings.GoogleCustomClientSecret;
            GoogleAuthService.Instance.AuthStateChanged += (isAuth) =>
            {
                Dispatcher.Invoke(() => UpdateGoogleAccountUi());
            };

            GoogleDriveSyncService.Instance.StatusChanged += (msg) =>
            {
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (TxtGoogleSyncInfo != null)
                    {
                        TxtGoogleSyncInfo.Text = msg;
                    }
                }));
            };

            // Tự động kiểm tra và đồng bộ Google Drive ở chế độ nền nếu người dùng đã bật AutoSync
            if (_settings.GoogleAutoSync && GoogleAuthService.Instance.IsLoggedIn)
            {
                Task.Run(async () =>
                {
                    try
                    {
                        await Task.Delay(2500);
                        await GoogleDriveSyncService.Instance.SyncNowAsync();
                    }
                    catch { }
                });
            }
        }

        private void InitializeControls()
        {
            // Bảng mã
            CmbCharset.ItemsSource = Enum.GetValues(typeof(Charset));
            // Kiểu gõ
            CmbInputMethod.ItemsSource = Enum.GetValues(typeof(InputMethod));

            // Macro DataGrid
            if (_macroManager != null)
            {
                DgMacro.ItemsSource = _macroManager.MacroList;
            }

            // Converter ComboBoxes
            CmbConvertSource.ItemsSource = Enum.GetValues(typeof(Charset));
            CmbConvertSource.SelectedItem = Charset.Unicode;
            CmbConvertTarget.ItemsSource = Enum.GetValues(typeof(Charset));
            CmbConvertTarget.SelectedItem = Charset.TCVN3;

            // Bảng mã cho phím F4 (Tab Phím tắt)
            if (CmbShortcutF4Charset != null)
            {
                CmbShortcutF4Charset.ItemsSource = Enum.GetValues(typeof(Charset));
            }
            // Kiểu gõ cho phím F6 (Tab Phím tắt)
            if (CmbShortcutF6InputMethod != null)
            {
                CmbShortcutF6InputMethod.ItemsSource = Enum.GetValues(typeof(InputMethod));
            }
            // Kiểu gõ cho phím F7 (Tab Phím tắt)
            if (CmbShortcutF7InputMethod != null)
            {
                CmbShortcutF7InputMethod.ItemsSource = Enum.GetValues(typeof(InputMethod));
            }

            // Compact Mode ComboBoxes
            if (CmbCompactCharset != null)
            {
                CmbCompactCharset.ItemsSource = Enum.GetValues(typeof(Charset));
            }
            if (CmbCompactInputMethod != null)
            {
                CmbCompactInputMethod.ItemsSource = Enum.GetValues(typeof(InputMethod));
            }

            // Đồng bộ dữ liệu cài đặt từ _settings ra UI
            SyncSettingsToUi();
        }

        public void RefreshState()
        {
            if (_settings.IsVietnamese)
            {
                TxtQuickLangStatus.Text = "[VI] TIẾNG VIỆT";
                TxtQuickLangStatus.Foreground = _brushPink;
                BtnQuickLangToggle.Background = _brushPinkBg;
                BtnQuickLangToggle.BorderBrush = _brushPink;
            }
            else
            {
                TxtQuickLangStatus.Text = "[EN] TIẾNG ANH";
                TxtQuickLangStatus.Foreground = _brushCyan;
                BtnQuickLangToggle.Background = _brushCyanBg;
                BtnQuickLangToggle.BorderBrush = _brushCyan;
            }

            SyncSettingsToUi();
            RenderTypingStats();
        }

        private void SyncSettingsToUi()
        {
            if (_settings == null) return;

            bool previousState = _isUpdatingUi;
            _isUpdatingUi = true;
            try
            {
                if (CmbCharset != null)
                {
                    if (!(CmbCharset.SelectedItem is Charset cs) || cs != _settings.CurrentCharset)
                        CmbCharset.SelectedItem = _settings.CurrentCharset;
                }

                if (CmbInputMethod != null)
                {
                    if (!(CmbInputMethod.SelectedItem is InputMethod im) || im != _settings.CurrentInputMethod)
                        CmbInputMethod.SelectedItem = _settings.CurrentInputMethod;
                }

                if (ChkSwitchCtrl != null) ChkSwitchCtrl.IsChecked = _settings.SwitchCtrl;
                if (ChkSwitchAlt != null) ChkSwitchAlt.IsChecked = _settings.SwitchAlt;
                if (ChkSwitchWin != null) ChkSwitchWin.IsChecked = _settings.SwitchWin;
                if (ChkSwitchShift != null) ChkSwitchShift.IsChecked = _settings.SwitchShift;
                if (TxtSwitchKeyChar != null && TxtSwitchKeyChar.Text != _settings.SwitchKeyChar)
                {
                    TxtSwitchKeyChar.Text = _settings.SwitchKeyChar ?? "Z";
                }
                if (ChkSwitchBeep != null) ChkSwitchBeep.IsChecked = _settings.SwitchBeep;

                // Tab Tùy chọn
                if (ChkCheckSpelling != null) ChkCheckSpelling.IsChecked = _settings.CheckSpelling;
                if (ChkRestoreIfWrongSpelling != null) ChkRestoreIfWrongSpelling.IsChecked = _settings.RestoreIfWrongSpelling;
                if (ChkModernTone != null) ChkModernTone.IsChecked = _settings.ModernToneRules;
                if (ChkFreeMark != null) ChkFreeMark.IsChecked = _settings.FreeMark;
                if (ChkAllowConsonantZFWJ != null) ChkAllowConsonantZFWJ.IsChecked = _settings.AllowConsonantZFWJ;
                if (ChkUpperCaseFirstChar != null) ChkUpperCaseFirstChar.IsChecked = _settings.UpperCaseFirstChar;
                if (ChkFixRecommendBrowser != null) ChkFixRecommendBrowser.IsChecked = _settings.FixRecommendBrowser;
                if (ChkClipboard != null) ChkClipboard.IsChecked = _settings.SendViaClipboard;
                if (ChkSmartCodePassthrough != null) ChkSmartCodePassthrough.IsChecked = _settings.SmartCodePassthrough;
                if (ChkEscKeyUndo != null) ChkEscKeyUndo.IsChecked = _settings.EscKeyUndo;
                if (ChkEnableStatusOsd != null) ChkEnableStatusOsd.IsChecked = _settings.EnableStatusOsd;
                if (ChkAutoExclude != null) ChkAutoExclude.IsChecked = _settings.AutoExcludeEnabled;
                if (ChkStartWithWindows != null) ChkStartWithWindows.IsChecked = _settings.StartWithWindows;
                if (ChkStartAsAdmin != null) ChkStartAsAdmin.IsChecked = _settings.StartAsAdmin;
                if (ChkOpenDialogOnStartup != null) ChkOpenDialogOnStartup.IsChecked = _settings.OpenDialogOnStartup;

                // Tab Clipboard
                if (ChkEnableClipboard != null) ChkEnableClipboard.IsChecked = _settings.EnableClipboardHistory;
                if (ChkClipboardAutoHide != null) ChkClipboardAutoHide.IsChecked = _settings.ClipboardAutoHide;
                if (ChkClipboardAlwaysOnTop != null) ChkClipboardAlwaysOnTop.IsChecked = _settings.ClipboardAlwaysOnTop;
                if (ChkClipboardIgnoreDuplicates != null) ChkClipboardIgnoreDuplicates.IsChecked = _settings.ClipboardIgnoreDuplicates;
                if (ChkClipboardPasteAsPlainText != null) ChkClipboardPasteAsPlainText.IsChecked = _settings.ClipboardPasteAsPlainText;
                if (ChkClipboardMaskSensitive != null) ChkClipboardMaskSensitive.IsChecked = _settings.ClipboardMaskSensitive;
                if (ChkClipboardAutoPurgeSensitive != null) ChkClipboardAutoPurgeSensitive.IsChecked = _settings.ClipboardAutoPurgeSensitive;
                if (TxtClipboardMaxItems != null) TxtClipboardMaxItems.Text = _settings.ClipboardMaxItems.ToString();
                if (TxtClipboardStorageDir != null)
                {
                    var histMgr = (Application.Current as App)?.ClipboardHistory;
                    string dir = histMgr?.GetClipboardDirectory() ?? SettingsManager.GetDefaultClipboardDirectory();
                    TxtClipboardStorageDir.Text = dir;
                }

                // Các tính năng mở rộng Cyberpunk & Checkbox quản lý
                if (ChkSmartEnglishBypass != null) ChkSmartEnglishBypass.IsChecked = _settings.SmartEnglishBypass;
                if (ChkOneKeyUndoRaw != null) ChkOneKeyUndoRaw.IsChecked = _settings.OneKeyUndoRaw;
                if (ChkInlineMathEvaluator != null) ChkInlineMathEvaluator.IsChecked = _settings.InlineMathEvaluator;
                if (ChkEnableCaretIndicator != null) ChkEnableCaretIndicator.IsChecked = _settings.EnableCaretIndicator;
                if (ChkEnableKeySound != null) ChkEnableKeySound.IsChecked = _settings.EnableKeySound;
                if (ChkGameMode != null) ChkGameMode.IsChecked = _settings.GameModeEnabled;
                if (ChkQuickTextTransform != null) ChkQuickTextTransform.IsChecked = _settings.QuickTextTransformEnabled;
                if (ChkP2PAutoSync != null) ChkP2PAutoSync.IsChecked = _settings.P2PAutoSyncEnabled;
                if (ChkTypingStats != null) ChkTypingStats.IsChecked = _settings.TypingStatsEnabled;
                if (TxtSyncFolderPath != null)
                {
                    string targetSync = !string.IsNullOrEmpty(_settings.SyncFolderPath)
                        ? _settings.SyncFolderPath
                        : SettingsManager.GetDefaultProfileDirectory();
                    if (TxtSyncFolderPath.Text != targetSync)
                    {
                        TxtSyncFolderPath.Text = targetSync;
                    }
                }
                if (ChkGoogleAutoSync != null) ChkGoogleAutoSync.IsChecked = _settings.GoogleAutoSync;
                if (TxtGoogleClientId != null && TxtGoogleClientId.Text != _settings.GoogleCustomClientId)
                    TxtGoogleClientId.Text = _settings.GoogleCustomClientId ?? string.Empty;
                if (TxtGoogleClientSecret != null && TxtGoogleClientSecret.Password != _settings.GoogleCustomClientSecret)
                    TxtGoogleClientSecret.Password = _settings.GoogleCustomClientSecret ?? string.Empty;
                UpdateGoogleAccountUi();


                // Đồng bộ ComboBox Compact Mode
                if (CmbCompactCharset != null)
                {
                    if (!(CmbCompactCharset.SelectedItem is Charset ccs) || ccs != _settings.CurrentCharset)
                        CmbCompactCharset.SelectedItem = _settings.CurrentCharset;
                }
                if (CmbCompactInputMethod != null)
                {
                    if (!(CmbCompactInputMethod.SelectedItem is InputMethod cim) || cim != _settings.CurrentInputMethod)
                        CmbCompactInputMethod.SelectedItem = _settings.CurrentInputMethod;
                }

                // Profile ComboBox
                if (CmbProfile != null)
                {
                    string p = _settings.ActiveProfile ?? "Office";
                    foreach (ComboBoxItem it in CmbProfile.Items)
                    {
                        if (string.Equals(it.Tag as string, p, StringComparison.OrdinalIgnoreCase))
                        {
                            it.IsSelected = true;
                            break;
                        }
                    }
                }

                ApplyCompactModeUi(_settings.IsCompactMode);

                // Tab Gõ tắt
                if (ChkUseMacro != null) ChkUseMacro.IsChecked = _settings.UseMacro;
                if (ChkUseMacroInEnglish != null) ChkUseMacroInEnglish.IsChecked = _settings.UseMacroInEnglish;
                if (ChkAutoCapsMacro != null) ChkAutoCapsMacro.IsChecked = _settings.AutoCapsMacro;
                if (ChkDynamicMacro != null) ChkDynamicMacro.IsChecked = _settings.DynamicMacroEnabled;
                if (ChkMacroQuickListWinSpace != null) ChkMacroQuickListWinSpace.IsChecked = _settings.MacroQuickListWinSpace;

                // Phím kích hoạt (Trigger Mask: bit 0=Space, bit 1=Enter, bit 2=2x LShift, bit 3=2x RShift)
                if (ChkTriggerSpace != null) ChkTriggerSpace.IsChecked = (_settings.MacroTriggerMask & 0x01) != 0;
                if (ChkTriggerEnter != null) ChkTriggerEnter.IsChecked = (_settings.MacroTriggerMask & 0x02) != 0;
                if (ChkTriggerDoubleLShift != null) ChkTriggerDoubleLShift.IsChecked = (_settings.MacroTriggerMask & 0x04) != 0;
                if (ChkTriggerDoubleRShift != null) ChkTriggerDoubleRShift.IsChecked = (_settings.MacroTriggerMask & 0x08) != 0;

                // Tab Phím tắt (Modifiers: Ctrl, Shift, Alt, Win)
                if (ChkShortcutCtrl != null) ChkShortcutCtrl.IsChecked = (_settings.ShortcutModifier & 0x01) != 0;
                if (ChkShortcutShift != null) ChkShortcutShift.IsChecked = (_settings.ShortcutModifier & 0x02) != 0;
                if (ChkShortcutAlt != null) ChkShortcutAlt.IsChecked = (_settings.ShortcutModifier & 0x04) != 0;
                if (ChkShortcutWin != null) ChkShortcutWin.IsChecked = (_settings.ShortcutModifier & 0x08) != 0;

                // Tab Phím tắt (F1 - F12)
                if (ChkShortcutF1 != null) ChkShortcutF1.IsChecked = (_settings.ShortcutEnableMask & (1 << 1)) != 0;
                if (ChkShortcutF2 != null) ChkShortcutF2.IsChecked = (_settings.ShortcutEnableMask & (1 << 2)) != 0;
                if (ChkShortcutF3 != null) ChkShortcutF3.IsChecked = (_settings.ShortcutEnableMask & (1 << 3)) != 0;
                if (ChkShortcutF4 != null) ChkShortcutF4.IsChecked = (_settings.ShortcutEnableMask & (1 << 4)) != 0;
                if (CmbShortcutF4Charset != null)
                {
                    CmbShortcutF4Charset.SelectedItem = _settings.ShortcutF4Charset;
                    CmbShortcutF4Charset.IsEnabled = (ChkShortcutF4?.IsChecked == true);
                }
                if (ChkShortcutF5 != null) ChkShortcutF5.IsChecked = (_settings.ShortcutEnableMask & (1 << 5)) != 0;
                bool isF7 = (_settings.CurrentInputMethod == _settings.ShortcutF7InputMethod);
                bool isF6 = (_settings.CurrentInputMethod == _settings.ShortcutF6InputMethod) || !isF7;
                if (isF7)
                {
                    if (RadShortcutF7 != null) RadShortcutF7.IsChecked = true;
                }
                else
                {
                    if (RadShortcutF6 != null) RadShortcutF6.IsChecked = true;
                }
                if (CmbShortcutF6InputMethod != null)
                {
                    CmbShortcutF6InputMethod.SelectedItem = _settings.ShortcutF6InputMethod;
                    CmbShortcutF6InputMethod.IsEnabled = true;
                }
                if (CmbShortcutF7InputMethod != null)
                {
                    CmbShortcutF7InputMethod.SelectedItem = _settings.ShortcutF7InputMethod;
                    CmbShortcutF7InputMethod.IsEnabled = true;
                }
                if (ChkShortcutF8 != null) ChkShortcutF8.IsChecked = (_settings.ShortcutEnableMask & (1 << 8)) != 0;
                if (ChkShortcutF9 != null) ChkShortcutF9.IsChecked = (_settings.ShortcutEnableMask & (1 << 9)) != 0;
                if (ChkShortcutF11 != null) ChkShortcutF11.IsChecked = (_settings.ShortcutEnableMask & (1 << 11)) != 0;
                if (ChkShortcutF12 != null) ChkShortcutF12.IsChecked = (_settings.ShortcutEnableMask & (1 << 12)) != 0;

                // Đồng bộ phím tắt Game Mode & Quick Text
                if (ChkGameModeCtrl != null) ChkGameModeCtrl.IsChecked = _settings.GameModeCtrl;
                if (ChkGameModeAlt != null) ChkGameModeAlt.IsChecked = _settings.GameModeAlt;
                if (ChkGameModeWin != null) ChkGameModeWin.IsChecked = _settings.GameModeWin;
                if (ChkGameModeShift != null) ChkGameModeShift.IsChecked = _settings.GameModeShift;
                if (TxtGameModeKeyChar != null) TxtGameModeKeyChar.Text = _settings.GameModeKeyChar ?? "F11";

                if (ChkQuickTextCtrl != null) ChkQuickTextCtrl.IsChecked = _settings.QuickTextCtrl;
                if (ChkQuickTextAlt != null) ChkQuickTextAlt.IsChecked = _settings.QuickTextAlt;
                if (ChkQuickTextWin != null) ChkQuickTextWin.IsChecked = _settings.QuickTextWin;
                if (ChkQuickTextShift != null) ChkQuickTextShift.IsChecked = _settings.QuickTextShift;
                if (TxtQuickTextKeyChar != null) TxtQuickTextKeyChar.Text = _settings.QuickTextKeyChar ?? "U";
            }
            finally
            {
                _isUpdatingUi = previousState;
            }
        }

        private void SyncUiToSettings()
        {
            if (_isUpdatingUi) return;

            if (ChkSwitchCtrl != null) _settings.SwitchCtrl = ChkSwitchCtrl.IsChecked == true;
            if (ChkSwitchAlt != null) _settings.SwitchAlt = ChkSwitchAlt.IsChecked == true;
            if (ChkSwitchWin != null) _settings.SwitchWin = ChkSwitchWin.IsChecked == true;
            if (ChkSwitchShift != null) _settings.SwitchShift = ChkSwitchShift.IsChecked == true;
            if (TxtSwitchKeyChar != null) _settings.SwitchKeyChar = TxtSwitchKeyChar.Text.Trim();
            if (ChkSwitchBeep != null) _settings.SwitchBeep = ChkSwitchBeep.IsChecked == true;
            _settings.UpdateSwitchModeFromCustomKeys();

            // Tab Tùy chọn
            if (ChkCheckSpelling != null) _settings.CheckSpelling = ChkCheckSpelling.IsChecked == true;
            if (ChkRestoreIfWrongSpelling != null) _settings.RestoreIfWrongSpelling = ChkRestoreIfWrongSpelling.IsChecked == true;
            if (ChkModernTone != null) _settings.ModernToneRules = ChkModernTone.IsChecked == true;
            if (ChkFreeMark != null) _settings.FreeMark = ChkFreeMark.IsChecked == true;
            if (ChkAllowConsonantZFWJ != null) _settings.AllowConsonantZFWJ = ChkAllowConsonantZFWJ.IsChecked == true;
            if (ChkUpperCaseFirstChar != null) _settings.UpperCaseFirstChar = ChkUpperCaseFirstChar.IsChecked == true;
            if (ChkFixRecommendBrowser != null) _settings.FixRecommendBrowser = ChkFixRecommendBrowser.IsChecked == true;
            if (ChkClipboard != null) _settings.SendViaClipboard = ChkClipboard.IsChecked == true;
            if (ChkSmartCodePassthrough != null) _settings.SmartCodePassthrough = ChkSmartCodePassthrough.IsChecked == true;
            if (ChkEscKeyUndo != null) _settings.EscKeyUndo = ChkEscKeyUndo.IsChecked == true;
            if (ChkEnableStatusOsd != null) _settings.EnableStatusOsd = ChkEnableStatusOsd.IsChecked == true;
            if (ChkAutoExclude != null) _settings.AutoExcludeEnabled = ChkAutoExclude.IsChecked == true;
            if (ChkStartWithWindows != null) _settings.StartWithWindows = ChkStartWithWindows.IsChecked == true;
            if (ChkStartAsAdmin != null) _settings.StartAsAdmin = ChkStartAsAdmin.IsChecked == true;
            if (ChkOpenDialogOnStartup != null) _settings.OpenDialogOnStartup = ChkOpenDialogOnStartup.IsChecked == true;

            // Tab Clipboard
            if (ChkEnableClipboard != null) _settings.EnableClipboardHistory = ChkEnableClipboard.IsChecked == true;
            if (ChkClipboardAutoHide != null) _settings.ClipboardAutoHide = ChkClipboardAutoHide.IsChecked == true;
            if (ChkClipboardAlwaysOnTop != null) _settings.ClipboardAlwaysOnTop = ChkClipboardAlwaysOnTop.IsChecked == true;
            if (ChkClipboardIgnoreDuplicates != null) _settings.ClipboardIgnoreDuplicates = ChkClipboardIgnoreDuplicates.IsChecked == true;
            if (ChkClipboardPasteAsPlainText != null) _settings.ClipboardPasteAsPlainText = ChkClipboardPasteAsPlainText.IsChecked == true;
            if (ChkClipboardMaskSensitive != null) _settings.ClipboardMaskSensitive = ChkClipboardMaskSensitive.IsChecked == true;
            if (ChkClipboardAutoPurgeSensitive != null) _settings.ClipboardAutoPurgeSensitive = ChkClipboardAutoPurgeSensitive.IsChecked == true;

            // Mở rộng Cyberpunk & Checkbox quản lý
            if (ChkSmartEnglishBypass != null) _settings.SmartEnglishBypass = ChkSmartEnglishBypass.IsChecked == true;
            if (ChkOneKeyUndoRaw != null) _settings.OneKeyUndoRaw = ChkOneKeyUndoRaw.IsChecked == true;
            if (ChkInlineMathEvaluator != null) _settings.InlineMathEvaluator = ChkInlineMathEvaluator.IsChecked == true;
            if (ChkEnableCaretIndicator != null) _settings.EnableCaretIndicator = ChkEnableCaretIndicator.IsChecked == true;
            if (ChkEnableKeySound != null) _settings.EnableKeySound = ChkEnableKeySound.IsChecked == true;
            if (ChkGameMode != null) _settings.GameModeEnabled = ChkGameMode.IsChecked == true;
            if (ChkQuickTextTransform != null) _settings.QuickTextTransformEnabled = ChkQuickTextTransform.IsChecked == true;
            if (ChkP2PAutoSync != null) _settings.P2PAutoSyncEnabled = ChkP2PAutoSync.IsChecked == true;
            if (ChkGoogleAutoSync != null) _settings.GoogleAutoSync = ChkGoogleAutoSync.IsChecked == true;
            if (ChkTypingStats != null) _settings.TypingStatsEnabled = ChkTypingStats.IsChecked == true;
            if (TxtSyncFolderPath != null) _settings.SyncFolderPath = TxtSyncFolderPath.Text.Trim();

            // Tab Gõ tắt
            if (ChkUseMacro != null) _settings.UseMacro = ChkUseMacro.IsChecked == true;
            if (ChkUseMacroInEnglish != null) _settings.UseMacroInEnglish = ChkUseMacroInEnglish.IsChecked == true;
            if (ChkAutoCapsMacro != null) _settings.AutoCapsMacro = ChkAutoCapsMacro.IsChecked == true;
            if (ChkDynamicMacro != null) _settings.DynamicMacroEnabled = ChkDynamicMacro.IsChecked == true;
            if (ChkMacroQuickListWinSpace != null) _settings.MacroQuickListWinSpace = ChkMacroQuickListWinSpace.IsChecked == true;

            // Trigger Mask
            int mask = 0;
            if (ChkTriggerSpace?.IsChecked == true) mask |= 0x01;
            if (ChkTriggerEnter?.IsChecked == true) mask |= 0x02;
            if (ChkTriggerDoubleLShift?.IsChecked == true) mask |= 0x04;
            if (ChkTriggerDoubleRShift?.IsChecked == true) mask |= 0x08;
            _settings.MacroTriggerMask = mask;

            // Tab Phím tắt (Modifiers: Ctrl, Shift, Alt, Win)
            int mod = 0;
            if (ChkShortcutCtrl?.IsChecked == true) mod |= 0x01;
            if (ChkShortcutShift?.IsChecked == true) mod |= 0x02;
            if (ChkShortcutAlt?.IsChecked == true) mod |= 0x04;
            if (ChkShortcutWin?.IsChecked == true) mod |= 0x08;
            _settings.ShortcutModifier = mod;

            // Tab Phím tắt (F1 - F12)
            int fMask = 0;
            if (ChkShortcutF1?.IsChecked == true) fMask |= (1 << 1);
            if (ChkShortcutF2?.IsChecked == true) fMask |= (1 << 2);
            if (ChkShortcutF3?.IsChecked == true) fMask |= (1 << 3);
            if (ChkShortcutF4?.IsChecked == true) fMask |= (1 << 4);
            if (ChkShortcutF5?.IsChecked == true) fMask |= (1 << 5);
            // F6 và F7 luôn được bật để người dùng dùng phím tắt chuyển đổi bất kỳ lúc nào
            fMask |= (1 << 6);
            fMask |= (1 << 7);
            if (ChkShortcutF8?.IsChecked == true) fMask |= (1 << 8);
            if (ChkShortcutF9?.IsChecked == true) fMask |= (1 << 9);
            if (ChkShortcutF11?.IsChecked == true) fMask |= (1 << 11);
            if (ChkShortcutF12?.IsChecked == true) fMask |= (1 << 12);
            _settings.ShortcutEnableMask = fMask;

            if (CmbShortcutF4Charset != null)
            {
                CmbShortcutF4Charset.IsEnabled = (ChkShortcutF4?.IsChecked == true);
                if (CmbShortcutF4Charset.SelectedItem is Charset f4cs)
                {
                    _settings.ShortcutF4Charset = f4cs;
                }
            }

            if (CmbShortcutF6InputMethod != null)
            {
                CmbShortcutF6InputMethod.IsEnabled = true;
                if (CmbShortcutF6InputMethod.SelectedItem is InputMethod f6im)
                {
                    _settings.ShortcutF6InputMethod = f6im;
                }
            }

            if (CmbShortcutF7InputMethod != null)
            {
                CmbShortcutF7InputMethod.IsEnabled = true;
                if (CmbShortcutF7InputMethod.SelectedItem is InputMethod f7im)
                {
                    _settings.ShortcutF7InputMethod = f7im;
                }
            }

            if (ChkGameModeCtrl != null) _settings.GameModeCtrl = ChkGameModeCtrl.IsChecked == true;
            if (ChkGameModeAlt != null) _settings.GameModeAlt = ChkGameModeAlt.IsChecked == true;
            if (ChkGameModeWin != null) _settings.GameModeWin = ChkGameModeWin.IsChecked == true;
            if (ChkGameModeShift != null) _settings.GameModeShift = ChkGameModeShift.IsChecked == true;
            if (TxtGameModeKeyChar != null) _settings.GameModeKeyChar = TxtGameModeKeyChar.Text.Trim();

            if (ChkQuickTextCtrl != null) _settings.QuickTextCtrl = ChkQuickTextCtrl.IsChecked == true;
            if (ChkQuickTextAlt != null) _settings.QuickTextAlt = ChkQuickTextAlt.IsChecked == true;
            if (ChkQuickTextWin != null) _settings.QuickTextWin = ChkQuickTextWin.IsChecked == true;
            if (ChkQuickTextShift != null) _settings.QuickTextShift = ChkQuickTextShift.IsChecked == true;
            if (TxtQuickTextKeyChar != null) _settings.QuickTextKeyChar = TxtQuickTextKeyChar.Text.Trim();
        }

        private void BtnQuickLangToggle_Click(object sender, RoutedEventArgs e)
        {
            _settings.IsVietnamese = !_settings.IsVietnamese;
            SettingsManager.SaveSettings(_settings);
            _trayManager.UpdateTrayIcon();
            _trayManager.BuildContextMenu();
            RefreshState();
            (Application.Current as App)?.ShowStatusOsd(_settings.IsVietnamese);
        }

        private void CmbCharset_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isUpdatingUi) return;
            if (CmbCharset.SelectedItem is Charset cs)
            {
                _settings.CurrentCharset = cs;
                SettingsManager.SaveSettings(_settings);
                _trayManager?.BuildContextMenu();
            }
        }

        private void CmbInputMethod_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isUpdatingUi) return;
            if (CmbInputMethod.SelectedItem is InputMethod im)
            {
                _settings.CurrentInputMethod = im;
                _isUpdatingUi = true;
                try
                {
                    if (CmbCompactInputMethod != null) CmbCompactInputMethod.SelectedItem = im;
                    if (im == _settings.ShortcutF6InputMethod && RadShortcutF6 != null)
                    {
                        RadShortcutF6.IsChecked = true;
                    }
                    else if (im == _settings.ShortcutF7InputMethod && RadShortcutF7 != null)
                    {
                        RadShortcutF7.IsChecked = true;
                    }
                }
                finally
                {
                    _isUpdatingUi = false;
                }
                SettingsManager.SaveSettings(_settings);
                _trayManager?.UpdateTrayIcon();
                _trayManager?.BuildContextMenu();
            }
        }

        private void BtnCustomInputMethod_Click(object sender, RoutedEventArgs e)
        {
            var customWnd = new CustomInputMethodWindow(_settings)
            {
                Owner = this
            };

            if (customWnd.ShowDialog() == true)
            {
                if (_settings.CurrentInputMethod != InputMethod.Custom)
                {
                    _settings.CurrentInputMethod = InputMethod.Custom;
                    CmbInputMethod.SelectedItem = InputMethod.Custom;
                }
                SettingsManager.SaveSettings(_settings);
                _trayManager?.BuildContextMenu();
            }
        }

        private void BtnOpenSpellingDict_Click(object sender, RoutedEventArgs e)
        {
            SpellingCorrectionManager.Instance.OpenDictionaryFile();
        }

        private void TxtSwitchKeyChar_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (_isUpdatingUi) return;
            if (TxtSwitchKeyChar != null)
            {
                _settings.SwitchKeyChar = TxtSwitchKeyChar.Text.Trim();
                _settings.UpdateSwitchModeFromCustomKeys();
                SettingsManager.SaveSettings(_settings);
            }
        }

        private void CmbShortcutF4Charset_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isUpdatingUi) return;
            if (CmbShortcutF4Charset.SelectedItem is Charset cs)
            {
                _settings.ShortcutF4Charset = cs;
                SettingsManager.SaveSettings(_settings);
            }
        }

        private void RadShortcutF6_Checked(object sender, RoutedEventArgs e)
        {
            if (_isUpdatingUi) return;
            _settings.ShortcutEnableMask |= (1 << 6) | (1 << 7);
            _settings.CurrentInputMethod = _settings.ShortcutF6InputMethod;
            SettingsManager.SaveSettings(_settings);

            _isUpdatingUi = true;
            try
            {
                if (CmbInputMethod != null) CmbInputMethod.SelectedItem = _settings.CurrentInputMethod;
                if (CmbCompactInputMethod != null) CmbCompactInputMethod.SelectedItem = _settings.CurrentInputMethod;
            }
            finally
            {
                _isUpdatingUi = false;
            }

            if (_settings.SwitchBeep)
            {
                KeyboardHook.PlayInputMethodBeep(_settings.CurrentInputMethod);
            }
            _trayManager?.UpdateTrayIcon();
            _trayManager?.BuildContextMenu();
            (Application.Current as App)?.ShowStatusOsd(_settings.IsVietnamese);
        }

        private void RadShortcutF7_Checked(object sender, RoutedEventArgs e)
        {
            if (_isUpdatingUi) return;
            _settings.ShortcutEnableMask |= (1 << 6) | (1 << 7);
            _settings.CurrentInputMethod = _settings.ShortcutF7InputMethod;
            SettingsManager.SaveSettings(_settings);

            _isUpdatingUi = true;
            try
            {
                if (CmbInputMethod != null) CmbInputMethod.SelectedItem = _settings.CurrentInputMethod;
                if (CmbCompactInputMethod != null) CmbCompactInputMethod.SelectedItem = _settings.CurrentInputMethod;
            }
            finally
            {
                _isUpdatingUi = false;
            }

            if (_settings.SwitchBeep)
            {
                KeyboardHook.PlayInputMethodBeep(_settings.CurrentInputMethod);
            }
            _trayManager?.UpdateTrayIcon();
            _trayManager?.BuildContextMenu();
            (Application.Current as App)?.ShowStatusOsd(_settings.IsVietnamese);
        }

        private void CmbShortcutF6InputMethod_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isUpdatingUi) return;
            if (CmbShortcutF6InputMethod.SelectedItem is InputMethod im)
            {
                _settings.ShortcutF6InputMethod = im;
                if (RadShortcutF6?.IsChecked == true)
                {
                    _settings.CurrentInputMethod = im;
                    _isUpdatingUi = true;
                    try
                    {
                        if (CmbInputMethod != null) CmbInputMethod.SelectedItem = im;
                        if (CmbCompactInputMethod != null) CmbCompactInputMethod.SelectedItem = im;
                    }
                    finally
                    {
                        _isUpdatingUi = false;
                    }
                    _trayManager?.UpdateTrayIcon();
                    _trayManager?.BuildContextMenu();
                }
                SettingsManager.SaveSettings(_settings);
            }
        }

        private void CmbShortcutF7InputMethod_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isUpdatingUi) return;
            if (CmbShortcutF7InputMethod.SelectedItem is InputMethod im)
            {
                _settings.ShortcutF7InputMethod = im;
                if (RadShortcutF7?.IsChecked == true)
                {
                    _settings.CurrentInputMethod = im;
                    _isUpdatingUi = true;
                    try
                    {
                        if (CmbInputMethod != null) CmbInputMethod.SelectedItem = im;
                        if (CmbCompactInputMethod != null) CmbCompactInputMethod.SelectedItem = im;
                    }
                    finally
                    {
                        _isUpdatingUi = false;
                    }
                    _trayManager?.UpdateTrayIcon();
                    _trayManager?.BuildContextMenu();
                }
                SettingsManager.SaveSettings(_settings);
            }
        }

        private void TxtGameModeKeyChar_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (_isUpdatingUi) return;
            if (TxtGameModeKeyChar != null)
            {
                _settings.GameModeKeyChar = TxtGameModeKeyChar.Text.Trim();
                SettingsManager.SaveSettings(_settings);
            }
        }

        private void TxtQuickTextKeyChar_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (_isUpdatingUi) return;
            if (TxtQuickTextKeyChar != null)
            {
                _settings.QuickTextKeyChar = TxtQuickTextKeyChar.Text.Trim();
                SettingsManager.SaveSettings(_settings);
            }
        }

        public void SelectTab(int index)
        {
            if (MainTabControl != null && index >= 0 && index < MainTabControl.Items.Count)
            {
                MainTabControl.SelectedIndex = index;
            }
        }

        public void SelectMacroTab()
        {
            SelectTab(2); // Tab 2: GÕ TẮT
        }

        public void SelectConvertTab()
        {
            SelectTab(3); // Tab 3: CHUYỂN MÃ
        }

        public void SelectOptionsTab()
        {
            SelectTab(1); // Tab 1: TÙY CHỌN
        }

        public void SelectAboutTab()
        {
            SelectTab(7); // Tab 7: THÔNG TIN
        }

        private void SettingCheckChanged(object sender, RoutedEventArgs e)
        {
            if (_isUpdatingUi) return;

            // Loại trừ tương hỗ giữa OSD chuột và Caret HUD để không bao giờ bị hiện đúp 2 huy hiệu [VI]
            if (sender == ChkEnableStatusOsd && ChkEnableStatusOsd.IsChecked == true && ChkEnableCaretIndicator != null)
            {
                ChkEnableCaretIndicator.IsChecked = false;
            }
            else if (sender == ChkEnableCaretIndicator && ChkEnableCaretIndicator.IsChecked == true && ChkEnableStatusOsd != null)
            {
                ChkEnableStatusOsd.IsChecked = false;
            }

            SyncUiToSettings();
            SettingsManager.SaveSettings(_settings);
            _trayManager?.BuildContextMenu();

            if (_settings.GoogleAutoSync && GoogleAuthService.Instance.IsLoggedIn)
            {
                TriggerDebouncedGoogleUpload();
            }
        }

        private void TriggerDebouncedGoogleUpload()
        {
            if (_autoSyncDebounceTimer == null)
            {
                _autoSyncDebounceTimer = new System.Windows.Threading.DispatcherTimer
                {
                    Interval = TimeSpan.FromSeconds(3)
                };
                _autoSyncDebounceTimer.Tick += async (s, e) =>
                {
                    _autoSyncDebounceTimer.Stop();
                    if (_settings.GoogleAutoSync && GoogleAuthService.Instance.IsLoggedIn)
                    {
                        try
                        {
                            var res = await GoogleDriveSyncService.Instance.UploadAsync();
                            if (res.Success)
                            {
                                _settings.GoogleLastSyncTime = DateTime.Now.ToString("dd/MM/yyyy HH:mm:ss");
                                SettingsManager.SaveSettings(_settings);
                                UpdateGoogleAccountUi();
                            }
                        }
                        catch { }
                    }
                };
            }
            _autoSyncDebounceTimer.Stop();
            _autoSyncDebounceTimer.Start();
        }

        private bool _isUpdatingMacroFields = false;

        private void DgMacro_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isUpdatingMacroFields) return;

            if (DgMacro.SelectedItem is MacroEntry selected)
            {
                _isUpdatingMacroFields = true;
                TxtMacroShortcut.Text = selected.Shortcut;
                TxtMacroReplacement.Text = selected.Replacement;
                _isUpdatingMacroFields = false;
            }
        }

        private void TxtMacroShortcut_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (_isUpdatingMacroFields) return;

            string query = TxtMacroShortcut.Text?.Trim();
            if (string.IsNullOrEmpty(query))
            {
                _isUpdatingMacroFields = true;
                TxtMacroReplacement.Text = string.Empty;
                DgMacro.SelectedItem = null;
                _isUpdatingMacroFields = false;
                return;
            }

            if (_macroManager?.MacroList == null || _macroManager.MacroList.Count == 0)
                return;

            // Cơ chế OpenKey C++ (MacroDialog.cpp dòng 164-184):
            // 1. Exact match trước: item.Shortcut.Equals(query, OrdinalIgnoreCase)
            MacroEntry matched = null;
            foreach (var item in _macroManager.MacroList)
            {
                if (string.Equals(item.Shortcut, query, StringComparison.OrdinalIgnoreCase))
                {
                    matched = item;
                    break;
                }
            }

            // 2. Prefix match nếu chưa tìm thấy exact match
            if (matched == null)
            {
                foreach (var item in _macroManager.MacroList)
                {
                    if (item.Shortcut != null && item.Shortcut.StartsWith(query, StringComparison.OrdinalIgnoreCase))
                    {
                        matched = item;
                        break;
                    }
                }
            }

            if (matched != null)
            {
                _isUpdatingMacroFields = true;
                DgMacro.SelectedItem = matched;
                DgMacro.ScrollIntoView(matched);
                TxtMacroReplacement.Text = matched.Replacement;
                _isUpdatingMacroFields = false;
            }
        }

        private void BtnAddMacro_Click(object sender, RoutedEventArgs e)
        {
            string shortcut = TxtMacroShortcut.Text?.Trim();
            string replacement = TxtMacroReplacement.Text?.Trim();

            if (string.IsNullOrEmpty(shortcut) || string.IsNullOrEmpty(replacement))
            {
                MessageBox.Show("Vui lòng nhập cả từ viết tắt và cụm từ thay thế!", "GhostKeyVN",
                                MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            foreach (var item in _macroManager.MacroList)
            {
                if (string.Equals(item.Shortcut, shortcut, StringComparison.OrdinalIgnoreCase))
                {
                    item.Replacement = replacement;
                    _macroManager.Save();
                    TxtMacroShortcut.Clear();
                    TxtMacroReplacement.Clear();
                    return;
                }
            }

            _macroManager.MacroList.Add(new MacroEntry(shortcut, replacement));
            _macroManager.Save();
            TxtMacroShortcut.Clear();
            TxtMacroReplacement.Clear();
        }

        private void BtnDeleteMacro_Click(object sender, RoutedEventArgs e)
        {
            if (DgMacro.SelectedItem is MacroEntry selected)
            {
                _macroManager.MacroList.Remove(selected);
                _macroManager.Save();
            }
            else
            {
                string shortcut = TxtMacroShortcut.Text?.Trim();
                if (!string.IsNullOrEmpty(shortcut))
                {
                    for (int i = 0; i < _macroManager.MacroList.Count; i++)
                    {
                        if (string.Equals(_macroManager.MacroList[i].Shortcut, shortcut, StringComparison.OrdinalIgnoreCase))
                        {
                            _macroManager.MacroList.RemoveAt(i);
                            _macroManager.Save();
                            TxtMacroShortcut.Clear();
                            TxtMacroReplacement.Clear();
                            return;
                        }
                    }
                }
                MessageBox.Show("Vui lòng chọn từ gõ tắt cần xóa!", "GhostKeyVN",
                                MessageBoxButton.OK, MessageBoxImage.Information);
            }
        }

        private void BtnDeleteAllMacro_Click(object sender, RoutedEventArgs e)
        {
            var result = MessageBox.Show("Bạn có chắc chắn muốn xóa TOÀN BỘ danh sách gõ tắt không?",
                                         "Xác nhận xóa tất cả", MessageBoxButton.YesNo, MessageBoxImage.Warning);
            if (result == MessageBoxResult.Yes)
            {
                _macroManager.MacroList.Clear();
                _macroManager.Save();
                TxtMacroShortcut.Clear();
                TxtMacroReplacement.Clear();
                MessageBox.Show("Đã xóa toàn bộ danh sách gõ tắt!", "GhostKeyVN",
                                MessageBoxButton.OK, MessageBoxImage.Information);
            }
        }

        private void BtnImportMacro_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new Microsoft.Win32.OpenFileDialog
            {
                Filter = "Text Files (*.txt)|*.txt|Markdown Files (*.md)|*.md|All Files (*.*)|*.*",
                Title = "Nhập danh sách gõ tắt từ file (OpenKey / Unikey)"
            };

            if (dlg.ShowDialog() == true)
            {
                var result = MessageBox.Show("Bạn có muốn giữ lại dữ liệu gõ tắt hiện tại không?\n\n- Chọn Yes để GỘP thêm dữ liệu từ file.\n- Chọn No để GHI ĐÈ toàn bộ danh sách.",
                                             "Dữ liệu gõ tắt", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
                if (result == MessageBoxResult.Cancel) return;
                bool append = (result == MessageBoxResult.Yes);

                int count = _macroManager.ImportFromFile(dlg.FileName, append);
                if (count > 0)
                {
                    _macroManager.Save();
                    MessageBox.Show($"Đã nạp thành công {count} mục gõ tắt từ file!", "GhostKeyVN",
                                    MessageBoxButton.OK, MessageBoxImage.Information);
                }
                else
                {
                    MessageBox.Show("Không tìm thấy mục gõ tắt hợp lệ nào trong file!", "GhostKeyVN",
                                    MessageBoxButton.OK, MessageBoxImage.Warning);
                }
            }
        }

        private void BtnExportMacro_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new Microsoft.Win32.SaveFileDialog
            {
                Filter = "Text Files (*.txt)|*.txt|All Files (*.*)|*.*",
                FileName = "openkeymacro.txt",
                Title = "Xuất danh sách gõ tắt ra file"
            };

            if (dlg.ShowDialog() == true)
            {
                _macroManager.ExportToFile(dlg.FileName);
                MessageBox.Show("Đã xuất danh sách gõ tắt thành công!", "GhostKeyVN",
                                MessageBoxButton.OK, MessageBoxImage.Information);
            }
        }

        private void BtnConvertEvKey_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new Microsoft.Win32.OpenFileDialog
            {
                Filter = "EVKey Macro (*.txt)|*.txt|All Files (*.*)|*.*",
                Title = "Chuyển đổi file gõ tắt từ EVKey"
            };

            if (dlg.ShowDialog() == true)
            {
                var result = MessageBox.Show("Bạn có muốn giữ lại dữ liệu gõ tắt hiện tại không?\n\n- Chọn Yes để GỘP thêm.\n- Chọn No để GHI ĐÈ toàn bộ.",
                                             "Chuyển đổi EVKey Macro", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
                if (result == MessageBoxResult.Cancel) return;
                bool append = (result == MessageBoxResult.Yes);

                int count = _macroManager.ConvertEvKeyFromFile(dlg.FileName, append);
                if (count > 0)
                {
                    _macroManager.Save();
                    MessageBox.Show($"Đã chuyển đổi thành công {count} mục gõ tắt từ EVKey!", "GhostKeyVN",
                                    MessageBoxButton.OK, MessageBoxImage.Information);
                }
                else
                {
                    MessageBox.Show("Không tìm thấy macro EVKey hợp lệ trong file!", "GhostKeyVN",
                                    MessageBoxButton.OK, MessageBoxImage.Warning);
                }
            }
        }

        private void BtnSaveMacro_Click(object sender, RoutedEventArgs e)
        {
            _macroManager.Save();
            MessageBox.Show("Đã lưu danh sách gõ tắt thành công!", "GhostKeyVN",
                            MessageBoxButton.OK, MessageBoxImage.Information);
        }

        private void BtnConvertText_Click(object sender, RoutedEventArgs e)
        {
            var src = (Charset)CmbConvertSource.SelectedItem;
            var dst = (Charset)CmbConvertTarget.SelectedItem;
            TxtConvertOutput.Text = CharsetConverter.Convert(TxtConvertInput.Text, src, dst);
        }

        private void BtnConvertClipboard_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                if (Clipboard.ContainsText())
                {
                    string text = Clipboard.GetText();
                    var src = (Charset)CmbConvertSource.SelectedItem;
                    var dst = (Charset)CmbConvertTarget.SelectedItem;
                    string converted = CharsetConverter.Convert(text, src, dst);
                    Clipboard.SetText(converted);
                    TxtConvertInput.Text = text;
                    TxtConvertOutput.Text = converted;
                    MessageBox.Show("Đã chuyển mã và sao chép vào Clipboard thành công!", "GhostKeyVN",
                                    MessageBoxButton.OK, MessageBoxImage.Information);
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show("Lỗi chuyển mã Clipboard: " + ex.Message, "GhostKeyVN",
                                MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void BtnRemoveDiacritics_Click(object sender, RoutedEventArgs e)
        {
            TxtConvertOutput.Text = CharsetConverter.RemoveDiacritics(TxtConvertInput.Text);
        }

        private void BtnSaveSettings_Click(object sender, RoutedEventArgs e)
        {
            SyncUiToSettings();
            SettingsManager.SaveSettings(_settings);
            SettingsManager.ApplyStartupConfig(_settings.StartWithWindows, _settings.StartAsAdmin);
            _trayManager?.BuildContextMenu();
            MessageBox.Show("Đã lưu cấu hình GhostKeyVN thành công!", "GhostKeyVN",
                            MessageBoxButton.OK, MessageBoxImage.Information);
        }

        private void BtnCloseToTray_Click(object sender, RoutedEventArgs e)
        {
            Hide();
        }

        private void BtnExitApp_Click(object sender, RoutedEventArgs e)
        {
            _isRealExit = true;
            (Application.Current as App)?.ExitApplication();
        }

        private void BtnAutoUpdate_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                string url = "https://github.com/ghostminhtoan/ModernKey-GMTPC/releases/download/Release/ModernKey.exe";
                string tempExe = "ModernKey_update.exe";
                string batScript = "update_modernkey.bat";
                
                BtnAutoUpdate.Content = "ĐANG TẢI...";
                BtnAutoUpdate.IsEnabled = false;

                System.Threading.Tasks.Task.Run(() =>
                {
                    try
                    {
                        // Enable TLS 1.2
                        System.Net.ServicePointManager.SecurityProtocol = System.Net.SecurityProtocolType.Tls12;
                        
                        using (var client = new System.Net.WebClient())
                        {
                            client.Headers.Add("User-Agent", "ModernKeyUpdater");
                            string apiUrl = "https://api.github.com/repos/ghostminhtoan/ModernKey-GMTPC/releases/tags/Release";
                            string json = client.DownloadString(apiUrl);
                            
                            // Find the asset's updated_at (approximate logic to find the first asset's updated_at)
                            var match = System.Text.RegularExpressions.Regex.Match(json, @"""name"":\s*""ModernKey.exe"".*?""updated_at"":\s*""(.*?)""", System.Text.RegularExpressions.RegexOptions.Singleline);
                            if (match.Success)
                            {
                                DateTime onlineTime = DateTime.Parse(match.Groups[1].Value).ToLocalTime();
                                DateTime localTime = System.IO.File.GetLastWriteTime(System.Reflection.Assembly.GetExecutingAssembly().Location);
                                
                                if (onlineTime <= localTime)
                                {
                                    Dispatcher.Invoke(() =>
                                    {
                                        MessageBox.Show($"Phiên bản hiện tại của bạn ({localTime:yyyy-MM-dd HH:mm}) đã là mới nhất hoặc mới hơn bản online ({onlineTime:yyyy-MM-dd HH:mm})!\nKhông cần cập nhật.", "Thông báo", MessageBoxButton.OK, MessageBoxImage.Information);
                                        BtnAutoUpdate.IsEnabled = true;
                                        BtnAutoUpdate.Content = "AUTO UPDATE";
                                    });
                                    return;
                                }
                            }

                            client.DownloadFile(url, tempExe);
                        }

                        string batContent = $@"@echo off
timeout /t 2 /nobreak > NUL
move /Y ""{tempExe}"" ""{System.AppDomain.CurrentDomain.FriendlyName}""
start """" ""{System.AppDomain.CurrentDomain.FriendlyName}""
del ""%~f0""
";
                        System.IO.File.WriteAllText(batScript, batContent);
                        Process.Start(new ProcessStartInfo()
                        {
                            FileName = batScript,
                            UseShellExecute = true,
                            CreateNoWindow = true,
                            WindowStyle = ProcessWindowStyle.Hidden
                        });

                        Dispatcher.Invoke(() =>
                        {
                            _isRealExit = true;
                            (Application.Current as App)?.ExitApplication();
                        });
                    }
                    catch (Exception ex)
                    {
                        Dispatcher.Invoke(() =>
                        {
                            MessageBox.Show("Lỗi khi tải bản cập nhật: " + ex.Message, "Lỗi Update", MessageBoxButton.OK, MessageBoxImage.Error);
                            BtnAutoUpdate.IsEnabled = true;
                            BtnAutoUpdate.Content = "AUTO UPDATE";
                        });
                    }
                });
            }
            catch (Exception ex)
            {
                MessageBox.Show("Lỗi: " + ex.Message);
                BtnAutoUpdate.IsEnabled = true;
                BtnAutoUpdate.Content = "AUTO UPDATE";
            }
        }

        public void ApplyCompactModeUi(bool isCompact)
        {
            if (isCompact)
            {
                if (MainTabControl != null) MainTabControl.Visibility = Visibility.Collapsed;
                if (MainFooter != null) MainFooter.Visibility = Visibility.Collapsed;
                if (CompactPanel != null) CompactPanel.Visibility = Visibility.Visible;
                if (BtnToggleCompact != null) BtnToggleCompact.Content = "[MỞ RỘNG]";
                Height = 190;
                Width = 580;
                ResizeMode = ResizeMode.NoResize;
            }
            else
            {
                if (CompactPanel != null) CompactPanel.Visibility = Visibility.Collapsed;
                if (MainTabControl != null) MainTabControl.Visibility = Visibility.Visible;
                if (MainFooter != null) MainFooter.Visibility = Visibility.Visible;
                if (BtnToggleCompact != null) BtnToggleCompact.Content = "[COMPACT]";
                Height = 720;
                Width = 900;
                ResizeMode = ResizeMode.CanResize;
            }
        }

        private void BtnToggleCompact_Click(object sender, RoutedEventArgs e)
        {
            _settings.IsCompactMode = !_settings.IsCompactMode;
            ApplyCompactModeUi(_settings.IsCompactMode);
            SettingsManager.SaveSettings(_settings);
        }

        private void BtnApplyProfile_Click(object sender, RoutedEventArgs e)
        {
            if (CmbProfile?.SelectedItem is ComboBoxItem item && item.Tag is string profName)
            {
                _settings.ApplyProfile(profName);
                SettingsManager.SaveSettings(_settings);
                RefreshState();
                MessageBox.Show($"Đã áp dụng thành công profile: [{profName}]!", "GhostKeyVN Profile",
                                MessageBoxButton.OK, MessageBoxImage.Information);
            }
        }

        private void BtnExportProfileJson_Click(object sender, RoutedEventArgs e)
        {
            var sfd = new Microsoft.Win32.SaveFileDialog
            {
                Filter = "JSON Profile (*.json)|*.json|All Files (*.*)|*.*",
                FileName = $"ModernKey_Profile_{_settings.ActiveProfile}.json",
                Title = "Xuất cấu hình ModernKey ra file JSON"
            };

            if (sfd.ShowDialog() == true)
            {
                if (SettingsManager.ExportProfileJson(_settings, sfd.FileName))
                {
                    MessageBox.Show("Xuất file JSON cấu hình thành công!", "Thông báo",
                                    MessageBoxButton.OK, MessageBoxImage.Information);
                }
                else
                {
                    MessageBox.Show("Có lỗi xảy ra khi xuất file JSON!", "Lỗi",
                                    MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
        }

        private void BtnImportProfileJson_Click(object sender, RoutedEventArgs e)
        {
            var ofd = new Microsoft.Win32.OpenFileDialog
            {
                Filter = "JSON Profile (*.json)|*.json|All Files (*.*)|*.*",
                Title = "Nhập cấu hình ModernKey từ file JSON"
            };

            if (ofd.ShowDialog() == true)
            {
                if (SettingsManager.ImportProfileJson(ofd.FileName, _settings))
                {
                    SettingsManager.SaveSettings(_settings);
                    RefreshState();
                    MessageBox.Show("Nhập cấu hình JSON thành công!", "Thông báo",
                                    MessageBoxButton.OK, MessageBoxImage.Information);
                }
                else
                {
                    MessageBox.Show("Không thể đọc cấu hình từ file JSON đã chọn!", "Lỗi",
                                    MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
        }

        private void TxtClipboardMaxItems_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                ApplyClipboardMaxItems();
                Keyboard.ClearFocus();
                e.Handled = true;
            }
        }

        private void ApplyClipboardMaxItems()
        {
            if (_isUpdatingUi) return;
            if (int.TryParse(TxtClipboardMaxItems.Text.Trim(), out int val) && val >= 5 && val <= 99999)
            {
                _settings.ClipboardMaxItems = val;
                TxtClipboardMaxItems.Text = val.ToString();
                if (Application.Current is App app && app.ClipboardHistory != null)
                {
                    app.ClipboardHistory.ApplyMaxLimit();
                }
            }
            else
            {
                int fallback = (_settings.ClipboardMaxItems >= 5 && _settings.ClipboardMaxItems <= 99999) ? _settings.ClipboardMaxItems : 500;
                _settings.ClipboardMaxItems = fallback;
                TxtClipboardMaxItems.Text = fallback.ToString();
            }
        }

        private void TxtClipboardMaxItems_LostFocus(object sender, RoutedEventArgs e)
        {
            if (_isUpdatingUi) return;
            // Nếu người dùng chưa bấm Enter để áp dụng thì khôi phục lại giá trị đang lưu trong cài đặt
            TxtClipboardMaxItems.Text = _settings.ClipboardMaxItems.ToString();
        }

        private void BtnOpenComfortShortcuts_Click(object sender, RoutedEventArgs e)
        {
            if (Application.Current is App app)
            {
                app.ShowComfortShortcutsWindow();
            }
            else
            {
                var wnd = new ComfortShortcutsWindow();
                wnd.Show();
                wnd.Activate();
            }
        }

        private void BtnOpenClipboardHud_Click(object sender, RoutedEventArgs e)
        {
            if (Application.Current is App app)
            {
                app.ShowClipboardWindow();
            }
        }

        private void BtnClearClipboardHistory_Click(object sender, RoutedEventArgs e)
        {
            if (Application.Current is App app && app.ClipboardHistory != null)
            {
                var res = MessageBox.Show("Bạn có chắc chắn muốn xóa lịch sử clipboard (giữ lại các mục ghim yêu thích)?",
                                          "Xác nhận", MessageBoxButton.YesNo, MessageBoxImage.Question);
                if (res == MessageBoxResult.Yes)
                {
                    app.ClipboardHistory.ClearAll(keepFavorites: true);
                    MessageBox.Show("Đã làm sạch lịch sử clipboard!", "GhostKeyVN", MessageBoxButton.OK, MessageBoxImage.Information);
                }
            }
        }

        private void BtnClearAllClipboardHistory_Click(object sender, RoutedEventArgs e)
        {
            if (Application.Current is App app && app.ClipboardHistory != null)
            {
                var res = MessageBox.Show("Bạn có chắc chắn muốn xóa TOÀN BỘ lịch sử clipboard (kể cả mục yêu thích)?",
                                          "Cảnh báo xóa sạch", MessageBoxButton.YesNo, MessageBoxImage.Warning);
                if (res == MessageBoxResult.Yes)
                {
                    app.ClipboardHistory.ClearAll(keepFavorites: false);
                    MessageBox.Show("Đã xóa toàn bộ dữ liệu clipboard!", "GhostKeyVN", MessageBoxButton.OK, MessageBoxImage.Information);
                }
            }
        }

        private void TxtSyncFolderPath_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (_isUpdatingUi) return;
            if (TxtSyncFolderPath != null)
            {
                _settings.SyncFolderPath = TxtSyncFolderPath.Text.Trim();
                SettingsManager.SaveSettings(_settings);
                SettingsManager.SetupSyncWatcher(_settings.SyncFolderPath);
            }
        }

        private void BtnBrowseSyncFolder_Click(object sender, RoutedEventArgs e)
        {
            string currentDir = !string.IsNullOrEmpty(TxtSyncFolderPath?.Text) && System.IO.Directory.Exists(TxtSyncFolderPath.Text)
                ? TxtSyncFolderPath.Text
                : SettingsManager.GetDefaultProfileDirectory();

            IntPtr ownerHandle = new System.Windows.Interop.WindowInteropHelper(this).Handle;
            string selected = VistaFolderBrowserDialog.ShowDialog(ownerHandle, "Chọn thư mục đồng bộ GhostKeyVN (LAN, OneDrive, Dropbox, v.v.):", currentDir);

            if (!string.IsNullOrEmpty(selected))
            {
                TxtSyncFolderPath.Text = selected;
                _settings.SyncFolderPath = selected;
                SettingsManager.SaveSettings(_settings);
                SettingsManager.SetupSyncWatcher(_settings.SyncFolderPath);
                SettingsManager.ExportToSyncFolder(_settings.SyncFolderPath, _settings);
                MessageBox.Show($"Đã thiết lập thư mục đồng bộ thành công:\n{selected}", "GhostKeyVN Sync", MessageBoxButton.OK, MessageBoxImage.Information);
            }
        }

        private void BtnSetDefaultSyncPath_Click(object sender, RoutedEventArgs e)
        {
            string defaultDir = SettingsManager.GetDefaultProfileDirectory();
            TxtSyncFolderPath.Text = defaultDir;
            _settings.SyncFolderPath = defaultDir;
            SettingsManager.SaveSettings(_settings);
            SettingsManager.SetupSyncWatcher(defaultDir);
            SettingsManager.ExportToSyncFolder(defaultDir, _settings);
            MessageBox.Show($"Đã đặt lại thư mục đồng bộ về đường dẫn profile mặc định:\n{defaultDir}", "GhostKeyVN Sync", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        private void BtnSyncNow_Click(object sender, RoutedEventArgs e)
        {
            string path = TxtSyncFolderPath?.Text?.Trim();
            if (string.IsNullOrEmpty(path) || !System.IO.Directory.Exists(path))
            {
                MessageBox.Show("Vui lòng chọn một thư mục hợp lệ trước khi đồng bộ!", "Lỗi đồng bộ", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            SettingsManager.ExportToSyncFolder(path, _settings);
            MessageBox.Show("Đã đồng bộ cấu hình và file gõ tắt sang thư mục thành công!", "GhostKeyVN Sync", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        #region Google Drive Cloud Sync Handlers
        private void UpdateGoogleAccountUi()
        {
            bool loggedIn = GoogleAuthService.Instance.IsLoggedIn;
            if (loggedIn)
            {
                var user = GoogleAuthService.Instance.CurrentUser;
                string email = user?.Email ?? _settings.GoogleAccountEmail;
                string name = user?.Name ?? _settings.GoogleAccountName;
                string lastSync = !string.IsNullOrEmpty(_settings.GoogleLastSyncTime) ? _settings.GoogleLastSyncTime : "Chưa đồng bộ";

                if (TxtGoogleAccountStatus != null)
                    TxtGoogleAccountStatus.Text = $"ĐÃ KẾT NỐI: {email}";
                if (TxtGoogleSyncInfo != null)
                    TxtGoogleSyncInfo.Text = $"Tài khoản: {name} | Đồng bộ gần nhất: {lastSync}";
                if (TxtGoogleAvatarLetter != null)
                    TxtGoogleAvatarLetter.Text = !string.IsNullOrEmpty(email) ? email[0].ToString().ToUpperInvariant() : "G";

                // Top Header Bar
                if (TxtTopGoogleStatus != null)
                    TxtTopGoogleStatus.Text = !string.IsNullOrEmpty(email) ? (email.Length > 20 ? email.Substring(0, 18) + ".." : email) : "[GOOGLE SYNC]";
                if (TxtTopGoogleLetter != null)
                    TxtTopGoogleLetter.Text = !string.IsNullOrEmpty(email) ? email[0].ToString().ToUpperInvariant() : "G";
                if (BtnTopGoogleSync != null)
                    BtnTopGoogleSync.ToolTip = $"Đã kết nối: {email}\nNhấn để đồng bộ ngay hoặc mở quản lý Cloud Sync.";

                // Tab 1 Quick Banner
                if (TxtBannerGoogleStatus != null)
                    TxtBannerGoogleStatus.Text = $"ĐÃ KẾT NỐI GOOGLE DRIVE: {email}";
                if (TxtBannerGoogleDesc != null)
                    TxtBannerGoogleDesc.Text = $"Tài khoản: {name} | Đồng bộ gần nhất: {lastSync}";
                if (TxtBannerGoogleLetter != null)
                    TxtBannerGoogleLetter.Text = !string.IsNullOrEmpty(email) ? email[0].ToString().ToUpperInvariant() : "G";
                if (BtnBannerGoogleLogin != null) BtnBannerGoogleLogin.Visibility = Visibility.Collapsed;
                if (BtnBannerGoogleSyncNow != null) BtnBannerGoogleSyncNow.Visibility = Visibility.Visible;

                if (BtnGoogleLogin != null) BtnGoogleLogin.Visibility = Visibility.Collapsed;
                if (BtnGoogleLogout != null) BtnGoogleLogout.Visibility = Visibility.Visible;
                if (PanelGoogleSyncActions != null) PanelGoogleSyncActions.Visibility = Visibility.Visible;
            }
            else
            {
                if (TxtGoogleAccountStatus != null)
                    TxtGoogleAccountStatus.Text = "Chưa đăng nhập tài khoản Google";
                if (TxtGoogleSyncInfo != null)
                    TxtGoogleSyncInfo.Text = "Đăng nhập tự động mở trình duyệt để sync cài đặt, phím tắt và gõ tắt";
                if (TxtGoogleAvatarLetter != null)
                    TxtGoogleAvatarLetter.Text = "G";

                // Top Header Bar
                if (TxtTopGoogleStatus != null)
                    TxtTopGoogleStatus.Text = "[ĐĂNG NHẬP GOOGLE]";
                if (TxtTopGoogleLetter != null)
                    TxtTopGoogleLetter.Text = "G";
                if (BtnTopGoogleSync != null)
                    BtnTopGoogleSync.ToolTip = "Đăng nhập Google để đồng bộ Cài đặt, Phím tắt và Gõ tắt qua Google Drive";

                // Tab 1 Quick Banner
                if (TxtBannerGoogleStatus != null)
                    TxtBannerGoogleStatus.Text = "ĐỒNG BỘ ĐÁM MÂY GOOGLE DRIVE";
                if (TxtBannerGoogleDesc != null)
                    TxtBannerGoogleDesc.Text = "Đăng nhập tài khoản Google để tự động sao lưu & đồng bộ Cài đặt, Phím tắt, Gõ tắt";
                if (TxtBannerGoogleLetter != null)
                    TxtBannerGoogleLetter.Text = "G";
                if (BtnBannerGoogleLogin != null)
                {
                    BtnBannerGoogleLogin.Visibility = Visibility.Visible;
                    BtnBannerGoogleLogin.IsEnabled = true;
                    BtnBannerGoogleLogin.Content = "ĐĂNG NHẬP GOOGLE";
                }
                if (BtnBannerGoogleSyncNow != null) BtnBannerGoogleSyncNow.Visibility = Visibility.Collapsed;

                if (BtnGoogleLogin != null)
                {
                    BtnGoogleLogin.Visibility = Visibility.Visible;
                    BtnGoogleLogin.IsEnabled = true;
                    BtnGoogleLogin.Content = "ĐĂNG NHẬP GOOGLE";
                }
                if (BtnGoogleLogout != null) BtnGoogleLogout.Visibility = Visibility.Collapsed;
                if (PanelGoogleSyncActions != null) PanelGoogleSyncActions.Visibility = Visibility.Collapsed;
            }
        }

        private async void BtnTopGoogleSync_Click(object sender, RoutedEventArgs e)
        {
            if (!GoogleAuthService.Instance.IsLoggedIn)
            {
                BtnGoogleLogin_Click(sender, e);
            }
            else
            {
                if (MainTabControl != null)
                {
                    MainTabControl.SelectedIndex = 1; // Tab Hệ Thống
                }
                await PerformGoogleSyncNowAsync();
            }
        }

        private void BtnGoToGoogleSettings_Click(object sender, RoutedEventArgs e)
        {
            if (MainTabControl != null)
            {
                MainTabControl.SelectedIndex = 1; // Tab Hệ Thống
            }
        }

        private async void BtnGoogleLogin_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                if (BtnGoogleLogin != null)
                {
                    BtnGoogleLogin.IsEnabled = false;
                    BtnGoogleLogin.Content = "ĐANG MỞ BROWSER...";
                }
                if (TxtGoogleSyncInfo != null)
                {
                    TxtGoogleSyncInfo.Text = "Trình duyệt đang mở... Vui lòng chọn tài khoản Google để hoàn tất đăng nhập.";
                }

                GoogleAuthService.Instance.CustomClientId = _settings.GoogleCustomClientId;
                GoogleAuthService.Instance.CustomClientSecret = _settings.GoogleCustomClientSecret;

                var user = await GoogleAuthService.Instance.SignInWithBrowserAsync();
                if (user != null)
                {
                    string googleProfileDir = SettingsManager.GetDefaultProfileDirectory(true);
                    _settings = SettingsManager.LoadSettings();
                    _settings.GoogleAccountEmail = user.Email;
                    _settings.GoogleAccountName = user.Name;
                    SettingsManager.SaveSettings(_settings);

                    ComfortShortcutManager.Instance.Load();
                    (Application.Current as App)?.MacroManager?.Load();
                    SyncSettingsToUi();
                    UpdateGoogleAccountUi();

                    if (TxtSyncFolderPath != null && (string.IsNullOrEmpty(TxtSyncFolderPath.Text) || TxtSyncFolderPath.Text.Contains("profile")))
                    {
                        TxtSyncFolderPath.Text = googleProfileDir;
                        _settings.SyncFolderPath = googleProfileDir;
                        SettingsManager.SaveSettings(_settings);
                    }

                    var askSync = MessageBox.Show(
                        $"Đăng nhập thành công với tài khoản: {user.Email}!\n\nĐã kích hoạt profile Google tại:\n{googleProfileDir}\n\nBạn có muốn thực hiện đồng bộ hai chiều (Settings, Phím tắt, Gõ tắt) với Google Drive ngay bây giờ?",
                        "GhostKeyVN Cloud Sync",
                        MessageBoxButton.YesNo,
                        MessageBoxImage.Question);

                    if (askSync == MessageBoxResult.Yes)
                    {
                        await PerformGoogleSyncNowAsync();
                    }
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show("Đăng nhập Google không thành công: " + ex.Message, "Lỗi kết nối", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            finally
            {
                if (BtnGoogleLogin != null)
                {
                    BtnGoogleLogin.IsEnabled = true;
                    BtnGoogleLogin.Content = "ĐĂNG NHẬP GOOGLE";
                }
                UpdateGoogleAccountUi();
            }
        }

        private void BtnGoogleLogout_Click(object sender, RoutedEventArgs e)
        {
            if (MessageBox.Show("Bạn có chắc chắn muốn đăng xuất tài khoản Google khỏi thiết bị này?", "Xác nhận đăng xuất", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
            {
                GoogleAuthService.Instance.SignOut();

                string localProfileDir = SettingsManager.GetDefaultProfileDirectory(false);
                _settings = SettingsManager.LoadSettings();
                _settings.GoogleAccountEmail = string.Empty;
                _settings.GoogleAccountName = string.Empty;
                SettingsManager.SaveSettings(_settings);

                ComfortShortcutManager.Instance.Load();
                (Application.Current as App)?.MacroManager?.Load();
                SyncSettingsToUi();
                UpdateGoogleAccountUi();

                if (TxtSyncFolderPath != null && (string.IsNullOrEmpty(TxtSyncFolderPath.Text) || TxtSyncFolderPath.Text.Contains("profile")))
                {
                    TxtSyncFolderPath.Text = localProfileDir;
                    _settings.SyncFolderPath = localProfileDir;
                    SettingsManager.SaveSettings(_settings);
                }

                MessageBox.Show($"Đã đăng xuất tài khoản Google thành công.\nĐã chuyển về profile Local:\n{localProfileDir}", "GhostKeyVN", MessageBoxButton.OK, MessageBoxImage.Information);
            }
        }

        private async void BtnGoogleSyncNow_Click(object sender, RoutedEventArgs e)
        {
            await PerformGoogleSyncNowAsync();
        }

        private async void BtnGoogleUpload_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                if (BtnGoogleUpload != null) BtnGoogleUpload.IsEnabled = false;
                if (TxtGoogleSyncInfo != null) TxtGoogleSyncInfo.Text = "Đang tải lên cài đặt, phím tắt và gõ tắt lên Google Drive...";

                var res = await GoogleDriveSyncService.Instance.UploadAsync();
                if (res.Success)
                {
                    _settings.GoogleLastSyncTime = DateTime.Now.ToString("dd/MM/yyyy HH:mm:ss");
                    SettingsManager.SaveSettings(_settings);
                    UpdateGoogleAccountUi();
                    MessageBox.Show("Đã sao lưu thành công Cài đặt, Phím tắt và Gõ tắt lên Google Drive!", "GhostKeyVN Cloud Sync", MessageBoxButton.OK, MessageBoxImage.Information);
                }
                else
                {
                    MessageBox.Show(res.Message, "Lỗi tải lên", MessageBoxButton.OK, MessageBoxImage.Warning);
                }
            }
            finally
            {
                if (BtnGoogleUpload != null) BtnGoogleUpload.IsEnabled = true;
                UpdateGoogleAccountUi();
            }
        }

        private async void BtnGoogleDownload_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                if (MessageBox.Show("Thao tác này sẽ tải dữ liệu từ Google Drive và ghi đè Cài đặt, Phím tắt, Gõ tắt trên máy này. Bạn có muốn tiếp tục?", "Xác nhận tải về", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
                    return;

                if (BtnGoogleDownload != null) BtnGoogleDownload.IsEnabled = false;
                if (TxtGoogleSyncInfo != null) TxtGoogleSyncInfo.Text = "Đang tải dữ liệu từ Google Drive về máy tính...";

                var res = await GoogleDriveSyncService.Instance.DownloadAsync();
                if (res.Success)
                {
                    _settings = SettingsManager.LoadSettings();
                    _settings.GoogleLastSyncTime = DateTime.Now.ToString("dd/MM/yyyy HH:mm:ss");
                    SettingsManager.SaveSettings(_settings);
                    SyncSettingsToUi();
                    UpdateGoogleAccountUi();
                    MessageBox.Show(res.Message, "GhostKeyVN Cloud Sync", MessageBoxButton.OK, MessageBoxImage.Information);
                }
                else
                {
                    MessageBox.Show(res.Message, "Lỗi tải về", MessageBoxButton.OK, MessageBoxImage.Warning);
                }
            }
            finally
            {
                if (BtnGoogleDownload != null) BtnGoogleDownload.IsEnabled = true;
                UpdateGoogleAccountUi();
            }
        }

        private async Task PerformGoogleSyncNowAsync()
        {
            try
            {
                if (BtnGoogleSyncNow != null) BtnGoogleSyncNow.IsEnabled = false;
                if (TxtGoogleSyncInfo != null) TxtGoogleSyncInfo.Text = "Đang kiểm tra và đồng bộ hai chiều với Google Drive...";

                var res = await GoogleDriveSyncService.Instance.SyncNowAsync();
                if (res.Success)
                {
                    _settings = SettingsManager.LoadSettings();
                    _settings.GoogleLastSyncTime = DateTime.Now.ToString("dd/MM/yyyy HH:mm:ss");
                    SettingsManager.SaveSettings(_settings);
                    SyncSettingsToUi();
                    UpdateGoogleAccountUi();
                    MessageBox.Show(res.Message, "GhostKeyVN Cloud Sync", MessageBoxButton.OK, MessageBoxImage.Information);
                }
                else
                {
                    MessageBox.Show(res.Message, "Lỗi đồng bộ", MessageBoxButton.OK, MessageBoxImage.Warning);
                }
            }
            finally
            {
                if (BtnGoogleSyncNow != null) BtnGoogleSyncNow.IsEnabled = true;
                UpdateGoogleAccountUi();
            }
        }

        private void BtnSaveGoogleClientConfig_Click(object sender, RoutedEventArgs e)
        {
            _settings.GoogleCustomClientId = TxtGoogleClientId?.Text?.Trim() ?? string.Empty;
            _settings.GoogleCustomClientSecret = TxtGoogleClientSecret?.Password?.Trim() ?? string.Empty;
            SettingsManager.SaveSettings(_settings);
            GoogleAuthService.Instance.CustomClientId = _settings.GoogleCustomClientId;
            GoogleAuthService.Instance.CustomClientSecret = _settings.GoogleCustomClientSecret;
            MessageBox.Show("Đã lưu cấu hình Google Client ID thành công!", "GhostKeyVN", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        #endregion

        private void BtnBrowseClipboardFolder_Click(object sender, RoutedEventArgs e)
        {
            var historyMgr = (Application.Current as App)?.ClipboardHistory;
            string currentDir = historyMgr?.GetClipboardDirectory() ?? SettingsManager.GetDefaultClipboardDirectory();

            IntPtr ownerHandle = new System.Windows.Interop.WindowInteropHelper(this).Handle;
            string target = VistaFolderBrowserDialog.ShowDialog(ownerHandle, "Chọn thư mục lưu trữ dữ liệu Clipboard (Lịch sử, Yêu thích, Ảnh cache):", currentDir);

            if (!string.IsNullOrWhiteSpace(target))
            {
                target = target.Trim();
                if (string.Equals(System.IO.Path.GetFullPath(target).TrimEnd('\\', '/'), System.IO.Path.GetFullPath(currentDir).TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }

                var result = MessageBox.Show(
                    $"Bạn có muốn sao chép toàn bộ dữ liệu lịch sử và ảnh hiện tại sang thư mục mới không?\n\nThư mục mới:\n{target}",
                    "Xác nhận chuyển thư mục lưu trữ",
                    MessageBoxButton.YesNoCancel,
                    MessageBoxImage.Question);

                if (result == MessageBoxResult.Cancel) return;

                bool copyExisting = (result == MessageBoxResult.Yes);
                try
                {
                    if (historyMgr != null)
                    {
                        historyMgr.ChangeStorageDirectory(target, copyExisting);
                    }
                    else
                    {
                        _settings.ClipboardStorageFolder = target;
                        SettingsManager.SaveSettings(_settings);
                    }

                    if (TxtClipboardStorageDir != null)
                    {
                        TxtClipboardStorageDir.Text = target;
                    }

                    MessageBox.Show("Đã đổi thư mục lưu trữ Clipboard thành công!", "Thông báo", MessageBoxButton.OK, MessageBoxImage.Information);
                }
                catch (Exception ex)
                {
                    MessageBox.Show("Lỗi khi chuyển thư mục lưu trữ: " + ex.Message, "Lỗi", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
        }

        private void BtnOpenClipboardFolder_Click(object sender, RoutedEventArgs e)
        {
            var historyMgr = (Application.Current as App)?.ClipboardHistory;
            string dir = historyMgr?.GetClipboardDirectory() ?? SettingsManager.GetDefaultClipboardDirectory();
            if (!System.IO.Directory.Exists(dir))
            {
                try { System.IO.Directory.CreateDirectory(dir); } catch { }
            }

            try
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = dir,
                    UseShellExecute = true
                });
            }
            catch (Exception ex)
            {
                MessageBox.Show("Không thể mở thư mục: " + ex.Message, "Thông báo", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void BtnResetClipboardFolder_Click(object sender, RoutedEventArgs e)
        {
            var defaultDir = SettingsManager.GetDefaultClipboardDirectory();
            var historyMgr = (Application.Current as App)?.ClipboardHistory;
            string currentDir = historyMgr?.GetClipboardDirectory() ?? defaultDir;

            if (string.Equals(System.IO.Path.GetFullPath(currentDir).TrimEnd('\\', '/'), System.IO.Path.GetFullPath(defaultDir).TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase))
            {
                MessageBox.Show("Thư mục lưu trữ hiện tại đã là thư mục mặc định!", "Thông báo", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            var confirm = MessageBox.Show(
                "Bạn có muốn khôi phục về thư mục lưu trữ mặc định (clipboard\\) không?",
                "Xác nhận",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);

            if (confirm == MessageBoxResult.Yes)
            {
                try
                {
                    if (historyMgr != null)
                    {
                        historyMgr.ChangeStorageDirectory(string.Empty, false);
                    }
                    else
                    {
                        _settings.ClipboardStorageFolder = string.Empty;
                        SettingsManager.SaveSettings(_settings);
                    }

                    if (TxtClipboardStorageDir != null)
                    {
                        TxtClipboardStorageDir.Text = defaultDir;
                    }

                    MessageBox.Show("Đã khôi phục về thư mục lưu trữ mặc định!", "Thông báo", MessageBoxButton.OK, MessageBoxImage.Information);
                }
                catch (Exception ex)
                {
                    MessageBox.Show("Lỗi: " + ex.Message, "Lỗi", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
        }

        private void BtnRefreshStats_Click(object sender, RoutedEventArgs e)
        {
            RenderTypingStats();
        }

        private void BtnResetStats_Click(object sender, RoutedEventArgs e)
        {
            var res = MessageBox.Show("Bạn có chắc chắn muốn đặt lại toàn bộ thống kê gõ phím về 0?", "Xác nhận đặt lại", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (res == MessageBoxResult.Yes)
            {
                TypingStatsManager.Instance.ResetStats();
                RenderTypingStats();
            }
        }

        private void RenderTypingStats()
        {
            try
            {
                var stats = TypingStatsManager.Instance;
                if (TxtStatsWpm != null) TxtStatsWpm.Text = stats.CurrentWpm.ToString();
                if (TxtStatsKeystrokes != null) TxtStatsKeystrokes.Text = stats.TotalKeystrokes.ToString("N0");
                if (TxtStatsWords != null) TxtStatsWords.Text = stats.TotalWords.ToString("N0");
                if (TxtStatsTime != null)
                {
                    int mins = stats.ActiveTypingMinutes;
                    if (mins < 60) TxtStatsTime.Text = $"{mins}m";
                    else TxtStatsTime.Text = $"{mins / 60}h {mins % 60}m";
                }

                if (GridHourlyHeatmap != null)
                {
                    GridHourlyHeatmap.Children.Clear();
                    GridHourlyHeatmap.ColumnDefinitions.Clear();

                    int[] hourly = stats.GetHourlyActivity();
                    int max = 1;
                    for (int i = 0; i < hourly.Length; i++)
                    {
                        if (hourly[i] > max) max = hourly[i];
                    }

                    for (int i = 0; i < 24; i++)
                    {
                        GridHourlyHeatmap.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

                        double ratio = (double)hourly[i] / max;
                        double barHeight = Math.Max(4, ratio * 90);

                        var bar = new Border
                        {
                            VerticalAlignment = VerticalAlignment.Bottom,
                            HorizontalAlignment = HorizontalAlignment.Center,
                            Width = 14,
                            Height = barHeight,
                            CornerRadius = new CornerRadius(2, 2, 0, 0),
                            Background = hourly[i] == 0 ? new SolidColorBrush(Color.FromRgb(0x18, 0x22, 0x2A))
                                        : ratio > 0.7 ? new SolidColorBrush(Color.FromRgb(0xFF, 0x00, 0x7F))
                                        : ratio > 0.3 ? new SolidColorBrush(Color.FromRgb(0x00, 0xF0, 0xFF))
                                        : new SolidColorBrush(Color.FromRgb(0x00, 0xFF, 0x66)),
                            ToolTip = $"{i}h: {hourly[i]} phím"
                        };
                        Grid.SetColumn(bar, i);
                        GridHourlyHeatmap.Children.Add(bar);
                    }
                }
            }
            catch { }
        }

        #region AI Workspace (WebView2 Multi-Tab Independent Instances)

        private bool _isAiInitialized = false;
        private string _currentAiUrl = "https://gemini.google.com/app";
        private Microsoft.Web.WebView2.Core.CoreWebView2Environment _aiEnvironment = null;

        // Quản lý riêng từng instance WebView2 cho từng dịch vụ AI để giữ nguyên vẹn 100% ngữ cảnh hội thoại
        private readonly Dictionary<string, Microsoft.Web.WebView2.Wpf.WebView2> _aiWebViews = new Dictionary<string, Microsoft.Web.WebView2.Wpf.WebView2>(StringComparer.OrdinalIgnoreCase);

        private Microsoft.Web.WebView2.Wpf.WebView2 AiWebView
        {
            get
            {
                if (_aiWebViews.TryGetValue(_currentAiUrl, out var wv))
                {
                    return wv;
                }
                return System.Linq.Enumerable.FirstOrDefault(_aiWebViews.Values);
            }
        }

        private async void EnsureAiWorkspaceInitialized()
        {
            try
            {
                if (_aiEnvironment == null)
                {
                    if (PnlAiNotice != null) PnlAiNotice.Visibility = Visibility.Visible;
                    if (TxtAiNoticeTitle != null) TxtAiNoticeTitle.Text = "⚡ KHỞI TẠO AI WORKSPACE...";
                    if (TxtAiNoticeDesc != null) TxtAiNoticeDesc.Text = "Đang thiết lập Chromium WebView2 Portable Session độc lập...";

                    string userDataFolder = System.IO.Path.Combine(SettingsManager.GetConfigDirectory(), "ai_webview2_data");
                    if (!System.IO.Directory.Exists(userDataFolder))
                    {
                        System.IO.Directory.CreateDirectory(userDataFolder);
                    }

                    _aiEnvironment = await Microsoft.Web.WebView2.Core.CoreWebView2Environment.CreateAsync(null, userDataFolder);
                }

                _isAiInitialized = true;
                if (PnlAiNotice != null) PnlAiNotice.Visibility = Visibility.Collapsed;

                NavigateToAiService(_currentAiUrl, "Google Gemini");
            }
            catch (Exception ex)
            {
                if (PnlAiNotice != null) PnlAiNotice.Visibility = Visibility.Visible;
                if (TxtAiNoticeTitle != null) TxtAiNoticeTitle.Text = "⚠ CHƯA CÀI ĐẶT WEBVIEW2 RUNTIME";
                if (TxtAiNoticeDesc != null) TxtAiNoticeDesc.Text = "Hệ thống Windows cần Microsoft Edge WebView2 Runtime để mở AI trực tiếp. Nhấn nút dưới đây để tải về từ Microsoft (hoặc Windows Update đã có sẵn trên Win 10/11).\nChi tiết lỗi: " + ex.Message;
                if (BtnInstallWebView2 != null) BtnInstallWebView2.Visibility = Visibility.Visible;
            }
        }

        private async void NavigateToAiService(string url, string name)
        {
            if (TxtAiCurrentService != null)
            {
                TxtAiCurrentService.Text = $"[{name.ToUpper()} // SẴN SÀNG]";
            }

            HighlightActiveAiButton(name);
            _currentAiUrl = url;

            if (_aiEnvironment == null)
            {
                EnsureAiWorkspaceInitialized();
                return;
            }

            // Ẩn tất cả WebView của các tab khác để bảo toàn nguyên trạng ngữ cảnh
            foreach (var kvp in _aiWebViews)
            {
                if (!string.Equals(kvp.Key, url, StringComparison.OrdinalIgnoreCase) && kvp.Value != null)
                {
                    kvp.Value.Visibility = Visibility.Collapsed;
                }
            }

            // Nếu dịch vụ này đã có WebView2 đang chạy: hiện lên ngay lập tức, dữ liệu/chat cũ còn nguyên 100%
            if (_aiWebViews.TryGetValue(url, out var existingWv) && existingWv != null)
            {
                existingWv.Visibility = Visibility.Visible;
                existingWv.Focus();
                return;
            }

            // Nếu dịch vụ này chưa được mở lần nào: khởi tạo WebView2 mới riêng biệt cho dịch vụ đó
            try
            {
                var newWv = new Microsoft.Web.WebView2.Wpf.WebView2
                {
                    Visibility = Visibility.Visible
                };

                if (AiWebViewContainer != null)
                {
                    AiWebViewContainer.Children.Insert(0, newWv);
                }

                _aiWebViews[url] = newWv;

                await newWv.EnsureCoreWebView2Async(_aiEnvironment);
                newWv.CoreWebView2.Settings.IsStatusBarEnabled = false;
                newWv.CoreWebView2.Settings.AreDevToolsEnabled = false;
                newWv.CoreWebView2.Navigate(url);
                newWv.Focus();
            }
            catch (Exception ex)
            {
                Debug.WriteLine("Lỗi khởi tạo tab AI: " + ex.Message);
            }
        }

        private void HighlightActiveAiButton(string activeName)
        {
            var btnList = new[]
            {
                (BtnAiGemini, "Google Gemini", _brushCyan, _brushCyanBg),
                (BtnAiChatGPT, "ChatGPT", new SolidColorBrush(Color.FromRgb(0x00, 0xFF, 0x66)), new SolidColorBrush(Color.FromRgb(0x0F, 0x1F, 0x17))),
                (BtnAiDeepSeek, "DeepSeek", new SolidColorBrush(Color.FromRgb(0xA0, 0x66, 0xFF)), new SolidColorBrush(Color.FromRgb(0x1E, 0x17, 0x38))),
                (BtnAiClaude, "Claude", new SolidColorBrush(Color.FromRgb(0xFF, 0x99, 0x33)), new SolidColorBrush(Color.FromRgb(0x26, 0x1A, 0x13))),
                (BtnAiQwen, "Qwen", new SolidColorBrush(Color.FromRgb(0xC7, 0x7D, 0xFF)), new SolidColorBrush(Color.FromRgb(0x1B, 0x12, 0x38))),
                (BtnAiGoogleTranslate, "Google Dịch", new SolidColorBrush(Color.FromRgb(0x00, 0xAA, 0xFF)), new SolidColorBrush(Color.FromRgb(0x14, 0x14, 0x2B))),
                (BtnAiGoogleLens, "Google Lens", new SolidColorBrush(Color.FromRgb(0xFF, 0xB7, 0x03)), new SolidColorBrush(Color.FromRgb(0x1A, 0x18, 0x0E))),
                (BtnAiGoogleImageTranslate, "Google Dịch Ảnh", new SolidColorBrush(Color.FromRgb(0xFB, 0x56, 0x07)), new SolidColorBrush(Color.FromRgb(0x1E, 0x0D, 0x25)))
            };

            foreach (var item in btnList)
            {
                if (item.Item1 == null) continue;
                bool isTarget = string.Equals(item.Item2, activeName, StringComparison.OrdinalIgnoreCase);
                item.Item1.BorderBrush = isTarget ? _brushPink : item.Item3;
                item.Item1.Foreground = isTarget ? _brushPink : item.Item3;
            }
        }

        private void BtnAiGemini_Click(object sender, RoutedEventArgs e)
        {
            NavigateToAiService("https://gemini.google.com/app", "Google Gemini");
        }

        private void BtnAiChatGPT_Click(object sender, RoutedEventArgs e)
        {
            NavigateToAiService("https://chatgpt.com", "ChatGPT");
        }

        private void BtnAiDeepSeek_Click(object sender, RoutedEventArgs e)
        {
            NavigateToAiService("https://chat.deepseek.com", "DeepSeek");
        }

        private void BtnAiClaude_Click(object sender, RoutedEventArgs e)
        {
            NavigateToAiService("https://claude.ai", "Claude");
        }

        private void BtnAiQwen_Click(object sender, RoutedEventArgs e)
        {
            NavigateToAiService("https://chat.qwen.com", "Qwen");
        }

        private void BtnAiGoogleTranslate_Click(object sender, RoutedEventArgs e)
        {
            NavigateToAiService("https://translate.google.com/?sl=auto&tl=vi&op=translate", "Google Dịch");
        }

        private void BtnAiGoogleLens_Click(object sender, RoutedEventArgs e)
        {
            NavigateToAiService("https://lens.google.com/", "Google Lens");
        }

        private void BtnAiGoogleImageTranslate_Click(object sender, RoutedEventArgs e)
        {
            NavigateToAiService("https://translate.google.com/?op=images", "Google Dịch Ảnh");
        }

        public void ActivateAiServiceFromExternal(string serviceUrl, string pasteContent, bool isImage = false)
        {
            string sName = "Google Gemini";
            if (serviceUrl.Contains("chatgpt")) sName = "ChatGPT";
            else if (serviceUrl.Contains("deepseek")) sName = "DeepSeek";
            else if (serviceUrl.Contains("claude")) sName = "Claude";
            else if (serviceUrl.Contains("qwen")) sName = "Qwen";
            else if (serviceUrl.Contains("lens")) sName = "Google Lens";
            else if (serviceUrl.Contains("images")) sName = "Google Dịch Ảnh";
            else if (serviceUrl.Contains("translate")) sName = "Google Dịch";

            EnsureAiWorkspaceInitialized();
            NavigateToAiService(serviceUrl, sName);

            if (!string.IsNullOrEmpty(pasteContent) || isImage)
            {
                AutoPasteToAiWorkspaceAsync(serviceUrl, pasteContent, isImage);
            }
        }

        private async void AutoPasteToAiWorkspaceAsync(string serviceUrl, string pasteContent, bool isImage)
        {
            try
            {
                // Chờ WebView2 của dịch vụ AI sẵn sàng (tối đa 25 * 200ms = 5s)
                Microsoft.Web.WebView2.Wpf.WebView2 targetWv = null;
                for (int w = 0; w < 25; w++)
                {
                    targetWv = AiWebView;
                    if (targetWv?.CoreWebView2 != null) break;
                    await System.Threading.Tasks.Task.Delay(200);
                }

                if (targetWv?.CoreWebView2 == null) return;

                // Chuỗi thoát ký tự an toàn cho JavaScript injection
                string escaped = (pasteContent ?? string.Empty)
                    .Replace("\\", "\\\\")
                    .Replace("\"", "\\\"")
                    .Replace("\r", "")
                    .Replace("\n", "\\n");

                // Vòng lặp thăm dò (polling) chờ trang web tải xong và ô chat xuất hiện trong DOM
                // Thử tối đa 25 lần (mỗi lần 400ms = tối đa 10s)
                for (int attempt = 0; attempt < 25; attempt++)
                {
                    await System.Threading.Tasks.Task.Delay(400);

                    if (targetWv.CoreWebView2 == null) break;

                    string checkAndInsertScript = @"(function() {
                        try {
                            var isSpecial = window.location.href.indexOf('lens.google.com') !== -1 || window.location.href.indexOf('op=images') !== -1;
                            if (isSpecial) {
                                if (document.body) {
                                    document.body.focus();
                                    return JSON.stringify({ ready: true, special: true });
                                }
                                return JSON.stringify({ ready: false });
                            }

                            var selectors = [
                                '#prompt-textarea',
                                'textarea#prompt-textarea',
                                'rich-textarea div[contenteditable=""true""]',
                                'textarea#chat-input',
                                'div.ProseMirror[contenteditable=""true""]',
                                'div.ql-editor[contenteditable=""true""]',
                                'textarea.er8xn',
                                'textarea[aria-label*=""prompt"" i]',
                                'textarea[aria-label*=""source text"" i]',
                                'textarea[aria-label*=""văn bản nguồn"" i]',
                                'textarea[placeholder*=""DeepSeek"" i]',
                                'textarea[placeholder*=""Qwen"" i]',
                                'div[contenteditable=""true""][role=""textbox""]',
                                'div[contenteditable=""true""]',
                                'textarea',
                                '[role=""textbox""]'
                            ];

                            for (var i = 0; i < selectors.length; i++) {
                                var el = document.querySelector(selectors[i]);
                                if (el && el.offsetParent !== null && !el.disabled) {
                                    el.focus();
                                    var textInserted = false;
                                    " + (isImage ? "" : @"
                                    try {
                                        textInserted = document.execCommand('insertText', false, """ + escaped + @""");
                                    } catch(e) {}
                                    if (!textInserted) {
                                        try {
                                            if ('value' in el) {
                                                el.value = """ + escaped + @""";
                                                el.dispatchEvent(new Event('input', { bubbles: true }));
                                                el.dispatchEvent(new Event('change', { bubbles: true }));
                                                textInserted = true;
                                            }
                                        } catch(e) {}
                                    }
                                    ") + @"
                                    return JSON.stringify({ ready: true, textInserted: textInserted });
                                }
                            }
                        } catch(e) {}
                        return JSON.stringify({ ready: false });
                    })();";

                    string scriptResult = await targetWv.CoreWebView2.ExecuteScriptAsync(checkAndInsertScript);
                    if (!string.IsNullOrEmpty(scriptResult) && scriptResult.IndexOf("\"ready\":true", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        bool textInserted = scriptResult.IndexOf("\"textInserted\":true", StringComparison.OrdinalIgnoreCase) >= 0;

                        // Focus WebView2 control và cửa sổ MainWindow
                        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
                        Show();
                        Activate();
                        targetWv.Focus();

                        // Nếu là hình ảnh, hoặc là text nhưng execCommand chưa dán được: Gửi phím Ctrl + V vật lý
                        if (isImage || !textInserted)
                        {
                            await System.Threading.Tasks.Task.Delay(150);
                            KeySender.SendCtrlVPaste();
                        }
                        return;
                    }
                }

                // Fallback nếu hết 10 giây mà chưa match selector
                if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
                Show();
                Activate();
                targetWv.Focus();
                await System.Threading.Tasks.Task.Delay(200);
                KeySender.SendCtrlVPaste();
            }
            catch (Exception ex)
            {
                Debug.WriteLine("AutoPasteToAiWorkspace error: " + ex.Message);
            }
        }

        private void PasteContentToAi(string text)
        {
            AutoPasteToAiWorkspaceAsync(_currentAiUrl, text, false);
        }

        private void MnuAiOpenWeb_Click(object sender, RoutedEventArgs e)
        {
            EnsureAiWorkspaceInitialized();
            var targetWv = AiWebView;
            if (targetWv != null)
            {
                targetWv.Visibility = Visibility.Visible;
                targetWv.Focus();
            }
            if (TxtAiCurrentService != null)
            {
                TxtAiCurrentService.Text = "[WEB AI ĐÃ ĐƯỢC MỞ LẠI // SẴN SÀNG]";
            }
        }

        private void MnuAiCloseWeb_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                // Giải phóng toàn bộ các instance WebView2 đang mở để trả lại RAM 100%
                foreach (var kvp in _aiWebViews.Values)
                {
                    if (kvp != null)
                    {
                        try
                        {
                            kvp.Dispose();
                            if (AiWebViewContainer != null && AiWebViewContainer.Children.Contains(kvp))
                            {
                                AiWebViewContainer.Children.Remove(kvp);
                            }
                        }
                        catch { }
                    }
                }
                _aiWebViews.Clear();
                _aiEnvironment = null;
                _isAiInitialized = false;

                // Dọn dẹp bộ nhớ và gọi TrimWorkingSet để trả lại RAM cho hệ thống
                GC.Collect();
                GC.WaitForPendingFinalizers();
                App.TrimWorkingSet();

                if (PnlAiNotice != null)
                {
                    PnlAiNotice.Visibility = Visibility.Visible;
                }
                if (TxtAiNoticeTitle != null)
                {
                    TxtAiNoticeTitle.Text = "🛑 ĐÃ ĐÓNG WEB AI // GIẢI PHÓNG 100% RAM";
                }
                if (TxtAiNoticeDesc != null)
                {
                    TxtAiNoticeDesc.Text = "Chromium WebView2 đã được giải phóng hoàn toàn để tiết kiệm RAM tối đa cho máy tính.\nNhấp chuột phải vào Tab [AI WORKSPACE] -> Chọn 'Mở Web AI' bất kỳ lúc nào để bật lại.";
                }
                if (BtnInstallWebView2 != null)
                {
                    BtnInstallWebView2.Visibility = Visibility.Collapsed;
                }
                if (TxtAiCurrentService != null)
                {
                    TxtAiCurrentService.Text = "[WEB AI: ĐÃ ĐÓNG ĐỂ TIẾT KIỆM RAM]";
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show("Lỗi khi đóng Web AI: " + ex.Message, "Thông báo", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void BtnAiOpenStandaloneWindow_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var curWv = AiWebView;
                if (curWv == null)
                {
                    EnsureAiWorkspaceInitialized();
                    curWv = AiWebView;
                }

                // Bảo toàn trực tiếp instance WebView2 của tab hiện tại sang cửa sổ riêng
                if (AiWebViewContainer != null && curWv != null && AiWebViewContainer.Children.Contains(curWv))
                {
                    AiWebViewContainer.Children.Remove(curWv);
                }

                var standalone = new Window
                {
                    Title = $"GHOSTKEY VN // AI WORKSPACE FULL SCREEN - {_currentAiUrl}",
                    Width = 1100,
                    Height = 750,
                    WindowStartupLocation = WindowStartupLocation.CenterScreen,
                    Background = new SolidColorBrush(Color.FromRgb(0x0A, 0x02, 0x10)),
                    Icon = this.Icon
                };

                var grid = new Grid();
                if (curWv != null)
                {
                    grid.Children.Add(curWv);
                }
                standalone.Content = grid;

                if (TxtAiCurrentService != null)
                {
                    TxtAiCurrentService.Text = "[WEB AI ĐANG CHẠY TẠI CỬA SỔ RIÊNG]";
                }

                standalone.Closed += (s, ev) =>
                {
                    try
                    {
                        grid.Children.Clear();
                        if (AiWebViewContainer != null && curWv != null && !AiWebViewContainer.Children.Contains(curWv))
                        {
                            AiWebViewContainer.Children.Insert(0, curWv);
                        }
                        if (TxtAiCurrentService != null && !string.IsNullOrEmpty(_currentAiUrl))
                        {
                            TxtAiCurrentService.Text = $"[{_currentAiUrl.ToUpper()} // SẴN SÀNG]";
                        }
                    }
                    catch { }
                };

                standalone.Show();
            }
            catch (Exception ex)
            {
                MessageBox.Show("Lỗi khi mở cửa sổ riêng: " + ex.Message, "Thông báo", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void BtnAiHome_Click(object sender, RoutedEventArgs e)
        {
            var targetWv = AiWebView;
            if (targetWv?.CoreWebView2 == null) return;

            string homeUrl = GetDefaultUrlForCurrentAi();
            if (!string.IsNullOrEmpty(homeUrl))
            {
                targetWv.CoreWebView2.Navigate(homeUrl);
                if (TxtAiCurrentService != null)
                {
                    string sName = GetAiServiceName(homeUrl);
                    TxtAiCurrentService.Text = $"[{sName.ToUpper()} // TRANG CHỦ]";
                }
            }
        }

        private string GetDefaultUrlForCurrentAi()
        {
            if (string.IsNullOrEmpty(_currentAiUrl)) return "https://gemini.google.com/app";

            string lower = _currentAiUrl.ToLowerInvariant();
            if (lower.Contains("gemini")) return "https://gemini.google.com/app";
            if (lower.Contains("chatgpt")) return "https://chatgpt.com";
            if (lower.Contains("deepseek")) return "https://chat.deepseek.com";
            if (lower.Contains("claude")) return "https://claude.ai";
            if (lower.Contains("qwen")) return "https://chat.qwen.com";
            if (lower.Contains("lens")) return "https://lens.google.com/";
            if (lower.Contains("op=images")) return "https://translate.google.com/?op=images";
            if (lower.Contains("translate")) return "https://translate.google.com/?sl=auto&tl=vi&op=translate";

            return _currentAiUrl;
        }

        private string GetAiServiceName(string url)
        {
            if (string.IsNullOrEmpty(url)) return "Google Gemini";
            string lower = url.ToLowerInvariant();
            if (lower.Contains("gemini")) return "Google Gemini";
            if (lower.Contains("chatgpt")) return "ChatGPT";
            if (lower.Contains("deepseek")) return "DeepSeek";
            if (lower.Contains("claude")) return "Claude";
            if (lower.Contains("qwen")) return "Qwen";
            if (lower.Contains("lens")) return "Google Lens";
            if (lower.Contains("images")) return "Google Dịch Ảnh";
            if (lower.Contains("translate")) return "Google Dịch";
            return "AI";
        }

        private void BtnAiReload_Click(object sender, RoutedEventArgs e)
        {
            var targetWv = AiWebView;
            if (targetWv?.CoreWebView2 != null)
            {
                targetWv.CoreWebView2.Reload();
            }
        }

        private void BtnAiManageCookies_Click(object sender, RoutedEventArgs e)
        {
            OpenAiCookieManager();
        }

        private void MnuAiManageCookies_Click(object sender, RoutedEventArgs e)
        {
            OpenAiCookieManager();
        }

        private void OpenAiCookieManager()
        {
            EnsureAiWorkspaceInitialized();
            var targetWv = AiWebView;
            if (targetWv?.CoreWebView2 == null)
            {
                MessageBox.Show("Vui lòng đợi AI Workspace khởi tạo xong trước khi quản lý Cookie!", "Thông báo", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            string sName = GetAiServiceName(_currentAiUrl);
            var cookieWin = new AiCookieManagerWindow(targetWv, sName, _currentAiUrl)
            {
                Owner = this
            };
            cookieWin.ShowDialog();
        }

        private void BtnAiOpenExternal_Click(object sender, RoutedEventArgs e)
        {
            if (!string.IsNullOrEmpty(_currentAiUrl))
            {
                try
                {
                    Process.Start(new ProcessStartInfo
                    {
                        FileName = _currentAiUrl,
                        UseShellExecute = true
                    });
                }
                catch { }
            }
        }

        private void BtnAiPasteClipboard_Click(object sender, RoutedEventArgs e)
        {
            if (!_isAiInitialized || AiWebView?.CoreWebView2 == null)
            {
                MessageBox.Show("AI Workspace chưa sẵn sàng!", "Thông báo", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            try
            {
                bool hasImage = Clipboard.ContainsImage();
                string clipText = string.Empty;
                if (Clipboard.ContainsText())
                {
                    clipText = Clipboard.GetText();
                }

                if (string.IsNullOrEmpty(clipText) && !hasImage)
                {
                    MessageBox.Show("Clipboard hiện tại không có văn bản hoặc hình ảnh!", "Thông báo", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                AutoPasteToAiWorkspaceAsync(_currentAiUrl, clipText, hasImage);
            }
            catch (Exception ex)
            {
                MessageBox.Show("Lỗi khi dán vào AI: " + ex.Message, "Thông báo", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void BtnInstallWebView2_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = "https://go.microsoft.com/fwlink/p/?LinkId=2124703",
                    UseShellExecute = true
                });
            }
            catch { }
        }

        #endregion

        protected override void OnClosing(CancelEventArgs e)
        {
            if (!_isRealExit)
            {
                e.Cancel = true;
                Hide();
                App.TrimWorkingSet();
            }
            else
            {
                base.OnClosing(e);
            }
        }
    }
}
