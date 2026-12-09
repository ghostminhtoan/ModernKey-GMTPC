# Graph Report - openkey all  (2026-12-07)

## Corpus Check
- 207 files · ~417,963 words
- Verdict: corpus is large enough that graph structure adds value.
- Unclassified: 78 file(s) not represented in the graph (top: .ico 14, .tlog 11, .manifest 6)
- WARNING: 78 of 285 files seen (27%) have no supported extractor and are missing from this graph entirely. It may look complete while representing only part of the codebase.

## Summary
- 3361 nodes · 8198 edges · 124 communities (101 shown, 23 thin omitted)
- Extraction: 93% EXTRACTED · 7% INFERRED · 0% AMBIGUOUS · INFERRED: 546 edges (avg confidence: 0.85)
- Token cost: 0 input · 0 output

## Community Hubs (Navigation)
- Clipboard & Core Namespaces
- AppSettings & Configuration
- ClipboardWindow UI Bindings
- MainWindow XAML Controls
- Win32 MainControlDialog
- ComfortShortcutManager & OSD
- ClipboardItem Visual Model
- MacroScriptEditorDialog
- MainWindow & WebView2 AI
- ClipboardWindow Filtering
- macOS ViewController UI
- MacroQuickListWindow
- C++ Vietnamese Engine
- KeySender & Placeholders
- MainWindow Settings & AI
- Win32 AppDelegate
- ClipboardListener Win32 Hook
- EditClipboardDialog UI
- App Startup & Status OSD
- C++ Engine DataTypes
- KeyboardHook & Remapping
- ComfortShortcutsWindow UI
- AiCookieManagerWindow
- Volume & Audio OSD
- ClipboardHistoryManager Storage
- ComfortShortcutsWindow (25)
- ConvertToolDialog (26)
- OpenKey (27)
- ClipboardWindow.xaml (28)
- VietnameseEngine (29)
- ClipboardAppsDialog (30)
- ComfortShortcutModels (31)
- README (32)
- MacroManager (33)
- msbuild (34)
- MacroDialog (35)
- AppDelegate (36)
- KeyCombinationDialog (37)
- ClipboardWindow (38)
- VistaFolderBrowserDialog (39)
- CustomInputMethodDialog (40)
- AppDelegate (41)
- GoogleDriveSyncService (42)
- App.xaml (43)
- BaseDialog (44)
- OpenKeyHelper (45)
- CustomInputMethodWindow (46)
- SelectGroupDialog.xaml (47)
- SmartSwitchKey (48)
- ClipboardWindow.xaml (49)
- MacroRecorder (50)
- Macro (51)
- ConvertToolViewController (52)
- ClipboardWindow.xaml (53)
- AboutDialog (54)
- ComfortShortcutsWindow (55)
- TypingStatsManager (56)
- MacroViewController (57)
- App (58)
- SettingsManager (59)
- VolumeOsdWindow (60)
- TextTransformWindow.xaml (61)
- GoogleAuthService (62)
- VietnameseEngine (63)
- MacroDialog (64)
- SpellingCorrectionManager (65)
- ClipboardWindow.xaml (66)
- ComfortShortcutModels (67)
- ComfortShortcutsWindow (68)
- MainWindow (69)
- SystemTrayHelper (70)
- OpenKeyUpdate (71)
- VolumeController (72)
- StickyNoteWindow (73)
- ClipboardItem (74)
- GoogleDriveSyncService (75)
- OpenKeyManager (76)
- EditMacroDialog (78)
- ClipboardWindow.xaml (80)
- VolumeController (81)
- OpenKeyManager (82)
- VolumeController (83)
- VietnameseEngine (84)
- Enums (85)
- ComfortShortcutsWindow (86)
- CaretIndicatorWindow.xaml (87)
- ComfortShortcutsWindow (88)
- VolumeController (89)
- QuickInputDialog.xaml (90)
- AboutViewController (91)
- VolumeController (92)
- DataType (93)
- CustomInputRule (95)
- ViewController (96)
- GoogleDriveSyncService (97)
- CaretIndicatorWindow (98)
- Enums (99)
- OpenKeySpelling (100)
- sjcl.min (101)
- StatusOsdWindow (102)
- MyTextField (103)
- OpenKey (104)
- MacroDialog (105)
- ModernKey (106)
- WebAiToastWindow (107)
- DataType (108)
- AudioDeviceOsdWindow (109)
- ClipboardWindow.xaml (110)
- ComfortShortcutManager (111)
- ClipboardWindow.xaml (112)
- MainWindow (113)
- ComfortShortcutsWindow (114)
- MainWindow (115)
- MainWindow (116)
- MainWindow (117)
- MainWindow (118)
- OpenKey (121)
- OpenKeyUpdate (122)

