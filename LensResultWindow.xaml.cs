using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using Microsoft.Web.WebView2.Core;

namespace ModernKey
{
    public partial class LensResultWindow : Window
    {
        private const uint WDA_EXCLUDEFROMCAPTURE = 0x00000011;

        [DllImport("user32.dll")]
        private static extern bool SetWindowDisplayAffinity(IntPtr hwnd, uint dwAffinity);

        private bool _isWebViewReady;
        private bool _allowClose;
        private TaskCompletionSource<string> _pendingDownloadTcs;

        public LensResultWindow()
        {
            InitializeComponent();
            SourceInitialized += LensResultWindow_SourceInitialized;
            Closing += LensResultWindow_Closing;
        }

        private void LensResultWindow_SourceInitialized(object sender, EventArgs e)
        {
            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd != IntPtr.Zero)
                SetWindowDisplayAffinity(hwnd, WDA_EXCLUDEFROMCAPTURE);
        }

        private void LensResultWindow_Closing(object sender, CancelEventArgs e)
        {
            if (!_allowClose)
            {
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
            Action<int, string> onProgress)
        {
            if (onProgress != null) onProgress(35, "Đang kết nối Google Dịch Ảnh...");
            await EnsureWebViewAndNavigateAsync(targetUrl);

            if (onProgress != null) onProgress(55, "Đang tải ảnh lên Google...");
            bool injected = await InjectImageToGoogleTranslateAsync(base64Png);

            if (!injected)
            {
                ShowResultWindow();
                if (onProgress != null) onProgress(100, "Không tự nạp được ảnh, hãy dán (Ctrl+V) vào khung Web.");
                return false;
            }

            if (openInViewer)
            {
                if (onProgress != null) onProgress(75, "Đang chờ Google dịch & tải ảnh kết quả...");
                string savedImagePath = await WaitAndDownloadTranslatedImageAsync(onProgress);
                if (!string.IsNullOrEmpty(savedImagePath) && File.Exists(savedImagePath))
                {
                    if (onProgress != null) onProgress(100, "Hoàn tất! Đang mở bằng ứng dụng xem ảnh...");
                    Process.Start(new ProcessStartInfo(savedImagePath) { UseShellExecute = true });
                    return true;
                }

                ShowResultWindow();
                if (onProgress != null) onProgress(100, "Không tải được ảnh tự động, đã mở Cửa sổ Web.");
                return true;
            }

            ShowResultWindow();
            if (onProgress != null) onProgress(100, "Đã dịch xong trên Cửa sổ Web!");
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
                if (!IsLoaded)
                {
                    // Tạo HWND ẩn ngoài màn hình tạm thời để EnsureCoreWebView2Async hoạt động không nháy
                    double oldLeft = Left;
                    double oldTop = Top;
                    Left = -32000;
                    Top = -32000;
                    Show();
                    Hide();
                    Left = oldLeft;
                    Top = oldTop;
                }

                string userDataDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, ".portable", "webview2_lens");
                Directory.CreateDirectory(userDataDir);
                CoreWebView2Environment env = await CoreWebView2Environment.CreateAsync(null, userDataDir);
                await ResultWebView.EnsureCoreWebView2Async(env);
                ResultWebView.CoreWebView2.DownloadStarting += CoreWebView2_DownloadStarting;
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

        private void CoreWebView2_DownloadStarting(object sender, CoreWebView2DownloadStartingEventArgs e)
        {
            if (_pendingDownloadTcs == null) return;

            string tempDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, ".portable", "temp", "google lens");
            Directory.CreateDirectory(tempDir);

            string origExt = Path.GetExtension(e.ResultFilePath);
            if (string.IsNullOrWhiteSpace(origExt))
                origExt = ".png";

            string tempDownloadPath = Path.Combine(tempDir, "downloading_" + Guid.NewGuid().ToString("N") + origExt);
            e.ResultFilePath = tempDownloadPath;
            e.Handled = true;

            CoreWebView2DownloadOperation op = e.DownloadOperation;
            op.StateChanged += (s, args) =>
            {
                if (op.State == CoreWebView2DownloadState.Completed)
                {
                    try
                    {
                        string timeNoteName = DateTime.Now.ToString("yyyy-MM-dd HH.mm.ss");
                        string finalPath = Path.Combine(tempDir, timeNoteName + origExt);
                        int counter = 2;
                        while (File.Exists(finalPath))
                        {
                            finalPath = Path.Combine(tempDir, timeNoteName + " (" + counter + ")" + origExt);
                            counter++;
                        }

                        if (File.Exists(tempDownloadPath))
                            File.Move(tempDownloadPath, finalPath);

                        if (_pendingDownloadTcs != null)
                            _pendingDownloadTcs.TrySetResult(finalPath);
                    }
                    catch
                    {
                        if (_pendingDownloadTcs != null)
                            _pendingDownloadTcs.TrySetResult(tempDownloadPath);
                    }
                }
                else if (op.State == CoreWebView2DownloadState.Interrupted)
                {
                    if (_pendingDownloadTcs != null)
                        _pendingDownloadTcs.TrySetResult(null);
                }
            };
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

        private async Task<string> WaitAndDownloadTranslatedImageAsync(Action<int, string> onProgress)
        {
            string clickDownloadScript = @"
(function() {
    var btns = Array.from(document.querySelectorAll('button, a'));
    for (var i = 0; i < btns.length; i++) {
        var txt = (btns[i].innerText || btns[i].textContent || '').toLowerCase();
        var aria = (btns[i].getAttribute('aria-label') || '').toLowerCase();
        if (txt.indexOf('download translation') !== -1 ||
            txt.indexOf('tải bản dịch') !== -1 ||
            aria.indexOf('download translation') !== -1 ||
            aria.indexOf('tải bản dịch') !== -1) {
            if (!btns[i].disabled && btns[i].getAttribute('aria-disabled') !== 'true') {
                btns[i].click();
                return true;
            }
        }
    }
    return false;
})();";

            _pendingDownloadTcs = new TaskCompletionSource<string>();
            try
            {
                for (int attempt = 0; attempt < 24; attempt++)
                {
                    await Task.Delay(500);

                    string clicked = await ResultWebView.CoreWebView2.ExecuteScriptAsync(clickDownloadScript);
                    if (string.Equals(clicked, "true", StringComparison.OrdinalIgnoreCase))
                    {
                        if (onProgress != null) onProgress(90, "Đang lưu ảnh đã dịch...");
                        Task completed = await Task.WhenAny(_pendingDownloadTcs.Task, Task.Delay(6000));
                        if (completed == _pendingDownloadTcs.Task && !string.IsNullOrEmpty(_pendingDownloadTcs.Task.Result))
                            return _pendingDownloadTcs.Task.Result;
                        break;
                    }
                }
            }
            finally
            {
                _pendingDownloadTcs = null;
            }

            return null;
        }
    }
}
