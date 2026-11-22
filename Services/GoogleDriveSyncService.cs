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

        public const string TargetFolderName = "GhostKey VN";
        public const string SyncFileName = "ghostkeyvn_cloud_sync.json";

        private readonly HttpClient _httpClient = new HttpClient();
        private readonly JavaScriptSerializer _serializer = new JavaScriptSerializer
        {
            MaxJsonLength = int.MaxValue
        };

        private string _cachedFolderId = null;

        public event Action<GoogleSyncResult> SyncCompleted;
        public event Action<string> StatusChanged;

        private void NotifyStatus(string msg)
        {
            Debug.WriteLine("[GoogleDriveSync] " + msg);
            StatusChanged?.Invoke(msg);
        }

        #region Folder Management
        public async Task<string> EnsureTargetFolderAsync(string token, CancellationToken ct = default)
        {
            if (string.IsNullOrEmpty(token)) return null;

            // 1. Kiểm tra cache folder ID nếu còn hiệu lực
            if (!string.IsNullOrEmpty(_cachedFolderId))
            {
                try
                {
                    string verifyUrl = $"https://www.googleapis.com/drive/v3/files/{_cachedFolderId}?fields=id,trashed";
                    using (var req = new HttpRequestMessage(HttpMethod.Get, verifyUrl))
                    {
                        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                        using (var res = await _httpClient.SendAsync(req, ct))
                        {
                            if (res.IsSuccessStatusCode)
                            {
                                string vJson = await res.Content.ReadAsStringAsync();
                                var vDict = _serializer.Deserialize<Dictionary<string, object>>(vJson);
                                bool trashed = vDict.ContainsKey("trashed") && Convert.ToBoolean(vDict["trashed"]);
                                if (!trashed) return _cachedFolderId;
                            }
                        }
                    }
                }
                catch { }
                _cachedFolderId = null;
            }

            // 2. Tìm kiếm thư mục 'GhostKey VN' trên Drive của người dùng
            string queryUrl = "https://www.googleapis.com/drive/v3/files?q=name%20%3D%20'GhostKey%20VN'%20and%20mimeType%20%3D%20'application%2Fvnd.google-apps.folder'%20and%20trashed%20%3D%20false&fields=files(id,name)";
            using (var req = new HttpRequestMessage(HttpMethod.Get, queryUrl))
            {
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                using (var res = await _httpClient.SendAsync(req, ct))
                {
                    if (res.IsSuccessStatusCode)
                    {
                        string json = await res.Content.ReadAsStringAsync();
                        var dict = _serializer.Deserialize<Dictionary<string, object>>(json);
                        if (dict.ContainsKey("files") && dict["files"] is System.Collections.ArrayList files && files.Count > 0)
                        {
                            if (files[0] is Dictionary<string, object> folderObj)
                            {
                                string existingId = folderObj.ContainsKey("id") ? folderObj["id"]?.ToString() : null;
                                if (!string.IsNullOrEmpty(existingId))
                                {
                                    _cachedFolderId = existingId;
                                    Debug.WriteLine($"[GoogleDriveSync] Đã tìm thấy folder '{TargetFolderName}' (ID: {existingId})");
                                    return existingId;
                                }
                            }
                        }
                    }
                }
            }

            // 3. Nếu chưa có -> Tạo mới folder 'GhostKey VN'
            NotifyStatus($"Đang khởi tạo thư mục '{TargetFolderName}' trên Google Drive...");
            string createUrl = "https://www.googleapis.com/drive/v3/files";
            var folderMeta = new Dictionary<string, object>
            {
                { "name", TargetFolderName },
                { "mimeType", "application/vnd.google-apps.folder" }
            };

            using (var createReq = new HttpRequestMessage(HttpMethod.Post, createUrl))
            {
                createReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                createReq.Content = new StringContent(_serializer.Serialize(folderMeta), Encoding.UTF8, "application/json");

                using (var createRes = await _httpClient.SendAsync(createReq, ct))
                {
                    if (createRes.IsSuccessStatusCode)
                    {
                        string cJson = await createRes.Content.ReadAsStringAsync();
                        var cDict = _serializer.Deserialize<Dictionary<string, object>>(cJson);
                        string newFolderId = cDict.ContainsKey("id") ? cDict["id"]?.ToString() : null;
                        if (!string.IsNullOrEmpty(newFolderId))
                        {
                            _cachedFolderId = newFolderId;
                            Debug.WriteLine($"[GoogleDriveSync] Đã tạo mới folder '{TargetFolderName}' (ID: {newFolderId})");
                            return newFolderId;
                        }
                    }
                    else
                    {
                        string err = await createRes.Content.ReadAsStringAsync();
                        Debug.WriteLine($"[GoogleDriveSync] Tạo folder thất bại: {createRes.StatusCode} - {err}");
                    }
                }
            }

            return null;
        }
        #endregion

        #region Upload & Download Operations with Quota Retry Backoff
        public async Task<GoogleSyncResult> UploadAsync(CancellationToken ct = default)
        {
            string token = await GoogleAuthService.Instance.GetValidAccessTokenAsync(ct);
            if (string.IsNullOrEmpty(token))
            {
                return new GoogleSyncResult
                {
                    Success = false,
                    Action = GoogleSyncAction.Failed,
                    Message = "Chưa đăng nhập tài khoản Google hoặc phiên xác thực đã hết hạn."
                };
            }

            int quotaRetryCount = 0;
            const int maxQuotaRetries = 5;
            int networkRetryCount = 0;
            const int maxNetworkRetries = 3;

            try
            {
                // 1. Thu thập gói dữ liệu cấu hình cục bộ
                var package = GatherLocalSyncPackage();
                string jsonContent = _serializer.Serialize(package);

                while (true)
                {
                    ct.ThrowIfCancellationRequested();

                    // Đảm bảo thư mục 'GhostKey VN' tồn tại trên Google Drive
                    string folderId = await EnsureTargetFolderAsync(token, ct);

                    // Kiểm tra xem file đồng bộ đã tồn tại chưa
                    var remoteMeta = await GetRemoteFileInfoAsync(token, folderId, ct);
                    string fileId = remoteMeta?.Id;

                    HttpResponseMessage response = null;

                    if (!string.IsNullOrEmpty(fileId))
                    {
                        // Cập nhật file hiện có bằng PATCH uploadType=media
                        string updateUrl = $"https://www.googleapis.com/upload/drive/v3/files/{fileId}?uploadType=media";
                        var request = new HttpRequestMessage(new HttpMethod("PATCH"), updateUrl)
                        {
                            Content = new StringContent(jsonContent, Encoding.UTF8, "application/json")
                        };
                        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                        response = await _httpClient.SendAsync(request, ct);
                    }
                    else
                    {
                        // Tạo mới file trong folder 'GhostKey VN' bằng chuẩn multipart/related
                        string boundary = "----GhostKeyVnBoundary" + DateTime.UtcNow.Ticks.ToString("x");
                        string uploadUrl = "https://www.googleapis.com/upload/drive/v3/files?uploadType=multipart";

                        var metaDict = new Dictionary<string, object>
                        {
                            { "name", SyncFileName }
                        };
                        if (!string.IsNullOrEmpty(folderId))
                        {
                            metaDict["parents"] = new string[] { folderId };
                        }

                        var multipart = new MultipartContent("related", boundary);
                        var metaContent = new StringContent(_serializer.Serialize(metaDict), Encoding.UTF8, "application/json");
                        multipart.Add(metaContent);

                        var fileContent = new StringContent(jsonContent, Encoding.UTF8, "application/json");
                        multipart.Add(fileContent);

                        var request = new HttpRequestMessage(HttpMethod.Post, uploadUrl)
                        {
                            Content = multipart
                        };
                        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                        response = await _httpClient.SendAsync(request, ct);

                        // Fallback 2-step: nếu multipart thất bại, tạo file rỗng rồi PATCH media
                        if (!response.IsSuccessStatusCode && (int)response.StatusCode == 400)
                        {
                            try
                            {
                                var fallbackMeta = new Dictionary<string, object> { { "name", SyncFileName } };
                                if (!string.IsNullOrEmpty(folderId)) fallbackMeta["parents"] = new string[] { folderId };

                                var step1Req = new HttpRequestMessage(HttpMethod.Post, "https://www.googleapis.com/drive/v3/files");
                                step1Req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                                step1Req.Content = new StringContent(_serializer.Serialize(fallbackMeta), Encoding.UTF8, "application/json");

                                var step1Res = await _httpClient.SendAsync(step1Req, ct);
                                if (step1Res.IsSuccessStatusCode)
                                {
                                    string s1Json = await step1Res.Content.ReadAsStringAsync();
                                    var s1Dict = _serializer.Deserialize<Dictionary<string, object>>(s1Json);
                                    string newId = s1Dict.ContainsKey("id") ? s1Dict["id"]?.ToString() : null;
                                    if (!string.IsNullOrEmpty(newId))
                                    {
                                        string patchUrl = $"https://www.googleapis.com/upload/drive/v3/files/{newId}?uploadType=media";
                                        var step2Req = new HttpRequestMessage(new HttpMethod("PATCH"), patchUrl)
                                        {
                                            Content = new StringContent(jsonContent, Encoding.UTF8, "application/json")
                                        };
                                        step2Req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                                        response = await _httpClient.SendAsync(step2Req, ct);
                                    }
                                }
                            }
                            catch { }
                        }
                    }

                    if (response != null && response.IsSuccessStatusCode)
                    {
                        var result = new GoogleSyncResult
                        {
                            Success = true,
                            Action = GoogleSyncAction.Uploaded,
                            Message = $"Đã tải lên và sao lưu cấu hình vào thư mục '{TargetFolderName}' trên Google Drive thành công!"
                        };
                        NotifyStatus(result.Message);
                        SyncCompleted?.Invoke(result);
                        return result;
                    }

                    int status = response != null ? (int)response.StatusCode : 0;
                    string errContent = response != null ? await response.Content.ReadAsStringAsync() : "Không nhận được phản hồi";

                    // Cơ chế phòng vệ Rate Limit & Quota Exceeded (403, 429) học từ Comic Downloader GMTPC Avalonia
                    if (status == 429 || status == 403)
                    {
                        quotaRetryCount++;
                        if (quotaRetryCount <= maxQuotaRetries)
                        {
                            string waitMsg = $"⚠️ Quota Google Drive tạm đầy / Giới hạn tốc độ. Tự động chờ 4s rồi thử lại (lần {quotaRetryCount}/{maxQuotaRetries})...";
                            NotifyStatus(waitMsg);
                            await Task.Delay(4000, ct);
                            token = await GoogleAuthService.Instance.GetValidAccessTokenAsync(ct, forceRefresh: true);
                            continue;
                        }

                        throw new Exception($"Google Drive Quota Exceeded ({status}): {errContent}");
                    }

                    // Token hết hạn (401)
                    if (status == 401)
                    {
                        token = await GoogleAuthService.Instance.GetValidAccessTokenAsync(ct, forceRefresh: true);
                        if (!string.IsNullOrEmpty(token)) continue;
                    }

                    // Lỗi máy chủ tạm thời (5xx)
                    if (status >= 500 && networkRetryCount < maxNetworkRetries)
                    {
                        networkRetryCount++;
                        NotifyStatus($"Máy chủ Google Drive báo lỗi tạm thời ({status}). Thử lại lần {networkRetryCount} sau 3s...");
                        await Task.Delay(3000, ct);
                        continue;
                    }

                    throw new Exception($"Tải lên Google Drive thất bại ({status}): {errContent}");
                }
            }
            catch (Exception ex)
            {
                var result = new GoogleSyncResult
                {
                    Success = false,
                    Action = GoogleSyncAction.Failed,
                    Message = "Lỗi tải lên Google Drive: " + ex.Message
                };
                NotifyStatus(result.Message);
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
                    Message = "Chưa đăng nhập tài khoản Google hoặc phiên xác thực đã hết hạn."
                };
            }

            int quotaRetryCount = 0;
            const int maxQuotaRetries = 5;
            int networkRetryCount = 0;
            const int maxNetworkRetries = 3;

            try
            {
                while (true)
                {
                    ct.ThrowIfCancellationRequested();

                    string folderId = await EnsureTargetFolderAsync(token, ct);
                    var remoteMeta = await GetRemoteFileInfoAsync(token, folderId, ct);
                    if (remoteMeta == null || string.IsNullOrEmpty(remoteMeta.Id))
                    {
                        return new GoogleSyncResult
                        {
                            Success = false,
                            Action = GoogleSyncAction.Failed,
                            Message = $"Chưa tìm thấy bản sao lưu nào trong thư mục '{TargetFolderName}' trên Google Drive để tải về."
                        };
                    }

                    string downloadUrl = $"https://www.googleapis.com/drive/v3/files/{remoteMeta.Id}?alt=media";
                    using (var request = new HttpRequestMessage(HttpMethod.Get, downloadUrl))
                    {
                        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                        using (var response = await _httpClient.SendAsync(request, ct))
                        {
                            if (response.IsSuccessStatusCode)
                            {
                                string jsonContent = await response.Content.ReadAsStringAsync();
                                var package = _serializer.Deserialize<GoogleSyncPackage>(jsonContent);
                                if (package == null)
                                {
                                    throw new Exception("Dữ liệu sao lưu trên Google Drive không đúng định dạng JSON.");
                                }

                                ApplySyncPackage(package);

                                var result = new GoogleSyncResult
                                {
                                    Success = true,
                                    Action = GoogleSyncAction.Downloaded,
                                    Message = $"Đã tải về và áp dụng thành công dữ liệu từ '{package.DeviceName}' (cập nhật lúc: {package.UpdatedAt})!"
                                };
                                NotifyStatus(result.Message);
                                SyncCompleted?.Invoke(result);
                                return result;
                            }

                            int status = (int)response.StatusCode;
                            string errContent = await response.Content.ReadAsStringAsync();

                            // Xử lý Quota Exceeded / Rate Limit (403, 429)
                            if (status == 429 || status == 403)
                            {
                                quotaRetryCount++;
                                if (quotaRetryCount <= maxQuotaRetries)
                                {
                                    string waitMsg = $"⚠️ Quota Google Drive tạm đầy / Giới hạn tốc độ. Tự động chờ 4s rồi tải lại (lần {quotaRetryCount}/{maxQuotaRetries})...";
                                    NotifyStatus(waitMsg);
                                    await Task.Delay(4000, ct);
                                    token = await GoogleAuthService.Instance.GetValidAccessTokenAsync(ct, forceRefresh: true);
                                    continue;
                                }

                                throw new Exception($"Google Drive Quota Exceeded ({status}): {errContent}");
                            }

                            if (status == 401)
                            {
                                token = await GoogleAuthService.Instance.GetValidAccessTokenAsync(ct, forceRefresh: true);
                                if (!string.IsNullOrEmpty(token)) continue;
                            }

                            if (status >= 500 && networkRetryCount < maxNetworkRetries)
                            {
                                networkRetryCount++;
                                await Task.Delay(3000, ct);
                                continue;
                            }

                            throw new Exception($"Tải từ Google Drive thất bại ({status}): {errContent}");
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                var result = new GoogleSyncResult
                {
                    Success = false,
                    Action = GoogleSyncAction.Failed,
                    Message = "Lỗi tải về từ Google Drive: " + ex.Message
                };
                NotifyStatus(result.Message);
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
                string folderId = await EnsureTargetFolderAsync(token, ct);
                var remoteInfo = await GetRemoteFileInfoAsync(token, folderId, ct);
                if (remoteInfo == null || string.IsNullOrEmpty(remoteInfo.Id))
                {
                    // Chưa có trên cloud -> Tải lên
                    return await UploadAsync(ct);
                }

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
        #endregion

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

        private async Task<RemoteDriveFileMeta> GetRemoteFileInfoAsync(string token, string folderId, CancellationToken ct)
        {
            // 1. Tìm trong thư mục 'GhostKey VN'
            if (!string.IsNullOrEmpty(folderId))
            {
                string q = $"'{folderId}' in parents and name = '{SyncFileName}' and trashed = false";
                string queryUrl = $"https://www.googleapis.com/drive/v3/files?q={Uri.EscapeDataString(q)}&fields=files(id,name,modifiedTime)";
                using (var req = new HttpRequestMessage(HttpMethod.Get, queryUrl))
                {
                    req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                    using (var res = await _httpClient.SendAsync(req, ct))
                    {
                        if (res.IsSuccessStatusCode)
                        {
                            string json = await res.Content.ReadAsStringAsync();
                            var meta = ParseFirstFileMeta(json);
                            if (meta != null) return meta;
                        }
                    }
                }
            }

            // 2. Fallback tìm kiếm trong toàn bộ drive.file (theo tên file)
            try
            {
                string qFallback = $"name = '{SyncFileName}' and trashed = false";
                string queryFallbackUrl = $"https://www.googleapis.com/drive/v3/files?q={Uri.EscapeDataString(qFallback)}&fields=files(id,name,modifiedTime)";
                using (var req = new HttpRequestMessage(HttpMethod.Get, queryFallbackUrl))
                {
                    req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                    using (var res = await _httpClient.SendAsync(req, ct))
                    {
                        if (res.IsSuccessStatusCode)
                        {
                            string json = await res.Content.ReadAsStringAsync();
                            var meta = ParseFirstFileMeta(json);
                            if (meta != null) return meta;
                        }
                    }
                }
            }
            catch { }

            // 3. Fallback kiểm tra appDataFolder cũ
            try
            {
                string queryAppData = $"https://www.googleapis.com/drive/v3/files?spaces=appDataFolder&q=name='{SyncFileName}'&fields=files(id,name,modifiedTime)";
                using (var req = new HttpRequestMessage(HttpMethod.Get, queryAppData))
                {
                    req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                    using (var res = await _httpClient.SendAsync(req, ct))
                    {
                        if (res.IsSuccessStatusCode)
                        {
                            string json = await res.Content.ReadAsStringAsync();
                            var meta = ParseFirstFileMeta(json);
                            if (meta != null) return meta;
                        }
                    }
                }
            }
            catch { }

            return null;
        }

        private RemoteDriveFileMeta ParseFirstFileMeta(string json)
        {
            try
            {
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
            catch { }
            return null;
        }
        #endregion
    }
}
