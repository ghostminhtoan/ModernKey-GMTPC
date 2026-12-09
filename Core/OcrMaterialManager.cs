using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Tesseract;

namespace ModernKey.Core
{
    /// <summary>
    /// Quản lý tài nguyên OCR (tessdata) tải theo nhu cầu từ GitHub Release "material"
    /// vào thư mục .portable\capture2text\ và chạy Tesseract OCR tốc độ cao trong RAM.
    /// </summary>
    public sealed class OcrMaterialManager : IDisposable
    {
        public const string MaterialReleaseUrl =
            "https://github.com/ghostminhtoan/ModernKey-GMTPC/releases/download/material/capture2text-tessdata.zip";

        private static readonly HttpClient HttpClient = new HttpClient
        {
            Timeout = TimeSpan.FromMinutes(3)
        };

        private readonly object _engineLock = new object();
        private readonly SemaphoreSlim _downloadLock = new SemaphoreSlim(1, 1);
        private TesseractEngine _cachedEngine;
        private string _cachedLang;
        private bool _disposed;

        public string PortableDir { get; }
        public string TessdataDir { get; }

        public OcrMaterialManager()
        {
            PortableDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, ".portable", "capture2text");
            TessdataDir = Path.Combine(PortableDir, "tessdata");
        }

        /// <summary>
        /// Kiểm tra dữ liệu OCR cho ngôn ngữ chỉ định đã sẵn sàng trong .portable\capture2text\ chưa.
        /// </summary>
        public bool IsMaterialReady(string lang = "eng")
        {
            if (string.IsNullOrWhiteSpace(lang)) lang = "eng";
            string trainedData = Path.Combine(TessdataDir, lang + ".traineddata");
            return File.Exists(trainedData);
        }

        /// <summary>
        /// Đảm bảo tài nguyên OCR đã được tải từ GitHub Release "material" về .portable\capture2text\.
        /// </summary>
        public async Task<bool> EnsureMaterialAsync(
            string lang = "eng",
            Action<string> onStatus = null,
            CancellationToken cancellationToken = default(CancellationToken))
        {
            if (IsMaterialReady(lang))
                return true;

            await _downloadLock.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                if (IsMaterialReady(lang))
                    return true;

                Directory.CreateDirectory(PortableDir);
                Directory.CreateDirectory(TessdataDir);

                string tempZip = Path.Combine(Path.GetTempPath(), "ghostkey_capture2text_" + Guid.NewGuid().ToString("N") + ".zip");
                try
                {
                    if (onStatus != null) onStatus("Đang tải dữ liệu OCR từ release material...");

                    using (HttpResponseMessage response = await HttpClient.GetAsync(MaterialReleaseUrl, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false))
                    {
                        response.EnsureSuccessStatusCode();
                        using (Stream remoteStream = await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                        using (FileStream localStream = new FileStream(tempZip, FileMode.Create, FileAccess.Write, FileShare.None, 81920, true))
                        {
                            await remoteStream.CopyToAsync(localStream, 81920, cancellationToken).ConfigureAwait(false);
                        }
                    }

                    if (onStatus != null) onStatus("Đang giải nén vào .portable\\capture2text\\...");
                    ExtractZipOverwrite(tempZip, PortableDir);

                    return IsMaterialReady(lang);
                }
                finally
                {
                    try
                    {
                        if (File.Exists(tempZip))
                            File.Delete(tempZip);
                    }
                    catch
                    {
                        // Bỏ qua lỗi dọn file tạm
                    }
                }
            }
            finally
            {
                _downloadLock.Release();
            }
        }

