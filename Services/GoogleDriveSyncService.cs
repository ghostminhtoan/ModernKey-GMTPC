using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using ModernKey.Config;
using ModernKey.Core;

namespace ModernKey.Services
{
    public class GoogleSyncPackage
    {
        public int Version { get; set; } = 1;
        public string DeviceName { get; set; } = string.Empty;
        public string UpdatedAt { get; set; } = string.Empty;
        public string SettingsIni { get; set; } = string.Empty;
        public string ShortcutsJson { get; set; } = string.Empty;
        public Dictionary<string, string> ExtraShortcutProfiles { get; set; } = new Dictionary<string, string>();
        public string MacroFileName { get; set; } = string.Empty;
        public string MacroContent { get; set; } = string.Empty;
    }

    public enum GoogleSyncAction
    {
        Uploaded,
        Downloaded,
        UpToDate,
        Failed
    }

    public class GoogleSyncResult
    {
        public bool Success { get; set; }
        public GoogleSyncAction Action { get; set; }
        public string Message { get; set; } = string.Empty;
        public DateTime Timestamp { get; set; } = DateTime.Now;
    }

    public class GoogleDriveSyncService
    {
        private static GoogleDriveSyncService _instance;
        public static GoogleDriveSyncService Instance => _instance ?? (_instance = new GoogleDriveSyncService());

        public const string SyncFileName = "ghostkeyvn_cloud_sync.json";
        private readonly HttpClient _httpClient = new HttpClient();
        private readonly JavaScriptSerializer _serializer = new JavaScriptSerializer
        {
            MaxJsonLength = int.MaxValue
        };

        private readonly object _syncLock = new object();
        public event Action<GoogleSyncResult> SyncCompleted;

        public async Task<GoogleSyncResult> UploadAsync(CancellationToken ct = default)
        {
            string token = await GoogleAuthService.Instance.GetValidAccessTokenAsync(ct);
            if (string.IsNullOrEmpty(token))
            {
                return new GoogleSyncResult
                {
                    Success = false,
                    Action = GoogleSyncAction.Failed,
                    Message = "Chưa đăng nhập tài khoản Google hoặc phiên đã hết hạn."
                };
            }

            try
            {
                // 1. Thu thập dữ liệu cục bộ: Settings, Phím tắt, Gõ tắt
                var package = GatherLocalSyncPackage();
                string jsonContent = _serializer.Serialize(package);

                // 2. Kiểm tra xem file đồng bộ đã tồn tại trong appDataFolder trên Google Drive chưa
                string fileId = await FindRemoteSyncFileIdAsync(token, ct);

                if (!string.IsNullOrEmpty(fileId))
                {
                    // Cập nhật file hiện có
                    string updateUrl = $"https://www.googleapis.com/upload/drive/v3/files/{fileId}?uploadType=media";
                    var request = new HttpRequestMessage(new HttpMethod("PATCH"), updateUrl)
                    {
                        Content = new StringContent(jsonContent, Encoding.UTF8, "application/json")
                    };
                    request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

                    var response = await _httpClient.SendAsync(request, ct);
                    if (!response.IsSuccessStatusCode)
                    {
                        string err = await response.Content.ReadAsStringAsync();
                        throw new Exception($"Cập nhật Google Drive thất bại: {response.StatusCode} - {err}");
                    }
                }
                else
                {
                    // Tạo mới file đồng bộ trong appDataFolder
                    string uploadUrl = "https://www.googleapis.com/upload/drive/v3/files?uploadType=multipart";
                    var boundary = "----GhostKeyVnBoundary" + Guid.NewGuid().ToString("N");
                    var content = new MultipartFormDataContent(boundary);

                    // Phần 1: Metadata
                    var metaDict = new Dictionary<string, object>
                    {
                        { "name", SyncFileName },
                        { "parents", new string[] { "appDataFolder" } }
                    };
                    var metaContent = new StringContent(_serializer.Serialize(metaDict), Encoding.UTF8, "application/json");
                    content.Add(metaContent);

                    // Phần 2: Nội dung JSON
                    var fileContent = new StringContent(jsonContent, Encoding.UTF8, "application/json");
                    content.Add(fileContent);

                    var request = new HttpRequestMessage(HttpMethod.Post, uploadUrl)
                    {
                        Content = content
                    };
                    request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

                    var response = await _httpClient.SendAsync(request, ct);
                    if (!response.IsSuccessStatusCode)
                    {
                        string err = await response.Content.ReadAsStringAsync();
                        throw new Exception($"Tạo file trên Google Drive thất bại: {response.StatusCode} - {err}");
                    }
                }

                var result = new GoogleSyncResult
                {
                    Success = true,
                    Action = GoogleSyncAction.Uploaded,
                    Message = "Đã tải lên Cloud Google Drive thành công!"
                };

                SyncCompleted?.Invoke(result);
                return result;
            }
            catch (Exception ex)
            {
                var result = new GoogleSyncResult
                {
                    Success = false,
                    Action = GoogleSyncAction.Failed,
                    Message = "Lỗi tải lên Google Drive: " + ex.Message
                };
                SyncCompleted?.Invoke(result);
                return result;
            }
        }