## God Nodes (most connected - your core abstractions)
1. `ClipboardWindow` - 199 edges
2. `Window` - 185 edges
3. `Window` - 177 edges
4. `ClipboardItem` - 148 edges
5. `AppSettings` - 127 edges
6. `MainWindow` - 115 edges
7. `ComfortShortcutsWindow` - 85 edges
8. `Window` - 84 edges
9. `ComfortShortcutManager` - 84 edges
10. `MainControlDialog` - 78 edges

## Surprising Connections (you probably didn't know these)
- `keyboardHookProcess()` --calls--> `vTempOffSpellChecking()`  [INFERRED]
  openkey C++/Sources/OpenKey/win32/OpenKey/OpenKey/OpenKey.cpp → openkey C++/Sources/OpenKey/engine/Engine.cpp
- `keyboardHookProcess()` --calls--> `vClearMacroKey()`  [INFERRED]
  openkey C++/Sources/OpenKey/win32/OpenKey/OpenKey/OpenKey.cpp → openkey C++/Sources/OpenKey/engine/Engine.cpp
- `Custom Input Method (33 Actions)` --conceptually_related_to--> `OpenKey Shared Engine & Platform Sources`  [INFERRED]
  Modernkey WPF GMTPC/README.md → openkey C++/Sources/README.md
- `Macro System (Auto-Caps & CESU-8)` --shares_data_with--> `OpenKey Macro & Word Correction`  [INFERRED]
  Modernkey WPF GMTPC/README.md → openkey C++/CHANGELOG.md
- `convertUtil()` --calls--> `utf8ToWideString()`  [INFERRED]
  openkey C++/Sources/OpenKey/engine/ConvertTool.cpp → openkey C++/Sources/OpenKey/engine/Engine.cpp

## Import Cycles
- None detected.

## Communities (124 total, 23 thin omitted)

### Community 0 - "Clipboard & Core Namespaces"
Cohesion: 0.08
Nodes (14): ModernKey.Config, ModernKey, ModernKey.Core, ModernKey.Tray, ModernKey.Hook, ModernKey.Models, ModernKey.Services, TypingState (+6 more)

### Community 1 - "AppSettings & Configuration"
Cohesion: 0.02
Nodes (99): AppSettings, ActiveProfile, AllowConsonantZFWJ, AllowNumberInWordBreak, AutoCapsMacro, AutoExcludeEnabled, CheckSpelling, ClipboardActiveFilter (+91 more)

### Community 2 - "ClipboardWindow UI Bindings"
Cohesion: 0.03
Nodes (87): AppIconSource, AppIconVisibility, BlurBadgeVisibility, ColorBadgeVisibility, ColorSwatchBrush, CompactItemPadding, CompactSubInfoVisibility, CustomTitleVisibility (+79 more)

### Community 3 - "MainWindow XAML Controls"
Cohesion: 0.06
Nodes (91): Replacement, ChkAllowConsonantZFWJ, ChkAutoCapsMacro, ChkAutoExclude, ChkCheckSpelling, ChkClipboard, ChkClipboardAlwaysOnTop, ChkClipboardAutoHide (+83 more)

### Community 4 - "Win32 MainControlDialog"
Cohesion: 0.03
Nodes (63): MainControlDialog::fillData(), MainControlDialog::initDialog(), MainControlDialog::onTabIndexChanged(), MainControlDialog, checkAllowOtherLanguages, checkAllowZWJF, checkAlt, checkBeep (+55 more)

### Community 5 - "ComfortShortcutManager & OSD"
Cohesion: 0.06
Nodes (6): ComfortShortcutManager, AvailableProfiles, CurrentProfile, Instance, RECT, Shortcuts

### Community 6 - "ClipboardItem Visual Model"
Cohesion: 0.04
Nodes (65): ClipboardItem, AppIconVisibility, BackgroundColorHex, BlurBadgeVisibility, BlurMode, BlurRadius, BlurToggleText, ByteSize (+57 more)

### Community 7 - "MacroScriptEditorDialog"
Cohesion: 0.05
Nodes (35): ActionDisplay, DelayDisplay, DetailsDisplay, RawScriptLine, StepNumber, BtnRecord, BtnSaveStepEdit, BtnTestRun (+27 more)

