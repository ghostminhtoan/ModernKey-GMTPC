using System;
using System.Collections.Generic;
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

        private readonly string _prefsPath;
        private LensResultWindow _resultWindow;
        private bool _isBusy;
        private bool _sourceShowAll;
        private bool _targetShowAll;
        private bool _suppressSelectionChanged;
        private string _lastSourceCode = "auto";
        private string _lastTargetCode = "en";
        private string _lastOutputMode = "web";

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
            StatusTextBlock.Text = "Link dịch: " + BuildTranslateUrl(_lastSourceCode, _lastTargetCode);
        }

        private void OutputModeComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_suppressSelectionChanged) return;
            _lastOutputMode = GetSelectedOutputMode();
            SavePreferences();
        }

        private async void ToggleButton_Click(object sender, RoutedEventArgs e)
        {
            if (_isBusy) return;
            _isBusy = true;
            ToggleButton.IsEnabled = false;

            try
            {
                string sl = _lastSourceCode;
                string tl = _lastTargetCode;
                bool openInViewer = string.Equals(GetSelectedOutputMode(), "viewer", StringComparison.OrdinalIgnoreCase);

                // 1. Chụp ngầm vùng màn hình bên dưới khung trong suốt
                StatusTextBlock.Text = "Đang chụp vùng màn hình...";
                System.Drawing.Rectangle captureRect = GetCaptureRectangle();
                if (captureRect.Width < 20 || captureRect.Height < 20)
                {
                    StatusTextBlock.Text = "Khung quá nhỏ để chụp.";
                    return;
                }

                string base64Png = await Task.Run(() =>
                {
                    using (Bitmap bmp = CaptureScreenRegion(captureRect))
                    using (MemoryStream ms = new MemoryStream())
                    {
                        bmp.Save(ms, ImageFormat.Png);
                        return Convert.ToBase64String(ms.ToArray());
                    }
                });

                // 2. Đẩy sang cửa sổ kết quả riêng (AllowsTransparency=False) để tránh xung đột WebView2
                if (_resultWindow == null)
                    _resultWindow = new LensResultWindow();

                string targetUrl = BuildTranslateUrl(sl, tl);
                await _resultWindow.TranslateCapturedImageAsync(
                    targetUrl,
                    base64Png,
                    openInViewer,
                    msg => StatusTextBlock.Text = msg);

                ShowWebResultButton.Visibility = Visibility.Visible;
            }
            catch (Exception ex)
            {
                StatusTextBlock.Text = "Lỗi: " + ex.Message;
            }
            finally
            {
                _isBusy = false;
                ToggleButton.IsEnabled = true;
            }
        }

        private static string BuildTranslateUrl(string sl, string tl)
        {
            return "https://translate.google.com/?sl=" + Uri.EscapeDataString(sl) +
                   "&tl=" + Uri.EscapeDataString(tl) + "&op=images";
        }

        private System.Drawing.Rectangle GetCaptureRectangle()
        {
            PresentationSource source = PresentationSource.FromVisual(this);
            double dpiX = 1.0;
            double dpiY = 1.0;
            if (source != null && source.CompositionTarget != null)
            {
                dpiX = source.CompositionTarget.TransformToDevice.M11;
                dpiY = source.CompositionTarget.TransformToDevice.M22;
            }

            int x = (int)Math.Round(Left * dpiX);
            int y = (int)Math.Round((Top + 40) * dpiY);
            int w = (int)Math.Round(ActualWidth * dpiX);
            int h = (int)Math.Round(Math.Max(20, ActualHeight - 66) * dpiY);

            return new System.Drawing.Rectangle(x, y, w, h);
        }

        private static Bitmap CaptureScreenRegion(System.Drawing.Rectangle rect)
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
            return item != null && item.Tag != null ? item.Tag.ToString() : "web";
        }

        private void ShowWebResultButton_Click(object sender, RoutedEventArgs e)
        {
            if (_resultWindow != null)
                _resultWindow.ShowResultWindow();
        }

        private void CloseButton_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }

        private void LiveTranslateOverlayWindow_Closed(object sender, EventArgs e)
        {
            if (_resultWindow != null)
            {
                _resultWindow.ForceCloseAndDispose();
                _resultWindow = null;
            }
        }
    }
}
