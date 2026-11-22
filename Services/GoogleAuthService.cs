using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using ModernKey.Config;

namespace ModernKey.Services
{
    public class GoogleUserInfo
    {
        public string Id { get; set; } = string.Empty;
        public string Email { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public string Picture { get; set; } = string.Empty;
    }

    public class GoogleAuthTokens
    {
        public string AccessToken { get; set; } = string.Empty;
        public string RefreshToken { get; set; } = string.Empty;
        public DateTime ExpiresAt { get; set; } = DateTime.MinValue;
        public string Email { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public string Picture { get; set; } = string.Empty;
    }

    public class GoogleAuthService
    {
        private static GoogleAuthService _instance;
        public static GoogleAuthService Instance => _instance ?? (_instance = new GoogleAuthService());

        // Default Desktop OAuth 2.0 Client ID for Google Drive desktop integration
        public const string DefaultClientId = "202264815644.apps.googleusercontent.com";
        public const string DefaultClientSecret = "X4Z3ca8xfWDb1Voo-F9a7ZxJ";

        public string CustomClientId { get; set; } = string.Empty;
        public string CustomClientSecret { get; set; } = string.Empty;

        public GoogleUserInfo CurrentUser { get; private set; }
        public bool IsLoggedIn => CurrentUser != null && !string.IsNullOrEmpty(CurrentUser.Email);

        public event Action<bool> AuthStateChanged;

        private GoogleAuthTokens _tokens;
        private readonly object _lock = new object();
        private readonly HttpClient _httpClient = new HttpClient();
        private readonly JavaScriptSerializer _serializer = new JavaScriptSerializer();

        public GoogleAuthService()
        {
            LoadSavedTokens();
        }

        public string GetEffectiveClientId()
        {
            if (!string.IsNullOrWhiteSpace(CustomClientId))
                return CustomClientId.Trim();
            return DefaultClientId;
        }

        public string GetEffectiveClientSecret()
        {
            if (!string.IsNullOrWhiteSpace(CustomClientSecret))
                return CustomClientSecret.Trim();
            return DefaultClientSecret;
        }

        private string GetTokenFilePath()
        {
            string newPath = SettingsManager.GetAuthFilePath();
            try
            {
                if (!File.Exists(newPath))
                {
                    string oldConfigDir = SettingsManager.GetConfigDirectory();
                    string oldPath1 = Path.Combine(oldConfigDir, "google_auth.json");
                    string oldPath2 = Path.Combine(SettingsManager.GetProfileRootDirectory(), "local", "google_auth.json");
                    string oldPath3 = Path.Combine(SettingsManager.GetProfileRootDirectory(), "google", "google_auth.json");

                    string sourcePath = File.Exists(oldPath1) ? oldPath1 : (File.Exists(oldPath2) ? oldPath2 : (File.Exists(oldPath3) ? oldPath3 : null));
                    if (!string.IsNullOrEmpty(sourcePath) && File.Exists(sourcePath))
                    {
                        File.Copy(sourcePath, newPath, true);
                    }
                }
            }
            catch { }
            return newPath;
        }

        public void ReloadTokens()
        {
            LoadSavedTokens();
        }