### Community 8 - "MainWindow & WebView2 AI"
Cohesion: 0.07
Nodes (3): TxtClipboardMaxItems, MainWindow, AiWebView

### Community 9 - "ClipboardWindow Filtering"
Cohesion: 0.06
Nodes (7): ClipboardWindow, CurrentMode, IsSequentialPaste, MINMAXINFO, MONITORINFO, POINT, RECT

### Community 10 - "macOS ViewController UI"
Cohesion: 0.05
Nodes (47): ViewController, -omTempOffSpellChecking, -onAllowZFWJ, -onAutoCapsMacro, -onAutoRememberSwitchKey, -onBeepSound, -onCheckNewVersionOnStartup, -onCheckSpelling (+39 more)

### Community 11 - "MacroQuickListWindow"
Cohesion: 0.07
Nodes (21): SelectedItem.Replacement, Bd, BtnAdd, BtnEdit, BtnPaste, BtnSequenceKey, LstShortcuts, TxtCount (+13 more)

### Community 12 - "C++ Vietnamese Engine"
Cohesion: 0.12
Nodes (50): Uint16, Uint8, canAppendCurrentKeyToMacro(), canApplyTBTStandaloneInVowel(), canHasEndConsonant(), canTBTStandaloneStartVowel(), checkCorrectVowel(), checkForStandaloneChar() (+42 more)

### Community 13 - "KeySender & Placeholders"
Cohesion: 0.13
Nodes (8): KeySender, ClipboardFormatItem, HARDWAREINPUT, INPUT, INPUTUNION, IsInternalClipboardActive, KEYBDINPUT, MOUSEINPUT

### Community 14 - "MainWindow Settings & AI"
Cohesion: 0.06
Nodes (30): BtnAiChatGPT, BtnAiClaude, BtnAiDeepSeek, BtnAiGemini, BtnAiGoogleImageTranslate, BtnAiGoogleLens, BtnAiGoogleTranslate, BtnAiQwen (+22 more)

### Community 15 - "Win32 AppDelegate"
Cohesion: 0.08
Nodes (15): vSetCheckSpelling(), AppDelegate, aboutDialog, clipboardAppsDialog, convertDialog, customInputMethodDialog, hInstance, macroDialog (+7 more)

### Community 16 - "ClipboardListener Win32 Hook"
Cohesion: 0.11
Nodes (5): ClipboardListener, SourceAppInfo, KBDLLHOOKSTRUCT, GUITHREADINFO, RECT

### Community 17 - "EditClipboardDialog UI"
Cohesion: 0.08
Nodes (27): BrdNonTextNotice, BtnCancel, BtnClearShortcut, BtnOk, BtnPickCustomColor, ChkAlt, ChkCtrl, ChkShift (+19 more)

### Community 18 - "App Startup & Status OSD"
Cohesion: 0.08
Nodes (17): CmbCharset, CmbCompactCharset, CmbCompactInputMethod, CmbConvertSource, CmbConvertTarget, CmbInputMethod, CmbProfile, CmbShortcutF4Charset (+9 more)

### Community 19 - "C++ Engine DataTypes"
Cohesion: 0.07
Nodes (29): convertUtil(), findKeyCode(), getUnicodeCompoundMarkIndex(), CustomRule, action, key, Int8, Uint32 (+21 more)

### Community 20 - "KeyboardHook & Remapping"
Cohesion: 0.09
Nodes (5): KeyboardHook, HookProc, MSLLHOOKSTRUCT, POINT, WinEventDelegate

### Community 21 - "ComfortShortcutsWindow UI"
Cohesion: 0.09
Nodes (3): CmbActionType, CmbProfiles, ComfortShortcutsWindow

### Community 22 - "AiCookieManagerWindow"
Cohesion: 0.08
Nodes (20): CboProfiles, ChkFilterServiceDomain, TxtAccountName, TxtCookieData, TxtPassword, TxtServiceInfo, TxtStatus, Window (+12 more)

### Community 23 - "Volume & Audio OSD"
Cohesion: 0.07
Nodes (7): AudioDeviceOsdWindow, Instance, StatusOsdWindow, POINT, VolumeOsdWindow, Instance, WebAiToastWindow

### Community 24 - "ClipboardHistoryManager Storage"
Cohesion: 0.11
Nodes (3): ClipboardHistoryManager, FavoriteItems, Items

