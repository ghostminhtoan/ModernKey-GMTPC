using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using ModernKey.Core;

namespace ModernKey
{
    public partial class LiveTranslateOverlayWindow : Window
    {
        private const uint WDA_EXCLUDEFROMCAPTURE = 0x00000011;

        [DllImport("user32.dll")]
        private static extern bool SetWindowDisplayAffinity(IntPtr hwnd, uint dwAffinity);

        private sealed class LensPreferences
        {
            public string SourceLang { get; set; }
            public string TargetLang { get; set; }
            public string OutputMode { get; set; }
        }

        private static LensResultWindow _sharedResultWindow;
        private readonly string _prefsPath;
        private Rectangle? _lastSelectedRect;
        private bool _isBusy;
        private bool _sourceShowAll;
        private bool _targetShowAll;
        private bool _suppressSelectionChanged;
        private string _lastSourceCode = "auto";
        private string _lastTargetCode = "vi";
        private string _lastOutputMode = "viewer";

        public LiveTranslateOverlayWindow()
        {
            InitializeComponent();
            _prefsPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, ".portable", "lens_settings.json");
            LoadPreferences();

            _sourceShowAll = !IsInPreviewList(_lastSourceCode, true);
            _targetShowAll = !IsInPreviewList(_lastTargetCode, false);

            PopulateLanguageCombo(SourceLangComboBox, true, _sourceShowAll, _lastSourceCode);
            PopulateLanguageCombo(TargetLangComboBox, false, _targetShowAll, _lastTargetCode);
            SelectOutputMode(_lastOutputMode);

            SourceInitialized += LiveTranslateOverlayWindow_SourceInitialized;
            Closed += LiveTranslateOverlayWindow_Closed;

            if (_sharedResultWindow != null)
                ShowWebResultButton.Visibility = Visibility.Visible;
        }