        private void LoadSavedTokens()
        {
            try
            {
                string path = GetTokenFilePath();
                if (File.Exists(path))
                {
                    string json = File.ReadAllText(path, Encoding.UTF8);
                    var tokens = _serializer.Deserialize<GoogleAuthTokens>(json);
                    if (tokens != null && (!string.IsNullOrEmpty(tokens.RefreshToken) || !string.IsNullOrEmpty(tokens.AccessToken)))
                    {
                        _tokens = tokens;
                        CurrentUser = new GoogleUserInfo
                        {
                            Email = tokens.Email,
                            Name = tokens.Name,
                            Picture = tokens.Picture
                        };
                        return;
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine("[GoogleAuth] LoadSavedTokens error: " + ex.Message);
            }

            _tokens = null;
            CurrentUser = null;
        }

        private void SaveTokens()
        {
            try
            {
                string path = GetTokenFilePath();
                string dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                {
                    Directory.CreateDirectory(dir);
                }

                if (_tokens != null)
                {
                    string json = _serializer.Serialize(_tokens);
                    File.WriteAllText(path, json, Encoding.UTF8);
                }
                else if (File.Exists(path))
                {
                    File.Delete(path);
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine("[GoogleAuth] SaveTokens error: " + ex.Message);
            }
        }

        public async Task<GoogleUserInfo> SignInWithBrowserAsync(CancellationToken ct = default)
        {
            // 1. Tìm cổng loopback khả dụng
            int port = GetRandomUnusedPort();
            string redirectUri = $"http://127.0.0.1:{port}/";

            // 2. Sinh mã PKCE: Code Verifier & Code Challenge (RFC 7636)
            string codeVerifier = GeneratePkceCodeVerifier();
            string codeChallenge = GeneratePkceCodeChallenge(codeVerifier);

            // 3. Khởi tạo HttpListener
            using (var listener = new HttpListener())
            {
                listener.Prefixes.Add(redirectUri);
                listener.Start();

                // 4. Xây dựng URL đăng nhập Google OAuth 2.0
                string clientId = GetEffectiveClientId();
                string scopes = Uri.EscapeDataString("openid email profile https://www.googleapis.com/auth/drive.appdata https://www.googleapis.com/auth/drive.file");
                string authUrl = $"https://accounts.google.com/o/oauth2/v2/auth" +
                                 $"?client_id={Uri.EscapeDataString(clientId)}" +
                                 $"&redirect_uri={Uri.EscapeDataString(redirectUri)}" +
                                 $"&response_type=code" +
                                 $"&scope={scopes}" +
                                 $"&code_challenge={Uri.EscapeDataString(codeChallenge)}" +
                                 $"&code_challenge_method=S256" +
                                 $"&access_type=offline" +
                                 $"&prompt=select_account%20consent";

                // 5. Mở trình duyệt mặc định của hệ thống
                Process.Start(new ProcessStartInfo(authUrl) { UseShellExecute = true });

                // 6. Chờ nhận phản hồi redirect từ Google qua loopback (timeout 120s)
                using (var cts = CancellationTokenSource.CreateLinkedTokenSource(ct))
                {
                    cts.CancelAfter(TimeSpan.FromSeconds(120));

                    using (cts.Token.Register(() =>
                    {
                        try { listener.Stop(); } catch { }
                    }))
                    {
                        HttpListenerContext context = null;
                        string code = null;
                        string error = null;

                        while (!cts.Token.IsCancellationRequested)
                        {
                            try
                            {
                                context = await listener.GetContextAsync();
                            }
                            catch (Exception)
                            {
                                if (ct.IsCancellationRequested)
                                    throw new OperationCanceledException("Quá trình đăng nhập đã bị hủy.", ct);
                                throw new TimeoutException("Đã hết thời gian chờ đăng nhập (120s). Vui lòng thử lại.");
                            }

                            if (context == null) continue;

                            // Bỏ qua các request favicon.ico hoặc static assets của browser
                            if (context.Request.Url.AbsolutePath.EndsWith("favicon.ico", StringComparison.OrdinalIgnoreCase))
                            {
                                try
                                {
                                    context.Response.StatusCode = 404;
                                    context.Response.Close();
                                }
                                catch { }
                                continue;
                            }

                            code = context.Request.QueryString["code"];
                            error = context.Request.QueryString["error"];

                            if (!string.IsNullOrEmpty(code) || !string.IsNullOrEmpty(error))
                            {
                                break;
                            }

                            try
                            {
                                context.Response.StatusCode = 200;
                                context.Response.Close();
                            }
                            catch { }
                        }

                        if (context == null)
                        {
                            throw new TimeoutException("Không nhận được phản hồi đăng nhập từ Google.");
                        }

                        // Trả về trang HTML thông báo đăng nhập đẹp mắt cho trình duyệt
                        string responseHtml;
                        if (!string.IsNullOrEmpty(code))
                        {
                            responseHtml = @"<!DOCTYPE html>
<html>
<head>
    <meta charset='utf-8'>
    <title>GhostKeyVN - Đăng nhập Google thành công</title>
    <style>
        body { background: #0c101b; color: #00FF66; font-family: 'Segoe UI', Tahoma, Geneva, Verdana, sans-serif; display: flex; align-items: center; justify-content: center; height: 100vh; margin: 0; }
        .box { background: #131b2e; border: 1px solid #00F0FF; padding: 40px; border-radius: 12px; text-align: center; box-shadow: 0 0 30px rgba(0, 240, 255, 0.25); max-width: 520px; }
        h2 { color: #00F0FF; margin-top: 0; font-size: 24px; }
        p { color: #cbd5e1; font-size: 15px; line-height: 1.6; }
        .badge { display: inline-block; padding: 8px 18px; background: rgba(0,255,102,0.15); color: #00FF66; border-radius: 6px; font-weight: bold; margin-top: 20px; border: 1px solid #00FF66; }
    </style>
</head>
<body>
    <div class='box'>
        <h2>ĐĂNG NHẬP GOOGLE THÀNH CÔNG!</h2>
        <p>Tài khoản Google của bạn đã được kết nối với <b>GhostKeyVN (ModernKey)</b>.</p>
        <p>Bây giờ bạn có thể đồng bộ Cài đặt, Phím tắt và Gõ tắt với Google Drive.</p>
        <div class='badge'>ĐÃ KẾT NỐI - BẠN CÓ THỂ ĐÓNG TAB NÀY</div>
    </div>
    <script>setTimeout(function() { window.close(); }, 3500);</script>
</body>
</html>";
                        }
                        else
                        {
                            responseHtml = $@"<!DOCTYPE html>
<html>
<head>
    <meta charset='utf-8'>
    <title>GhostKeyVN - Đăng nhập không thành công</title>
    <style>
        body {{ background: #0c101b; color: #FF0055; font-family: 'Segoe UI', sans-serif; display: flex; align-items: center; justify-content: center; height: 100vh; margin: 0; }}
        .box {{ background: #131b2e; border: 1px solid #FF0055; padding: 40px; border-radius: 12px; text-align: center; max-width: 520px; }}
        h2 {{ color: #FF0055; margin-top: 0; }}
        p {{ color: #cbd5e1; font-size: 15px; }}
    </style>
</head>
<body>
    <div class='box'>
        <h2>ĐĂNG NHẬP KHÔNG THÀNH CÔNG</h2>
        <p>Lỗi: {error ?? "Không nhận được mã xác thực từ Google."}</p>
        <p>Vui lòng quay lại ứng dụng và thử lại.</p>
    </div>
</body>
</html>";
                        }

                        byte[] buffer = Encoding.UTF8.GetBytes(responseHtml);
                        context.Response.ContentLength64 = buffer.Length;
                        context.Response.ContentType = "text/html; charset=utf-8";
                        await context.Response.OutputStream.WriteAsync(buffer, 0, buffer.Length);
                        context.Response.OutputStream.Close();

                        if (string.IsNullOrEmpty(code))
                        {
                            throw new Exception("Đăng nhập thất bại: " + (error ?? "Người dùng hủy thao tác."));
                        }

                        // 7. Đổi code lấy AccessToken & RefreshToken
                        await ExchangeCodeForTokensAsync(code, codeVerifier, redirectUri);

                        // 8. Lấy thông tin tài khoản người dùng
                        await FetchUserInfoAsync();

                        AuthStateChanged?.Invoke(IsLoggedIn);
                        return CurrentUser;
                    }
                }
            }
        }

        private async Task ExchangeCodeForTokensAsync(string code, string codeVerifier, string redirectUri)
        {
            string clientId = GetEffectiveClientId();
            string clientSecret = GetEffectiveClientSecret();

            var form = new List<KeyValuePair<string, string>>
            {
                new KeyValuePair<string, string>("code", code),
                new KeyValuePair<string, string>("client_id", clientId),
                new KeyValuePair<string, string>("redirect_uri", redirectUri),
                new KeyValuePair<string, string>("grant_type", "authorization_code"),
                new KeyValuePair<string, string>("code_verifier", codeVerifier)
            };

            if (!string.IsNullOrEmpty(clientSecret))
            {
                form.Add(new KeyValuePair<string, string>("client_secret", clientSecret));
            }

            var request = new HttpRequestMessage(HttpMethod.Post, "https://oauth2.googleapis.com/token")
            {
                Content = new FormUrlEncodedContent(form)
            };

            var response = await _httpClient.SendAsync(request);
            string responseText = await response.Content.ReadAsStringAsync();

            if (!response.IsSuccessStatusCode)
            {
                throw new Exception($"Lỗi nhận token từ Google ({response.StatusCode}): {responseText}");
            }

            var dict = _serializer.Deserialize<Dictionary<string, object>>(responseText);
            string accessToken = dict.ContainsKey("access_token") ? dict["access_token"]?.ToString() : string.Empty;
            string refreshToken = dict.ContainsKey("refresh_token") ? dict["refresh_token"]?.ToString() : string.Empty;
            int expiresIn = dict.ContainsKey("expires_in") ? Convert.ToInt32(dict["expires_in"]) : 3600;

            lock (_lock)
            {
                if (_tokens == null) _tokens = new GoogleAuthTokens();
                _tokens.AccessToken = accessToken;
                if (!string.IsNullOrEmpty(refreshToken))
                {
                    _tokens.RefreshToken = refreshToken;
                }
                _tokens.ExpiresAt = DateTime.UtcNow.AddSeconds(expiresIn);
                SaveTokens();
            }
        }

        public async Task<string> GetValidAccessTokenAsync(CancellationToken ct = default, bool forceRefresh = false)
        {
            lock (_lock)
            {
                if (_tokens == null) return null;
                if (!forceRefresh && !string.IsNullOrEmpty(_tokens.AccessToken) && _tokens.ExpiresAt > DateTime.UtcNow.AddMinutes(2))
                {
                    return _tokens.AccessToken;
                }
            }

            // Cần refresh token
            if (string.IsNullOrEmpty(_tokens?.RefreshToken))
            {
                return null;
            }

            string clientId = GetEffectiveClientId();
            string clientSecret = GetEffectiveClientSecret();

            var form = new List<KeyValuePair<string, string>>
            {
                new KeyValuePair<string, string>("client_id", clientId),
                new KeyValuePair<string, string>("refresh_token", _tokens.RefreshToken),
                new KeyValuePair<string, string>("grant_type", "refresh_token")
            };

            if (!string.IsNullOrEmpty(clientSecret))
            {
                form.Add(new KeyValuePair<string, string>("client_secret", clientSecret));
            }

            var request = new HttpRequestMessage(HttpMethod.Post, "https://oauth2.googleapis.com/token")
            {
                Content = new FormUrlEncodedContent(form)
            };

            var response = await _httpClient.SendAsync(request, ct);
            string responseText = await response.Content.ReadAsStringAsync();

            if (!response.IsSuccessStatusCode)
            {
                Debug.WriteLine("[GoogleAuth] Refresh token failed: " + responseText);
                return null;
            }

            var dict = _serializer.Deserialize<Dictionary<string, object>>(responseText);
            string newAccessToken = dict.ContainsKey("access_token") ? dict["access_token"]?.ToString() : string.Empty;
            int expiresIn = dict.ContainsKey("expires_in") ? Convert.ToInt32(dict["expires_in"]) : 3600;

            lock (_lock)
            {
                _tokens.AccessToken = newAccessToken;
                _tokens.ExpiresAt = DateTime.UtcNow.AddSeconds(expiresIn);
                SaveTokens();
                return _tokens.AccessToken;
            }
        }

        public async Task<GoogleUserInfo> FetchUserInfoAsync()
        {
            string token = await GetValidAccessTokenAsync();
            if (string.IsNullOrEmpty(token)) return null;

            var request = new HttpRequestMessage(HttpMethod.Get, "https://www.googleapis.com/oauth2/v3/userinfo");
            request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);

            var response = await _httpClient.SendAsync(request);
            if (!response.IsSuccessStatusCode) return null;

            string json = await response.Content.ReadAsStringAsync();
            var dict = _serializer.Deserialize<Dictionary<string, object>>(json);

            var info = new GoogleUserInfo
            {
                Id = dict.ContainsKey("sub") ? dict["sub"]?.ToString() : string.Empty,
                Email = dict.ContainsKey("email") ? dict["email"]?.ToString() : string.Empty,
                Name = dict.ContainsKey("name") ? dict["name"]?.ToString() : string.Empty,
                Picture = dict.ContainsKey("picture") ? dict["picture"]?.ToString() : string.Empty
            };

            lock (_lock)
            {
                CurrentUser = info;
                if (_tokens != null)
                {
                    _tokens.Email = info.Email;
                    _tokens.Name = info.Name;
                    _tokens.Picture = info.Picture;
                    SaveTokens();
                }
            }

            return info;
        }

        public void SignOut()
        {
            lock (_lock)
            {
                _tokens = null;
                CurrentUser = null;
                SaveTokens();
            }

            AuthStateChanged?.Invoke(false);
        }

        #region Helper Methods
        private static int GetRandomUnusedPort()
        {
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            int port = ((IPEndPoint)listener.LocalEndpoint).Port;
            listener.Stop();
            return port;
        }

        private static string GeneratePkceCodeVerifier()
        {
            byte[] bytes = new byte[32];
            using (var rng = new RNGCryptoServiceProvider())
            {
                rng.GetBytes(bytes);
            }
            return Base64UrlEncode(bytes);
        }

        private static string GeneratePkceCodeChallenge(string codeVerifier)
        {
            using (var sha256 = SHA256.Create())
            {
                byte[] hash = sha256.ComputeHash(Encoding.ASCII.GetBytes(codeVerifier));
                return Base64UrlEncode(hash);
            }
        }

        private static string Base64UrlEncode(byte[] input)
        {
            string base64 = Convert.ToBase64String(input);
            return base64.Replace("+", "-").Replace("/", "_").TrimEnd('=');
        }
        #endregion
    }
}
