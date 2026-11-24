using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using ModernKey.Config;
using ModernKey.Core;

namespace ModernKey
{
    public class AiCookieProfile
    {
        public string Id { get; set; } = Guid.NewGuid().ToString("N");
        public string ServiceKey { get; set; } = string.Empty;
        public string AccountName { get; set; } = string.Empty;
        public string RawCookies { get; set; } = string.Empty;
        public DateTime UpdatedAt { get; set; } = DateTime.Now;

        public override string ToString()
        {
            return string.IsNullOrEmpty(AccountName) ? "(Chưa đặt tên)" : AccountName;
        }
    }

    public partial class AiCookieManagerWindow : Window
    {
        private readonly WebView2 _targetWv;
        private readonly string _serviceName;
        private readonly string _serviceUrl;
        private readonly string _serviceKey;
        private readonly string _defaultDomain;
        private readonly JavaScriptSerializer _serializer = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };

        private List<AiCookieProfile> _allProfiles = new List<AiCookieProfile>();
        private bool _isLoadingProfiles = false;

        public AiCookieManagerWindow(WebView2 targetWv, string serviceName, string serviceUrl)
        {
            InitializeComponent();

            _targetWv = targetWv;
            _serviceName = serviceName ?? "AI Workspace";
            _serviceUrl = string.IsNullOrEmpty(serviceUrl) ? "https://gemini.google.com/app" : serviceUrl;
            _serviceKey = GetServiceKey(_serviceUrl);
            _defaultDomain = GetDefaultDomain(_serviceUrl);

            TxtServiceInfo.Text = $"[DỊCH VỤ: {_serviceName.ToUpper()} // DOMAIN MẶC ĐỊNH: {_defaultDomain}]";

            LoadProfiles();
        }

        private string GetServiceKey(string url)
        {
            if (string.IsNullOrEmpty(url)) return "gemini";
            string lower = url.ToLowerInvariant();
            if (lower.Contains("gemini")) return "gemini";
            if (lower.Contains("chatgpt")) return "chatgpt";
            if (lower.Contains("deepseek")) return "deepseek";
            if (lower.Contains("claude")) return "claude";
            if (lower.Contains("qwen")) return "qwen";
            if (lower.Contains("lens")) return "lens";
            if (lower.Contains("translate")) return "translate";
            return "general";
        }

        private string GetDefaultDomain(string url)
        {
            if (string.IsNullOrEmpty(url)) return ".google.com";
            string lower = url.ToLowerInvariant();
            if (lower.Contains("gemini") || lower.Contains("google")) return ".google.com";
            if (lower.Contains("chatgpt") || lower.Contains("openai")) return ".chatgpt.com";
            if (lower.Contains("deepseek")) return ".deepseek.com";
            if (lower.Contains("claude")) return ".claude.ai";
            if (lower.Contains("qwen")) return ".qwen.com";

            try
            {
                var uri = new Uri(url);
                return "." + uri.Host.TrimStart('.');
            }
            catch
            {
                return ".google.com";
            }
        }

        private string GetProfilesFilePath()
        {
            return Path.Combine(SettingsManager.GetConfigDirectory(), "ai_cookie_profiles.json");
        }