        public async Task<GoogleSyncResult> DownloadAsync(CancellationToken ct = default)
        {
            string token = await GoogleAuthService.Instance.GetValidAccessTokenAsync(ct);
            if (string.IsNullOrEmpty(token))
            {
                return new GoogleSyncResult
                {
                    Success = false,
                    Action = GoogleSyncAction.Failed,
                    Message = "Chưa đăng nhập tài khoản Google hoặc phiên đã hết hạn."
                };
            }

            try
            {
                // 1. Tìm file trên Google Drive
                string fileId = await FindRemoteSyncFileIdAsync(token, ct);
                if (string.IsNullOrEmpty(fileId))
                {
                    return new GoogleSyncResult
                    {
                        Success = false,
                        Action = GoogleSyncAction.Failed,
                        Message = "Chưa tìm thấy bản sao lưu nào trên Google Drive để tải về."
                    };
                }

                // 2. Tải nội dung file
                string downloadUrl = $"https://www.googleapis.com/drive/v3/files/{fileId}?alt=media";
                var request = new HttpRequestMessage(HttpMethod.Get, downloadUrl);
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

                var response = await _httpClient.SendAsync(request, ct);
                if (!response.IsSuccessStatusCode)
                {
                    string err = await response.Content.ReadAsStringAsync();
                    throw new Exception($"Tải từ Google Drive thất bại: {response.StatusCode} - {err}");
                }

                string jsonContent = await response.Content.ReadAsStringAsync();
                var package = _serializer.Deserialize<GoogleSyncPackage>(jsonContent);
                if (package == null)
                {
                    throw new Exception("Dữ liệu sao lưu trên Google Drive không đúng định dạng.");
                }

                // 3. Phục hồi dữ liệu vào máy tính (Atomic write)
                ApplySyncPackage(package);

                var result = new GoogleSyncResult
                {
                    Success = true,
                    Action = GoogleSyncAction.Downloaded,
                    Message = $"Đã tải về và áp dụng thành công dữ liệu từ '{package.DeviceName}' (cập nhật lúc: {package.UpdatedAt})!"
                };

                SyncCompleted?.Invoke(result);
                return result;
            }
            catch (Exception ex)
            {
                var result = new GoogleSyncResult
                {
                    Success = false,
                    Action = GoogleSyncAction.Failed,
                    Message = "Lỗi tải về từ Google Drive: " + ex.Message
                };
                SyncCompleted?.Invoke(result);
                return result;
            }
        }