### Community 25 - "ComfortShortcutsWindow (25)"
Cohesion: 0.08
Nodes (35): BtnOpenScriptEditor, BtnPreviewVolumeOsd, BtnRecordMacro, PanelAudioControl, PanelAudioStepSize, PanelBlockKey, PanelChangeCase, PanelKeystrokeMacro (+27 more)

### Community 26 - "ConvertToolDialog (26)"
Cohesion: 0.08
Nodes (17): ConvertToolDialog, checkAlertWhenCompleted, checkAllCaps, checkAlt, checkCapsEarchWord, checkCapsFirstLetter, checkConvertClipboard, checkCtrl (+9 more)

### Community 27 - "OpenKey (27)"
Cohesion: 0.14
Nodes (29): checkHotKey(), EnsureClipRestoreThread(), FlushBatchInput(), handleMacro(), InsertKeyLength(), isClipboardAppActive(), isGameTypingActive(), isRemoteDesktopActive() (+21 more)

### Community 28 - "ClipboardWindow.xaml (28)"
Cohesion: 0.09
Nodes (6): BtnGroupFilterMenu, BtnPinAlwaysOnTop, RbModeFavorites, RbModeHistory, IsCompactMode, RadioButton

### Community 30 - "ClipboardAppsDialog (30)"
Cohesion: 0.09
Nodes (14): ClipboardAppsDialog, appList, btnAdd, btnDelete, btnTarget, checkAll, ClipboardAppsDialog::ClipboardAppsDialog(), countdownSeconds (+6 more)

### Community 31 - "ComfortShortcutModels (31)"
Cohesion: 0.11
Nodes (35): ComfortShortcutItem, ActionType, ActiveScope, AudioAction, AudioStepSize, Category, ChangeCaseMode, Id (+27 more)

### Community 32 - "README (32)"
Cohesion: 0.06
Nodes (36): Clipboard Injection & Protection, Custom Input Method (33 Actions), ModernKey GMTPC README, Macro System (Auto-Caps & CESU-8), ModernKey GMTPC, Numeric & Symbol Sequence Protection, Portable Mode (.portable), Tư Bình Trần Input Method (+28 more)

### Community 33 - "MacroManager (33)"
Cohesion: 0.14
Nodes (6): EngineTester, MacroManager, MacroList, MacroEntry, Replacement, Shortcut

### Community 34 - "msbuild (34)"
Cohesion: 0.06
Nodes (34): needs, permissions, runs-on, steps, outputs, runs-on, steps, env (+26 more)

### Community 35 - "MacroDialog (35)"
Cohesion: 0.08
Nodes (18): MacroDialog::fillData(), MacroDialog, displayMacroContent, displayMacroText, hAddButton, hAutoCaps, hMacroContent, hMacroName (+10 more)

### Community 36 - "AppDelegate (36)"
Cohesion: 0.12
Nodes (29): AppDelegate, -applicationDidFinishLaunching, -applicationShouldHandleReopenhasVisibleWindows, -applicationWillTerminate, -askPermission, -createStatusBarMenu, -fillData, -loadDefaultConfig (+21 more)

### Community 37 - "KeyCombinationDialog (37)"
Cohesion: 0.11
Nodes (17): ChkDistinguishLeftRight, ChkModAlt, ChkModCtrl, ChkModShift, ChkModWin, PnlDigitKeys, PnlFKeys, PnlMediaKeys (+9 more)

### Community 38 - "ClipboardWindow (38)"
Cohesion: 0.07
Nodes (19): BtnClearSearch, BtnClose, BtnCompactToggle, BtnFilterMenu, BtnMinimize, BtnQuickLookOpenExternal, BtnSequentialPasteToggle, BtnStickyNoteAction (+11 more)

### Community 39 - "VistaFolderBrowserDialog (39)"
Cohesion: 0.08
Nodes (5): VistaFolderBrowserDialog, FileOpenDialogRCW, IFileDialog, IFileOpenDialog, IShellItem

### Community 40 - "CustomInputMethodDialog (40)"
Cohesion: 0.11
Nodes (13): CustomInputMethodDialog::fillData(), CustomInputMethodDialog, btnAdd, btnDelete, btnLoadPreset, btnReplace, comboAction, comboPresets (+5 more)

### Community 41 - "AppDelegate (41)"
Cohesion: 0.11
Nodes (3): AppDelegate, -applicationDidFinishLaunching, -applicationWillTerminate

### Community 42 - "GoogleDriveSyncService (42)"
Cohesion: 0.19
Nodes (5): GoogleDriveSyncService, Instance, RemoteDriveFileMeta, Id, ModifiedTime