        private void LoadProfiles()
        {
            _isLoadingProfiles = true;
            try
            {
                _allProfiles.Clear();
                string path = GetProfilesFilePath();
                if (File.Exists(path))
                {
                    string json = File.ReadAllText(path, Encoding.UTF8);
                    if (!string.IsNullOrWhiteSpace(json))
                    {
                        var list = _serializer.Deserialize<List<AiCookieProfile>>(json);
                        if (list != null)
                        {
                            _allProfiles = list;
                        }
                    }
                }

                var currentServiceProfiles = _allProfiles
                    .Where(p => string.Equals(p.ServiceKey, _serviceKey, StringComparison.OrdinalIgnoreCase))
                    .OrderByDescending(p => p.UpdatedAt)
                    .ToList();

                CboProfiles.Items.Clear();
                CboProfiles.Items.Add(new ComboBoxItem { Content = "-- Chọn hoặc Nhập mới --", Tag = null });

                foreach (var profile in currentServiceProfiles)
                {
                    CboProfiles.Items.Add(new ComboBoxItem { Content = profile.AccountName, Tag = profile });
                }

                CboProfiles.SelectedIndex = currentServiceProfiles.Count > 0 ? 1 : 0;
            }
            catch (Exception ex)
            {
                Debug.WriteLine("LoadProfiles error: " + ex.Message);
            }
            finally
            {
                _isLoadingProfiles = false;
            }
        }

        private void SaveAllProfilesToDisk()
        {
            try
            {
                string path = GetProfilesFilePath();
                string dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                {
                    Directory.CreateDirectory(dir);
                }

                string json = _serializer.Serialize(_allProfiles);
                File.WriteAllText(path, json, Encoding.UTF8);
            }
            catch (Exception ex)
            {
                Debug.WriteLine("SaveAllProfilesToDisk error: " + ex.Message);
            }
        }