        private void MoveToolbarButton_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ButtonState == MouseButtonState.Pressed)
            {
                e.Handled = true;
                DragMove();
            }
        }

        private void LiveTranslateOverlayWindow_SourceInitialized(object sender, EventArgs e)
        {
            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd != IntPtr.Zero)
                SetWindowDisplayAffinity(hwnd, WDA_EXCLUDEFROMCAPTURE);
        }

        private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ButtonState == MouseButtonState.Pressed)
                DragMove();
        }

        private static bool IsInPreviewList(string code, bool includeAuto)
        {
            List<TranslateLanguageOption> preview = GoogleTranslateLanguages.BuildList(includeAuto, false);
            foreach (TranslateLanguageOption opt in preview)
            {
                if (!opt.IsSeparator && !opt.IsShowAllTrigger &&
                    string.Equals(opt.Code, code, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        private void LoadPreferences()
        {
            try
            {
                if (!File.Exists(_prefsPath)) return;
                string json = File.ReadAllText(_prefsPath);
                JavaScriptSerializer serializer = new JavaScriptSerializer();
                LensPreferences prefs = serializer.Deserialize<LensPreferences>(json);
                if (prefs == null) return;

                if (!string.IsNullOrWhiteSpace(prefs.SourceLang)) _lastSourceCode = prefs.SourceLang;
                if (!string.IsNullOrWhiteSpace(prefs.TargetLang)) _lastTargetCode = prefs.TargetLang;
                if (!string.IsNullOrWhiteSpace(prefs.OutputMode)) _lastOutputMode = prefs.OutputMode;
            }
            catch
            {
                // Dùng mặc định nếu file cấu hình hỏng
            }
        }

        private void SavePreferences()
        {
            try
            {
                string dir = Path.GetDirectoryName(_prefsPath);
                if (!string.IsNullOrEmpty(dir))
                    Directory.CreateDirectory(dir);

                LensPreferences prefs = new LensPreferences
                {
                    SourceLang = _lastSourceCode,
                    TargetLang = _lastTargetCode,
                    OutputMode = _lastOutputMode
                };
                JavaScriptSerializer serializer = new JavaScriptSerializer();
                File.WriteAllText(_prefsPath, serializer.Serialize(prefs));
            }
            catch
            {
                // Bỏ qua lỗi ghi file
            }
        }

        private void SelectOutputMode(string modeTag)
        {
            _suppressSelectionChanged = true;
            try
            {
                for (int i = 0; i < OutputModeComboBox.Items.Count; i++)
                {
                    ComboBoxItem item = OutputModeComboBox.Items[i] as ComboBoxItem;
                    if (item != null && item.Tag != null &&
                        string.Equals(item.Tag.ToString(), modeTag, StringComparison.OrdinalIgnoreCase))
                    {
                        OutputModeComboBox.SelectedIndex = i;
                        return;
                    }
                }
                OutputModeComboBox.SelectedIndex = 0;
            }
            finally
            {
                _suppressSelectionChanged = false;
            }
        }

        private void PopulateLanguageCombo(ComboBox combo, bool includeAuto, bool showAll, string selectedCode)
        {
            _suppressSelectionChanged = true;
            try
            {
                List<TranslateLanguageOption> items = GoogleTranslateLanguages.BuildList(includeAuto, showAll);
                combo.ItemsSource = items;

                int targetIndex = 0;
                for (int i = 0; i < items.Count; i++)
                {
                    if (!items[i].IsSeparator && !items[i].IsShowAllTrigger &&
                        string.Equals(items[i].Code, selectedCode, StringComparison.OrdinalIgnoreCase))
                    {
                        targetIndex = i;
                        break;
                    }
                }
                combo.SelectedIndex = targetIndex;
            }
            finally
            {
                _suppressSelectionChanged = false;
            }
        }

        private void LangComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_suppressSelectionChanged) return;

            ComboBox combo = sender as ComboBox;
            if (combo == null) return;

            TranslateLanguageOption selected = combo.SelectedItem as TranslateLanguageOption;
            if (selected == null) return;

            bool isSource = ReferenceEquals(combo, SourceLangComboBox);
            string prevCode = isSource ? _lastSourceCode : _lastTargetCode;

            if (selected.IsSeparator)
            {
                PopulateLanguageCombo(combo, isSource, isSource ? _sourceShowAll : _targetShowAll, prevCode);
                return;
            }

            if (selected.IsShowAllTrigger)
            {
                if (isSource) _sourceShowAll = true;
                else _targetShowAll = true;

                PopulateLanguageCombo(combo, isSource, true, prevCode);
                combo.IsDropDownOpen = true;
                return;
            }

            if (isSource) _lastSourceCode = selected.Code;
            else _lastTargetCode = selected.Code;

            SavePreferences();
            UpdateProgress(0, "Đã lưu: " + _lastSourceCode + " → " + _lastTargetCode);
        }

        private void OutputModeComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_suppressSelectionChanged) return;
            _lastOutputMode = GetSelectedOutputMode();
            SavePreferences();
        }

        private async void SelectRegionButton_Click(object sender, RoutedEventArgs e)
        {
            if (_isBusy) return;

            bool resultWasVisible = _sharedResultWindow != null && _sharedResultWindow.IsVisible;
            if (resultWasVisible)
                _sharedResultWindow.Hide();
            Hide();
            await Task.Delay(140);

            RegionSelectorWindow selector = new RegionSelectorWindow();
            bool? ok = selector.ShowDialog();

            Show();
            Activate();

            if (ok == true && selector.SelectedScreenRect.HasValue)
            {
                _lastSelectedRect = selector.SelectedScreenRect.Value;
                RescanButton.Visibility = Visibility.Visible;
                await TranslateRectAsync(_lastSelectedRect.Value);
            }
            else
            {
                if (resultWasVisible && _sharedResultWindow != null)
                    _sharedResultWindow.ShowResultWindow();
                UpdateProgress(0, "Đã hủy chọn vùng.");
            }
        }

        private async void RescanButton_Click(object sender, RoutedEventArgs e)
        {
            if (_isBusy || !_lastSelectedRect.HasValue) return;
            await TranslateRectAsync(_lastSelectedRect.Value);
        }

        private async void PasteClipboardButton_Click(object sender, RoutedEventArgs e)
        {
            if (_isBusy) return;

            string base64Png = TryGetClipboardImageBase64();
            if (string.IsNullOrEmpty(base64Png))
            {
                UpdateProgress(0, "Clipboard hiện không có hình ảnh nào.");
                return;
            }

            await TranslateBase64Async(base64Png);
        }

        private async Task TranslateRectAsync(Rectangle captureRect)
        {
            // Ẩn tạm cả Toolbar và Cửa sổ Kết quả để chắc chắn 100% không bao giờ capture dính tool
            bool resultWasVisible = _sharedResultWindow != null && _sharedResultWindow.IsVisible;
            if (resultWasVisible)
                _sharedResultWindow.Hide();
            Hide();
            await Task.Delay(140);

            string base64Png;
            try
            {
                base64Png = await Task.Run(() =>
                {
                    using (Bitmap bmp = CaptureScreenRegion(captureRect))
                    using (MemoryStream ms = new MemoryStream())
                    {
                        bmp.Save(ms, ImageFormat.Png);
                        return Convert.ToBase64String(ms.ToArray());
                    }
                });
            }
            finally
            {
                Show();
                Activate();
            }

            UpdateProgress(15, "Đã chụp vùng màn hình...");
            await TranslateBase64Async(base64Png);
        }

        private async Task TranslateBase64Async(string base64Png)
        {
            _isBusy = true;
            SetActionButtonsEnabled(false);

            try
            {
                string sl = _lastSourceCode;
                string tl = _lastTargetCode;
                bool openInViewer = string.Equals(GetSelectedOutputMode(), "viewer", StringComparison.OrdinalIgnoreCase);

                if (_sharedResultWindow == null)
                    _sharedResultWindow = new LensResultWindow();

                string targetUrl = BuildTranslateUrl(sl, tl);
                await _sharedResultWindow.TranslateCapturedImageAsync(
                    targetUrl,
                    base64Png,
                    openInViewer,
                    (pct, msg) => Dispatcher.Invoke(() => UpdateProgress(pct, msg)));

                ShowWebResultButton.Visibility = Visibility.Visible;
            }
            catch (Exception ex)
            {
                UpdateProgress(0, "Lỗi: " + ex.Message);
            }
            finally
            {
                _isBusy = false;
                SetActionButtonsEnabled(true);
            }
        }

        private void SetActionButtonsEnabled(bool enabled)
        {
            SelectRegionButton.IsEnabled = enabled;
            PasteClipboardButton.IsEnabled = enabled;
            RescanButton.IsEnabled = enabled;
        }

        private static string TryGetClipboardImageBase64()
        {
            try
            {
                if (Clipboard.ContainsImage())
                {
                    BitmapSource source = Clipboard.GetImage();
                    if (source != null)
                    {
                        PngBitmapEncoder encoder = new PngBitmapEncoder();
                        encoder.Frames.Add(BitmapFrame.Create(source));
                        using (MemoryStream ms = new MemoryStream())
                        {
                            encoder.Save(ms);
                            return Convert.ToBase64String(ms.ToArray());
                        }
                    }
                }

                if (Clipboard.ContainsFileDropList())
                {
                    StringCollection files = Clipboard.GetFileDropList();
                    if (files != null && files.Count > 0)
                    {
                        string path = files[0];
                        if (!string.IsNullOrEmpty(path) && File.Exists(path))
                        {
                            using (System.Drawing.Image img = System.Drawing.Image.FromFile(path))
                            using (MemoryStream ms = new MemoryStream())
                            {
                                img.Save(ms, ImageFormat.Png);
                                return Convert.ToBase64String(ms.ToArray());
                            }
                        }
                    }
                }
            }
            catch
            {
                // Bỏ qua lỗi đọc clipboard
            }

            return null;
        }

        private void UpdateProgress(int percent, string status)
        {
            TranslateProgressBar.Value = percent;
            StatusTextBlock.Text = status;
        }

        private static string BuildTranslateUrl(string sl, string tl)
        {
            return "https://translate.google.com/?sl=" + Uri.EscapeDataString(sl) +
                   "&tl=" + Uri.EscapeDataString(tl) + "&op=images";
        }

        private static Bitmap CaptureScreenRegion(Rectangle rect)
        {
            Bitmap bmp = new Bitmap(rect.Width, rect.Height, PixelFormat.Format24bppRgb);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.CopyFromScreen(rect.Location, System.Drawing.Point.Empty, rect.Size);
            }
            return bmp;
        }

        private string GetSelectedOutputMode()
        {
            ComboBoxItem item = OutputModeComboBox.SelectedItem as ComboBoxItem;
            return item != null && item.Tag != null ? item.Tag.ToString() : "viewer";
        }

        private void ShowWebResultButton_Click(object sender, RoutedEventArgs e)
        {
            if (_sharedResultWindow != null)
                _sharedResultWindow.ShowResultWindow();
        }

        private void CloseButton_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }

        private void LiveTranslateOverlayWindow_Closed(object sender, EventArgs e)
        {
            // Không đóng _sharedResultWindow khi tắt Toolbar để người dùng tiếp tục xem/thao tác WebView
        }

        public static void CleanupSharedResultWindow()
        {
            if (_sharedResultWindow != null)
            {
                _sharedResultWindow.ForceCloseAndDispose();
                _sharedResultWindow = null;
            }
        }
    }
}