### Community 43 - "App.xaml (43)"
Cohesion: 0.09
Nodes (7): App, ClipboardHistory, CurrentMacroManager, CurrentSettings, CurrentTrayManager, MacroManager, SoundManager

### Community 44 - "BaseDialog (44)"
Cohesion: 0.09
Nodes (10): BaseDialog, BaseDialog::BaseDialog(), hDlg, hInstance, resId, BaseDialog::bringOnTop(), BaseDialog::closeDialog(), BaseDialog::getHwnd() (+2 more)

### Community 45 - "OpenKeyHelper (45)"
Cohesion: 0.22
Nodes (6): loadClipboardAppsData(), OpenKeyHelper::getVersionNumber(), getPortableConfigPath(), getPortablePath(), isPortableMode(), OpenKeyHelper

### Community 46 - "CustomInputMethodWindow (46)"
Cohesion: 0.11
Nodes (19): ActionName, DisplayKey, BtnAdd, BtnClose, BtnDelete, BtnLoadPreset, BtnReplace, BtnSave (+11 more)

### Community 47 - "SelectGroupDialog.xaml (47)"
Cohesion: 0.10
Nodes (17): CountText, DisplayName, BtnCancel, BtnOk, LstGroups, TxtGroupName, Window, SelectGroupDialog (+9 more)

### Community 48 - "SmartSwitchKey (48)"
Cohesion: 0.12
Nodes (13): startNewSession(), vTempOffEngine(), getAppInputMethodStatus(), getSmartSwitchKeySaveData(), isExcludedApp(), isGameApp(), setAppInputMethodStatus(), ClipboardRestoreWorker() (+5 more)

### Community 49 - "ClipboardWindow.xaml (49)"
Cohesion: 0.08
Nodes (4): BtnClearAllFooter, BtnDeleteItem, BtnMergeOptionsMenu, MnuToggleBlur

### Community 50 - "MacroRecorder (50)"
Cohesion: 0.13
Nodes (8): MacroRecorder, Instance, IsRecording, KBDLLHOOKSTRUCT, LowLevelProc, MSLLHOOKSTRUCT, POINT, RecordedCommands

### Community 51 - "Macro (51)"
Cohesion: 0.22
Nodes (22): addMacro(), convert(), deleteMacro(), getAllMacro(), hasMacro(), importEvKeyLines(), initMacroMap(), isEvKeyMarkerLine() (+14 more)

### Community 52 - "ConvertToolViewController (52)"
Cohesion: 0.12
Nodes (22): ConvertToolViewController, -fillData, -onAlertWhenCompleted, -onFromCodeSelected, -onMyTextFieldKeyChangecharacter, -onOKButton, -onReverseCode, -onSCommand (+14 more)

### Community 53 - "ClipboardWindow.xaml (53)"
Cohesion: 0.09
Nodes (5): BtnCopyDirect, BtnPasteDirect, BtnPasteKeystroke, BtnPastePlainText, CtxMenuMergeFiles

### Community 54 - "AboutDialog (54)"
Cohesion: 0.11
Nodes (4): AboutDialog, AboutDialog::AboutDialog(), hUpdateButton, AboutDialog::fillData()

### Community 55 - "ComfortShortcutsWindow (55)"
Cohesion: 0.08
Nodes (12): CmbActiveScope, CmbChangeCaseMode, CmbInsertTag, CmbMonitorAction, CmbMouseAction, CmbReplaceWithKey, CmbRunAddApp, CmbSystemAction (+4 more)

### Community 56 - "TypingStatsManager (56)"
Cohesion: 0.12
Nodes (12): TypingStatsManager, ActiveTypingMinutes, CurrentDateStr, CurrentWpm, HourlyKeystrokes, Instance, TodayEnglishWords, TodayKeystrokes (+4 more)

### Community 57 - "MacroViewController (57)"
Cohesion: 0.11
Nodes (13): MacroViewController, -controlTextDidChange, -numberOfRowsInTableView, -onAddMacro, -onAutoCapButton, -onDeleteMacro, -onExportToFile, -onLoadFromFile (+5 more)

### Community 58 - "App (58)"
Cohesion: 0.11
Nodes (22): IsDropDownOpen, Application, border, contentPresenter, ContentSite, DropDown, DropDownBorder, ItemBorder (+14 more)