        public async Task<GoogleSyncResult> SyncNowAsync(CancellationToken ct = default)
        {
            string token = await GoogleAuthService.Instance.GetValidAccessTokenAsync(ct);
            if (string.IsNullOrEmpty(token))
            {
                return new GoogleSyncResult
                {
                    Success = false,
                    Action = GoogleSyncAction.Failed,
                    Message = "Chưa đăng nhập tài khoản Google."
                };
            }

            try
            {
                // Lấy thông tin thời gian sửa đổi từ Remote
                var remoteInfo = await GetRemoteFileInfoAsync(token, ct);
                if (remoteInfo == null || string.IsNullOrEmpty(remoteInfo.Id))
                {
                    // Chưa có trên cloud -> Tải lên
                    return await UploadAsync(ct);
                }

                // So sánh thời gian sửa đổi
                DateTime remoteModified = remoteInfo.ModifiedTime;
                DateTime localModified = GetLatestLocalConfigTime();

                if (remoteModified > localModified.AddSeconds(5))
                {
                    // Bản sao lưu trên Cloud mới hơn -> Tải về
                    return await DownloadAsync(ct);
                }
                else
                {
                    // Bản sao lưu cục bộ mới hơn hoặc bằng -> Tải lên Cloud
                    return await UploadAsync(ct);
                }
            }
            catch (Exception ex)
            {
                return new GoogleSyncResult
                {
                    Success = false,
                    Action = GoogleSyncAction.Failed,
                    Message = "Lỗi đồng bộ hai chiều: " + ex.Message
                };
            }
        }

        #region Internal Helper Methods
        private GoogleSyncPackage GatherLocalSyncPackage()
        {
            var package = new GoogleSyncPackage
            {
                Version = 1,
                DeviceName = Environment.MachineName,
                UpdatedAt = DateTime.UtcNow.ToString("o")
            };

            // 1. Settings (settings.ini)
            string settingsPath = SettingsManager.GetConfigFilePath();
            if (File.Exists(settingsPath))
            {
                try { package.SettingsIni = File.ReadAllText(settingsPath, Encoding.UTF8); } catch { }
            }

            // 2. Keyboard Shortcuts (comfort_shortcuts.json)
            string shortcutsPath = ComfortShortcutManager.Instance.GetShortcutsFilePath();
            if (File.Exists(shortcutsPath))
            {
                try { package.ShortcutsJson = File.ReadAllText(shortcutsPath, Encoding.UTF8); } catch { }
            }

            // Các file profile phụ (ví dụ: comfort_shortcuts_gaming.json...)
            string cfgDir = SettingsManager.GetConfigDirectory();
            if (Directory.Exists(cfgDir))
            {
                var extraFiles = Directory.GetFiles(cfgDir, "comfort_shortcuts_*.json");
                foreach (var f in extraFiles)
                {
                    try
                    {
                        string fname = Path.GetFileName(f);
                        package.ExtraShortcutProfiles[fname] = File.ReadAllText(f, Encoding.UTF8);
                    }
                    catch { }
                }
            }

            // 3. Gõ tắt / Macro (openkeymacro wpf.txt / openkeymacro.txt)
            string macroPath = SettingsManager.GetMacroFilePath();
            package.MacroFileName = Path.GetFileName(macroPath);
            if (File.Exists(macroPath))
            {
                try { package.MacroContent = File.ReadAllText(macroPath, Encoding.UTF8); } catch { }
            }

            return package;
        }

        private void ApplySyncPackage(GoogleSyncPackage package)
        {
            string cfgDir = SettingsManager.GetConfigDirectory();
            if (!Directory.Exists(cfgDir)) Directory.CreateDirectory(cfgDir);

            // 1. Ghi settings.ini
            if (!string.IsNullOrEmpty(package.SettingsIni))
            {
                string settingsPath = SettingsManager.GetConfigFilePath();
                WriteAtomic(settingsPath, package.SettingsIni);
            }

            // 2. Ghi comfort_shortcuts.json
            if (!string.IsNullOrEmpty(package.ShortcutsJson))
            {
                string shortcutsPath = ComfortShortcutManager.Instance.GetShortcutsFilePath();
                WriteAtomic(shortcutsPath, package.ShortcutsJson);
            }

            // Ghi các profile shortcuts phụ
            if (package.ExtraShortcutProfiles != null)
            {
                foreach (var kvp in package.ExtraShortcutProfiles)
                {
                    if (!string.IsNullOrEmpty(kvp.Key) && kvp.Value != null)
                    {
                        string pPath = Path.Combine(cfgDir, kvp.Key);
                        WriteAtomic(pPath, kvp.Value);
                    }
                }
            }

            // 3. Ghi file gõ tắt / macro
            if (!string.IsNullOrEmpty(package.MacroContent))
            {
                string macroPath = SettingsManager.GetMacroFilePath();
                WriteAtomic(macroPath, package.MacroContent);
            }

            // Nạp lại cấu hình và bộ gõ ngay lập tức trên UI thread
            Application.Current?.Dispatcher?.Invoke(() =>
            {
                try
                {
                    ComfortShortcutManager.Instance.Load();
                }
                catch (Exception ex)
                {
                    Debug.WriteLine("[GoogleSync] Reload shortcuts error: " + ex.Message);
                }

                try
                {
                    (Application.Current as App)?.MacroManager?.Load();
                }
                catch (Exception ex)
                {
                    Debug.WriteLine("[GoogleSync] Reload macro error: " + ex.Message);
                }
            });
        }

