using System;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using Microsoft.Web.WebView2.Core;

namespace ModernKey.Core
{
    public static class SjclDecryptor
    {
        private static string _cachedSjclJs = null;
        private static readonly object _lock = new object();
        private static readonly JavaScriptSerializer _serializer = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };

        // Chuỗi SJCL minified nén bằng GZip Base64 (~11KB)
        private const string SjclGzBase64 = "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";

        public static string GetSjclJs()
        {
            if (_cachedSjclJs != null) return _cachedSjclJs;

            lock (_lock)
            {
                if (_cachedSjclJs != null) return _cachedSjclJs;

                try
                {
                    byte[] gzBytes = Convert.FromBase64String(SjclGzBase64);
                    using (var msIn = new MemoryStream(gzBytes))
                    using (var gz = new GZipStream(msIn, CompressionMode.Decompress))
                    using (var msOut = new MemoryStream())
                    {
                        gz.CopyTo(msOut);
                        _cachedSjclJs = Encoding.UTF8.GetString(msOut.ToArray());
                    }
                }
                catch (Exception ex)
                {
                    _cachedSjclJs = "/* Error decompressing SJCL: " + ex.Message + " */";
                }

                return _cachedSjclJs;
            }
        }

        public static bool IsCkzEncrypted(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return false;
            string trimmed = raw.Trim();
            if (!trimmed.StartsWith("{") || !trimmed.EndsWith("}")) return false;

            return trimmed.Contains("\"iv\"") &&
                   trimmed.Contains("\"ct\"") &&
                   (trimmed.Contains("\"mode\"") || trimmed.Contains("\"cipher\""));
        }

        public static async Task<(bool Success, string Result, string Error)> DecryptAsync(CoreWebView2 coreWv, string encryptedJson, string password)
        {
            if (coreWv == null)
            {
                return (false, null, "WebView2 Core chưa sẵn sàng.");
            }

            if (string.IsNullOrEmpty(encryptedJson))
            {
                return (false, null, "Dữ liệu mã hóa rỗng.");
            }

            try
            {
                string sjclCode = GetSjclJs();
                string safeEncrypted = _serializer.Serialize(encryptedJson);
                string safePassword = _serializer.Serialize(password ?? string.Empty);

                string evalScript = @"(function() {
                    try {
                        " + sjclCode + @"
                        var enc = " + safeEncrypted + @";
                        var pwd = " + safePassword + @";
                        var decrypted = sjcl.decrypt(pwd, enc);
                        return JSON.stringify({ success: true, data: decrypted });
                    } catch(e) {
                        return JSON.stringify({ success: false, error: e.message || String(e) });
                    }
                })();";

                string rawResult = await coreWv.ExecuteScriptAsync(evalScript);
                if (string.IsNullOrEmpty(rawResult))
                {
                    return (false, null, "Không nhận được phản hồi từ JavaScript engine.");
                }

                // WebView2 trả về chuỗi JSON bọc trong string (hoặc raw JSON string)
                string unescaped = rawResult;
                if (unescaped.StartsWith("\"") && unescaped.EndsWith("\""))
                {
                    try
                    {
                        unescaped = _serializer.Deserialize<string>(rawResult);
                    }
                    catch { }
                }

                var dict = _serializer.Deserialize<System.Collections.Generic.Dictionary<string, object>>(unescaped);
                if (dict != null && dict.ContainsKey("success") && Convert.ToBoolean(dict["success"]))
                {
                    string data = dict.ContainsKey("data") ? dict["data"]?.ToString() : string.Empty;
                    return (true, data, null);
                }
                else
                {
                    string err = dict != null && dict.ContainsKey("error") ? dict["error"]?.ToString() : "Mật khẩu không đúng hoặc tệp .ckz bị hỏng.";
                    return (false, null, err);
                }
            }
            catch (Exception ex)
            {
                return (false, null, ex.Message);
            }
        }
    }
}