### Community 60 - "VolumeOsdWindow (60)"
Cohesion: 0.11
Nodes (22): HorizontalBorder, MuteSlash, RootContainer, RootScaleTransform, TxtVerticalPercent, VerticalBorder, VerticalFillBar, VerticalMuteSlash (+14 more)

### Community 61 - "TextTransformWindow.xaml (61)"
Cohesion: 0.19
Nodes (6): TxtInfo, TxtPreview, Window, TextTransformWindow, TextBlock, TextBox

### Community 62 - "GoogleAuthService (62)"
Cohesion: 0.13
Nodes (11): GoogleAuthService, CurrentUser, CustomClientId, CustomClientSecret, Instance, IsLoggedIn, GoogleUserInfo, Email (+3 more)

### Community 64 - "MacroDialog (64)"
Cohesion: 0.17
Nodes (4): utf8ToWideString(), wideStringToUtf8(), clearMacro(), saveToFile()

### Community 65 - "SpellingCorrectionManager (65)"
Cohesion: 0.15
Nodes (5): EnglishDictionary, CustomWordCount, SpellingCorrectionManager, CorrectionCount, Instance

### Community 66 - "ClipboardWindow.xaml (66)"
Cohesion: 0.11
Nodes (6): BtnMaximize, ImgPreview, ImgQuickLookBody, LstClipboard, ListBox, Image

### Community 67 - "ComfortShortcutModels (67)"
Cohesion: 0.10
Nodes (16): TvShortcuts, ShortcutActionType, AudioControl, BlockKey, ChangeCase, ChangeLanguage, KeystrokeMacro, MonitorControl (+8 more)

### Community 68 - "ComfortShortcutsWindow (68)"
Cohesion: 0.10
Nodes (11): TxtKeyCombination, TxtLabel, TxtMacroKeystrokes, TxtOpenUrls, TxtPasteContent, TxtRunProgramPaths, TxtRunStartInFolder, TxtSearch (+3 more)

### Community 69 - "MainWindow (69)"
Cohesion: 0.12
Nodes (11): TxtClipboardStorageDir, TxtConvertInput, TxtConvertOutput, TxtGameModeKeyChar, TxtGoogleClientId, TxtMacroReplacement, TxtMacroShortcut, TxtQuickTextKeyChar (+3 more)

### Community 70 - "SystemTrayHelper (70)"
Cohesion: 0.17
Nodes (4): SystemTrayHelper::createPopupMenu(), loadTrayIcon(), SystemTrayHelper, WndProc()

### Community 71 - "OpenKeyUpdate (71)"
Cohesion: 0.11
Nodes (4): MainDialogProcess(), StartUpdate(), UpdateThreadFunction(), wWinMain()

### Community 73 - "StickyNoteWindow (73)"
Cohesion: 0.15
Nodes (9): BtnPinToggle, TxtCharCount, TxtContent, TxtTime, Window, StickyNoteWindow, Button, TextBlock (+1 more)

### Community 74 - "ClipboardItem (74)"
Cohesion: 0.15
Nodes (4): AppIconSource, FullImageSource, ImageSource, ThumbSource

### Community 75 - "GoogleDriveSyncService (75)"
Cohesion: 0.11
Nodes (17): GoogleAuthTokens, AccessToken, Email, ExpiresAt, Name, Picture, RefreshToken, GoogleSyncAction (+9 more)

### Community 76 - "OpenKeyManager (76)"
Cohesion: 0.16
Nodes (16): -onCheckNewVersion, -activeAppChanged, -onQuickConvert, -receiveSleepNote, -onConvertButton, OpenKeyManager, +checkNewVersioncallbackFunc, +getApplicationSupportFolder (+8 more)

### Community 78 - "EditMacroDialog (78)"
Cohesion: 0.16
Nodes (12): BtnCancel, BtnOk, TxtHeaderTitle, TxtReplacement, TxtShortcut, Window, EditMacroDialog, Replacement (+4 more)

### Community 81 - "VolumeController (81)"
Cohesion: 0.17
Nodes (4): IMMDevice, IMMDeviceCollection, IMMDeviceEnumerator, MMDeviceEnumeratorComObject

### Community 82 - "OpenKeyManager (82)"
Cohesion: 0.20
Nodes (3): MainControlDialog::onUpdateButton(), OpenKeyManager, _lastKeyCode

### Community 83 - "VolumeController (83)"
Cohesion: 0.23
Nodes (5): CoreAudioApi, IPropertyStore, PolicyConfigClient, PROPERTYKEY, PROPVARIANT

