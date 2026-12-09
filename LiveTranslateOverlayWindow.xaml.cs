using System;
using System.Collections.Generic;
using System.Diagnostics;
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
using Microsoft.Web.WebView2.Core;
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
        private bool _isWebViewReady;
        private bool _hasWebSession;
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
                string mode = GetSelectedOutputMode();

                // Ẩn WebView trước khi chụp để khung luôn ở trạng thái trong suốt sạch sẽ
                SetWebViewVisible(false);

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

                // 2. Luôn điều hướng lại URL sạch theo sl & tl để đảm bảo lần bấm sau không kẹt ảnh cũ
                string targetUrl = BuildTranslateUrl(sl, tl);
                StatusTextBlock.Text = "Đang kết nối " + targetUrl + " ...";
                await NavigateFreshGoogleTranslateAsync(targetUrl);

                // 3. Bơm ảnh vào input[type=file] của Google Translate Images
                StatusTextBlock.Text = "Đang gửi ảnh lên Google để dịch...";
                bool injected = await InjectImageToGoogleTranslateAsync(base64Png);
                _hasWebSession = true;

                if (!injected)
                {
                    SetWebViewVisible(true);
                    StatusTextBlock.Text = "Không tự nạp được ảnh vào trang, bạn có thể dán (Ctrl+V) trực tiếp.";
                    return;
                }

                if (string.Equals(mode, "viewer", StringComparison.OrdinalIgnoreCase))
                {
                    StatusTextBlock.Text = "Đang chờ ảnh kết quả từ Google để mở bằng App xem ảnh...";
                    string savedImagePath = await WaitAndSaveTranslatedImageAsync();
                    if (!string.IsNullOrEmpty(savedImagePath))
                    {
                        Process.Start(new ProcessStartInfo(savedImagePath) { UseShellExecute = true });
                        StatusTextBlock.Text = "Đã mở ảnh dịch bằng ứng dụng mặc định!";
                    }
                    else
                    {
                        SetWebViewVisible(true);
                        StatusTextBlock.Text = "Chưa lấy được file ảnh trực tiếp, đã mở chế độ Web tương tác.";
                    }
                }
                else
                {
                    SetWebViewVisible(true);
                    StatusTextBlock.Text = "Đã dịch xong (" + sl + " → " + tl + "). Bấm 'ẨN WEB (NGẮM)' để chụp vùng khác.";
                }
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

        private async Task NavigateFreshGoogleTranslateAsync(string targetUrl)
        {
            if (!_isWebViewReady)
            {
                string userDataDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, ".portable", "webview2_lens");
                Directory.CreateDirectory(userDataDir);
                CoreWebView2Environment env = await CoreWebView2Environment.CreateAsync(null, userDataDir);
                await LensWebView.EnsureCoreWebView2Async(env);
                _isWebViewReady = true;
            }

            TaskCompletionSource<bool> navDone = new TaskCompletionSource<bool>();
            EventHandler<CoreWebView2NavigationCompletedEventArgs> handler = null;
            handler = (s, args) =>
            {
                LensWebView.CoreWebView2.NavigationCompleted -= handler;
                navDone.TrySetResult(args.IsSuccess);
            };

            LensWebView.CoreWebView2.NavigationCompleted += handler;
            LensWebView.CoreWebView2.Navigate(targetUrl);
            await navDone.Task;
            await Task.Delay(700);
            await LensWebView.CoreWebView2.ExecuteScriptAsync(
                "var st=document.createElement('style');st.innerHTML='header,c-wiz>div:first-child>div:first-child>nav{display:none!important;}';document.head.appendChild(st);");
        }

        private async Task<bool> InjectImageToGoogleTranslateAsync(string base64Png)
        {
            string script = @"
(function() {
    try {
        var b64 = '" + base64Png + @"';
        var bin = atob(b64);
        var arr = new Uint8Array(bin.length);
        for (var i = 0; i < bin.length; i++) arr[i] = bin.charCodeAt(i);
        var file = new File([arr], 'capture.png', { type: 'image/png' });
        var inputs = document.querySelectorAll('input[type=""file""]');
        var targetInput = null;
        for (var j = 0; j < inputs.length; j++) {
            var acc = (inputs[j].getAttribute('accept') || '').toLowerCase();
            if (acc.indexOf('image') !== -1 || acc.indexOf('png') !== -1 || acc.indexOf('jpeg') !== -1) {
                targetInput = inputs[j];
                break;
            }
        }
        if (!targetInput && inputs.length > 0) {
            targetInput = inputs[inputs.length - 1];
        }
        if (!targetInput) return false;

        var dt = new DataTransfer();
        dt.items.add(file);
        targetInput.files = dt.files;
        targetInput.dispatchEvent(new Event('change', { bubbles: true }));
        return true;
    } catch (e) {
        return false;
    }
})();";

            for (int attempt = 0; attempt < 8; attempt++)
            {
                string result = await LensWebView.CoreWebView2.ExecuteScriptAsync(script);
                if (string.Equals(result, "true", StringComparison.OrdinalIgnoreCase))
                    return true;

                await Task.Delay(400);
            }

            return false;
        }

        private async Task<string> WaitAndSaveTranslatedImageAsync()
        {
            string fetchScript = @"
(async function() {
    var imgs = Array.from(document.querySelectorAll('img[src^=""blob:""]'));
    if (imgs.length === 0) return '';
    var target = imgs[imgs.length - 1];
    try {
        var resp = await fetch(target.src);
        var blob = await resp.blob();
        return await new Promise(function(resolve) {
            var reader = new FileReader();
            reader.onloadend = function() { resolve(reader.result || ''); };
            reader.readAsDataURL(blob);
        });
    } catch (e) {
        return '';
    }
})();";

            for (int attempt = 0; attempt < 25; attempt++)
            {
                await Task.Delay(500);
                string countStr = await LensWebView.CoreWebView2.ExecuteScriptAsync("document.querySelectorAll('img[src^=\"blob:\"]').length");
                int count;
                if (int.TryParse(countStr, out count) && count >= 2)
                {
                    string dataUrlJson = await LensWebView.CoreWebView2.ExecuteScriptAsync(fetchScript);
                    string dataUrl = UnquoteJsonString(dataUrlJson);
                    if (!string.IsNullOrEmpty(dataUrl))
                    {
                        int commaIdx = dataUrl.IndexOf(',');
                        if (commaIdx > 0)
                        {
                            byte[] bytes = Convert.FromBase64String(dataUrl.Substring(commaIdx + 1));
                            string cacheDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, ".portable", "lens_cache");
                            Directory.CreateDirectory(cacheDir);
                            string filePath = Path.Combine(cacheDir, "translated_" + DateTime.Now.ToString("yyyyMMdd_HHmmss_fff") + ".png");
                            File.WriteAllBytes(filePath, bytes);
                            return filePath;
                        }
                    }
                }
            }

            return null;
        }

        private static string UnquoteJsonString(string jsonStr)
        {
            if (string.IsNullOrEmpty(jsonStr) || jsonStr == "null") return string.Empty;
            if (jsonStr.Length >= 2 && jsonStr[0] == '"' && jsonStr[jsonStr.Length - 1] == '"')
                return jsonStr.Substring(1, jsonStr.Length - 2).Replace("\\/", "/");
            return jsonStr;
        }

        private void SetWebViewVisible(bool visible)
        {
            LensWebView.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
            if (_hasWebSession)
            {
                ToggleWebViewButton.Visibility = Visibility.Visible;
                ToggleWebViewButton.Content = visible ? "ẨN WEB (NGẮM)" : "XEM KẾT QUẢ";
            }
            else
            {
                ToggleWebViewButton.Visibility = Visibility.Collapsed;
            }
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

        private void ToggleWebViewButton_Click(object sender, RoutedEventArgs e)
        {
            bool currentlyVisible = LensWebView.Visibility == Visibility.Visible;
            SetWebViewVisible(!currentlyVisible);
            StatusTextBlock.Text = currentlyVisible
                ? "Đang ở chế độ ngắm trong suốt. Di chuyển khung rồi bấm BẮT ĐẦU hoặc bấm XEM KẾT QUẢ."
                : "Đang hiển thị lại kết quả Web.";
        }

        private void CloseButton_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }

        private void LiveTranslateOverlayWindow_Closed(object sender, EventArgs e)
        {
            try
            {
                LensWebView.Dispose();
            }
            catch
            {
                // Bỏ qua lỗi dispose WebView2 khi đóng cửa sổ
            }
        }
    }
}
