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
using ModernKey.Models;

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
        public const string SyncPackageFileName = "ghostkeyvn_cloud_sync.json";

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

            // 1. Kiểm tra RAM cache nếu còn hiệu lực
            if (!string.IsNullOrEmpty(_cachedFolderId))
            {
                if (await VerifyFolderExistsAsync(_cachedFolderId, token, ct))
                {
                    return _cachedFolderId;
                }
                _cachedFolderId = null;
            }

            // 2. Kiểm tra Disk Cache (từ AppSettings đã lưu trước đó)
            try
            {
                var settings = SettingsManager.LoadSettings();
                if (!string.IsNullOrEmpty(settings.GoogleDriveFolderId))
                {
                    if (await VerifyFolderExistsAsync(settings.GoogleDriveFolderId, token, ct))
                    {
                        _cachedFolderId = settings.GoogleDriveFolderId;
                        return _cachedFolderId;
                    }
                }
            }
            catch { }

            // 3. Tìm kiếm thông minh: Tìm các thư mục 'GhostKey VN' đã có sẵn trên Google Drive
            NotifyStatus("Đang kiểm tra thư mục 'GhostKey VN' trên Google Drive...");
            string queryUrl = "https://www.googleapis.com/drive/v3/files?spaces=drive&q=mimeType%20%3D%20'application%2Fvnd.google-apps.folder'%20and%20name%20%3D%20'GhostKey%20VN'%20and%20trashed%20%3D%20false&fields=files(id,name,createdTime)&orderBy=createdTime%20desc";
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
                            // Tái sử dụng thư mục đã tồn tại, TUYỆT ĐỐI không tạo mới trùng lặp!
                            if (files[0] is Dictionary<string, object> folderObj)
                            {
                                string existingId = folderObj.ContainsKey("id") ? folderObj["id"]?.ToString() : null;
                                if (!string.IsNullOrEmpty(existingId))
                                {
                                    _cachedFolderId = existingId;
                                    SaveTargetFolderIdToDisk(existingId);
                                    Debug.WriteLine($"[GoogleDriveSync] Tái sử dụng thư mục '{TargetFolderName}' có sẵn (ID: {existingId})");
                                    return existingId;
                                }
                            }
                        }
                    }
                }
            }

            // 4. CHỈ KHI NÀO TRÊN DRIVE HOÀN TOÀN CHƯA CÓ FOLDER THÌ MỚI TẠO MỚI 1 LẦN DUY NHẤT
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
                            SaveTargetFolderIdToDisk(newFolderId);
                            Debug.WriteLine($"[GoogleDriveSync] Đã tạo mới thư mục '{TargetFolderName}' (ID: {newFolderId})");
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

        private async Task<bool> VerifyFolderExistsAsync(string folderId, string token, CancellationToken ct)
        {
            try
            {
                string verifyUrl = $"https://www.googleapis.com/drive/v3/files/{folderId}?fields=id,name,trashed";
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
                            return !trashed;
                        }
                    }
                }
            }
            catch { }
            return false;
        }

        private void SaveTargetFolderIdToDisk(string folderId)
        {
            try
            {
                var settings = SettingsManager.LoadSettings();
                settings.GoogleDriveFolderId = folderId;
                SettingsManager.SaveSettings(settings);
            }
            catch { }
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

            try
            {
                // 1. Đảm bảo thư mục 'GhostKey VN' duy nhất tồn tại trên Google Drive
                string folderId = await EnsureTargetFolderAsync(token, ct);
                if (string.IsNullOrEmpty(folderId))
                {
                    throw new Exception("Không thể kết nối hoặc khởi tạo thư mục 'GhostKey VN' trên Google Drive.");
                }

                // 2. Đồng bộ các file còn thiếu giữa profile\local và profile\google trước khi upload
                string cfgDir = SettingsManager.GetConfigDirectory();
                string portableRoot = SettingsManager.EnsurePortableDirectory();
                string localDir = Path.Combine(portableRoot, "profile", "local");
                SettingsManager.SyncMissingProfileFiles(cfgDir, localDir);

                // 3. Chuẩn bị danh sách các file cấu hình rời rạc cần upload
                var filesToUpload = new List<string>();

                // a. settings.ini
                string iniPath = Path.Combine(cfgDir, "settings.ini");
                if (File.Exists(iniPath)) filesToUpload.Add(iniPath);

                // b. comfort_shortcuts.json & comfort_shortcuts.json.bak
                string scPath = Path.Combine(cfgDir, "comfort_shortcuts.json");
                if (File.Exists(scPath)) filesToUpload.Add(scPath);

                string scBakPath = Path.Combine(cfgDir, "comfort_shortcuts.json.bak");
                if (!File.Exists(scBakPath) && File.Exists(Path.Combine(localDir, "comfort_shortcuts.json.bak")))
                {
                    try { File.Copy(Path.Combine(localDir, "comfort_shortcuts.json.bak"), scBakPath, true); } catch { }
                }
                if (File.Exists(scBakPath)) filesToUpload.Add(scBakPath);

                // c. openkeymacro wpf.txt / openkeymacro.txt
                string macroWpfPath = Path.Combine(cfgDir, "openkeymacro wpf.txt");
                if (File.Exists(macroWpfPath)) filesToUpload.Add(macroWpfPath);

                string macroTxtPath = Path.Combine(cfgDir, "openkeymacro.txt");
                if (File.Exists(macroTxtPath)) filesToUpload.Add(macroTxtPath);

                // d. typing_stats.json
                string typingStats = Path.Combine(cfgDir, "typing_stats.json");
                if (File.Exists(typingStats)) filesToUpload.Add(typingStats);

                // e. Các profile phím tắt phụ (nếu có)
                if (Directory.Exists(cfgDir))
                {
                    foreach (var extra in Directory.GetFiles(cfgDir, "comfort_shortcuts_*.json*"))
                    {
                        if (!filesToUpload.Contains(extra)) filesToUpload.Add(extra);
                    }
                }

                // 4. Upload từng file rời vào thư mục 'GhostKey VN' trên Google Drive
                int successCount = 0;
                foreach (var filePath in filesToUpload)
                {
                    ct.ThrowIfCancellationRequested();
                    string fileName = Path.GetFileName(filePath);
                    NotifyStatus($"Đang đồng bộ file '{fileName}' lên Google Drive...");

                    byte[] data = File.ReadAllBytes(filePath);
                    string mimeType = fileName.EndsWith(".json", StringComparison.OrdinalIgnoreCase) || fileName.EndsWith(".bak", StringComparison.OrdinalIgnoreCase)
                        ? "application/json"
                        : "text/plain";

                    bool ok = await UploadSingleFileWithRetryAsync(folderId, fileName, data, mimeType, token, ct);
                    if (ok) successCount++;
                }

                // 5. Đồng thời tạo gói snapshot tổng hợp ghostkeyvn_cloud_sync.json để sao lưu toàn vẹn
                try
                {
                    var package = GatherLocalSyncPackage();
                    string jsonContent = _serializer.Serialize(package);
                    byte[] pkgData = Encoding.UTF8.GetBytes(jsonContent);
                    await UploadSingleFileWithRetryAsync(folderId, SyncPackageFileName, pkgData, "application/json", token, ct);
                }
                catch (Exception exPkg)
                {
                    Debug.WriteLine("[GoogleDriveSync] Upload package snapshot error: " + exPkg.Message);
                }

                var result = new GoogleSyncResult
                {
                    Success = true,
                    Action = GoogleSyncAction.Uploaded,
                    Message = $"Đã đồng bộ thành công {successCount} tệp cấu hình vào thư mục '{TargetFolderName}' trên Google Drive!"
                };
                NotifyStatus(result.Message);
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
                NotifyStatus(result.Message);
                SyncCompleted?.Invoke(result);
                return result;
            }
        }

        private async Task<bool> UploadSingleFileWithRetryAsync(string folderId, string fileName, byte[] data, string mimeType, string token, CancellationToken ct)
        {
            int quotaRetryCount = 0;
            const int maxQuotaRetries = 5;
            int networkRetryCount = 0;
            const int maxNetworkRetries = 3;

            while (true)
            {
                ct.ThrowIfCancellationRequested();

                // Kiểm tra xem file đã tồn tại trong thư mục chưa
                string fileId = await FindFileInFolderAsync(folderId, fileName, token, ct);
                HttpResponseMessage response = null;

                if (!string.IsNullOrEmpty(fileId))
                {
                    // Cập nhật file hiện có
                    string updateUrl = $"https://www.googleapis.com/upload/drive/v3/files/{fileId}?uploadType=media";
                    using (var request = new HttpRequestMessage(new HttpMethod("PATCH"), updateUrl))
                    {
                        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                        request.Content = new ByteArrayContent(data);
                        request.Content.Headers.ContentType = new MediaTypeHeaderValue(mimeType);
                        response = await _httpClient.SendAsync(request, ct);
                    }
                }
                else
                {
                    // Tạo file mới trong folder bằng multipart/related chuẩn
                    string boundary = "----GhostKeyBoundary" + DateTime.UtcNow.Ticks.ToString("x");
                    string uploadUrl = "https://www.googleapis.com/upload/drive/v3/files?uploadType=multipart";

                    var metaDict = new Dictionary<string, object>
                    {
                        { "name", fileName },
                        { "parents", new string[] { folderId } }
                    };

                    var multipart = new MultipartContent("related", boundary);
                    var metaPart = new StringContent(_serializer.Serialize(metaDict), Encoding.UTF8, "application/json");
                    multipart.Add(metaPart);

                    var filePart = new ByteArrayContent(data);
                    filePart.Headers.ContentType = new MediaTypeHeaderValue(mimeType);
                    multipart.Add(filePart);

                    using (var request = new HttpRequestMessage(HttpMethod.Post, uploadUrl))
                    {
                        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                        request.Content = multipart;
                        response = await _httpClient.SendAsync(request, ct);
                    }

                    // Fallback 2-step nếu multipart bị từ chối
                    if (response != null && !response.IsSuccessStatusCode && (int)response.StatusCode == 400)
                    {
                        try
                        {
                            var createReq = new HttpRequestMessage(HttpMethod.Post, "https://www.googleapis.com/drive/v3/files");
                            createReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                            createReq.Content = new StringContent(_serializer.Serialize(metaDict), Encoding.UTF8, "application/json");
                            var createRes = await _httpClient.SendAsync(createReq, ct);
                            if (createRes.IsSuccessStatusCode)
                            {
                                string cJson = await createRes.Content.ReadAsStringAsync();
                                var cDict = _serializer.Deserialize<Dictionary<string, object>>(cJson);
                                string newFileId = cDict.ContainsKey("id") ? cDict["id"]?.ToString() : null;
                                if (!string.IsNullOrEmpty(newFileId))
                                {
                                    string patchUrl = $"https://www.googleapis.com/upload/drive/v3/files/{newFileId}?uploadType=media";
                                    var patchReq = new HttpRequestMessage(new HttpMethod("PATCH"), patchUrl);
                                    patchReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                                    patchReq.Content = new ByteArrayContent(data);
                                    patchReq.Content.Headers.ContentType = new MediaTypeHeaderValue(mimeType);
                                    response = await _httpClient.SendAsync(patchReq, ct);
                                }
                            }
                        }
                        catch { }
                    }
                }

                if (response != null && response.IsSuccessStatusCode)
                {
                    return true;
                }

                int status = response != null ? (int)response.StatusCode : 0;
                string errContent = response != null ? await response.Content.ReadAsStringAsync() : "No response";

                // Xử lý Quota Exceeded / Rate Limit (403, 429) học từ Comic Downloader GMTPC Avalonia
                if (status == 429 || status == 403)
                {
                    quotaRetryCount++;
                    if (quotaRetryCount <= maxQuotaRetries)
                    {
                        string waitMsg = $"⚠️ Quota Google Drive tạm đầy ({fileName}). Tự động chờ 4s rồi thử lại (lần {quotaRetryCount}/{maxQuotaRetries})...";
                        NotifyStatus(waitMsg);
                        await Task.Delay(4000, ct);
                        token = await GoogleAuthService.Instance.GetValidAccessTokenAsync(ct, forceRefresh: true);
                        continue;
                    }
                    throw new Exception($"Google Drive Quota Exceeded cho '{fileName}': {errContent}");
                }

                if (status == 401)
                {
                    token = await GoogleAuthService.Instance.GetValidAccessTokenAsync(ct, forceRefresh: true);
                    if (!string.IsNullOrEmpty(token)) continue;
                }

                if (status >= 500 && networkRetryCount < maxNetworkRetries)
                {
                    networkRetryCount++;
                    NotifyStatus($"Lỗi máy chủ ({status}) khi tải '{fileName}'. Thử lại lần {networkRetryCount}...");
                    await Task.Delay(3000, ct);
                    continue;
                }

                throw new Exception($"Tải tệp '{fileName}' lên Drive thất bại ({status}): {errContent}");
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

            try
            {
                string folderId = await EnsureTargetFolderAsync(token, ct);
                if (string.IsNullOrEmpty(folderId))
                {
                    return new GoogleSyncResult
                    {
                        Success = false,
                        Action = GoogleSyncAction.Failed,
                        Message = $"Chưa tìm thấy thư mục '{TargetFolderName}' trên Google Drive."
                    };
                }

                // 1. Liệt kê danh sách tất cả các tệp trong thư mục 'GhostKey VN'
                NotifyStatus($"Đang tìm kiếm tệp sao lưu trong thư mục '{TargetFolderName}'...");
                string queryUrl = $"https://www.googleapis.com/drive/v3/files?spaces=drive&q='{folderId}'+in+parents+and+trashed+=+false&fields=files(id,name,modifiedTime)";

                var remoteFiles = new Dictionary<string, string>();
                using (var req = new HttpRequestMessage(HttpMethod.Get, queryUrl))
                {
                    req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                    using (var res = await _httpClient.SendAsync(req, ct))
                    {
                        if (res.IsSuccessStatusCode)
                        {
                            string json = await res.Content.ReadAsStringAsync();
                            var dict = _serializer.Deserialize<Dictionary<string, object>>(json);
                            if (dict.ContainsKey("files") && dict["files"] is System.Collections.ArrayList files)
                            {
                                foreach (var f in files)
                                {
                                    if (f is Dictionary<string, object> fo)
                                    {
                                        string fName = fo.ContainsKey("name") ? fo["name"]?.ToString() : null;
                                        string fId = fo.ContainsKey("id") ? fo["id"]?.ToString() : null;
                                        if (!string.IsNullOrEmpty(fName) && !string.IsNullOrEmpty(fId))
                                        {
                                            remoteFiles[fName] = fId;
                                        }
                                    }
                                }
                            }
                        }
                    }
                }

                if (remoteFiles.Count == 0)
                {
                    return new GoogleSyncResult
                    {
                        Success = false,
                        Action = GoogleSyncAction.Failed,
                        Message = $"Chưa tìm thấy tệp sao lưu nào trong thư mục '{TargetFolderName}' trên Google Drive để tải về."
                    };
                }

                string cfgDir = SettingsManager.GetConfigDirectory();
                if (!Directory.Exists(cfgDir)) Directory.CreateDirectory(cfgDir);

                // 2. Tải về từng tệp cấu hình rời
                int downloadedCount = 0;
                foreach (var kvp in remoteFiles)
                {
                    string fileName = kvp.Key;
                    string fileId = kvp.Value;

                    if (string.Equals(fileName, SyncPackageFileName, StringComparison.OrdinalIgnoreCase))
                    {
                        continue; // Bỏ qua file package để tải sau
                    }

                    NotifyStatus($"Đang tải tệp '{fileName}' từ Google Drive...");
                    byte[] data = await DownloadSingleFileWithRetryAsync(fileId, fileName, token, ct);
                    if (data != null && data.Length > 0)
                    {
                        string targetPath = Path.Combine(cfgDir, fileName);
                        WriteAtomicBytes(targetPath, data);
                        downloadedCount++;
                    }
                }

                // 3. Nếu có file package ghostkeyvn_cloud_sync.json mà chưa có file cấu hình rời nào được tải
                if (downloadedCount == 0 && remoteFiles.ContainsKey(SyncPackageFileName))
                {
                    byte[] pkgBytes = await DownloadSingleFileWithRetryAsync(remoteFiles[SyncPackageFileName], SyncPackageFileName, token, ct);
                    if (pkgBytes != null && pkgBytes.Length > 0)
                    {
                        string pkgJson = Encoding.UTF8.GetString(pkgBytes);
                        var package = _serializer.Deserialize<GoogleSyncPackage>(pkgJson);
                        if (package != null)
                        {
                            ApplySyncPackage(package);
                            downloadedCount++;
                        }
                    }
                }

                // 4. Nạp lại cấu hình vào app
                Application.Current?.Dispatcher?.Invoke(() =>
                {
                    try { ComfortShortcutManager.Instance.Load(); } catch { }
                    try { (Application.Current as App)?.MacroManager?.Load(); } catch { }
                });

                var result = new GoogleSyncResult
                {
                    Success = true,
                    Action = GoogleSyncAction.Downloaded,
                    Message = $"Đã tải về và áp dụng thành công {downloadedCount} tệp cấu hình từ thư mục '{TargetFolderName}' trên Google Drive!"
                };
                NotifyStatus(result.Message);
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
                NotifyStatus(result.Message);
                SyncCompleted?.Invoke(result);
                return result;
            }
        }

        private async Task<byte[]> DownloadSingleFileWithRetryAsync(string fileId, string fileName, string token, CancellationToken ct)
        {
            int quotaRetryCount = 0;
            const int maxQuotaRetries = 5;
            int networkRetryCount = 0;
            const int maxNetworkRetries = 3;

            while (true)
            {
                ct.ThrowIfCancellationRequested();

                string downloadUrl = $"https://www.googleapis.com/drive/v3/files/{fileId}?alt=media";
                using (var req = new HttpRequestMessage(HttpMethod.Get, downloadUrl))
                {
                    req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                    using (var res = await _httpClient.SendAsync(req, ct))
                    {
                        if (res.IsSuccessStatusCode)
                        {
                            return await res.Content.ReadAsByteArrayAsync();
                        }

                        int status = (int)res.StatusCode;
                        string errContent = await res.Content.ReadAsStringAsync();

                        if (status == 429 || status == 403)
                        {
                            quotaRetryCount++;
                            if (quotaRetryCount <= maxQuotaRetries)
                            {
                                string waitMsg = $"⚠️ Quota tạm đầy khi tải '{fileName}'. Chờ 4s thử lại (lần {quotaRetryCount}/{maxQuotaRetries})...";
                                NotifyStatus(waitMsg);
                                await Task.Delay(4000, ct);
                                token = await GoogleAuthService.Instance.GetValidAccessTokenAsync(ct, forceRefresh: true);
                                continue;
                            }
                            throw new Exception($"Quota exceeded khi tải '{fileName}': {errContent}");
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

                        throw new Exception($"Tải '{fileName}' thất bại ({status}): {errContent}");
                    }
                }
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
        private async Task<string> FindFileInFolderAsync(string folderId, string fileName, string token, CancellationToken ct)
        {
            try
            {
                string q = $"'{folderId}' in parents and name = '{fileName}' and trashed = false";
                string queryUrl = $"https://www.googleapis.com/drive/v3/files?spaces=drive&q={Uri.EscapeDataString(q)}&fields=files(id,name,modifiedTime)";
                using (var req = new HttpRequestMessage(HttpMethod.Get, queryUrl))
                {
                    req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                    using (var res = await _httpClient.SendAsync(req, ct))
                    {
                        if (res.IsSuccessStatusCode)
                        {
                            string json = await res.Content.ReadAsStringAsync();
                            var meta = ParseFirstFileMeta(json);
                            return meta?.Id;
                        }
                    }
                }
            }
            catch { }
            return null;
        }

        private GoogleSyncPackage GatherLocalSyncPackage()
        {
            var package = new GoogleSyncPackage
            {
                Version = 1,
                DeviceName = Environment.MachineName,
                UpdatedAt = DateTime.UtcNow.ToString("o")
            };

            string settingsPath = SettingsManager.GetConfigFilePath();
            if (File.Exists(settingsPath))
            {
                try { package.SettingsIni = File.ReadAllText(settingsPath, Encoding.UTF8); } catch { }
            }

            string shortcutsPath = ComfortShortcutManager.Instance.GetShortcutsFilePath();
            if (File.Exists(shortcutsPath))
            {
                try { package.ShortcutsJson = File.ReadAllText(shortcutsPath, Encoding.UTF8); } catch { }
            }

            string cfgDir = SettingsManager.GetConfigDirectory();
            if (Directory.Exists(cfgDir))
            {
                var extraFiles = Directory.GetFiles(cfgDir, "comfort_shortcuts_*.json*");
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

            if (!string.IsNullOrEmpty(package.SettingsIni))
            {
                string settingsPath = SettingsManager.GetConfigFilePath();
                WriteAtomic(settingsPath, package.SettingsIni);
            }

            if (!string.IsNullOrEmpty(package.ShortcutsJson))
            {
                string shortcutsPath = ComfortShortcutManager.Instance.GetShortcutsFilePath();
                WriteAtomic(shortcutsPath, package.ShortcutsJson);
            }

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

            if (!string.IsNullOrEmpty(package.MacroContent))
            {
                string macroPath = SettingsManager.GetMacroFilePath();
                WriteAtomic(macroPath, package.MacroContent);
            }
        }

        private static void WriteAtomic(string dst, string content)
        {
            WriteAtomicBytes(dst, Encoding.UTF8.GetBytes(content));
        }

        private static void WriteAtomicBytes(string dst, byte[] bytes)
        {
            string tmp = $"{dst}.tmp_{Guid.NewGuid():N}.tmp";
            try
            {
                string dir = Path.GetDirectoryName(dst);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                {
                    Directory.CreateDirectory(dir);
                }

                File.WriteAllBytes(tmp, bytes);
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
            if (!string.IsNullOrEmpty(folderId))
            {
                // Kiểm tra file settings.ini hoặc sync package trong folder
                foreach (var searchName in new[] { "settings.ini", SyncPackageFileName })
                {
                    string q = $"'{folderId}' in parents and name = '{searchName}' and trashed = false";
                    string queryUrl = $"https://www.googleapis.com/drive/v3/files?spaces=drive&q={Uri.EscapeDataString(q)}&fields=files(id,name,modifiedTime)";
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
            }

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