### Community 84 - "VietnameseEngine (84)"
Cohesion: 0.21
Nodes (6): InputMethod, Custom, SimpleTelex, Telex, TuBinhTran, Vni

### Community 85 - "Enums (85)"
Cohesion: 0.17
Nodes (11): CharsetConverter, Charset, BkpHcm1, BkpHcm2, TCVN3, Unicode, UnicodeCompound, VietwareF (+3 more)

### Community 86 - "ComfortShortcutsWindow (86)"
Cohesion: 0.17
Nodes (8): SliderBlurRadius, SliderPixelSize, Slider, SldAudioStepSize, SldVolumeOsdOpacity, SldVolumeOsdScale, SldWindowTransparency, Slider

### Community 87 - "CaretIndicatorWindow.xaml (87)"
Cohesion: 0.27
Nodes (4): CaretIndicatorWindow, GUITHREADINFO, POINT, RECT

### Community 88 - "ComfortShortcutsWindow (88)"
Cohesion: 0.18
Nodes (9): ChkPasteAsPlainText, ChkReplaceAlt, ChkReplaceCtrl, ChkReplaceShift, ChkReplaceWin, ChkRunSwitchAlreadyLaunched, ChkShortcutEnabled, ChkShowTextOnKeyboard (+1 more)

### Community 90 - "QuickInputDialog.xaml (90)"
Cohesion: 0.23
Nodes (7): TxtInput, TxtPrompt, Window, QuickInputDialog, InputText, TextBlock, TextBox

### Community 91 - "AboutViewController (91)"
Cohesion: 0.17
Nodes (7): AboutViewController, -onCheckUpdateOnStartup, -onFanPage, -onHomePage, -onLatestReleaseVersion, -viewDidLoad, +getBuildDate

### Community 93 - "DataType (93)"
Cohesion: 0.15
Nodes (12): vKeyEventState, KeyDown, KeyUp, MouseDown, MouseUp, vKeyInputType, vSimpleTelex1, vSimpleTelex2 (+4 more)

### Community 95 - "CustomInputRule (95)"
Cohesion: 0.31
Nodes (5): CustomInputRule, Action, ActionName, DisplayKey, Key

### Community 96 - "ViewController (96)"
Cohesion: 0.18
Nodes (8): +getTableCodes, -fillData, -initKey, -onRestart, -onTabButton, -showTab, -viewDidLoad, -viewWillAppear

### Community 97 - "GoogleDriveSyncService (97)"
Cohesion: 0.22
Nodes (9): GoogleSyncPackage, DeviceName, ExtraShortcutProfiles, MacroContent, MacroFileName, SettingsIni, ShortcutsJson, UpdatedAt (+1 more)

### Community 98 - "CaretIndicatorWindow (98)"
Cohesion: 0.25
Nodes (7): GlowEffect, IndicatorBorder, TxtLang, Window, Border, DropShadowEffect, TextBlock

### Community 99 - "Enums (99)"
Cohesion: 0.25
Nodes (8): SwitchKeyMode, AltShift, AltZ, CtrlShift, CtrlSpace, CtrlZ, Custom, WinSpace

### Community 102 - "StatusOsdWindow (102)"
Cohesion: 0.25
Nodes (7): OsdBorder, OsdShadow, TxtOsdStatus, Window, Border, DropShadowEffect, TextBlock

### Community 103 - "MyTextField (103)"
Cohesion: 0.25
Nodes (6): MyTextField, -becomeFirstResponder, -drawRect, -setTextByChar, -textDidChange, -textDidEndEditing

### Community 104 - "OpenKey (104)"
Cohesion: 0.29
Nodes (7): Byte, vKeyInit(), getMacroSaveData(), initSmartSwitchKey(), fileExists(), getExecuteFolderPath(), OpenKeyInit()

### Community 105 - "MacroDialog (105)"
Cohesion: 0.25
Nodes (6): getMacroTextPath(), MacroItemSort, content, text, wideContent, wideText

### Community 106 - "ModernKey (106)"
Cohesion: 0.29
Nodes (6): net472, Microsoft.Web.WebView2 (1.0.4314.35), System.Buffers (4.6.1), System.Memory (4.6.3), System.Runtime.CompilerServices.Unsafe (6.1.2), Microsoft.NET.Sdk

### Community 107 - "WebAiToastWindow (107)"
Cohesion: 0.33
Nodes (6): PbCountdown, TxtTimer, TxtTitle, Window, TextBlock, ProgressBar