        /// <summary>
        /// Nhận diện chữ từ Bitmap (tiền xử lý phóng to + grayscale tương tự Capture2Text).
        /// </summary>
        public string RecognizeText(Bitmap sourceBitmap, string lang = "eng")
        {
            if (sourceBitmap == null) return string.Empty;
            if (!IsMaterialReady(lang)) return string.Empty;

            using (Bitmap processed = PreprocessForOcr(sourceBitmap))
            using (MemoryStream ms = new MemoryStream())
            {
                processed.Save(ms, System.Drawing.Imaging.ImageFormat.Png);
                byte[] pngBytes = ms.ToArray();

                lock (_engineLock)
                {
                    TesseractEngine engine = GetOrCreateEngine(lang);
                    using (Pix pix = Pix.LoadFromMemory(pngBytes))
                    using (Page page = engine.Process(pix))
                    {
                        string text = page.GetText();
                        return string.IsNullOrWhiteSpace(text) ? string.Empty : text.Trim();
                    }
                }
            }
        }

        private TesseractEngine GetOrCreateEngine(string lang)
        {
            if (_cachedEngine != null && string.Equals(_cachedLang, lang, StringComparison.OrdinalIgnoreCase))
                return _cachedEngine;

            if (_cachedEngine != null)
            {
                _cachedEngine.Dispose();
                _cachedEngine = null;
            }

            _cachedEngine = new TesseractEngine(TessdataDir, lang, EngineMode.Default);
            _cachedLang = lang;
            return _cachedEngine;
        }

        /// <summary>
        /// Phóng to 2x (nếu ảnh nhỏ) và chuyển sang ảnh xám để Tesseract đọc chữ màn hình sắc nét hơn.
        /// </summary>
        private static Bitmap PreprocessForOcr(Bitmap source)
        {
            int scale = (source.Width < 1200 && source.Height < 800) ? 2 : 1;
            int targetWidth = Math.Max(1, source.Width * scale);
            int targetHeight = Math.Max(1, source.Height * scale);

            Bitmap result = new Bitmap(targetWidth, targetHeight, PixelFormat.Format24bppRgb);
            using (Graphics g = Graphics.FromImage(result))
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.SmoothingMode = SmoothingMode.HighQuality;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;

                using (ImageAttributes attrs = new ImageAttributes())
                {
                    ColorMatrix grayMatrix = new ColorMatrix(new float[][]
                    {
                        new float[] { 0.299f, 0.299f, 0.299f, 0, 0 },
                        new float[] { 0.587f, 0.587f, 0.587f, 0, 0 },
                        new float[] { 0.114f, 0.114f, 0.114f, 0, 0 },
                        new float[] { 0,      0,      0,      1, 0 },
                        new float[] { 0,      0,      0,      0, 1 }
                    });
                    attrs.SetColorMatrix(grayMatrix);

                    g.DrawImage(
                        source,
                        new Rectangle(0, 0, targetWidth, targetHeight),
                        0, 0, source.Width, source.Height,
                        GraphicsUnit.Pixel,
                        attrs);
                }
            }

            return result;
        }

        private static void ExtractZipOverwrite(string zipPath, string destinationDir)
        {
            using (ZipArchive archive = ZipFile.OpenRead(zipPath))
            {
                foreach (ZipArchiveEntry entry in archive.Entries)
                {
                    string fullPath = Path.GetFullPath(Path.Combine(destinationDir, entry.FullName));
                    string destRoot = Path.GetFullPath(destinationDir);
                    if (!fullPath.StartsWith(destRoot, StringComparison.OrdinalIgnoreCase))
                        continue;

                    if (string.IsNullOrEmpty(entry.Name))
                    {
                        Directory.CreateDirectory(fullPath);
                        continue;
                    }

                    string parent = Path.GetDirectoryName(fullPath);
                    if (!string.IsNullOrEmpty(parent))
                        Directory.CreateDirectory(parent);

                    entry.ExtractToFile(fullPath, true);
                }
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;

            lock (_engineLock)
            {
                if (_cachedEngine != null)
                {
                    _cachedEngine.Dispose();
                    _cachedEngine = null;
                }
            }

            _downloadLock.Dispose();
        }
    }
}
