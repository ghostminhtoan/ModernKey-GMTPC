using System;
using System.Collections;
using System.Drawing;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using ModernKey.Core;

namespace ModernKey
{
    public partial class LiveTranslateOverlayWindow : Window
    {
        private const uint WDA_EXCLUDEFROMCAPTURE = 0x00000011;

        [DllImport("user32.dll")]
        private static extern bool SetWindowDisplayAffinity(IntPtr hwnd, uint dwAffinity);

        private static readonly HttpClient TranslateHttp = new HttpClient
        {
            Timeout = TimeSpan.FromSeconds(10)
        };

        private readonly OcrMaterialManager _ocrManager = new OcrMaterialManager();
        private readonly DispatcherTimer _scanTimer;
        private CancellationTokenSource _cts;
        private bool _isRunning;
        private bool _isProcessing;
        private string _lastOcrText = string.Empty;

        public LiveTranslateOverlayWindow()
        {
            InitializeComponent();

            _scanTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(500)
            };
            _scanTimer.Tick += ScanTimer_Tick;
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

        private async void ToggleButton_Click(object sender, RoutedEventArgs e)
        {
            if (_isRunning)
            {
                StopLiveTranslate();
                return;
            }

            await StartLiveTranslateAsync();
        }

        private async Task StartLiveTranslateAsync()
        {
            string lang = GetSelectedLang();
            ToggleButton.IsEnabled = false;
            _cts = new CancellationTokenSource();

            try
            {
                if (!_ocrManager.IsMaterialReady(lang))
                {
                    StatusTextBlock.Text = "Đang tải OCR từ release material...";
                    bool ok = await _ocrManager.EnsureMaterialAsync(
                        lang,
                        msg => Dispatcher.Invoke(() => StatusTextBlock.Text = msg),
                        _cts.Token);

                    if (!ok)
                    {
                        StatusTextBlock.Text = "Không tải được dữ liệu OCR. Kiểm tra release material.";
                        return;
                    }
                }

                _isRunning = true;
                _lastOcrText = string.Empty;
                TranslatedTextBlock.Text = string.Empty;
                ToggleButton.Content = "DỪNG";
                ToggleButton.Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb(255, 145, 0));
                StatusTextBlock.Text = "Đang dịch thời gian thực (500ms/lần)...";
                _scanTimer.Start();
            }
            catch (OperationCanceledException)
            {
                StatusTextBlock.Text = "Đã hủy.";
            }
            catch (Exception ex)
            {
                StatusTextBlock.Text = "Lỗi: " + ex.Message;
            }
            finally
            {
                ToggleButton.IsEnabled = true;
            }
        }

        private void StopLiveTranslate()
        {
            _isRunning = false;
            _scanTimer.Stop();
            if (_cts != null)
            {
                _cts.Cancel();
                _cts.Dispose();
                _cts = null;
            }

            ToggleButton.Content = "BẮT ĐẦU";
            ToggleButton.Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0, 200, 83));
            StatusTextBlock.Text = "Đã dừng";
        }

        private async void ScanTimer_Tick(object sender, EventArgs e)
        {
            if (!_isRunning || _isProcessing) return;
            _isProcessing = true;

            try
            {
                System.Drawing.Rectangle captureRect = GetCaptureRectangle();
                if (captureRect.Width < 20 || captureRect.Height < 20)
                    return;

                string lang = GetSelectedLang();
                string ocrText = await Task.Run(() =>
                {
                    using (Bitmap bmp = CaptureScreenRegion(captureRect))
                    {
                        return _ocrManager.RecognizeText(bmp, lang);
                    }
                });

                if (string.IsNullOrWhiteSpace(ocrText) ||
                    string.Equals(ocrText, _lastOcrText, StringComparison.Ordinal))
                {
                    return;
                }

                _lastOcrText = ocrText;
                StatusTextBlock.Text = "Đang dịch...";

                string targetLang = GetSelectedTargetLang();
                string translated = await TranslateTextAsync(ocrText, targetLang);
                if (!string.IsNullOrWhiteSpace(translated))
                {
                    TranslatedTextBlock.Text = translated;
                    StatusTextBlock.Text = "Đã cập nhật lúc " + DateTime.Now.ToString("HH:mm:ss");
                }
            }
            catch (Exception ex)
            {
                StatusTextBlock.Text = "Lỗi OCR/Dịch: " + ex.Message;
            }
            finally
            {
                _isProcessing = false;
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
            int y = (int)Math.Round((Top + 38) * dpiY);
            int w = (int)Math.Round(ActualWidth * dpiX);
            int h = (int)Math.Round(Math.Max(20, ActualHeight - 64) * dpiY);

            return new System.Drawing.Rectangle(x, y, w, h);
        }

        private Bitmap CaptureScreenRegion(System.Drawing.Rectangle rect)
        {
            Bitmap bmp = new Bitmap(rect.Width, rect.Height, System.Drawing.Imaging.PixelFormat.Format24bppRgb);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.CopyFromScreen(rect.Location, System.Drawing.Point.Empty, rect.Size);
            }
            return bmp;
        }

        private static async Task<string> TranslateTextAsync(string text, string targetLang)
        {
            string url = "https://translate.googleapis.com/translate_a/single?client=gtx&sl=auto&tl=" +
                         Uri.EscapeDataString(targetLang) + "&dt=t&q=" +
                         Uri.EscapeDataString(text);

            string json = await TranslateHttp.GetStringAsync(url).ConfigureAwait(false);
            JavaScriptSerializer serializer = new JavaScriptSerializer();
            object parsed = serializer.DeserializeObject(json);

            object[] root = parsed as object[];
            if (root == null || root.Length == 0) return text;

            object[] sentences = root[0] as object[];
            if (sentences == null) return text;

            StringBuilder sb = new StringBuilder();
            foreach (object item in sentences)
            {
                object[] pair = item as object[];
                if (pair != null && pair.Length > 0 && pair[0] != null)
                    sb.Append(pair[0].ToString());
            }

            return sb.ToString().Trim();
        }

        private string GetSelectedLang()
        {
            ComboBoxItem item = LangComboBox.SelectedItem as ComboBoxItem;
            return item != null && item.Content != null ? item.Content.ToString() : "eng";
        }

        private string GetSelectedTargetLang()
        {
            ComboBoxItem item = TargetLangComboBox.SelectedItem as ComboBoxItem;
            return item != null && item.Content != null ? item.Content.ToString() : "vi";
        }

        private void CloseButton_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }

        private void LiveTranslateOverlayWindow_Closed(object sender, EventArgs e)
        {
            StopLiveTranslate();
            _ocrManager.Dispose();
        }
    }
}