### Community 108 - "DataType (108)"
Cohesion: 0.29
Nodes (7): HoolCodeState, vBreakWord, vDoNothing, vReplaceMaro, vRestore, vRestoreAndStartNewSession, vWillProcess

### Community 109 - "AudioDeviceOsdWindow (109)"
Cohesion: 0.33
Nodes (5): RootBorder, TxtDeviceName, Window, Border, TextBlock

### Community 111 - "ComfortShortcutManager (111)"
Cohesion: 0.33
Nodes (6): ActiveKeyReplacement, Alt, Ctrl, Shift, TargetVk, Win

### Community 113 - "MainWindow (113)"
Cohesion: 0.50
Nodes (4): CompactPanel, MainFooter, PnlAiNotice, Border

### Community 115 - "MainWindow (115)"
Cohesion: 0.67
Nodes (3): AiWebViewContainer, GridHourlyHeatmap, Grid

## Knowledge Gaps
- **586 isolated node(s):** `ComboBox`, `CheckBox`, `Id`, `ServiceKey`, `AccountName` (+581 more)
  These have ≤1 connection - possible missing edges or undocumented components. (Counts symbols only; 867 node(s) total have ≤1 connection when file, concept and rationale nodes are included.)
- **23 thin communities (<3 nodes) omitted from report** — run `graphify query` to explore isolated nodes.

## Suggested Questions
_Questions this graph is uniquely positioned to answer:_

- **Why does `AppSettings` connect `AppSettings & Configuration` to `Clipboard & Core Namespaces`, `MainWindow & WebView2 AI`, `ClipboardWindow Filtering`, `MacroQuickListWindow`, `MainWindow Settings & AI`, `ClipboardListener Win32 Hook`, `App Startup & Status OSD`, `KeyboardHook & Remapping`, `ComfortShortcutsWindow UI`, `ClipboardHistoryManager Storage`, `VietnameseEngine (29)`, `MacroManager (33)`, `App.xaml (43)`, `CustomInputMethodWindow (46)`, `SettingsManager (59)`, `MainWindow (69)`, `VietnameseEngine (84)`, `Enums (85)`, `Enums (99)`, `OpenKeySpelling (100)`?**
  _High betweenness centrality (0.153) - this node is a cross-community bridge._
- **Are the 3 inferred relationships involving `ClipboardWindow` (e.g. with `App.ShowClipboardWindow()` and `App.ToggleClipboardFavorites()`) actually correct?**
  _`ClipboardWindow` has 3 INFERRED edges - model-reasoned connections that need verification._
- **What connects `ComboBox`, `CheckBox`, `Id` to the rest of the system?**
  _586 weakly-connected nodes found - possible documentation gaps or missing edges._
- **Should `Clipboard & Core Namespaces` be split into smaller, more focused modules?**
  _Cohesion score 0.07919284218541786 - nodes in this community are weakly interconnected._
- **Why does `ClipboardWindow` connect `ClipboardWindow Filtering` to `Clipboard & Core Namespaces`, `AppSettings & Configuration`, `ClipboardWindow UI Bindings`, `ClipboardItem Visual Model`, `ClipboardListener Win32 Hook`, `EditClipboardDialog UI`, `App Startup & Status OSD`, `Volume & Audio OSD`, `ClipboardHistoryManager Storage`, `ClipboardWindow.xaml (28)`, `ClipboardWindow (38)`, `App.xaml (43)`, `ClipboardWindow.xaml (49)`, `ClipboardWindow.xaml (53)`, `ClipboardWindow.xaml (66)`, `StickyNoteWindow (73)`, `ClipboardItem (74)`, `GoogleDriveSyncService (75)`, `EditMacroDialog (78)`, `ClipboardWindow.xaml (80)`, `ComfortShortcutsWindow (86)`, `ClipboardHistoryManager (94)`, `ClipboardWindow.xaml (110)`, `ClipboardWindow.xaml (112)`?**
  _High betweenness centrality (0.136) - this node is a cross-community bridge._
- **Are the 6 inferred relationships involving `ClipboardItem` (e.g. with `ClipboardWindow.ExecutePasteSelected()` and `ClipboardHistoryManager.AddFiles()`) actually correct?**
  _`ClipboardItem` has 6 INFERRED edges - model-reasoned connections that need verification._
- **Should `AppSettings & Configuration` be split into smaller, more focused modules?**
  _Cohesion score 0.020202020202020204 - nodes in this community are weakly interconnected._