        private void CboProfiles_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isLoadingProfiles) return;

            if (CboProfiles.SelectedItem is ComboBoxItem item && item.Tag is AiCookieProfile profile)
            {
                TxtAccountName.Text = profile.AccountName;
                TxtCookieData.Text = profile.RawCookies;
                TxtStatus.Text = $"✓ Đã nạp dữ liệu tài khoản '{profile.AccountName}'. Bấm 'ÁP DỤNG & ĐĂNG NHẬP' để kích hoạt.";
            }
            else
            {
                TxtAccountName.Text = string.Empty;
                TxtCookieData.Text = string.Empty;
                TxtStatus.Text = "💡 Dán dữ liệu Cookie vào khung dưới và bấm 'LƯU PROFILE' hoặc 'ÁP DỤNG & ĐĂNG NHẬP'.";
            }
        }

        private void BtnSaveProfile_Click(object sender, RoutedEventArgs e)
        {
            string accName = TxtAccountName?.Text?.Trim();
            string cookieData = TxtCookieData?.Text?.Trim();

            if (string.IsNullOrEmpty(accName))
            {
                MessageBox.Show("Vui lòng nhập tên tài khoản gợi nhớ (ví dụ: Google Chính, Acc Phụ 1...)", "Thông báo", MessageBoxButton.OK, MessageBoxImage.Warning);
                TxtAccountName?.Focus();
                return;
            }

            if (string.IsNullOrEmpty(cookieData))
            {
                MessageBox.Show("Vui lòng dán dữ liệu Cookie vào khung dưới trước khi lưu!", "Thông báo", MessageBoxButton.OK, MessageBoxImage.Warning);
                TxtCookieData?.Focus();
                return;
            }

            // Tìm xem đã có profile nào cùng tên trong dịch vụ này chưa
            var existing = _allProfiles.FirstOrDefault(p =>
                string.Equals(p.ServiceKey, _serviceKey, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(p.AccountName, accName, StringComparison.OrdinalIgnoreCase));

            if (existing != null)
            {
                existing.RawCookies = cookieData;
                existing.UpdatedAt = DateTime.Now;
            }
            else
            {
                _allProfiles.Add(new AiCookieProfile
                {
                    ServiceKey = _serviceKey,
                    AccountName = accName,
                    RawCookies = cookieData,
                    UpdatedAt = DateTime.Now
                });
            }

            SaveAllProfilesToDisk();
            LoadProfiles();

            // Chọn lại item vừa lưu
            for (int i = 0; i < CboProfiles.Items.Count; i++)
            {
                if (CboProfiles.Items[i] is ComboBoxItem cbi && cbi.Tag is AiCookieProfile p && p.AccountName == accName)
                {
                    CboProfiles.SelectedIndex = i;
                    break;
                }
            }

            TxtStatus.Text = $"✓ Đã lưu thành công tài khoản '{accName}' vào danh sách!";
            MessageBox.Show($"Đã lưu tài khoản '{accName}' thành công!", "Thông báo", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        private void BtnDeleteProfile_Click(object sender, RoutedEventArgs e)
        {
            if (CboProfiles.SelectedItem is ComboBoxItem item && item.Tag is AiCookieProfile profile)
            {
                var confirm = MessageBox.Show($"Bạn có chắc chắn muốn xóa tài khoản '{profile.AccountName}' khỏi danh sách không?", "Xác nhận xóa", MessageBoxButton.YesNo, MessageBoxImage.Question);
                if (confirm == MessageBoxResult.Yes)
                {
                    _allProfiles.Remove(profile);
                    SaveAllProfilesToDisk();
                    LoadProfiles();
                    TxtAccountName.Text = string.Empty;
                    TxtCookieData.Text = string.Empty;
                    TxtStatus.Text = "✓ Đã xóa tài khoản khỏi danh sách.";
                }
            }
            else
            {
                MessageBox.Show("Vui lòng chọn một tài khoản trong danh sách để xóa!", "Thông báo", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private async void BtnOpenFile_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var ofd = new OpenFileDialog
                {
                    Title = "Chọn tệp sao lưu Cookie (.ckz, .json, .txt)",
                    Filter = "Tệp Cookie (*.ckz;*.json;*.txt)|*.ckz;*.json;*.txt|Tất cả tệp (*.*)|*.*",
                    CheckFileExists = true
                };

                if (ofd.ShowDialog() == true)
                {
                    string content = File.ReadAllText(ofd.FileName, Encoding.UTF8)?.Trim();
                    if (string.IsNullOrEmpty(content))
                    {
                        MessageBox.Show("Tệp đã chọn rỗng!", "Thông báo", MessageBoxButton.OK, MessageBoxImage.Warning);
                        return;
                    }

                    // Tự động gán tên tài khoản dựa trên tên file nếu chưa có
                    string fileNameNoExt = Path.GetFileNameWithoutExtension(ofd.FileName);
                    if (string.IsNullOrEmpty(TxtAccountName?.Text))
                    {
                        TxtAccountName.Text = fileNameNoExt;
                    }

                    // Kiểm tra xem có phải file .ckz mã hóa SJCL không
                    if (SjclDecryptor.IsCkzEncrypted(content) || ofd.FileName.EndsWith(".ckz", StringComparison.OrdinalIgnoreCase))
                    {
                        TxtCookieData.Text = content;
                        string pwd = TxtPassword?.Text?.Trim() ?? "1111";
                        TxtStatus.Text = "⏳ Đang giải mã tệp .ckz bằng mật khẩu...";

                        var (success, decrypted, error) = await SjclDecryptor.DecryptAsync(_targetWv.CoreWebView2, content, pwd);
                        if (success && !string.IsNullOrEmpty(decrypted))
                        {
                            TxtCookieData.Text = decrypted;
                            AnalyzeAndReportDecrypted(decrypted);
                            MessageBox.Show($"✓ Đã giải mã thành công tệp .ckz bằng mật khẩu '{pwd}'!\nBấm 'ÁP DỤNG & ĐĂNG NHẬP' để kích hoạt vào {_serviceName}.", "Thành công", MessageBoxButton.OK, MessageBoxImage.Information);
                        }
                        else
                        {
                            TxtStatus.Text = $"⚠ Lỗi giải mã: {error}. Vui lòng kiểm tra lại ô 'MẬT KHẨU .CKZ' và bấm '🔓 GIẢI MÃ .CKZ'.";
                            MessageBox.Show($"Không thể giải mã tệp .ckz với mật khẩu '{pwd}'!\nChi tiết: {error}\n\nVui lòng nhập đúng mật khẩu vào ô 'MẬT KHẨU .CKZ' và bấm '🔓 GIẢI MÃ .CKZ'.", "Lỗi mật khẩu", MessageBoxButton.OK, MessageBoxImage.Warning);
                        }
                    }
                    else
                    {
                        TxtCookieData.Text = content;
                        TxtStatus.Text = $"✓ Đã mở tệp '{Path.GetFileName(ofd.FileName)}'.";
                    }
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show("Lỗi khi mở tệp: " + ex.Message, "Lỗi", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private async void BtnDecrypt_Click(object sender, RoutedEventArgs e)
        {
            string raw = TxtCookieData?.Text?.Trim();
            if (string.IsNullOrEmpty(raw))
            {
                MessageBox.Show("Vui lòng dán nội dung tệp .ckz vào khung trước khi giải mã!", "Thông báo", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (!SjclDecryptor.IsCkzEncrypted(raw))
            {
                MessageBox.Show("Dữ liệu hiện tại không phải định dạng mã hóa SJCL (.ckz)!", "Thông báo", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            string pwd = TxtPassword?.Text?.Trim() ?? "1111";
            TxtStatus.Text = "⏳ Đang giải mã...";

            var (success, decrypted, error) = await SjclDecryptor.DecryptAsync(_targetWv.CoreWebView2, raw, pwd);
            if (success && !string.IsNullOrEmpty(decrypted))
            {
                TxtCookieData.Text = decrypted;
                AnalyzeAndReportDecrypted(decrypted);
                MessageBox.Show($"✓ Đã giải mã thành công tệp .ckz với mật khẩu '{pwd}'!", "Thành công", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            else
            {
                TxtStatus.Text = $"⚠ Lỗi giải mã: {error}. Kiểm tra lại mật khẩu.";
                MessageBox.Show($"Giải mã thất bại: {error}\nVui lòng kiểm tra lại mật khẩu trong ô 'MẬT KHẨU .CKZ'.", "Lỗi", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void AnalyzeAndReportDecrypted(string json)
        {
            try
            {
                if (json.StartsWith("["))
                {
                    var list = _serializer.Deserialize<List<Dictionary<string, object>>>(json);
                    if (list != null)
                    {
                        string primaryDomain = _defaultDomain.TrimStart('.').ToLowerInvariant();
                        string serviceKey = _serviceKey.ToLowerInvariant();
                        if (serviceKey == "gemini") serviceKey = "google";

                        int matchCount = list.Count(c =>
                        {
                            string d = c.ContainsKey("domain") ? c["domain"]?.ToString()?.ToLowerInvariant() : "";
                            return !string.IsNullOrEmpty(d) && (d.Contains(serviceKey) || d.Contains(primaryDomain));
                        });

                        TxtStatus.Text = $"✓ Giải mã thành công: {list.Count:N0} Cookie (có {matchCount:N0} cookie khớp với {_serviceName})! Bấm 'ÁP DỤNG & ĐĂNG NHẬP' để kích hoạt.";
                    }
                }
            }
            catch { }
        }

        private void TxtCookieData_TextChanged(object sender, TextChangedEventArgs e)
        {
            string text = TxtCookieData?.Text?.Trim() ?? string.Empty;
            if (string.IsNullOrEmpty(text)) return;

            if (SjclDecryptor.IsCkzEncrypted(text))
            {
                TxtStatus.Text = "🔐 Định dạng phát hiện: Tệp Cookie mã hóa SJCL (.ckz). Nhấn '🔓 GIẢI MÃ .CKZ' hoặc 'ÁP DỤNG' để tự động giải mã với mật khẩu.";
            }
            else if (text.StartsWith("["))
            {
                TxtStatus.Text = "🔍 Định dạng phát hiện: JSON Array (Cookie-Editor / EditThisCookie).";
            }
            else if (text.Contains("="))
            {
                TxtStatus.Text = "🔍 Định dạng phát hiện: Chuỗi Header / Key=Value.";
            }
        }

        private async void BtnApply_Click(object sender, RoutedEventArgs e)
        {
            string raw = TxtCookieData?.Text?.Trim();
            if (string.IsNullOrEmpty(raw))
            {
                MessageBox.Show("Vui lòng dán dữ liệu Cookie vào khung trước khi áp dụng!", "Thông báo", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (_targetWv?.CoreWebView2 == null)
            {
                MessageBox.Show("AI Workspace WebView2 chưa sẵn sàng!", "Lỗi", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            // Nếu dữ liệu đang ở dạng mã hóa .ckz thì tự động giải mã trước
            if (SjclDecryptor.IsCkzEncrypted(raw))
            {
                string pwd = TxtPassword?.Text?.Trim() ?? "1111";
                TxtStatus.Text = "⏳ Đang tự động giải mã tệp .ckz trước khi nạp...";
                var (ok, dec, err) = await SjclDecryptor.DecryptAsync(_targetWv.CoreWebView2, raw, pwd);
                if (ok && !string.IsNullOrEmpty(dec))
                {
                    raw = dec;
                    TxtCookieData.Text = dec;
                }
                else
                {
                    MessageBox.Show($"Không thể giải mã tệp .ckz với mật khẩu '{pwd}'!\nChi tiết: {err}\nVui lòng kiểm tra lại mật khẩu.", "Lỗi giải mã", MessageBoxButton.OK, MessageBoxImage.Error);
                    return;
                }
            }

            try
            {
                var cookieManager = _targetWv.CoreWebView2.CookieManager;
                int count = 0;

                // TH1: Dạng JSON Array (từ Cookie-Editor, EditThisCookie, storage export, hoặc .ckz đã giải mã)
                if (raw.StartsWith("["))
                {
                    var list = _serializer.Deserialize<List<Dictionary<string, object>>>(raw);
                    if (list != null)
                    {
                        bool filterByDomain = ChkFilterServiceDomain != null && ChkFilterServiceDomain.IsChecked == true;
                        string primaryDomain = _defaultDomain.TrimStart('.').ToLowerInvariant();
                        string serviceKey = _serviceKey.ToLowerInvariant();
                        if (serviceKey == "gemini") serviceKey = "google";

                        var matchedList = list.Where(item =>
                        {
                            string d = item.ContainsKey("domain") ? item["domain"]?.ToString()?.ToLowerInvariant() : "";
                            if (string.IsNullOrEmpty(d)) return true;
                            return d.Contains(serviceKey) || d.Contains(primaryDomain);
                        }).ToList();

                        var targetList = (filterByDomain && matchedList.Count > 0) ? matchedList : list;

                        foreach (var item in targetList)
                        {
                            string name = item.ContainsKey("name") ? item["name"]?.ToString() : null;
                            string val = item.ContainsKey("value") ? item["value"]?.ToString() : null;
                            if (string.IsNullOrEmpty(name)) continue;

                            string domain = item.ContainsKey("domain") ? item["domain"]?.ToString() : _defaultDomain;
                            if (string.IsNullOrEmpty(domain)) domain = _defaultDomain;

                            string path = item.ContainsKey("path") ? item["path"]?.ToString() : "/";
                            if (string.IsNullOrEmpty(path)) path = "/";

                            bool isSecure = true;
                            if (item.ContainsKey("secure") && item["secure"] != null)
                            {
                                bool.TryParse(item["secure"].ToString(), out isSecure);
                            }

                            bool isHttpOnly = false;
                            if (item.ContainsKey("httpOnly") && item["httpOnly"] != null)
                            {
                                bool.TryParse(item["httpOnly"].ToString(), out isHttpOnly);
                            }

                            double expires = 0;
                            if (item.ContainsKey("expirationDate") && item["expirationDate"] != null)
                            {
                                double.TryParse(item["expirationDate"].ToString(), out expires);
                            }

                            try
                            {
                                var c = cookieManager.CreateCookie(name, val ?? string.Empty, domain, path);
                                c.IsSecure = isSecure;
                                c.IsHttpOnly = isHttpOnly;
                                if (expires > 0)
                                {
                                    try
                                    {
                                        c.Expires = DateTimeOffset.FromUnixTimeSeconds((long)expires).UtcDateTime;
                                    }
                                    catch { }
                                }
                                cookieManager.AddOrUpdateCookie(c);
                                count++;
                            }
                            catch (Exception exCookie)
                            {
                                Debug.WriteLine($"Error adding cookie {name}: " + exCookie.Message);
                            }
                        }
                    }
                }
                // TH2: Dạng chuỗi Header "key1=val1; key2=val2; ..." hoặc Netscape format
                else
                {
                    string clean = raw.StartsWith("Cookie:", StringComparison.OrdinalIgnoreCase)
                        ? raw.Substring(7).Trim()
                        : raw;

                    // Thử phân tích dạng Netscape (phân tách dòng bằng newline và cột bằng tab/space)
                    var lines = clean.Split(new[] { "\r\n", "\r", "\n" }, StringSplitOptions.RemoveEmptyEntries);
                    bool isNetscape = lines.Any(l => !l.StartsWith("#") && (l.Contains("\t") || l.Split(' ').Length >= 7));

                    if (isNetscape)
                    {
                        foreach (var line in lines)
                        {
                            if (line.StartsWith("#") || string.IsNullOrWhiteSpace(line)) continue;
                            var parts = line.Split(new[] { '\t', ' ' }, StringSplitOptions.RemoveEmptyEntries);
                            if (parts.Length >= 7)
                            {
                                string domain = parts[0];
                                string path = parts[2];
                                bool isSecure = string.Equals(parts[3], "TRUE", StringComparison.OrdinalIgnoreCase);
                                double expires = 0;
                                double.TryParse(parts[4], out expires);
                                string name = parts[5];
                                string val = parts[6];

                                try
                                {
                                    var c = cookieManager.CreateCookie(name, val, domain, path);
                                    c.IsSecure = isSecure;
                                    if (expires > 0)
                                    {
                                        try
                                        {
                                            c.Expires = DateTimeOffset.FromUnixTimeSeconds((long)expires).UtcDateTime;
                                        }
                                        catch { }
                                    }
                                    cookieManager.AddOrUpdateCookie(c);
                                    count++;
                                }
                                catch { }
                            }
                        }
                    }
                    else
                    {
                        // Phân tích dạng Key=Value ngăn cách bởi dấu ';'
                        var pairs = clean.Split(';');
                        foreach (var pair in pairs)
                        {
                            if (string.IsNullOrWhiteSpace(pair)) continue;
                            int eqIdx = pair.IndexOf('=');
                            if (eqIdx <= 0) continue;

                            string name = pair.Substring(0, eqIdx).Trim();
                            string val = pair.Substring(eqIdx + 1).Trim();

                            try
                            {
                                var c = cookieManager.CreateCookie(name, val, _defaultDomain, "/");
                                c.IsSecure = true;
                                cookieManager.AddOrUpdateCookie(c);
                                count++;
                            }
                            catch (Exception exCookie)
                            {
                                Debug.WriteLine($"Error adding header cookie {name}: " + exCookie.Message);
                            }
                        }
                    }
                }

                if (count > 0)
                {
                    TxtStatus.Text = $"✓ Đã nạp thành công {count} Cookie vào {_serviceName}! Đang tải lại trang web...";
                    MessageBox.Show($"Đã nạp thành công {count} Cookie vào {_serviceName}!\nTrang web sẽ tự động tải lại để đăng nhập ngay bây giờ.", "Thành công", MessageBoxButton.OK, MessageBoxImage.Information);

                    // Tải lại trang web AI để áp dụng session đăng nhập mới
                    _targetWv.CoreWebView2.Reload();
                    Close();
                }
                else
                {
                    MessageBox.Show("Không tìm thấy cookie hợp lệ nào trong dữ liệu vừa nhập!\nVui lòng kiểm tra lại định dạng JSON hoặc Header string.", "Cảnh báo", MessageBoxButton.OK, MessageBoxImage.Warning);
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show("Lỗi phân tích và nạp Cookie: " + ex.Message, "Lỗi", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private async void BtnExportCurrent_Click(object sender, RoutedEventArgs e)
        {
            if (_targetWv?.CoreWebView2 == null)
            {
                MessageBox.Show("WebView2 chưa sẵn sàng!", "Lỗi", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            try
            {
                var cookieManager = _targetWv.CoreWebView2.CookieManager;
                var cookies = await cookieManager.GetCookiesAsync(_serviceUrl);

                if (cookies == null || cookies.Count == 0)
                {
                    MessageBox.Show($"Hiện tại chưa có Cookie nào được lưu trong {_serviceName}!", "Thông báo", MessageBoxButton.OK, MessageBoxImage.Information);
                    return;
                }

                var list = new List<Dictionary<string, object>>();
                foreach (var c in cookies)
                {
                    double expTimestamp = 0;
                    try
                    {
                        if (c.Expires != default(DateTime))
                        {
                            expTimestamp = new DateTimeOffset(c.Expires).ToUnixTimeSeconds();
                        }
                    }
                    catch { }

                    var dict = new Dictionary<string, object>
                    {
                        { "name", c.Name },
                        { "value", c.Value },
                        { "domain", c.Domain },
                        { "path", c.Path },
                        { "secure", c.IsSecure },
                        { "httpOnly", c.IsHttpOnly },
                        { "expirationDate", expTimestamp }
                    };
                    list.Add(dict);
                }

                string json = _serializer.Serialize(list);
                TxtCookieData.Text = json;

                try
                {
                    Clipboard.SetText(json);
                }
                catch { }

                TxtStatus.Text = $"✓ Đã xuất {cookies.Count} Cookie hiện tại và sao chép vào Clipboard!";
                MessageBox.Show($"Đã trích xuất thành công {cookies.Count} Cookie từ {_serviceName} và sao chép vào Clipboard!", "Thông báo", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show("Lỗi xuất Cookie: " + ex.Message, "Lỗi", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private async void BtnClearCookies_Click(object sender, RoutedEventArgs e)
        {
            if (_targetWv?.CoreWebView2 == null) return;

            var confirm = MessageBox.Show($"Bạn có chắc chắn muốn xóa sạch toàn bộ Cookie của {_serviceName} để đăng xuất tài khoản hiện tại không?", "Xác nhận đăng xuất", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (confirm != MessageBoxResult.Yes) return;

            try
            {
                var cookieManager = _targetWv.CoreWebView2.CookieManager;
                var cookies = await cookieManager.GetCookiesAsync(_serviceUrl);
                int count = 0;
                if (cookies != null)
                {
                    foreach (var c in cookies)
                    {
                        cookieManager.DeleteCookie(c);
                        count++;
                    }
                }

                TxtStatus.Text = $"✓ Đã xóa {count} Cookie và đăng xuất khỏi {_serviceName}.";
                MessageBox.Show($"Đã xóa thành công {count} Cookie!\nTrang web đang tải lại ở trạng thái đăng xuất.", "Thông báo", MessageBoxButton.OK, MessageBoxImage.Information);

                _targetWv.CoreWebView2.Reload();
                Close();
            }
            catch (Exception ex)
            {
                MessageBox.Show("Lỗi xóa Cookie: " + ex.Message, "Lỗi", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void BtnClose_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }
    }
}