        private static void WriteAtomic(string dst, string content)
        {
            string tmp = $"{dst}.tmp_{Guid.NewGuid():N}.tmp";
            try
            {
                string dir = Path.GetDirectoryName(dst);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                {
                    Directory.CreateDirectory(dir);
                }

                File.WriteAllText(tmp, content, Encoding.UTF8);
                if (File.Exists(dst))
                {
                    File.Delete(dst);
                }
                File.Move(tmp, dst);
            }
            finally
            {
                if (File.Exists(tmp))
                {
                    try { File.Delete(tmp); } catch { }
                }
            }
        }

        private DateTime GetLatestLocalConfigTime()
        {
            DateTime latest = DateTime.MinValue;
            string[] checkPaths = new[]
            {
                SettingsManager.GetConfigFilePath(),
                ComfortShortcutManager.Instance.GetShortcutsFilePath(),
                SettingsManager.GetMacroFilePath()
            };

            foreach (var p in checkPaths)
            {
                if (File.Exists(p))
                {
                    var t = File.GetLastWriteTimeUtc(p);
                    if (t > latest) latest = t;
                }
            }

            return latest == DateTime.MinValue ? DateTime.UtcNow : latest;
        }

        private class RemoteDriveFileMeta
        {
            public string Id { get; set; }
            public DateTime ModifiedTime { get; set; }
        }

        private async Task<RemoteDriveFileMeta> GetRemoteFileInfoAsync(string token, CancellationToken ct)
        {
            // Tìm trong appDataFolder trước
            string queryUrl = $"https://www.googleapis.com/drive/v3/files?spaces=appDataFolder&q=name='{SyncFileName}'&fields=files(id,name,modifiedTime)";
            var request = new HttpRequestMessage(HttpMethod.Get, queryUrl);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

            var response = await _httpClient.SendAsync(request, ct);
            if (response.IsSuccessStatusCode)
            {
                string json = await response.Content.ReadAsStringAsync();
                var dict = _serializer.Deserialize<Dictionary<string, object>>(json);
                if (dict.ContainsKey("files") && dict["files"] is System.Collections.ArrayList files && files.Count > 0)
                {
                    if (files[0] is Dictionary<string, object> fileObj)
                    {
                        string id = fileObj.ContainsKey("id") ? fileObj["id"]?.ToString() : null;
                        DateTime mod = DateTime.MinValue;
                        if (fileObj.ContainsKey("modifiedTime") && DateTime.TryParse(fileObj["modifiedTime"]?.ToString(), out var parsedMod))
                        {
                            mod = parsedMod.ToUniversalTime();
                        }
                        if (!string.IsNullOrEmpty(id))
                        {
                            return new RemoteDriveFileMeta { Id = id, ModifiedTime = mod };
                        }
                    }
                }
            }

            return null;
        }

        private async Task<string> FindRemoteSyncFileIdAsync(string token, CancellationToken ct)
        {
            var meta = await GetRemoteFileInfoAsync(token, ct);
            return meta?.Id;
        }
        #endregion
    }
}
