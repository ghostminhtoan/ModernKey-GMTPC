using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using Microsoft.Web.WebView2.Core;

namespace ModernKey
{
    public partial class LensResultWindow : Window
    {
        private bool _isWebViewReady;
        private bool _allowClose;

        public LensResultWindow()
        {
            InitializeComponent();
            Closing += LensResultWindow_Closing;
        }

        private void LensResultWindow_Closing(object sender, CancelEventArgs e)
        {
            if (!_allowClose)
            {
                // Ẩn thay vì hủy để giữ phiên WebView2 chạy nhanh cho lần dịch sau
                e.Cancel = true;
                Hide();
            }
        }

        public void ForceCloseAndDispose()
        {
            _allowClose = true;
            try
            {
                ResultWebView.Dispose();
            }
            catch
            {
                // Bỏ qua lỗi dispose WebView2
            }
            Close();
        }

        public async Task<bool> TranslateCapturedImageAsync(
            string targetUrl,
            string base64Png,
            bool openInViewer,
            Action<string> onStatus)
        {
            if (onStatus != null) onStatus("Đang kết nối Google Dịch Ảnh...");
            await EnsureWebViewAndNavigateAsync(targetUrl);

            if (onStatus != null) onStatus("Đang gửi ảnh lên Google để dịch...");
            bool injected = await InjectImageToGoogleTranslateAsync(base64Png);

            if (!injected)
            {
                ShowResultWindow();
                if (onStatus != null) onStatus("Không tự nạp được ảnh vào trang, bạn có thể dán (Ctrl+V) trực tiếp.");
                return false;
            }

            if (openInViewer)
            {
                if (onStatus != null) onStatus("Đang chờ ảnh kết quả từ Google để mở bằng App xem ảnh...");
                string savedImagePath = await WaitAndSaveTranslatedImageAsync();
                if (!string.IsNullOrEmpty(savedImagePath))
                {
                    Process.Start(new ProcessStartInfo(savedImagePath) { UseShellExecute = true });
                    if (onStatus != null) onStatus("Đã mở ảnh dịch bằng ứng dụng mặc định!");
                    return true;
                }

                ShowResultWindow();
                if (onStatus != null) onStatus("Chưa lấy được file ảnh trực tiếp, đã mở Cửa sổ Web riêng.");
                return true;
            }

            ShowResultWindow();
            if (onStatus != null) onStatus("Đã dịch xong! Bạn có thể thao tác trực tiếp trên Cửa sổ Web.");
            return true;
        }

        public void ShowResultWindow()
        {
            if (!IsVisible)
                Show();
            if (WindowState == WindowState.Minimized)
                WindowState = WindowState.Normal;
            Activate();
        }

        private async Task EnsureWebViewAndNavigateAsync(string targetUrl)
        {
            if (!_isWebViewReady)
            {
                // Phải đảm bảo HWND đã tạo trước khi EnsureCoreWebView2Async khi chạy ẩn
                if (!IsLoaded)
                {
                    Show();
                    Hide();
                }

                string userDataDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, ".portable", "webview2_lens");
                Directory.CreateDirectory(userDataDir);
                CoreWebView2Environment env = await CoreWebView2Environment.CreateAsync(null, userDataDir);
                await ResultWebView.EnsureCoreWebView2Async(env);
                _isWebViewReady = true;
            }

            TaskCompletionSource<bool> navDone = new TaskCompletionSource<bool>();
            EventHandler<CoreWebView2NavigationCompletedEventArgs> handler = null;
            handler = (s, args) =>
            {
                ResultWebView.CoreWebView2.NavigationCompleted -= handler;
                navDone.TrySetResult(args.IsSuccess);
            };

            ResultWebView.CoreWebView2.NavigationCompleted += handler;
            ResultWebView.CoreWebView2.Navigate(targetUrl);
            await navDone.Task;
            await Task.Delay(700);
            await ResultWebView.CoreWebView2.ExecuteScriptAsync(
                "var st=document.createElement('style');st.innerHTML='header{display:none!important;}';document.head.appendChild(st);");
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
                string result = await ResultWebView.CoreWebView2.ExecuteScriptAsync(script);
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
                string countStr = await ResultWebView.CoreWebView2.ExecuteScriptAsync("document.querySelectorAll('img[src^=\"blob:\"]').length");
                int count;
                if (int.TryParse(countStr, out count) && count >= 2)
                {
                    string dataUrlJson = await ResultWebView.CoreWebView2.ExecuteScriptAsync(fetchScript);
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
    }
}
