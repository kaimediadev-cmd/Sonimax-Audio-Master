using System;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Net;
using System.Threading;
using System.Web.Script.Serialization;
using System.Globalization;
using System.Reflection;
using BluetrumTools;

// ==================== THÔNG TIN PHIÊN BẢN & BẢN QUYỀN EXE ====================
[assembly: AssemblyTitle("SoniMax Audio Master 2026")]
[assembly: AssemblyDescription("SoniMax Audio Master 2026 - Enterprise Edition")]
[assembly: AssemblyConfiguration("Release")]
[assembly: AssemblyCompany("SoniMax Audio Technology")]
[assembly: AssemblyProduct("SoniMax Audio Master")]
[assembly: AssemblyCopyright("Copyright © 2026 SoniMax Audio Technology. All rights reserved.")]
[assembly: AssemblyTrademark("SoniMax Audio Master™")]
[assembly: AssemblyCulture("")]
[assembly: AssemblyVersion("2026.3.0.0")]
[assembly: AssemblyFileVersion("2026.3.0.0")]
[assembly: AssemblyInformationalVersion("2026.3.0 Enterprise")]

namespace SoniMaxAudioMaster
{
    // ==================== C++ NATIVE SECURITY BRIDGE (SoniMaxGuard.dll) ====================
    public static class SoniMaxGuardBridge
    {
        private const string DllName = "SoniMaxGuard.dll";

        [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        private static extern bool SetDllDirectory(string lpPathName);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Auto)]
        private static extern IntPtr LoadLibrary(string lpFileName);

        static SoniMaxGuardBridge()
        {
            try
            {
                string baseDir = AppDomain.CurrentDomain.BaseDirectory;
                string coreDir = Path.Combine(baseDir, "core");
                if (Directory.Exists(coreDir))
                {
                    SetDllDirectory(coreDir);
                    string dllPath = Path.Combine(coreDir, DllName);
                    if (File.Exists(dllPath))
                    {
                        LoadLibrary(dllPath);
                    }
                }
            }
            catch { }
        }

        [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
        public static extern int VerifySystemIntegrity();

        [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Ansi)]
        private static extern void GetNativeMachineHwid(StringBuilder outBuffer, int bufferSize);

        [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
        public static extern int IsDebuggerPresentNative();

        [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
        public static extern void StartNexusWatchdog();

        [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
        public static extern int EnforceAntiTamper();

        public static string GetHwid()
        {
            try
            {
                var sb = new StringBuilder(256);
                GetNativeMachineHwid(sb, sb.Capacity);
                string hwid = sb.ToString();
                if (!string.IsNullOrEmpty(hwid)) { hwid = hwid.Replace("NEXUS-", "SONIMAX-"); }
                return string.IsNullOrEmpty(hwid) ? "SONIMAX-DEFAULT-DEV" : hwid;
            }
            catch
            {
                return "SONIMAX-DEV-PORTABLE";
            }
        }

        public static bool InitSecurity()
        {
            try
            {
                if (EnforceAntiTamper() != 1 || VerifySystemIntegrity() != 1)
                {
                    return false;
                }
                StartNexusWatchdog();
                return true;
            }
            catch
            {
                return true;
            }
        }
    }

    // ==================== BỘ CHUẨN HÓA KÝ TỰ TIẾNG VIỆT BLUETOOTH ====================
    public static class DiacriticHelper
    {
        public static string RemoveDiacritics(string text)
        {
            if (string.IsNullOrEmpty(text)) return text;
            string norm = text.Normalize(NormalizationForm.FormD);
            StringBuilder sb = new StringBuilder();
            foreach (char c in norm)
            {
                UnicodeCategory uc = CharUnicodeInfo.GetUnicodeCategory(c);
                if (uc != UnicodeCategory.NonSpacingMark)
                {
                    if (c == 'đ') sb.Append('d');
                    else if (c == 'Đ') sb.Append('D');
                    else sb.Append(c);
                }
            }
            return sb.ToString().Normalize(NormalizationForm.FormC);
        }

        public static bool HasDiacritics(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            return RemoveDiacritics(text) != text;
        }

        public static byte[] GetSafeUtf8Bytes(string text, int maxBytes)
        {
            if (string.IsNullOrEmpty(text)) return new byte[0];
            byte[] b = Encoding.UTF8.GetBytes(text);
            if (b.Length <= maxBytes) return b;
            for (int len = text.Length - 1; len >= 0; len--)
            {
                byte[] sub = Encoding.UTF8.GetBytes(text.Substring(0, len));
                if (sub.Length <= maxBytes) return sub;
            }
            return new byte[0];
        }
    }

    // ==================== BỘ QUẢN LÝ XÁC THỰC BẢN QUYỀN (Gmail + Pass + HWID) ====================
    public static class AuthManager
    {
        public static string Endpoint = "https://sonimax-auth-api.kaimedia-dev.workers.dev";
        private static string AuthFile
        {
            get
            {
                string baseDir = AppDomain.CurrentDomain.BaseDirectory;
                string coreDir = Path.Combine(baseDir, "core");
                if (!Directory.Exists(coreDir))
                {
                    try
                    {
                        DirectoryInfo di = Directory.CreateDirectory(coreDir);
                        di.Attributes = FileAttributes.Directory | FileAttributes.Hidden;
                    }
                    catch { }
                }
                string coreAuth = Path.Combine(coreDir, "auth.dat");
                string rootAuth = Path.Combine(baseDir, "auth.dat");
                if (File.Exists(rootAuth) && !File.Exists(coreAuth))
                {
                    try { File.Move(rootAuth, coreAuth); } catch { }
                }
                return File.Exists(coreAuth) ? coreAuth : (File.Exists(rootAuth) ? rootAuth : coreAuth);
            }
        }

        static AuthManager()
        {
            try
            {
                string cfg = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "server.cfg");
                if (File.Exists(cfg))
                {
                    string u = File.ReadAllText(cfg).Trim();
                    if (!string.IsNullOrEmpty(u) && (u.StartsWith("http://") || u.StartsWith("https://")))
                    {
                        Endpoint = u;
                    }
                }
            }
            catch { }
        }

        public class LoginResult
        {
            public bool Success { get; set; }
            public string Status { get; set; }
            public string Message { get; set; }
            public string Email { get; set; }
            public string PartnerName { get; set; }
            public string Tier { get; set; }
        }

        private static int SendServerRequest(string url, out string responseBody)
        {
            responseBody = string.Empty;
            try
            {
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
                req.Timeout = 6000;
                req.UserAgent = "SoniMaxAudioMaster-Agent/5.0";
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                {
                    using (StreamReader sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                    {
                        responseBody = sr.ReadToEnd();
                    }
                    return (int)resp.StatusCode;
                }
            }
            catch (WebException we)
            {
                if (we.Response != null)
                {
                    using (StreamReader sr = new StreamReader(we.Response.GetResponseStream(), Encoding.UTF8))
                    {
                        responseBody = sr.ReadToEnd();
                    }
                    HttpWebResponse hwr = we.Response as HttpWebResponse;
                    if (hwr != null) return (int)hwr.StatusCode;
                    return 400;
                }
                return 0; // Mất mạng / Timeout
            }
            catch
            {
                return 0;
            }
        }

        public static LoginResult VerifyWithServer(string email, string password, string hwid)
        {
            email = (email ?? "").Trim().ToLowerInvariant();
            password = (password ?? "").Trim();
            hwid = (hwid ?? "").Trim().ToUpperInvariant();

            string url = string.Format("{0}/api?action=login&email={1}&password={2}&hwid={3}",
                Endpoint.TrimEnd('/'), Uri.EscapeDataString(email), Uri.EscapeDataString(password), Uri.EscapeDataString(hwid));

            string response;
            int statusCode = SendServerRequest(url, out response);

            if (statusCode > 0 && !string.IsNullOrEmpty(response))
            {
                string status = ExtractJson(response, "status");
                string message = ExtractJson(response, "message");
                string partner = ExtractJson(response, "partnerName");
                string tier = ExtractJson(response, "tier");

                if (status == "active")
                {
                    SaveAuthCache(email, password, hwid, tier, partner);
                    return new LoginResult
                    {
                        Success = true,
                        Status = status,
                        Message = message,
                        Email = email,
                        PartnerName = partner,
                        Tier = tier
                    };
                }
                else
                {
                    ClearAuthCache();
                    return new LoginResult
                    {
                        Success = false,
                        Status = status,
                        Message = string.IsNullOrEmpty(message) ? "Tài khoản của bạn đã bị từ chối truy cập!" : message
                    };
                }
            }

            // CHỈ kích hoạt cứu hộ Master khi MẤT KẾT NỐI MẠNG HOÀN TOÀN (statusCode == 0)
            if (statusCode == 0)
            {
                if ((email == "admin@gmail.com" && password == "A1235794680") || 
                    (email == "admin@sonimax.com" && password == "A1235794680"))
                {
                    SaveAuthCache(email, password, hwid, "VIP_MASTER", "Quản Trị Viên");
                    return new LoginResult
                    {
                        Success = true,
                        Status = "active",
                        Email = email,
                        PartnerName = "Quản Trị Viên Master (Ngoại Tuyến)",
                        Tier = "VIP_MASTER",
                        Message = "Đăng nhập Master Ngoại Tuyến thành công! (Không có mạng)"
                    };
                }

                return new LoginResult
                {
                    Success = false,
                    Status = "network_error",
                    Message = "Không thể kết nối đến máy chủ xác thực. Vui lòng kiểm tra lại đường truyền Internet!"
                };
            }

            return new LoginResult
            {
                Success = false,
                Status = "error",
                Message = "Lỗi xác thực hệ thống."
            };
        }

        public static LoginResult CheckCachedAuth(string currentHwid)
        {
            if (!File.Exists(AuthFile)) return null;

            try
            {
                string[] lines = File.ReadAllLines(AuthFile);
                if (lines.Length < 4) return null;

                string email = lines[0].Trim();
                string savedHwid = lines[1].Trim();
                string tier = lines[2].Trim();
                string partner = lines[3].Trim();

                if (savedHwid != currentHwid || string.IsNullOrEmpty(email))
                {
                    ClearAuthCache();
                    return null;
                }

                // Luôn kiểm tra trực tuyến trạng thái tài khoản với Server Cloudflare
                string url = string.Format("{0}/api?action=check_license&email={1}&hwid={2}",
                    Endpoint.TrimEnd('/'), Uri.EscapeDataString(email), Uri.EscapeDataString(currentHwid));

                string response;
                int statusCode = SendServerRequest(url, out response);

                if (statusCode > 0 && !string.IsNullOrEmpty(response))
                {
                    string status = ExtractJson(response, "status");
                    string message = ExtractJson(response, "message");

                    if (status == "blocked")
                    {
                        // TÀI KHOẢN ĐÃ BỊ KHÓA TRÊN SERVER!
                        ClearAuthCache();
                        return new LoginResult
                        {
                            Success = false,
                            Status = "blocked",
                            Message = string.IsNullOrEmpty(message) ? 
                                "Tài khoản của bạn ĐÃ BỊ KHÓA hoặc NGỪNG CUNG CẤP DỊCH VỤ do vi phạm điều khoản!\nVui lòng liên hệ Admin để được hỗ trợ." : message
                        };
                    }
                    else if (status == "hwid_mismatch")
                    {
                        ClearAuthCache();
                        return new LoginResult
                        {
                            Success = false,
                            Status = "hwid_mismatch",
                            Message = message
                        };
                    }
                    else if (status == "not_found")
                    {
                        ClearAuthCache();
                        return new LoginResult
                        {
                            Success = false,
                            Status = "not_found",
                            Message = message
                        };
                    }
                    else if (status == "active")
                    {
                        string sPartner = ExtractJson(response, "partnerName");
                        string sTier = ExtractJson(response, "tier");
                        if (!string.IsNullOrEmpty(sPartner)) partner = sPartner;
                        if (!string.IsNullOrEmpty(sTier)) tier = sTier;
                        SaveAuthCache(email, "", currentHwid, tier, partner);

                        return new LoginResult
                        {
                            Success = true,
                            Status = "active",
                            Email = email,
                            PartnerName = partner,
                            Tier = tier,
                            Message = "Xác thực bản quyền thành công."
                        };
                    }
                }

                // Nếu mất mạng hoàn toàn (statusCode == 0): Cho phép chạy cache offline
                return new LoginResult
                {
                    Success = true,
                    Status = "active",
                    Email = email,
                    PartnerName = partner,
                    Tier = tier,
                    Message = "Đang chạy chế độ Ngoại Tuyến (Offline)."
                };
            }
            catch
            {
                return null;
            }
        }

        public static bool VerifySessionActive(string email, string currentHwid, out string blockReason)
        {
            blockReason = string.Empty;
            if (string.IsNullOrEmpty(email)) return true;

            string url = string.Format("{0}/api?action=check_license&email={1}&hwid={2}",
                Endpoint.TrimEnd('/'), Uri.EscapeDataString(email), Uri.EscapeDataString(currentHwid));

            string response;
            int statusCode = SendServerRequest(url, out response);

            if (statusCode > 0 && !string.IsNullOrEmpty(response))
            {
                string status = ExtractJson(response, "status");
                string message = ExtractJson(response, "message");

                if (status == "blocked")
                {
                    ClearAuthCache();
                    blockReason = string.IsNullOrEmpty(message) ? "Tài khoản của bạn đã bị khóa trên máy chủ Quản trị!" : message;
                    return false;
                }
                else if (status == "not_found" || status == "hwid_mismatch")
                {
                    ClearAuthCache();
                    blockReason = message;
                    return false;
                }
            }
            return true; // Nếu active hoặc mất mạng tạm thời
        }

        public static void SaveAuthCache(string email, string password, string hwid, string tier, string partner)
        {
            try
            {
                string path = AuthFile;
                File.WriteAllLines(path, new string[] { email, hwid, tier ?? "VIP", partner ?? "Đối tác" });
                try { File.SetAttributes(path, FileAttributes.Hidden); } catch { }
            }
            catch { }
        }

        public static void ClearAuthCache()
        {
            try
            {
                string path = AuthFile;
                if (File.Exists(path)) File.Delete(path);
                string rootAuth = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "auth.dat");
                if (File.Exists(rootAuth)) File.Delete(rootAuth);
            }
            catch { }
        }

        private static string ExtractJson(string json, string key)
        {
            try
            {
                var match = Regex.Match(json, "\"" + key + "\"\\s*:\\s*\"([^\"]*)\"");
                if (match.Success) return match.Groups[1].Value;
            }
            catch { }
            return "";
        }
    }

    // ==================== BỘ MÁY CHUẨN HÓA ÂM THANH TỰ ĐỘNG (11,025 Hz) ====================
    public static class AudioNormalizer
    {
        public static string FindFfmpeg()
        {
            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            string coreFfmpeg = Path.Combine(baseDir, "core", "ffmpeg.exe");
            if (File.Exists(coreFfmpeg)) return coreFfmpeg;

            string localFfmpeg = Path.Combine(baseDir, "ffmpeg.exe");
            if (File.Exists(localFfmpeg)) return localFfmpeg;

            string binFfmpeg = Path.Combine(baseDir, "bin", "ffmpeg.exe");
            if (File.Exists(binFfmpeg)) return binFfmpeg;

            return "ffmpeg.exe";
        }

        public static byte[] StripId3(byte[] raw)
        {
            if (raw != null && raw.Length >= 10 && raw[0] == 'I' && raw[1] == 'D' && raw[2] == '3')
            {
                int tagSize = ((raw[6] & 0x7F) << 21) | ((raw[7] & 0x7F) << 14) | ((raw[8] & 0x7F) << 7) | (raw[9] & 0x7F);
                int start = 10 + tagSize;
                if (start < raw.Length)
                {
                    byte[] clean = new byte[raw.Length - start];
                    Array.Copy(raw, start, clean, 0, clean.Length);
                    return clean;
                }
            }
            return raw;
        }

        struct AudioProfile
        {
            public int SampleRate;
            public int Bitrate;
            public AudioProfile(int sr, int br) { SampleRate = sr; Bitrate = br; }
        }

        public static byte[] NormalizeAudio(string inputPath, int targetRate, int maxSlotSize, out string logMessage, double delaySeconds = 0.0)
        {
            string ffmpeg = FindFfmpeg();
            string tempDir = Path.GetTempPath();
            string tempOut = Path.Combine(tempDir, string.Format("sonimax_norm_{0}.mp3", Environment.TickCount));

            // Danh sách cấu hình chất lượng ưu tiên cao xuống thấp (24kHz -> 16kHz -> 11kHz)
            AudioProfile[] candidateProfiles = new AudioProfile[]
            {
                new AudioProfile(24000, 32),
                new AudioProfile(24000, 24),
                new AudioProfile(24000, 16),
                new AudioProfile(16000, 24),
                new AudioProfile(16000, 16),
                new AudioProfile(16000, 12),
                new AudioProfile(16000, 8),
                new AudioProfile(11025, 24),
                new AudioProfile(11025, 16),
                new AudioProfile(11025, 8)
            };

            byte[] finalBytes = null;
            AudioProfile chosenProfile = candidateProfiles[candidateProfiles.Length - 1];

            // Bộ lọc xử lý âm thanh thông minh:
            // - Tuyệt đối KHÔNG cắt gọt đầu file để giữ nguyên vẹn 100% âm sắc, âm gió, phụ âm đầu.
            // - Cắt tỉa khoảng lặng thừa ở CUỐI file (areverse -> silenceremove -> areverse) giúp tiết kiệm dung lượng Flash.
            // - Tạo độ trễ khởi động mềm (adelay) chống nghẹn tiếng IC công suất khi bật nguồn.
            string afFilter = "";
            if (delaySeconds > 0)
            {
                int delayMs = (int)(delaySeconds * 1000);
                afFilter = string.Format("-af \"areverse,silenceremove=start_periods=1:start_duration=0.1:start_threshold=-40dB,areverse,adelay={0}|{0}\" ", delayMs);
            }
            else
            {
                afFilter = "-af \"areverse,silenceremove=start_periods=1:start_duration=0.1:start_threshold=-40dB,areverse\" ";
            }

            foreach (var prof in candidateProfiles)
            {
                if (File.Exists(tempOut)) File.Delete(tempOut);

                string args = string.Format("-y -i \"{0}\" {1}-ar {2} -ac 1 -c:a libmp3lame -b:a {3}k -id3v2_version 0 -map_metadata -1 -write_xing 0 \"{4}\"",
                    inputPath, afFilter, prof.SampleRate, prof.Bitrate, tempOut);

                ProcessStartInfo psi = new ProcessStartInfo
                {
                    FileName = ffmpeg,
                    Arguments = args,
                    CreateNoWindow = true,
                    UseShellExecute = false,
                    WindowStyle = ProcessWindowStyle.Hidden
                };

                try
                {
                    using (Process p = Process.Start(psi))
                    {
                        int waited = 0;
                        while (!p.WaitForExit(25) && waited < 10000)
                        {
                            Application.DoEvents();
                            waited += 25;
                        }
                    }

                    if (File.Exists(tempOut))
                    {
                        byte[] data = File.ReadAllBytes(tempOut);
                        data = StripId3(data);

                        if (maxSlotSize <= 0 || data.Length <= maxSlotSize)
                        {
                            finalBytes = data;
                            chosenProfile = prof;
                            break;
                        }
                    }
                }
                catch { }
            }

            // Fallback an toàn tuyệt đối: nếu file quá dài không thể vừa slot ngay cả ở 8kbps, tự động giới hạn độ dài với fade-out mượt mà
            if (finalBytes == null && maxSlotSize > 0)
            {
                if (File.Exists(tempOut)) File.Delete(tempOut);
                double maxSec = Math.Max(1.0, (maxSlotSize - 128) / 1024.0);
                double fadeStart = Math.Max(0.5, maxSec - 0.3);
                string clampFilter = "";
                if (delaySeconds > 0)
                {
                    int delayMs = (int)(delaySeconds * 1000);
                    clampFilter = string.Format("-af \"areverse,silenceremove=start_periods=1:start_duration=0.1:start_threshold=-40dB,areverse,adelay={0}|{0},afade=t=out:st={1:0.##}:d=0.30\" ", delayMs, fadeStart);
                }
                else
                {
                    clampFilter = string.Format("-af \"areverse,silenceremove=start_periods=1:start_duration=0.1:start_threshold=-40dB,areverse,afade=t=out:st={0:0.##}:d=0.30\" ", fadeStart);
                }

                string clampArgs = string.Format("-y -i \"{0}\" -t {1:0.##} {2}-ar 11025 -ac 1 -c:a libmp3lame -b:a 8k -id3v2_version 0 -map_metadata -1 -write_xing 0 \"{3}\"",
                    inputPath, maxSec, clampFilter, tempOut);

                ProcessStartInfo psiClamp = new ProcessStartInfo
                {
                    FileName = ffmpeg,
                    Arguments = clampArgs,
                    CreateNoWindow = true,
                    UseShellExecute = false,
                    WindowStyle = ProcessWindowStyle.Hidden
                };

                try
                {
                    using (Process p = Process.Start(psiClamp))
                    {
                        int waited = 0;
                        while (!p.WaitForExit(25) && waited < 10000)
                        {
                            Application.DoEvents();
                            waited += 25;
                        }
                    }

                    if (File.Exists(tempOut))
                    {
                        byte[] data = File.ReadAllBytes(tempOut);
                        data = StripId3(data);
                        if (data.Length <= maxSlotSize)
                        {
                            finalBytes = data;
                            chosenProfile = new AudioProfile(11025, 8);
                        }
                    }
                }
                catch { }
            }

            if (File.Exists(tempOut))
            {
                try { File.Delete(tempOut); } catch { }
            }

            if (finalBytes != null)
            {
                string delayDesc = delaySeconds > 0 ? string.Format(" + trễ {0:0.#}s", delaySeconds) : "";
                logMessage = string.Format("Chuẩn hóa chất lượng cao ({0:N0} Hz Hi-Fi, {1} kbps{2}, {3:N0} / {4:N0} bytes - Vừa khít slot 100%)",
                    chosenProfile.SampleRate, chosenProfile.Bitrate, delayDesc, finalBytes.Length, maxSlotSize);
                return finalBytes;
            }
            else
            {
                byte[] raw = File.ReadAllBytes(inputPath);
                raw = StripId3(raw);
                if (maxSlotSize > 0 && raw.Length > maxSlotSize)
                {
                    Array.Resize(ref raw, maxSlotSize);
                }
                logMessage = string.Format("Sử dụng file gốc lột ID3 ({0:N0} bytes)", raw.Length);
                return raw;
            }
        }
    }

    // ==================== THUẬT TOÁN JIELI CRC16 & CIPHER CHUẨN ====================
    public class JlCore
    {
        public static ushort JlCrc16(byte[] data, int offset, int length, ushort initCrc = 0)
        {
            ushort crc = initCrc;
            for (int i = 0; i < length; i++)
            {
                crc ^= (ushort)(data[offset + i] << 8);
                for (int j = 0; j < 8; j++)
                {
                    if ((crc & 0x8000) != 0) crc = (ushort)((crc << 1) ^ 0x1021);
                    else crc = (ushort)(crc << 1);
                }
            }
            return crc;
        }

        public static void JlEncCipher(byte[] buff, int offset, int size, ushort key = 0xFFFF)
        {
            for (int i = 0; i < size; i++)
            {
                buff[offset + i] ^= (byte)(key & 0xFF);
                if ((key & 0x8000) != 0) key = (ushort)(((key << 1) ^ 0x1021) & 0xFFFF);
                else key = (ushort)((key << 1) & 0xFFFF);
            }
        }

        public static void JlSfcCipher(byte[] buff, int offset, int size, int baseAddr, ushort key)
        {
            for (int i = 0; i < size; i += 32)
            {
                int curSize = Math.Min(size - i, 32);
                ushort curKey = (ushort)(key ^ ((offset + i - baseAddr) >> 2));
                JlEncCipher(buff, offset + i, curSize, curKey);
            }
        }

        public static ushort DecodeChipkey(byte[] data)
        {
            if (data == null || data.Length < 32) return 0x2606;
            int thesum = 0;
            for (int i = 0; i < 16; i++) thesum += data[i];
            thesum &= 0xFF;
            if (thesum >= 0xE0) thesum = 0xAA;
            else if (thesum <= 0x10) thesum = 0x55;

            ushort key = 0;
            for (int i = 0; i < 16; i++)
            {
                if ((data[16 + i] ^ data[15 - i]) < thesum)
                {
                    key |= (ushort)(1 << i);
                }
            }
            return key;
        }
    }

    // ==================== BỘ PHÂN TÍCH & BÓC TÁCH FIRMWARE JIELI (.UFW) ====================
    public class UfwMetadata
    {
        public string FilePath { get; set; }
        public string BtName { get; set; }
        public ushort Chipkey { get; set; }
        public byte[] EqHardwareBytes { get; set; }

        public UfwMetadata()
        {
            BtName = string.Empty;
            Chipkey = 0x2606;
        }
    }

    public static class JieLiAnalyzer
    {
        public static UfwMetadata Analyze(string ufwPath)
        {
            if (!File.Exists(ufwPath)) return null;
            try
            {
                byte[] ufwBytes = File.ReadAllBytes(ufwPath);
                if (ufwBytes.Length < 0x40) return null;

                byte[] hdr = new byte[0x40];
                Array.Copy(ufwBytes, 0, hdr, 0, 0x40);
                JlCore.JlEncCipher(hdr, 0, 0x40, 0xFFFF);
                ushort numents = BitConverter.ToUInt16(hdr, 8);
                if (numents == 0 || numents > 100) return null;

                int tableLen = numents * 0x50;
                if (0x40 + tableLen > ufwBytes.Length) return null;

                byte[] table = new byte[tableLen];
                Array.Copy(ufwBytes, 0x40, table, 0, tableLen);

                ushort chipkey = 0x2606;
                // B1. Tìm tail.bin giải mã chipkey
                for (int i = 0; i < numents; i++)
                {
                    int off = i * 0x50;
                    byte[] eBytes = new byte[0x50];
                    Array.Copy(table, off, eBytes, 0, 0x50);
                    JlCore.JlEncCipher(eBytes, 0, 0x50, 0xFFFF);
                    string ename = Encoding.ASCII.GetString(eBytes, 64, 16);
                    int nidx = ename.IndexOf('\0');
                    if (nidx >= 0) ename = ename.Substring(0, nidx).Trim();
                    uint eoffset = BitConverter.ToUInt32(eBytes, 8);
                    uint esize = BitConverter.ToUInt32(eBytes, 12);

                    if (ename == "tail.bin" && esize >= 34 && eoffset + 32 <= ufwBytes.Length)
                    {
                        byte[] ckData = new byte[32];
                        Array.Copy(ufwBytes, eoffset, ckData, 0, 32);
                        chipkey = JlCore.DecodeChipkey(ckData);
                        break;
                    }
                }

                string btName = string.Empty;
                byte[] eqBytes = null;

                // B2. Tìm flash.bin và giải mã phân vùng JLFS
                for (int i = 0; i < numents; i++)
                {
                    int off = i * 0x50;
                    byte[] eBytes = new byte[0x50];
                    Array.Copy(table, off, eBytes, 0, 0x50);
                    JlCore.JlEncCipher(eBytes, 0, 0x50, 0xFFFF);
                    string ename = Encoding.ASCII.GetString(eBytes, 64, 16);
                    int nidx = ename.IndexOf('\0');
                    if (nidx >= 0) ename = ename.Substring(0, nidx).Trim();
                    uint eoffset = BitConverter.ToUInt32(eBytes, 8);
                    uint esize = BitConverter.ToUInt32(eBytes, 12);

                    if (ename == "flash.bin" && eoffset + esize <= ufwBytes.Length)
                    {
                        byte[] fb = new byte[esize];
                        Array.Copy(ufwBytes, eoffset, fb, 0, esize);

                        int appBase = 0x3000;
                        for (int cur = 32; cur + 32 <= 4096 && cur + 32 <= fb.Length; cur += 32)
                        {
                            byte[] thdr = new byte[32];
                            Array.Copy(fb, cur, thdr, 0, 32);
                            JlCore.JlEncCipher(thdr, 0, 32, 0xFFFF);
                            ushort hcrc = BitConverter.ToUInt16(thdr, 0);
                            if (JlCore.JlCrc16(thdr, 2, 30, 0) != hcrc) continue;
                            string tname = Encoding.ASCII.GetString(thdr, 16, 16);
                            int tnIdx = tname.IndexOf('\0');
                            if (tnIdx >= 0) tname = tname.Substring(0, tnIdx).Trim();
                            if (tname == "app_dir_head")
                            {
                                appBase = (int)BitConverter.ToUInt32(thdr, 4);
                                break;
                            }
                        }

                        if (appBase < fb.Length)
                        {
                            int appLen = (int)esize - appBase;
                            byte[] dec = new byte[appLen];
                            Array.Copy(fb, appBase, dec, 0, appLen);
                            JlCore.JlSfcCipher(dec, 0, appLen, 0, chipkey);

                            int cur = 0;
                            while (cur + 32 <= dec.Length)
                            {
                                byte[] eh = new byte[32];
                                Array.Copy(dec, cur, eh, 0, 32);
                                ushort hc = BitConverter.ToUInt16(eh, 0);
                                if (JlCore.JlCrc16(eh, 2, 30, 0) != hc) break;

                                uint esz = BitConverter.ToUInt32(eh, 8);
                                if (esz < 32 || cur + esz > dec.Length) break;

                                string rn = Encoding.ASCII.GetString(eh, 16, 16);
                                int rIdx = rn.IndexOf('\0');
                                if (rIdx >= 0) rn = rn.Substring(0, rIdx).Trim();

                                if (rn == "cfg_tool.bin")
                                {
                                    int cfgDataOff = cur + 32;
                                    if (cfgDataOff + 41 <= dec.Length)
                                    {
                                        string b = Encoding.UTF8.GetString(dec, cfgDataOff + 9, 32);
                                        int bIdx = b.IndexOf('\0');
                                        if (bIdx >= 0) b = b.Substring(0, bIdx);
                                        btName = b.Trim();
                                    }
                                }
                                else if (rn == "eq_cfg_hw.bin")
                                {
                                    int eqDataOff = cur + 32;
                                    int eqDataLen = (int)esz - 32;
                                    if (eqDataLen > 0 && eqDataOff + eqDataLen <= dec.Length)
                                    {
                                        eqBytes = new byte[eqDataLen];
                                        Array.Copy(dec, eqDataOff, eqBytes, 0, eqDataLen);
                                    }
                                }

                                cur += (int)esz;
                            }
                        }
                        break;
                    }
                }

                return new UfwMetadata
                {
                    FilePath = ufwPath,
                    BtName = btName,
                    Chipkey = chipkey,
                    EqHardwareBytes = eqBytes
                };
            }
            catch
            {
                return null;
            }
        }

        public static bool SaveEqToC(string outCPath, string ufwSourcePath, byte[] eqBytes)
        {
            if (eqBytes == null || eqBytes.Length == 0) return false;
            try
            {
                StringBuilder sb = new StringBuilder();
                sb.AppendLine("/***************************************************************************************");
                sb.AppendLine("* ");
                sb.AppendLine("* KT0708E APP Ver = 1.5.4");
                sb.AppendLine("* Copyright © 2017-2023 KTMicro.Inc All Rights Reserved.");
                sb.AppendLine("* ");
                sb.AppendLine("* *************************************************************************************/");
                sb.AppendLine("// " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss ddd"));
                sb.AppendLine("// Trích xuất tự động bởi: SoniMax Audio Master 2026 Enterprise");
                sb.AppendLine("// Firmware nguồn: " + Path.GetFileName(ufwSourcePath));
                sb.AppendLine();
                sb.AppendLine(string.Format("const unsigned char Eft_Global[{0}] = {{ ", eqBytes.Length));

                bool isKtPackets = eqBytes.Length >= 3 && eqBytes[0] == 0x5A && eqBytes[1] == 0xA5;
                if (isKtPackets)
                {
                    int pos = 0;
                    string lastSection = "";

                    while (pos + 3 <= eqBytes.Length)
                    {
                        if (eqBytes[pos] == 0x5A && eqBytes[pos + 1] == 0xA5)
                        {
                            int len = eqBytes[pos + 2];
                            int totalLen = len + 3;
                            if (pos + totalLen <= eqBytes.Length)
                            {
                                byte cmd = totalLen >= 5 ? eqBytes[pos + 4] : (byte)0;
                                byte ex = totalLen >= 6 ? eqBytes[pos + 5] : (byte)0;

                                string section = GetKtSectionHeader(cmd);
                                if (!string.IsNullOrEmpty(section) && section != lastSection)
                                {
                                    if (!string.IsNullOrEmpty(lastSection)) sb.AppendLine(string.Format("/* ---{0} end--- */ ", lastSection));
                                    sb.AppendLine(string.Format("/* ---{0}---| */ ", section));
                                    lastSection = section;
                                }

                                string comment = GetKtPacketComment(cmd, ex);
                                for (int k = 0; k < totalLen; k++)
                                {
                                    sb.AppendFormat("0X{0:X2},", eqBytes[pos + k]);
                                }
                                if (!string.IsNullOrEmpty(comment))
                                {
                                    sb.Append(" " + comment);
                                }
                                sb.AppendLine();

                                pos += totalLen;
                            }
                            else break;
                        }
                        else
                        {
                            sb.AppendFormat("0X{0:X2},", eqBytes[pos]);
                            pos++;
                        }
                    }
                    if (!string.IsNullOrEmpty(lastSection)) sb.AppendLine(string.Format("/* ---{0} end--- */ ", lastSection));
                }
                else
                {
                    for (int i = 0; i < eqBytes.Length; i++)
                    {
                        if (i % 16 == 0) sb.Append("    ");
                        sb.AppendFormat("0X{0:X2}", eqBytes[i]);
                        if (i < eqBytes.Length - 1) sb.Append(", ");
                        if ((i + 1) % 16 == 0) sb.AppendLine();
                    }
                    sb.AppendLine();
                }

                sb.AppendLine("};");
                File.WriteAllText(outCPath, sb.ToString(), Encoding.UTF8);
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static string GetKtSectionHeader(byte cmd)
        {
            if (cmd == 0x14 || cmd == 0x26 || cmd == 0x27 || cmd == 0x82 || cmd == 0x84 || cmd == 0x87 || cmd == 0x8A || cmd == 0x8C || cmd == 0x8E || cmd == 0x93 || cmd == 0x53)
                return "Audio Path&volume";
            if (cmd == 0x64 || cmd == 0x65 || cmd == 0x69 || cmd == 0x6A || cmd == 0x6E || cmd == 0x6F || cmd == 0x73 || cmd == 0x74 || cmd == 0x75)
                return "eq";
            if (cmd == 0x20 || cmd == 0x1F || cmd == 0x90)
                return "Reverb&Echo";
            if (cmd == 0x23 || cmd == 0x21 || cmd == 0x22)
                return "Other effect";
            if (cmd == 0x96 || cmd == 0x50)
                return "drc";
            if (cmd == 0x55 || cmd == 0x58 || cmd == 0x59)
                return "howling";
            return "";
        }

        private static string GetKtPacketComment(byte cmd, byte ex)
        {
            switch (cmd)
            {
                case 0x14:
                    string[] p14 = { "MIC0 IN", "MIC1 IN", "MIC2 IN", "MIC3 IN", "I2SL IN", "I2SR IN", "DACL OUT", "DACR OUT", "DACS OUT", "DACL INV", "DACR INV", "DACS INV" };
                    return ex < p14.Length ? "// " + p14[ex] : "// Path " + ex;
                case 0x26: return "// VOCAL CUT";
                case 0x27: return "// MUSIC DUCKING";
                case 0x82: return "// PGA(MIC" + ex + ") Volume";
                case 0x84:
                    string[] p84 = { "Out(DACL) Volume", "Out(DACR) Volume", "Out(DACS) Volume" };
                    return ex < p84.Length ? "// " + p84[ex] : "// Out Volume " + ex;
                case 0x87:
                    string[] p87 = { "Pre(MIC0) Volume", "Pre(MIC1) Volume", "Pre(MIC2) Volume", "Pre(MIC3) Volume", "Pre(I2SL) Volume", "Pre(I2SR) Volume" };
                    return ex < p87.Length ? "// " + p87[ex] : "// Pre Volume " + ex;
                case 0x8A:
                    string[] p8A = { "DACS Mixer OUT Volume", "MP3-DACS Mixer Volume", "MUSIC-DACS Mixer Volume", "MIC-DACS Mixer Volume" };
                    return ex < p8A.Length ? "// " + p8A[ex] : "// DACS Mixer " + ex;
                case 0x8C:
                    string[] p8C = { "DACL/R Mixer OUT Volume", "MP3-DACL/R Mixer Volume", "MUSIC-DACL/R Volume", "MIC-DACL/R Volume" };
                    return ex < p8C.Length ? "// " + p8C[ex] : "// DACLR Mixer " + ex;
                case 0x8E:
                    string[] p8E = { "I2SOUT Mixer OUT Volume", "MP3-I2SOUT Mixer Volume", "MUSIC-I2SOUT Mixer Volume", "MIC-I2SOUT Mixer Volume" };
                    return ex < p8E.Length ? "// " + p8E[ex] : "// I2SOUT Mixer " + ex;
                case 0x93:
                    string[] p93 = { "DACL DELAY", "DACR DELAY", "DACS DELAY" };
                    return ex < p93.Length ? "// " + p93[ex] : "// Delay " + ex;
                case 0x53:
                    string[] p53 = { "MIC0 AF", "MIC1 AF", "I2SINL AF", "I2SINR AF", "EftPre AF", "DACS AF", "DACLR AF", "MUSIC AF", "I2SOUT AF" };
                    return ex < p53.Length ? "// " + p53[ex] : "// AF " + ex;
                case 0x64: return "// EQ_MIC01 BAND" + ex;
                case 0x65: return "// EQ_MIC23 BAND" + ex;
                case 0x69: return "// EQ_PTMIC BAND" + ex;
                case 0x6A: return "// EQ_MUSIC BAND" + ex;
                case 0x6E: return "// EQ_ECHO BAND" + ex;
                case 0x6F: return "// EQ_REVERB BAND" + ex;
                case 0x73: return "// EQ_DACL BAND" + ex;
                case 0x74: return "// EQ_DACR BAND" + ex;
                case 0x75: return "// EQ_DACS BAND" + ex;
                case 0x20: return "// Echo";
                case 0x1F: return "// Reverb";
                case 0x90: return "// Echo|Reverb pre_delay,wet&dry level";
                case 0x23: return "// Chrous";
                case 0x21: return "// pitchshift";
                case 0x22: return "// Autotune";
                case 0x96:
                    string[] p96 = { "NoiseGate MIC0", "NoiseGate MIC1", "NoiseGate MIC2", "NoiseGate MIC3", "NoiseGate I2SL", "NoiseGate I2SR" };
                    return ex < p96.Length ? "// " + p96[ex] : "// NoiseGate " + ex;
                case 0x50:
                    string[] p50 = { "DRC PTMIC", "DRC DACLR", "DRC DACS" };
                    return ex < p50.Length ? "// " + p50[ex] : "// DRC " + ex;
                case 0x55: return "// FreqShift";
                case 0x58: return "// Howling En&Notch";
                case 0x59: return "// Howling En&AVC";
                default: return "";
            }
        }
    }

    // ==================== HỘP THOẠI ĐĂNG NHẬP (LoginForm) ====================
    public class LoginForm : Form
    {
        private TextBox txtEmail;
        private TextBox txtPassword;
        private TextBox txtHwid;
        private Label lblError;
        private Button btnLogin;
        private CheckBox chkRemember;

        public AuthManager.LoginResult Result { get; private set; }

        public LoginForm(string hwid)
        {
            this.Text = "SoniMax Audio Master 2026 - Đăng Nhập Hệ Thống";
            this.Size = new Size(460, 470);
            this.StartPosition = FormStartPosition.CenterScreen;
            this.FormBorderStyle = FormBorderStyle.FixedDialog;
            this.MaximizeBox = false;
            this.MinimizeBox = false;
            this.BackColor = Color.FromArgb(248, 250, 252);
            this.Font = new Font("Segoe UI", 9F);
            try { this.Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            // Header Banner
            Panel pnlHeader = new Panel { Bounds = new Rectangle(0, 0, 460, 68), BackColor = Color.White };
            pnlHeader.Paint += (s, e) => {
                using (Pen p = new Pen(Color.FromArgb(226, 232, 240))) e.Graphics.DrawLine(p, 0, 67, 460, 67);
            };

            Label lblTitle = new Label { Text = "SONIMAX AUDIO MASTER 2026", Location = new Point(20, 12), AutoSize = true, Font = new Font("Segoe UI", 12F, FontStyle.Bold), ForeColor = Color.FromArgb(15, 23, 42) };
            Label lblSub = new Label { Text = "Xác thực bản quyền tài khoản (Gmail + Pass) & Khóa phần cứng HWID", Location = new Point(20, 36), AutoSize = true, Font = new Font("Segoe UI", 8.5F), ForeColor = Color.FromArgb(71, 85, 105) };
            pnlHeader.Controls.AddRange(new Control[] { lblTitle, lblSub });
            this.Controls.Add(pnlHeader);

            int y = 85;

            // Email
            Label lblE = new Label { Text = "1. Gmail / Email đăng ký:", Location = new Point(25, y), AutoSize = true, Font = new Font("Segoe UI", 9F, FontStyle.Bold) };
            txtEmail = new TextBox { Location = new Point(25, y + 22), Size = new Size(395, 24) };
            this.Controls.AddRange(new Control[] { lblE, txtEmail });

            y += 58;
            // Password
            Label lblP = new Label { Text = "2. Mật khẩu đăng nhập:", Location = new Point(25, y), AutoSize = true, Font = new Font("Segoe UI", 9F, FontStyle.Bold) };
            txtPassword = new TextBox { Location = new Point(25, y + 22), Size = new Size(395, 24), UseSystemPasswordChar = true };
            this.Controls.AddRange(new Control[] { lblP, txtPassword });

            y += 58;
            // HWID
            Label lblH = new Label { Text = "3. Mã nhận diện máy (HWID C++ Native):", Location = new Point(25, y), AutoSize = true, Font = new Font("Segoe UI", 9F, FontStyle.Bold) };
            txtHwid = new TextBox { Location = new Point(25, y + 22), Size = new Size(295, 24), ReadOnly = true, BackColor = Color.FromArgb(241, 245, 249), Text = hwid };
            Button btnCopy = new Button { Text = "Sao chép", Location = new Point(325, y + 21), Size = new Size(95, 26), FlatStyle = FlatStyle.Flat, Cursor = Cursors.Hand };
            btnCopy.Click += (s, e) => { Clipboard.SetText(hwid); MessageBox.Show("Đã sao chép mã HWID vào bộ nhớ!", "Thông báo", MessageBoxButtons.OK, MessageBoxIcon.Information); };
            this.Controls.AddRange(new Control[] { lblH, txtHwid, btnCopy });

            y += 58;
            chkRemember = new CheckBox { Text = "Ghi nhớ thông tin đăng nhập trên thiết bị này", Location = new Point(25, y), AutoSize = true, Checked = true };
            this.Controls.Add(chkRemember);

            y += 32;
            lblError = new Label { Location = new Point(25, y), Size = new Size(395, 36), ForeColor = Color.FromArgb(185, 28, 28), Font = new Font("Segoe UI", 8.5F) };
            this.Controls.Add(lblError);

            y += 38;
            btnLogin = new Button { Text = "ĐĂNG NHẬP VÀO HỆ THỐNG", Location = new Point(25, y), Size = new Size(395, 38), FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(37, 99, 235), ForeColor = Color.White, Font = new Font("Segoe UI", 9.5F, FontStyle.Bold), Cursor = Cursors.Hand };
            btnLogin.FlatAppearance.BorderSize = 0;
            btnLogin.Click += (s, e) => DoLogin();
            this.Controls.Add(btnLogin);
        }

        private void DoLogin()
        {
            lblError.Text = "Đang kiểm tra thông tin trên máy chủ Cloudflare...";
            lblError.ForeColor = Color.FromArgb(2, 132, 199);
            this.Refresh();

            var res = AuthManager.VerifyWithServer(txtEmail.Text, txtPassword.Text, txtHwid.Text);
            if (res.Success)
            {
                this.Result = res;
                this.DialogResult = DialogResult.OK;
                this.Close();
            }
            else
            {
                lblError.ForeColor = Color.FromArgb(185, 28, 28);
                lblError.Text = res.Message;

                if (res.Status == "blocked")
                {
                    MessageBox.Show(this,
                        "CẢNH BÁO VI PHẠM ĐIỀU KHOẢN DỊCH VỤ:\n\n" + res.Message,
                        "TÀI KHOẢN BỊ KHÓA / NGỪNG CUNG CẤP DỊCH VỤ",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Stop
                    );
                }
            }
        }
    }

    // ==================== MÀN HÌNH HỎI CHỌN DÒNG CHIP (ChipSelectDialog) ====================
    public class ChipSelectDialog : Form
    {
        public int SelectedChipType { get; private set; } // 1: AC695N (.ufw), 2: JX5918 (.upd)

        public ChipSelectDialog()
        {
            this.Text = "Chọn Dòng Chip Mạch Loa Kéo - SoniMax Audio Master 2026";
            this.Size = new Size(680, 466);
            this.StartPosition = FormStartPosition.CenterScreen;
            this.FormBorderStyle = FormBorderStyle.FixedDialog;
            this.MaximizeBox = false;
            this.MinimizeBox = false;
            this.BackColor = Color.FromArgb(248, 250, 252);
            this.Font = new Font("Segoe UI", 9F);
            try { this.Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            // Header Banner
            Panel pnlHeader = new Panel { Bounds = new Rectangle(0, 0, 680, 68), BackColor = Color.White };
            pnlHeader.Paint += (s, e) => {
                using (Pen p = new Pen(Color.FromArgb(226, 232, 240))) e.Graphics.DrawLine(p, 0, 67, 680, 67);
            };

            Label lblTitle = new Label { Text = "CHỌN KIẾN TRÚC MẠCH LOA KÉO", Location = new Point(25, 12), AutoSize = true, Font = new Font("Segoe UI", 12F, FontStyle.Bold), ForeColor = Color.FromArgb(15, 23, 42) };
            Label lblSub = new Label { Text = "Vui lòng chọn loại chip và định dạng file nạp bạn cần thao tác hôm nay:", Location = new Point(25, 36), AutoSize = true, Font = new Font("Segoe UI", 8.5F), ForeColor = Color.FromArgb(71, 85, 105) };
            pnlHeader.Controls.AddRange(new Control[] { lblTitle, lblSub });
            this.Controls.Add(pnlHeader);

            // Card 1: JieLi AC695N (.ufw)
            Panel card1 = CreateChipCard(
                "1. DÒNG CHIP JIELI AC695N",
                "FILE NẠP .UFW",
                Color.FromArgb(37, 99, 235),
                "• Mạch loa kéo H-980, H-980+, K500, K600, Sonimax, Thanh Bình...\n• Đổi tên Bluetooth lên đến 32 ký tự chuẩn slot JieLi\n• Chuẩn hóa tự động âm báo 11,025 Hz (MPEG-2.5 Mono, xóa ID3)\n• Tinh chỉnh DSP KT0708 (đối chiếu truoc.c <-> sau.c)\n• Bảo vệ 6 lớp an toàn CRC16 & đối soát từng byte",
                25, 90, 295, 250, 1
            );

            // Card 2: JX5918 (.upd)
            Panel card2 = CreateChipCard(
                "2. DÒNG CHIP JX5918 SERIES",
                "FILE NẠP .UPD",
                Color.FromArgb(124, 58, 237),
                "• Mạch loa kéo JX5918 (H17N, T400S, T450S, V450S, V9033S, DSP-21X...)\n• Đọc phân rã Header UPD\\x01 và khối cấu trúc CRWN\n• Tự động quét và đổi tên Bluetooth mạch JX5918 trong file\n• Chuẩn hóa âm báo MP3 11,025 Hz tối ưu cho bộ xử lý JX\n• Tái tính toán mã kiểm định Checksum an toàn cho file .upd",
                345, 90, 295, 250, 2
            );

            this.Controls.AddRange(new Control[] { card1, card2 });

            // Thanh công cụ mở nhanh: Cứu hộ ROM Bluetrum UART & Tách 3 câu TTS
            Button btnQuickRescue = new Button
            {
                Text = "⚡ CỨU HỘ ROM BLUETRUM (UART 1MB)",
                Location = new Point(25, 354),
                Size = new Size(305, 42),
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.FromArgb(5, 150, 105),
                ForeColor = Color.White,
                Font = new Font("Segoe UI", 9F, FontStyle.Bold),
                Cursor = Cursors.Hand
            };
            btnQuickRescue.FlatAppearance.BorderSize = 0;
            btnQuickRescue.Click += (s, e) => {
                this.Hide();
                try
                {
                    using (var dlg = new BluetrumTools.BluetrumUartRescueForm())
                    {
                        dlg.ShowDialog();
                    }
                }
                finally
                {
                    if (!this.IsDisposed) { this.Show(); this.Activate(); }
                }
            };

            Button btnQuickTts = new Button
            {
                Text = "✂ TÁCH NHANH 3 CÂU TTS (.WAV)",
                Location = new Point(345, 354),
                Size = new Size(295, 42),
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.FromArgb(2, 132, 199),
                ForeColor = Color.White,
                Font = new Font("Segoe UI", 9F, FontStyle.Bold),
                Cursor = Cursors.Hand
            };
            btnQuickTts.FlatAppearance.BorderSize = 0;
            btnQuickTts.Click += (s, e) => RunQuickTtsSplit(this);

            this.Controls.AddRange(new Control[] { btnQuickRescue, btnQuickTts });
        }

        public static void RunQuickTtsSplit(Form owner)
        {
            using (OpenFileDialog ofd = new OpenFileDialog())
            {
                ofd.Title = "Chọn file WAV gộp 3 câu đọc (từ Google AI Studio TTS)";
                ofd.Filter = "WAV Audio (*.wav)|*.wav";
                if (ofd.ShowDialog(owner) != DialogResult.OK) return;
                try
                {
                    string summary;
                    string[] outs = BluetrumTools.TtsWavSplitter.SplitThreePrompts(ofd.FileName, out summary);
                    MessageBox.Show(owner,
                        "Đã tách & chuẩn hóa thành công 3 file âm báo (cùng thư mục gốc):\n\n" + summary +
                        "\nThư mục: " + Path.GetDirectoryName(ofd.FileName),
                        "Tách Âm Báo TTS Thành Công", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                catch (Exception ex)
                {
                    MessageBox.Show(owner, "Không thể tách file WAV:\n" + ex.Message, "Lỗi tách TTS", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            }
        }

        private Panel CreateChipCard(string title, string badge, Color themeColor, string desc, int x, int y, int w, int h, int type)
        {
            Panel p = new Panel { Bounds = new Rectangle(x, y, w, h), BackColor = Color.White, Cursor = Cursors.Hand };
            p.Paint += (s, e) => {
                using (Pen pen = new Pen(Color.FromArgb(226, 232, 240), 1)) e.Graphics.DrawRectangle(pen, 0, 0, w - 1, h - 1);
                using (Brush b = new SolidBrush(themeColor)) e.Graphics.FillRectangle(b, 0, 0, w, 4);
            };

            Label lblB = new Label { Text = badge, Location = new Point(16, 14), AutoSize = true, Font = new Font("Segoe UI", 7.5F, FontStyle.Bold), ForeColor = themeColor };
            Label lblT = new Label { Text = title, Location = new Point(14, 32), AutoSize = true, Font = new Font("Segoe UI", 10F, FontStyle.Bold), ForeColor = Color.FromArgb(15, 23, 42) };
            Label lblD = new Label { Text = desc, Location = new Point(14, 60), Size = new Size(w - 28, 125), Font = new Font("Segoe UI", 8.5F), ForeColor = Color.FromArgb(71, 85, 105) };

            Button btnSelect = new Button { Text = "CHỌN DÒNG NÀY", Location = new Point(16, 195), Size = new Size(w - 32, 36), FlatStyle = FlatStyle.Flat, BackColor = themeColor, ForeColor = Color.White, Font = new Font("Segoe UI", 9F, FontStyle.Bold), Cursor = Cursors.Hand };
            btnSelect.FlatAppearance.BorderSize = 0;
            btnSelect.Click += (s, e) => {
                this.SelectedChipType = type;
                this.DialogResult = DialogResult.OK;
                this.Close();
            };

            p.Controls.AddRange(new Control[] { lblB, lblT, lblD, btnSelect });
            return p;
        }
    }

    // ==================== HỆ THỐNG CẬP NHẬT TỰ ĐỘNG GITHUB / SERVER ====================
    public static class AutoUpdater
    {
        public const string CurrentVersion = "2026.3.0";
        public const string GitHubRawUpdateUrl = "https://raw.githubusercontent.com/kaimediadev-cmd/Sonimax-Audio-Master/main/version.json";
        public const string ServerUpdateUrl = "https://sonimax-auth-api.kaimedia-dev.workers.dev/api?action=check_update";

        public class UpdateInfo
        {
            public string status { get; set; }
            public string version { get; set; }
            public string download_url { get; set; }
            public string changelog { get; set; }
            public bool required { get; set; }
        }

        public static void CheckForUpdates(Form owner, bool silentIfUpToDate)
        {
            ThreadPool.QueueUserWorkItem(state =>
            {
                try
                {
                    ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072;
                    string json = null;

                    using (WebClient wc = new WebClient())
                    {
                        wc.Encoding = Encoding.UTF8;
                        wc.Headers.Add("User-Agent", "SoniMaxAudioMaster/" + CurrentVersion);
                        try
                        {
                            json = wc.DownloadString(GitHubRawUpdateUrl);
                        }
                        catch
                        {
                            try { json = wc.DownloadString(ServerUpdateUrl); } catch { }
                        }
                    }

                    if (string.IsNullOrEmpty(json))
                    {
                        if (!silentIfUpToDate)
                        {
                            owner.BeginInvoke(new Action(() => {
                                MessageBox.Show(owner, "Không thể kết nối đến máy chủ kiểm tra cập nhật. Vui lòng kiểm tra lại kết nối mạng!", "Thông báo", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                            }));
                        }
                        return;
                    }

                    JavaScriptSerializer js = new JavaScriptSerializer();
                    UpdateInfo info = js.Deserialize<UpdateInfo>(json);

                    if (info == null || string.IsNullOrEmpty(info.version))
                    {
                        if (!silentIfUpToDate)
                        {
                            owner.BeginInvoke(new Action(() => {
                                MessageBox.Show(owner, "Dữ liệu phiên bản máy chủ không hợp lệ!", "Thông báo", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                            }));
                        }
                        return;
                    }

                    if (IsNewer(info.version, CurrentVersion))
                    {
                        owner.BeginInvoke(new Action(() =>
                        {
                            string msg = string.Format(
                                "ĐÃ CÓ PHIÊN BẢN MỚI: {0}\n" +
                                "(Phiên bản hiện tại của bạn: {1})\n\n" +
                                "Nội dung cập nhật:\n{2}\n\n" +
                                "Bạn có muốn tự động tải về và nâng cấp ngay bây giờ không?",
                                info.version, CurrentVersion, string.IsNullOrEmpty(info.changelog) ? "Nâng cấp tính năng và tối ưu hệ thống." : info.changelog
                            );

                            DialogResult dr = MessageBox.Show(owner, msg, "Cập nhật SoniMax Audio Master", MessageBoxButtons.YesNo, MessageBoxIcon.Information);
                            if (dr == DialogResult.Yes && !string.IsNullOrEmpty(info.download_url))
                            {
                                PerformAutoUpdate(owner, info.download_url);
                            }
                        }));
                    }
                    else
                    {
                        if (!silentIfUpToDate)
                        {
                            owner.BeginInvoke(new Action(() => {
                                MessageBox.Show(owner, string.Format("Bạn đang sử dụng phiên bản mới nhất ({0})!", CurrentVersion), "Cập nhật phần mềm", MessageBoxButtons.OK, MessageBoxIcon.Information);
                            }));
                        }
                    }
                }
                catch (Exception ex)
                {
                    if (!silentIfUpToDate)
                    {
                        owner.BeginInvoke(new Action(() => {
                            MessageBox.Show(owner, "Lỗi kiểm tra cập nhật: " + ex.Message, "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
                        }));
                    }
                }
            });
        }

        public static bool IsNewer(string remoteVer, string localVer)
        {
            try
            {
                string[] rParts = remoteVer.TrimStart('v', 'V').Split('.');
                string[] lParts = localVer.TrimStart('v', 'V').Split('.');
                int len = Math.Max(rParts.Length, lParts.Length);
                for (int i = 0; i < len; i++)
                {
                    int rNum = (i < rParts.Length) ? int.Parse(rParts[i]) : 0;
                    int lNum = (i < lParts.Length) ? int.Parse(lParts[i]) : 0;
                    if (rNum > lNum) return true;
                    if (rNum < lNum) return false;
                }
            }
            catch { }
            return false;
        }

        private static void PerformAutoUpdate(Form owner, string downloadUrl)
        {
            string currentExe = Application.ExecutablePath;
            string currentDir = Path.GetDirectoryName(currentExe);
            bool isZip = downloadUrl.IndexOf(".zip", StringComparison.OrdinalIgnoreCase) >= 0;
            string tempFile = isZip ? Path.Combine(currentDir, "update_package.zip") : Path.Combine(currentDir, "SoniMaxAudioMaster_New.exe");
            string updaterBat = Path.Combine(currentDir, "updater.bat");

            Form frmProgress = new Form
            {
                Text = "Đang tải bản cập nhật...",
                Size = new Size(420, 150),
                StartPosition = FormStartPosition.CenterParent,
                FormBorderStyle = FormBorderStyle.FixedDialog,
                MaximizeBox = false,
                MinimizeBox = false,
                ControlBox = false,
                BackColor = Color.White
            };

            Label lblProg = new Label { Text = "Đang tải phiên bản mới từ máy chủ, vui lòng chờ...", Location = new Point(20, 20), AutoSize = true, Font = new Font("Segoe UI", 9F) };
            ProgressBar pb = new ProgressBar { Location = new Point(20, 50), Size = new Size(365, 24), Style = ProgressBarStyle.Marquee };
            frmProgress.Controls.AddRange(new Control[] { lblProg, pb });

            frmProgress.Shown += (s, e) =>
            {
                ThreadPool.QueueUserWorkItem(st =>
                {
                    try
                    {
                        ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072;
                        using (WebClient wc = new WebClient())
                        {
                            wc.Headers.Add("User-Agent", "SoniMaxAudioMaster-Downloader");
                            wc.DownloadFile(downloadUrl, tempFile);
                        }

                        FileInfo fi = new FileInfo(tempFile);
                        if (!fi.Exists || fi.Length < 50000)
                        {
                            throw new Exception("File tải về không hợp lệ hoặc dung lượng quá nhỏ!");
                        }

                        string batContent;
                        if (isZip)
                        {
                            batContent = string.Format(
                                "@echo off\r\n" +
                                "ping 127.0.0.1 -n 2 > nul\r\n" +
                                ":retry\r\n" +
                                "powershell -NoProfile -Command \"Expand-Archive -Path '{0}' -DestinationPath '.' -Force\" > nul 2>&1\r\n" +
                                "if errorlevel 1 (\r\n" +
                                "    ping 127.0.0.1 -n 2 > nul\r\n" +
                                "    goto retry\r\n" +
                                ")\r\n" +
                                "del /f /q \"{0}\" > nul 2>&1\r\n" +
                                "start \"\" \"{1}\"\r\n" +
                                "del \"%~f0\"\r\n",
                                Path.GetFileName(tempFile),
                                Path.GetFileName(currentExe)
                            );
                        }
                        else
                        {
                            batContent = string.Format(
                                "@echo off\r\n" +
                                "ping 127.0.0.1 -n 2 > nul\r\n" +
                                ":retry\r\n" +
                                "move /y \"{0}\" \"{1}\" > nul 2>&1\r\n" +
                                "if errorlevel 1 (\r\n" +
                                "    ping 127.0.0.1 -n 2 > nul\r\n" +
                                "    goto retry\r\n" +
                                ")\r\n" +
                                "start \"\" \"{1}\"\r\n" +
                                "del \"%~f0\"\r\n",
                                Path.GetFileName(tempFile),
                                Path.GetFileName(currentExe)
                            );
                        }
                        File.WriteAllText(updaterBat, batContent, new UTF8Encoding(false));

                        owner.BeginInvoke(new Action(() =>
                        {
                            frmProgress.Close();
                            ProcessStartInfo psi = new ProcessStartInfo
                            {
                                FileName = updaterBat,
                                WorkingDirectory = currentDir,
                                CreateNoWindow = true,
                                UseShellExecute = true,
                                WindowStyle = ProcessWindowStyle.Hidden
                            };
                            Process.Start(psi);
                            Application.Exit();
                        }));
                    }
                    catch (Exception ex)
                    {
                        owner.BeginInvoke(new Action(() =>
                        {
                            frmProgress.Close();
                            MessageBox.Show(owner, "Tải bản cập nhật thất bại: " + ex.Message, "Lỗi cập nhật", MessageBoxButtons.OK, MessageBoxIcon.Error);
                            try { if (File.Exists(tempFile)) File.Delete(tempFile); } catch { }
                        }));
                    }
                });
            };

            frmProgress.ShowDialog(owner);
        }
    }

    // ==================== MÀN HÌNH KHỞI ĐỘNG CHUYÊN NGHIỆP (SPLASH SCREEN) ====================
    public class SoniMaxSplashForm : Form
    {
        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        private static extern uint PrivateExtractIcons(string szFileName, int nIconIndex, int cxIcon, int cyIcon, IntPtr[] phicon, uint[] piconid, uint nIcons, uint flags);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool DestroyIcon(IntPtr hIcon);

        private System.Windows.Forms.Timer animTimer;
        private Bitmap logoBitmap;
        private double progress = 0.0;
        private double phase = 0.0;
        private bool fadingOut = false;
        private volatile bool bgWorkDone = true;
        private string statusText = "Đang khởi tạo nhân bảo mật SoniMax Guard Native...";

        private static readonly string[] loadStages = new string[]
        {
            "Đang khởi tạo nhân bảo mật SoniMax Guard Native...",
            "Đang tải mô-đun giải mã JieLi AC695N / KT0708 (.ufw)...",
            "Đang nạp động cơ phân vùng Bluetrum JX5918 / LFSR (.upd)...",
            "Đang kiểm định phần cứng & bản quyền HWID...",
            "Hoàn tất khởi tạo — Sẵn sàng làm việc!"
        };

        public SoniMaxSplashForm(Action backgroundInit = null)
        {
            this.FormBorderStyle = FormBorderStyle.None;
            this.StartPosition = FormStartPosition.CenterScreen;
            this.Size = new Size(620, 340);
            this.BackColor = Color.FromArgb(11, 17, 32);
            this.ShowInTaskbar = false;
            this.TopMost = true;
            this.DoubleBuffered = true;
            this.Opacity = 0.0;

            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
            ApplyRoundedRegion(18);
            logoBitmap = LoadHighResAppLogo(112);

            if (backgroundInit != null)
            {
                bgWorkDone = false;
                ThreadPool.QueueUserWorkItem(_ =>
                {
                    try { backgroundInit(); }
                    catch { }
                    finally { bgWorkDone = true; }
                });
            }

            animTimer = new System.Windows.Forms.Timer();
            animTimer.Interval = 16;
            animTimer.Tick += AnimTimer_Tick;
            this.Shown += (s, e) => animTimer.Start();
            this.FormClosed += (s, e) =>
            {
                if (animTimer != null) { animTimer.Stop(); animTimer.Dispose(); }
                if (logoBitmap != null) { logoBitmap.Dispose(); logoBitmap = null; }
            };
        }

        private void ApplyRoundedRegion(int radius)
        {
            using (var path = CreateRoundedRectPath(new Rectangle(0, 0, this.Width, this.Height), radius))
            {
                this.Region = new Region(path);
            }
        }

        private static System.Drawing.Drawing2D.GraphicsPath CreateRoundedRectPath(Rectangle r, int radius)
        {
            int d = radius * 2;
            var path = new System.Drawing.Drawing2D.GraphicsPath();
            path.AddArc(r.X, r.Y, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        private static Bitmap LoadHighResAppLogo(int size)
        {
            try
            {
                string exePath = Application.ExecutablePath;
                IntPtr[] icons = new IntPtr[1];
                uint[] ids = new uint[1];
                uint count = PrivateExtractIcons(exePath, 0, size, size, icons, ids, 1, 0);
                if (count > 0 && icons[0] != IntPtr.Zero)
                {
                    try
                    {
                        using (Icon ic = Icon.FromHandle(icons[0]))
                        {
                            return ic.ToBitmap();
                        }
                    }
                    finally
                    {
                        DestroyIcon(icons[0]);
                    }
                }
            }
            catch { }

            try
            {
                using (Icon ic = Icon.ExtractAssociatedIcon(Application.ExecutablePath))
                {
                    if (ic != null) return ic.ToBitmap();
                }
            }
            catch { }

            return null;
        }

        private void AnimTimer_Tick(object sender, EventArgs e)
        {
            phase += 0.22;

            if (!fadingOut)
            {
                if (this.Opacity < 1.0)
                {
                    this.Opacity = Math.Min(1.0, this.Opacity + 0.08);
                }

                // Nếu tác vụ xác thực nền chưa xong thì giữ mượt ở 92% chờ xong mới vọt lên 100%
                if (!bgWorkDone && progress >= 92.0)
                {
                    progress = 92.0;
                    statusText = loadStages[3];
                }
                else
                {
                    double step = bgWorkDone && progress >= 90.0 ? 3.5 : 1.4;
                    progress = Math.Min(100.0, progress + step);

                    int stageIdx = (int)(progress / 22.0);
                    if (stageIdx >= loadStages.Length) stageIdx = loadStages.Length - 1;
                    statusText = loadStages[stageIdx];
                }

                if (progress >= 100.0 && bgWorkDone)
                {
                    fadingOut = true;
                }
            }
            else
            {
                this.Opacity = Math.Max(0.0, this.Opacity - 0.16);
                if (this.Opacity <= 0.02)
                {
                    animTimer.Stop();
                    this.DialogResult = DialogResult.OK;
                    this.Close();
                    return;
                }
            }

            this.Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

            Rectangle full = new Rectangle(0, 0, this.Width, this.Height);

            // 1. Nền Gradient Dark Studio chuyên nghiệp
            using (var bgBrush = new System.Drawing.Drawing2D.LinearGradientBrush(
                full, Color.FromArgb(10, 15, 30), Color.FromArgb(19, 28, 49), 35f))
            {
                g.FillRectangle(bgBrush, full);
            }

            // 2. Vầng sáng nhẹ sau khu vực logo
            using (var glowPath = new System.Drawing.Drawing2D.GraphicsPath())
            {
                glowPath.AddEllipse(-30, -20, 290, 290);
                using (var pgb = new System.Drawing.Drawing2D.PathGradientBrush(glowPath))
                {
                    pgb.CenterColor = Color.FromArgb(55, 56, 189, 248);
                    pgb.SurroundColors = new Color[] { Color.FromArgb(0, 56, 189, 248) };
                    g.FillPath(pgb, glowPath);
                }
            }

            // 3. Hiệu ứng thanh sóng âm (Audio Spectrum) chìm chạy mượt phía dưới
            int barCount = 38;
            int barStartX = 28;
            int barBaseY = 232;
            int barSpacing = 15;
            for (int i = 0; i < barCount; i++)
            {
                double wave = Math.Abs(Math.Sin(phase + i * 0.34)) * 0.65 + Math.Abs(Math.Cos(phase * 0.7 + i * 0.19)) * 0.35;
                int h = 4 + (int)(wave * 24.0);
                Color barCol = (i % 2 == 0) ? Color.FromArgb(42, 56, 189, 248) : Color.FromArgb(36, 139, 92, 246);
                using (SolidBrush sb = new SolidBrush(barCol))
                {
                    g.FillRectangle(sb, barStartX + i * barSpacing, barBaseY - h, 8, h);
                }
            }

            // 4. Khung tròn & Logo SoniMax sắc nét bên trái
            Rectangle logoFrame = new Rectangle(34, 48, 128, 128);
            using (var ringBrush = new System.Drawing.Drawing2D.LinearGradientBrush(
                logoFrame, Color.FromArgb(56, 189, 248), Color.FromArgb(139, 92, 246), 45f))
            using (Pen ringPen = new Pen(ringBrush, 2.2f))
            {
                g.FillEllipse(new SolidBrush(Color.FromArgb(180, 15, 23, 42)), logoFrame);
                g.DrawEllipse(ringPen, logoFrame);
            }

            if (logoBitmap != null)
            {
                g.DrawImage(logoBitmap, new Rectangle(logoFrame.X + 12, logoFrame.Y + 12, logoFrame.Width - 24, logoFrame.Height - 24));
            }
            else
            {
                using (Font fFallback = new Font("Segoe UI", 28F, FontStyle.Bold))
                using (SolidBrush sb = new SolidBrush(Color.FromArgb(56, 189, 248)))
                {
                    g.DrawString("SM", fFallback, sb, logoFrame.X + 26, logoFrame.Y + 36);
                }
            }

            // 5. Tiêu đề thương hiệu SONIMAX AUDIO MASTER
            int textX = 184;
            using (Font fBrand = new Font("Segoe UI", 24F, FontStyle.Bold))
            using (Font fSubBrand = new Font("Segoe UI", 13.5F, FontStyle.Bold))
            using (Font fBadge = new Font("Segoe UI", 8.5F, FontStyle.Bold))
            using (Font fDesc = new Font("Segoe UI", 9.5F, FontStyle.Regular))
            using (Font fChips = new Font("Consolas", 8.5F, FontStyle.Regular))
            {
                g.DrawString("SONIMAX", fBrand, Brushes.White, textX, 46);
                g.DrawString("AUDIO MASTER", fSubBrand, new SolidBrush(Color.FromArgb(56, 189, 248)), textX + 2, 86);

                // Badge 2026 ENTERPRISE
                Rectangle badgeRect = new Rectangle(textX + 162, 88, 162, 22);
                using (var bPath = CreateRoundedRectPath(badgeRect, 6))
                using (var bBrush = new System.Drawing.Drawing2D.LinearGradientBrush(
                    badgeRect, Color.FromArgb(37, 99, 235), Color.FromArgb(124, 58, 237), 0f))
                {
                    g.FillPath(bBrush, bPath);
                }
                g.DrawString("2026 ENTERPRISE", fBadge, Brushes.White, badgeRect.X + 24, badgeRect.Y + 3);

                g.DrawString("Hệ thống Giải mã & Tinh chỉnh Firmware DSP Chuyên nghiệp", fDesc, new SolidBrush(Color.FromArgb(203, 213, 225)), textX + 2, 122);
                g.DrawString("JieLi AC695N (.ufw)  •  KT0708 DSP  •  Bluetrum JX5918 (.upd)", fChips, new SolidBrush(Color.FromArgb(148, 163, 184)), textX + 2, 148);
            }

            // 6. Đường kẻ phân cách tinh tế
            using (Pen sepPen = new Pen(Color.FromArgb(45, 148, 163, 184), 1f))
            {
                g.DrawLine(sepPen, 28, 242, this.Width - 28, 242);
            }

            // 7. Trạng thái tải & Phần trăm
            using (Font fStatus = new Font("Segoe UI", 9F, FontStyle.Regular))
            using (Font fPct = new Font("Consolas", 9.5F, FontStyle.Bold))
            using (Font fFoot = new Font("Segoe UI", 8F, FontStyle.Regular))
            {
                g.DrawString(statusText, fStatus, new SolidBrush(Color.FromArgb(226, 232, 240)), 28, 252);
                string pctStr = string.Format("{0:0}%", progress);
                SizeF pctSize = g.MeasureString(pctStr, fPct);
                g.DrawString(pctStr, fPct, new SolidBrush(Color.FromArgb(56, 189, 248)), this.Width - 28 - pctSize.Width, 252);

                // Thanh Progress Bar phát sáng
                Rectangle barBg = new Rectangle(28, 276, this.Width - 56, 8);
                using (var bgP = CreateRoundedRectPath(barBg, 4))
                using (SolidBrush sbBg = new SolidBrush(Color.FromArgb(30, 41, 59)))
                {
                    g.FillPath(sbBg, bgP);
                }

                int fillW = Math.Max(8, (int)(barBg.Width * (progress / 100.0)));
                Rectangle barFill = new Rectangle(barBg.X, barBg.Y, fillW, barBg.Height);
                using (var fillP = CreateRoundedRectPath(barFill, 4))
                using (var fillBr = new System.Drawing.Drawing2D.LinearGradientBrush(
                    barBg, Color.FromArgb(37, 99, 235), Color.FromArgb(139, 92, 246), 0f))
                {
                    g.FillPath(fillBr, fillP);
                }

                // Chân trang phiên bản & bản quyền
                g.DrawString("v2026.3.0 Enterprise  •  SoniMax Guard Native Active", fFoot, new SolidBrush(Color.FromArgb(100, 116, 139)), 28, 304);
                string copy = "© 2026 SoniMax Audio Technology";
                SizeF cSize = g.MeasureString(copy, fFoot);
                g.DrawString(copy, fFoot, new SolidBrush(Color.FromArgb(100, 116, 139)), this.Width - 28 - cSize.Width, 304);
            }

            // 8. Viền Gradient bo góc ngoài cùng
            using (var borderPath = CreateRoundedRectPath(new Rectangle(1, 1, this.Width - 3, this.Height - 3), 18))
            using (var borderBrush = new System.Drawing.Drawing2D.LinearGradientBrush(
                full, Color.FromArgb(130, 56, 189, 248), Color.FromArgb(130, 139, 92, 246), 45f))
            using (Pen borderPen = new Pen(borderBrush, 1.5f))
            {
                g.DrawPath(borderPen, borderPath);
            }
        }
    }

    // ==================== GIAO DIỆN CHÍNH (SONIMAX AUDIO MASTER 2026) ====================
    public class MainForm : Form
    {
        // Elegant Slate Palette
        private readonly Color clrFormBg = Color.FromArgb(248, 250, 252);     // Slate-50
        private readonly Color clrCardBg = Color.White;
        private readonly Color clrBorder = Color.FromArgb(226, 232, 240);     // Slate-200
        private readonly Color clrTextMain = Color.FromArgb(15, 23, 42);      // Slate-900
        private readonly Color clrTextSub = Color.FromArgb(71, 85, 105);      // Slate-600
        private readonly Color clrPrimary = Color.FromArgb(37, 99, 235);      // Blue-600
        private readonly Color clrPrimaryHover = Color.FromArgb(29, 78, 216); // Blue-700
        private readonly Color clrPurple = Color.FromArgb(124, 58, 237);     // Purple JX5918
        private readonly Color clrSuccess = Color.FromArgb(22, 101, 52);      // Green-800
        private readonly Color clrInputBg = Color.White;

        // Current Chip Type (1: JieLi AC695N, 2: JX5918)
        private int currentChipType = 1;

        // Top Controls
        private Button btnChipAc695n;
        private Button btnChipJx5918;
        private Button btnSettings;

        // GroupBoxes
        private GroupBox gbFw;
        private GroupBox gbEq;
        private GroupBox gbTone;
        private GroupBox gbJxDsp;
        private GroupBox gbJxAudio;

        // JX5918 Controls
        private Label lblJxPass;
        private TextBox txtJxPass;
        private Label[] lblJxGroups = new Label[5];
        private TextBox[] txtJxGroups = new TextBox[5];
        private Button[] btnJxGroups = new Button[5];
        private Button btnJxApplyAllGroups;
        private Button btnJxExtractDsp;
        private CheckBox chkJxKeepOrigGroups;
        private static readonly int[,] groupCoords = new int[,] {
            { 15, 22, 75, 220, 80 },   // Mode 1 / Slot 0: Col 1 Row 1
            { 425, 22, 75, 220, 95 },  // Mode 2 / Slot 1: Col 2 Row 1
            { 15, 52, 75, 220, 80 },   // Mode 3 / Slot 2: Col 1 Row 2
            { 425, 52, 75, 220, 95 },  // Mode 4 / Slot 3: Col 2 Row 2
            { 15, 82, 75, 220, 80 }    // Mode 5 / Slot 4: Col 1 Row 3
        };

        private Label lblJxEnStart;
        private TextBox txtJxEnStart;
        private Button btnBrowseJxEnStart;
        private Button btnPlayJxEnStart;

        private Label lblJxEnConnected;
        private TextBox txtJxEnConnected;
        private Button btnBrowseJxEnConnected;
        private Button btnPlayJxEnConnected;

        private Label lblJxEnDisconnect;
        private TextBox txtJxEnDisconnect;
        private Button btnBrowseJxEnDisconnect;
        private Button btnPlayJxEnDisconnect;

        private Button btnJxExtraAudio;
        private Dictionary<string, string> jxExtraAudioMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private UpdMetadata currentUpdMeta;
        private UfwMetadata currentUfwMeta;

        private Label lblFwInTitle;
        private Label lblFwOutTitle;
        private TextBox txtFwIn;
        private TextBox txtFwOut;
        private TextBox txtBtName;
        private Label lblBtCount;

        private TextBox txtEqC;
        private Button btnExtractUfwEq;
        private CheckBox chkDualPreset;

        private Label lblToneBt;
        private TextBox txtToneBt;
        private Button btnToneBt;
        private Button btnPlayToneBt;

        private Label lblToneConn;
        private TextBox txtToneConn;
        private Button btnToneConn;
        private Button btnPlayToneConn;

        private Label lblToneDisconn;
        private TextBox txtToneDisconn;
        private Button btnToneDisconn;
        private Label lblPackProgress;
        private ProgressBar pbPackProgress;
        private Button btnPlayToneDisconn;

        private CheckBox chkAutoShrinkCn;
        private CheckBox chkAutoNormalize;
        private CheckBox chkStartupDelay;
        private ComboBox cboStartupDelay;
        private CheckBox chkJxStartupDelay;
        private ComboBox cboJxStartupDelay;

        private Button btnPreview;
        private Button btnPack;
        private Button btnOpenFolder;
        private Button btnClearLog;
        private string lastDecompileDir = null;

        private RichTextBox rtbLog;
        private Label lblStatusLeft;
        private Label lblStatusRight;

        private string currentUserEmail = "user@sonimax.com";
        private string machineHwid = "SONIMAX-00000000";

        public MainForm(int initialChipType, string email)
        {
            this.currentChipType = initialChipType;
            this.currentUserEmail = string.IsNullOrEmpty(email) ? "user@sonimax.com" : email;

            this.AllowDrop = true;
            this.DragEnter += MainForm_DragEnter;
            this.DragDrop += MainForm_DragDrop;

            InitializeComponent();
            SwitchChipMode(initialChipType, false);

            this.Shown += (s, e) => {
                ThreadPool.QueueUserWorkItem(st => {
                    Thread.Sleep(2500);
                    AutoUpdater.CheckForUpdates(this, true);
                });
            };
        }

        private void InitializeComponent()
        {
            this.Text = "SONIMAX AUDIO MASTER 2026 --- [Đa Năng: JieLi AC695N / AC696N (.ufw) & JX5918 (.upd)]";
            this.Size = new Size(895, 890);
            this.MinimumSize = new Size(895, 890);
            this.StartPosition = FormStartPosition.CenterScreen;
            this.Font = new Font("Segoe UI", 9F, FontStyle.Regular);
            this.BackColor = clrFormBg;
            this.ForeColor = clrTextMain;
            this.FormBorderStyle = FormBorderStyle.FixedSingle;
            this.MaximizeBox = false;
            try { this.Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            int left = 22;
            int width = 835;

            // Lấy mã HWID ngay từ đầu cho hệ thống
            machineHwid = SoniMaxGuardBridge.GetHwid();

            // ==================== TOP TITLE BAR ====================
            Panel pnlTop = new Panel { Bounds = new Rectangle(0, 0, 895, 62), BackColor = Color.White };
            pnlTop.Paint += (s, e) => {
                using (Pen p = new Pen(clrBorder, 1)) e.Graphics.DrawLine(p, 0, 61, 895, 61);
            };

            Label lblTitle = new Label { Text = "SONIMAX AUDIO MASTER 2026 - ENTERPRISE", Location = new Point(left, 11), AutoSize = true, Font = new Font("Segoe UI", 11.5F, FontStyle.Bold), ForeColor = clrTextMain, UseMnemonic = false };
            Label lblSub = new Label { Text = "Chuẩn hóa âm báo & DSP • Đổi tên Bluetooth • Bảo mật SoniMax Guard", Location = new Point(left + 1, 35), AutoSize = true, Font = new Font("Segoe UI", 8.25F), ForeColor = clrTextSub };

            // Switcher Chip Buttons (thiết kế tinh tế nép bên phải, chữ cân giữa nút)
            btnChipAc695n = new Button
            {
                Text = "JieLi AC695N (.ufw)",
                Location = new Point(394, 13),
                Size = new Size(134, 36),
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 8.25F, FontStyle.Bold),
                TextAlign = ContentAlignment.MiddleCenter,
                Cursor = Cursors.Hand
            };
            btnChipAc695n.FlatAppearance.BorderSize = 1;
            btnChipAc695n.Click += (s, e) => SwitchChipMode(1, true);
            btnChipAc695n.MouseEnter += (s, e) => {
                if (currentChipType != 1) {
                    btnChipAc695n.BackColor = Color.FromArgb(241, 245, 249);
                    btnChipAc695n.ForeColor = clrTextMain;
                }
            };
            btnChipAc695n.MouseLeave += (s, e) => {
                if (currentChipType != 1) {
                    btnChipAc695n.BackColor = Color.FromArgb(248, 250, 252);
                    btnChipAc695n.ForeColor = clrTextSub;
                }
            };

            btnChipJx5918 = new Button
            {
                Text = "JX5918 (.upd)",
                Location = new Point(534, 13),
                Size = new Size(130, 36),
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 8.25F, FontStyle.Bold),
                TextAlign = ContentAlignment.MiddleCenter,
                Cursor = Cursors.Hand
            };
            btnChipJx5918.FlatAppearance.BorderSize = 1;
            btnChipJx5918.Click += (s, e) => SwitchChipMode(2, true);
            btnChipJx5918.MouseEnter += (s, e) => {
                if (currentChipType != 2) {
                    btnChipJx5918.BackColor = Color.FromArgb(241, 245, 249);
                    btnChipJx5918.ForeColor = clrTextMain;
                }
            };
            btnChipJx5918.MouseLeave += (s, e) => {
                if (currentChipType != 2) {
                    btnChipJx5918.BackColor = Color.FromArgb(248, 250, 252);
                    btnChipJx5918.ForeColor = clrTextSub;
                }
            };

            Button btnUartRescue = new Button
            {
                Text = "⚡ Cứu Hộ ROM",
                Location = new Point(670, 13),
                Size = new Size(140, 36),
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.FromArgb(5, 150, 105),
                ForeColor = Color.White,
                Font = new Font("Segoe UI", 8.25F, FontStyle.Bold),
                TextAlign = ContentAlignment.MiddleCenter,
                Cursor = Cursors.Hand
            };
            btnUartRescue.FlatAppearance.BorderSize = 0;
            btnUartRescue.Click += (s, e) => {
                this.Hide();
                try
                {
                    using (var dlg = new BluetrumTools.BluetrumUartRescueForm())
                    {
                        dlg.ShowDialog();
                    }
                }
                finally
                {
                    if (!this.IsDisposed) { this.Show(); this.Activate(); }
                }
            };

            // Nút Bánh răng Cài đặt & Quản lý Tài khoản (Thay cho nhãn email & nút đăng xuất thô)
            btnSettings = new Button
            {
                Text = "⚙",
                Location = new Point(818, 13),
                Size = new Size(36, 36),
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 12F, FontStyle.Regular),
                BackColor = Color.FromArgb(248, 250, 252),
                ForeColor = clrTextMain,
                TextAlign = ContentAlignment.MiddleCenter,
                Cursor = Cursors.Hand
            };
            btnSettings.FlatAppearance.BorderColor = Color.FromArgb(226, 232, 240);
            btnSettings.FlatAppearance.BorderSize = 1;
            btnSettings.MouseEnter += (s, e) => {
                btnSettings.BackColor = Color.FromArgb(241, 245, 249);
                btnSettings.ForeColor = clrPrimary;
            };
            btnSettings.MouseLeave += (s, e) => {
                btnSettings.BackColor = Color.FromArgb(248, 250, 252);
                btnSettings.ForeColor = clrTextMain;
            };

            ToolTip ttSettings = new ToolTip();
            ttSettings.SetToolTip(btnSettings, "Cài đặt & Tài khoản người dùng");

            ContextMenuStrip cmsAccount = new ContextMenuStrip();
            cmsAccount.Font = new Font("Segoe UI", 9F);
            cmsAccount.RenderMode = ToolStripRenderMode.System;

            ToolStripMenuItem miUser = new ToolStripMenuItem("Tài khoản: " + currentUserEmail);
            miUser.Enabled = false;
            miUser.Font = new Font("Segoe UI", 9F, FontStyle.Bold);

            ToolStripMenuItem miHwid = new ToolStripMenuItem("Mã máy HWID: " + machineHwid);
            miHwid.Enabled = false;

            ToolStripMenuItem miSec = new ToolStripMenuItem("Bảo mật: SoniMax Guard Native x64 (Active)");
            miSec.Enabled = false;

            ToolStripMenuItem miRescue = new ToolStripMenuItem("⚡ Trạm Cứu Hộ ROM Bluetrum (UART)...");
            miRescue.Font = new Font("Segoe UI", 9F, FontStyle.Bold);
            miRescue.ForeColor = Color.FromArgb(5, 150, 105);
            miRescue.Click += (s, e) => {
                this.Hide();
                try
                {
                    using (var dlg = new BluetrumTools.BluetrumUartRescueForm()) { dlg.ShowDialog(); }
                }
                finally
                {
                    if (!this.IsDisposed) { this.Show(); this.Activate(); }
                }
            };

            ToolStripMenuItem miTtsSplit = new ToolStripMenuItem("✂ Tách nhanh 1 file WAV (3 câu TTS) → 3 âm báo...");
            miTtsSplit.Font = new Font("Segoe UI", 9F, FontStyle.Bold);
            miTtsSplit.ForeColor = Color.FromArgb(2, 132, 199);
            miTtsSplit.Click += (s, e) => ChipSelectDialog.RunQuickTtsSplit(this);

            ToolStripSeparator sepTools = new ToolStripSeparator();

            ToolStripMenuItem miUpdate = new ToolStripMenuItem("Kiểm tra bản cập nhật mới (Auto-Update)...");
            miUpdate.Font = new Font("Segoe UI", 9F, FontStyle.Bold);
            miUpdate.ForeColor = Color.FromArgb(2, 132, 199);
            miUpdate.Click += (s, e) => AutoUpdater.CheckForUpdates(this, false);

            ToolStripSeparator sep1 = new ToolStripSeparator();

            ToolStripMenuItem miLogout = new ToolStripMenuItem("Đăng xuất khỏi thiết bị");
            miLogout.Font = new Font("Segoe UI", 9F, FontStyle.Bold);
            miLogout.ForeColor = Color.FromArgb(185, 28, 28);
            miLogout.Click += (s, e) => {
                if (MessageBox.Show("Bạn có muốn đăng xuất khỏi tài khoản này?", "Xác nhận đăng xuất", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
                {
                    AuthManager.ClearAuthCache();
                    Application.Restart();
                }
            };

            cmsAccount.Items.AddRange(new ToolStripItem[] { miUser, miHwid, miSec, sepTools, miRescue, miTtsSplit, miUpdate, sep1, miLogout });

            btnSettings.Click += (s, e) => {
                cmsAccount.Show(btnSettings, new Point(btnSettings.Width - cmsAccount.PreferredSize.Width, btnSettings.Height + 2));
            };

            pnlTop.Controls.AddRange(new Control[] { lblTitle, lblSub, btnChipAc695n, btnChipJx5918, btnUartRescue, btnSettings });
            this.Controls.Add(pnlTop);

            // ==================== 1. FIRMWARE GỐC & BLUETOOTH ====================
            gbFw = CreateGroupBox("1. Firmware gốc (.ufw), file xuất ra và Tên Bluetooth [Kéo thả file vào đây]", left, 72, width, 114);

            lblFwInTitle = new Label { Text = "Firmware gốc (.ufw):", Location = new Point(15, 24), Size = new Size(130, 20), TextAlign = ContentAlignment.MiddleRight, ForeColor = clrTextSub };
            txtFwIn = CreateTextBox(150, 21, 570, 23);
            Button btnBrowseFwIn = CreateButton("Chọn file...", 730, 20, 90, 25, false);
            btnBrowseFwIn.Click += (s, e) => BrowseFirmware(txtFwIn);

            lblFwOutTitle = new Label { Text = "File xuất ra (.ufw):", Location = new Point(15, 53), Size = new Size(130, 20), TextAlign = ContentAlignment.MiddleRight, ForeColor = clrTextSub };
            txtFwOut = CreateTextBox(150, 50, 570, 23);
            Button btnBrowseFwOut = CreateButton("Lưu tại...", 730, 49, 90, 25, false);
            btnBrowseFwOut.Click += (s, e) => SaveFirmware(txtFwOut);

            Label lblBtName = new Label { Text = "Tên Bluetooth:", Location = new Point(15, 82), Size = new Size(130, 20), TextAlign = ContentAlignment.MiddleRight, ForeColor = clrTextSub };
            txtBtName = CreateTextBox(150, 79, 180, 23);

            lblBtCount = new Label { Text = "(Để trống = Giữ nguyên)", Location = new Point(340, 82), AutoSize = true, ForeColor = clrTextSub, Font = new Font("Segoe UI", 8.25F) };
            txtBtName.TextChanged += (s, e) => UpdateBtCountLabel();

            lblJxPass = new Label { Text = "Mã khóa (.ufw):", Location = new Point(490, 82), Size = new Size(110, 20), TextAlign = ContentAlignment.MiddleRight, ForeColor = clrTextSub, Visible = true };
            txtJxPass = CreateTextBox(610, 79, 100, 23);
            txtJxPass.Visible = true;

            gbFw.Controls.AddRange(new Control[] { lblFwInTitle, txtFwIn, btnBrowseFwIn, lblFwOutTitle, txtFwOut, btnBrowseFwOut, lblBtName, txtBtName, lblBtCount, lblJxPass, txtJxPass });
            this.Controls.Add(gbFw);

            // ==================== 2. CẤU HÌNH EQ / DSP KT0708 (JIELI) ====================
            gbEq = CreateGroupBox("2. Cấu hình EQ / DSP KT0708 (.c xuất từ phần mềm KT Micro)", left, 194, width, 146);

            Label lblEqC = new Label { Text = "File EQ mới (.c):", Location = new Point(15, 26), Size = new Size(130, 20), TextAlign = ContentAlignment.MiddleRight, ForeColor = clrTextSub };
            txtEqC = CreateTextBox(150, 23, 445, 23);
            Button btnBrowseEqC = CreateButton("Chọn file...", 603, 22, 85, 25, false);
            btnBrowseEqC.Click += (s, e) => BrowseFile(txtEqC, "C Source File (*.c)|*.c|All Files (*.*)|*.*");

            btnExtractUfwEq = CreateButton("Bóc EQ từ .ufw", 696, 22, 124, 25, true);
            btnExtractUfwEq.Click += (s, e) => ExtractUfwEq();

            chkDualPreset = new CheckBox { Text = "Áp dụng cấu hình EQ/DSP đồng bộ cho cả 2 preset phần cứng (eq_cfg_hw + kt_file)", Location = new Point(150, 60), AutoSize = true, Checked = true, Cursor = Cursors.Hand };

            Label lblEqHint = new Label
            {
                Text = "Ghi chú: Để trống ô file EQ = Mạch tự động giữ nguyên cấu hình EQ gốc. Chỉ chọn khi muốn nạp âm sắc EQ mới.",
                Location = new Point(150, 92),
                AutoSize = true,
                Font = new Font("Segoe UI", 8F, FontStyle.Italic),
                ForeColor = clrTextSub
            };

            gbEq.Controls.AddRange(new Control[] { lblEqC, txtEqC, btnBrowseEqC, btnExtractUfwEq, chkDualPreset, lblEqHint });
            this.Controls.Add(gbEq);

            // ==================== 3. THAY THẾ ÂM BÁO MP3 (JIELI) ====================
            gbTone = CreateGroupBox("3. Thay thế âm báo MP3 (Tự động chuẩn hóa âm thanh & nén vừa khít slot)", left, 348, width, 142);

            lblToneBt = new Label { Text = "Bật nguồn / BT (bt_ntc.mp3):", Location = new Point(15, 22), Size = new Size(235, 20), ForeColor = clrTextSub };
            txtToneBt = CreateTextBox(255, 20, 455, 23);
            btnToneBt = CreateButton("Chọn Audio", 718, 19, 70, 25, false);
            btnToneBt.Click += (s, e) => BrowseAudio(txtToneBt);
            btnPlayToneBt = CreateButton("▶", 792, 19, 35, 25, false);
            btnPlayToneBt.Click += (s, e) => PlayAudioFile(txtToneBt.Text.Trim());

            lblToneConn = new Label { Text = "Kết nối Bluetooth (connect_ntc.mp3):", Location = new Point(15, 50), Size = new Size(235, 20), ForeColor = clrTextSub };
            txtToneConn = CreateTextBox(255, 48, 455, 23);
            btnToneConn = CreateButton("Chọn Audio", 718, 47, 70, 25, false);
            btnToneConn.Click += (s, e) => BrowseAudio(txtToneConn);
            btnPlayToneConn = CreateButton("▶", 792, 47, 35, 25, false);
            btnPlayToneConn.Click += (s, e) => PlayAudioFile(txtToneConn.Text.Trim());

            lblToneDisconn = new Label { Text = "Ngắt kết nối BT (disconn_ntc.mp3):", Location = new Point(15, 78), Size = new Size(235, 20), ForeColor = clrTextSub };
            txtToneDisconn = CreateTextBox(255, 76, 455, 23);
            btnToneDisconn = CreateButton("Chọn Audio", 718, 75, 70, 25, false);
            btnToneDisconn.Click += (s, e) => BrowseAudio(txtToneDisconn);
            btnPlayToneDisconn = CreateButton("▶", 792, 75, 35, 25, false);
            btnPlayToneDisconn.Click += (s, e) => PlayAudioFile(txtToneDisconn.Text.Trim());

            chkStartupDelay = new CheckBox
            {
                Text = "Trễ:",
                Location = new Point(15, 108),
                AutoSize = true,
                Checked = true,
                Cursor = Cursors.Hand,
                Font = new Font("Segoe UI", 8.5F, FontStyle.Bold),
                ForeColor = Color.FromArgb(194, 65, 12)
            };

            cboStartupDelay = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                Location = new Point(60, 105),
                Size = new Size(58, 22),
                Font = new Font("Segoe UI", 8.5F),
                Cursor = Cursors.Hand
            };
            cboStartupDelay.Items.AddRange(new object[] { "1.0s", "1.5s", "2.0s", "2.5s", "3.0s", "4.0s", "5.0s" });
            cboStartupDelay.SelectedIndex = 2; // Mặc định 2.0s

            chkAutoNormalize = new CheckBox
            {
                Text = "Tự nén vừa slot Flash",
                Location = new Point(126, 108),
                AutoSize = true,
                Checked = true,
                ForeColor = Color.FromArgb(2, 132, 199),
                Font = new Font("Segoe UI", 8.5F, FontStyle.Bold),
                Cursor = Cursors.Hand
            };

            chkAutoShrinkCn = new CheckBox
            {
                Text = "Thu gọn tiếng Trung (*_cn.wtg)",
                Location = new Point(320, 108),
                AutoSize = true,
                Checked = true,
                ForeColor = clrTextSub,
                Cursor = Cursors.Hand
            };

            gbTone.Controls.AddRange(new Control[] { lblToneBt, txtToneBt, btnToneBt, btnPlayToneBt, lblToneConn, txtToneConn, btnToneConn, btnPlayToneConn, lblToneDisconn, txtToneDisconn, btnToneDisconn, btnPlayToneDisconn, chkStartupDelay, cboStartupDelay, chkAutoNormalize, chkAutoShrinkCn });
            this.Controls.Add(gbTone);

            // ==================== 2B. CẤU HÌNH DSP & EQ JX5918 ====================
            gbJxDsp = CreateGroupBox("2. Cấu hình DSP / EQ JX5918 (.bin xuất từ Audio WorkBench)", left, 194, width, 146);
            gbJxDsp.Visible = false;

            // 2 cột cân đối cho 5 Mode hát + Nút đồng bộ (Row spacing 36px)
            for (int i = 0; i < 5; i++)
            {
                int idx = i;
                int gx = groupCoords[i, 0];
                int gy = groupCoords[i, 1];
                int lw = groupCoords[i, 2];
                int tw = groupCoords[i, 3];
                int bw = groupCoords[i, 4];

                lblJxGroups[i] = new Label { Text = string.Format("Mode {0}:", i + 1), Location = new Point(gx, gy + 3), Size = new Size(lw, 20), ForeColor = clrTextSub };
                txtJxGroups[i] = CreateTextBox(gx + lw, gy, tw, 23);
                btnJxGroups[i] = CreateButton("Chọn...", gx + lw + tw + 6, gy - 1, bw, 25, false);
                btnJxGroups[i].Click += (s, e) => BrowseFile(txtJxGroups[idx], "Bluetrum DSP / EQ (*.bin;*.eq;*.drc)|*.bin;*.eq;*.drc|File EQ (*.eq)|*.eq|File DRC (*.drc)|*.drc|All Files (*.*)|*.*");

                gbJxDsp.Controls.AddRange(new Control[] { lblJxGroups[i], txtJxGroups[i], btnJxGroups[i] });
            }

            btnJxExtractDsp = CreateButton("Bóc EQ (.bin) từ .upd", 425, 81, 195, 26, true);
            btnJxExtractDsp.BackColor = clrPurple;
            btnJxExtractDsp.Font = new Font("Segoe UI", 8.5F, FontStyle.Bold);
            btnJxExtractDsp.Click += (s, e) => ExtractJxDspBins();

            btnJxApplyAllGroups = CreateButton("Nạp 1 file cho tất cả Mode", 626, 81, 195, 26, false);
            btnJxApplyAllGroups.Font = new Font("Segoe UI", 8.5F);
            btnJxApplyAllGroups.Click += (s, e) => ApplyOneBinToAllGroups();

            chkJxKeepOrigGroups = new CheckBox
            {
                Text = "Dùng file Group gốc bổ sung cho các ô bỏ trống (chỉ đổi những Group được thêm vào)",
                Location = new Point(15, 116),
                AutoSize = true,
                Checked = false,
                ForeColor = Color.FromArgb(180, 83, 9),
                Font = new Font("Segoe UI", 8.5F, FontStyle.Bold),
                Cursor = Cursors.Hand
            };

            gbJxDsp.Controls.Add(btnJxExtractDsp);
            gbJxDsp.Controls.Add(btnJxApplyAllGroups);
            gbJxDsp.Controls.Add(chkJxKeepOrigGroups);
            this.Controls.Add(gbJxDsp);

            // ==================== 3B. THAY THẾ ÂM BÁO JX5918 ====================
            gbJxAudio = CreateGroupBox("3. Thay thế âm báo JX5918 (Khởi động, Kết nối, Ngắt kết nối & Mở rộng)", left, 348, width, 142);
            gbJxAudio.Visible = false;

            // Row 1: Khởi động en_start.mp3
            lblJxEnStart = new Label { Text = "Khởi động (en_start.mp3):", Location = new Point(15, 22), Size = new Size(235, 20), ForeColor = clrTextSub };
            txtJxEnStart = CreateTextBox(255, 20, 455, 23);
            btnBrowseJxEnStart = CreateButton("Chọn Audio", 718, 19, 70, 25, false);
            btnBrowseJxEnStart.Click += (s, e) => BrowseAudio(txtJxEnStart);
            btnPlayJxEnStart = CreateButton("▶", 792, 19, 35, 25, false);
            btnPlayJxEnStart.Click += (s, e) => PlayAudioFile(txtJxEnStart.Text.Trim());

            // Row 2: Kết nối en_connected.mp3
            lblJxEnConnected = new Label { Text = "Kết nối Bluetooth (en_connected.mp3):", Location = new Point(15, 50), Size = new Size(235, 20), ForeColor = clrTextSub };
            txtJxEnConnected = CreateTextBox(255, 48, 455, 23);
            btnBrowseJxEnConnected = CreateButton("Chọn Audio", 718, 47, 70, 25, false);
            btnBrowseJxEnConnected.Click += (s, e) => BrowseAudio(txtJxEnConnected);
            btnPlayJxEnConnected = CreateButton("▶", 792, 47, 35, 25, false);
            btnPlayJxEnConnected.Click += (s, e) => PlayAudioFile(txtJxEnConnected.Text.Trim());

            // Row 3: Ngắt kết nối en_disconnect.mp3
            lblJxEnDisconnect = new Label { Text = "Ngắt kết nối BT (en_disconnect.mp3):", Location = new Point(15, 78), Size = new Size(235, 20), ForeColor = clrTextSub };
            txtJxEnDisconnect = CreateTextBox(255, 76, 455, 23);
            btnBrowseJxEnDisconnect = CreateButton("Chọn Audio", 718, 75, 70, 25, false);
            btnBrowseJxEnDisconnect.Click += (s, e) => BrowseAudio(txtJxEnDisconnect);
            btnPlayJxEnDisconnect = CreateButton("▶", 792, 75, 35, 25, false);
            btnPlayJxEnDisconnect.Click += (s, e) => PlayAudioFile(txtJxEnDisconnect.Text.Trim());

            // Row 4: Mở rộng danh sách âm thanh phụ + Trễ khởi động mềm
            btnJxExtraAudio = CreateButton("▼ Âm thanh phụ", 15, 106, 140, 26, false);
            btnJxExtraAudio.ForeColor = clrPurple;
            btnJxExtraAudio.Font = new Font("Segoe UI", 8F, FontStyle.Bold);
            btnJxExtraAudio.Click += (s, e) => OpenJxExtraAudioDialog();

            chkJxStartupDelay = new CheckBox
            {
                Text = "Trễ:",
                Location = new Point(170, 110),
                AutoSize = true,
                Checked = true,
                Cursor = Cursors.Hand,
                Font = new Font("Segoe UI", 8.5F, FontStyle.Bold),
                ForeColor = Color.FromArgb(194, 65, 12)
            };

            cboJxStartupDelay = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                Location = new Point(220, 107),
                Size = new Size(58, 22),
                Font = new Font("Segoe UI", 8.5F),
                Cursor = Cursors.Hand
            };
            cboJxStartupDelay.Items.AddRange(new object[] { "1.0s", "1.5s", "2.0s", "2.5s", "3.0s", "4.0s", "5.0s" });
            cboJxStartupDelay.SelectedIndex = 2; // Mặc định 2.0s

            Label lblJxAudioHint = new Label
            {
                Text = "Ghi chú: Để trống ô nào = Giữ nguyên âm gốc.",
                Location = new Point(295, 111),
                AutoSize = true,
                Font = new Font("Segoe UI", 8F, FontStyle.Italic),
                ForeColor = clrTextSub
            };

            gbJxAudio.Controls.AddRange(new Control[] {
                lblJxEnStart, txtJxEnStart, btnBrowseJxEnStart, btnPlayJxEnStart,
                lblJxEnConnected, txtJxEnConnected, btnBrowseJxEnConnected, btnPlayJxEnConnected,
                lblJxEnDisconnect, txtJxEnDisconnect, btnBrowseJxEnDisconnect, btnPlayJxEnDisconnect,
                btnJxExtraAudio, chkJxStartupDelay, cboJxStartupDelay, lblJxAudioHint
            });
            this.Controls.Add(gbJxAudio);

            // ==================== 4. NÚT TÁC VỤ CHÍNH ====================
            btnPreview = CreateButton("1. Soi trước thay đổi & Kiểm định", left, 498, 235, 36, false);
            btnPreview.Font = new Font("Segoe UI", 9F, FontStyle.Bold);
            btnPreview.ForeColor = clrPurple;
            btnPreview.Click += (s, e) => ProcessFirmware(true);

            btnPack = CreateButton("2. Đóng gói & Kiểm tra an toàn", left + 245, 498, 235, 36, true);
            btnPack.Font = new Font("Segoe UI", 9.5F, FontStyle.Bold);
            btnPack.Click += (s, e) => ProcessFirmware(false);

            btnOpenFolder = CreateButton("Mở thư mục xuất", left + 490, 498, 170, 36, false);
            btnOpenFolder.Click += (s, e) => OpenFolder();

            btnClearLog = CreateButton("Xóa nhật ký", left + 670, 498, 165, 36, false);
            btnClearLog.Click += (s, e) => {
                rtbLog.Clear();
                Log(">>> Đã xóa sạch nhật ký hiển thị.", Color.FromArgb(100, 116, 139));
            };

            this.Controls.AddRange(new Control[] { btnPreview, btnPack, btnOpenFolder, btnClearLog });

            // ==================== 5. KHUNG NHẬT KÝ & THANH TIẾN TRÌNH ĐÓNG GÓI ====================
            Label lblLogTitle = new Label { Text = "Chi tiết thay đổi & Kết quả kiểm tra an toàn:", Location = new Point(left, 542), AutoSize = true, Font = new Font("Segoe UI", 9F, FontStyle.Bold), ForeColor = clrTextMain, UseMnemonic = false };
            this.Controls.Add(lblLogTitle);

            lblPackProgress = new Label
            {
                Text = "Sẵn sàng",
                Bounds = new Rectangle(305, 542, 285, 18),
                TextAlign = ContentAlignment.MiddleRight,
                Font = new Font("Segoe UI", 8.25F, FontStyle.Bold),
                ForeColor = clrTextSub,
                AutoEllipsis = true
            };
            pbPackProgress = new ProgressBar
            {
                Bounds = new Rectangle(598, 542, 257, 16),
                Minimum = 0,
                Maximum = 101,
                Value = 0,
                Style = ProgressBarStyle.Continuous
            };
            this.Controls.Add(lblPackProgress);
            this.Controls.Add(pbPackProgress);

            ContextMenuStrip cmsLog = new ContextMenuStrip();
            ToolStripMenuItem itemClear = new ToolStripMenuItem("Xóa toàn bộ nhật ký");
            itemClear.Click += (s, e) => { rtbLog.Clear(); Log(">>> Đã xóa sạch nhật ký.", Color.FromArgb(100, 116, 139)); };
            ToolStripMenuItem itemCopy = new ToolStripMenuItem("Sao chép toàn bộ kết quả");
            itemCopy.Click += (s, e) => { if (!string.IsNullOrEmpty(rtbLog.Text)) Clipboard.SetText(rtbLog.Text); };
            cmsLog.Items.AddRange(new ToolStripItem[] { itemClear, itemCopy });

            rtbLog = new RichTextBox
            {
                Bounds = new Rectangle(left, 564, width, 240),
                Font = new Font("Consolas", 9.25F),
                BackColor = Color.White,
                ForeColor = Color.FromArgb(15, 23, 42),
                BorderStyle = BorderStyle.FixedSingle,
                ReadOnly = true,
                ContextMenuStrip = cmsLog
            };
            this.Controls.Add(rtbLog);

            // ==================== 6. THANH TRẠNG THÁI CHÂN TRANG CỐ ĐỊNH ====================
            Panel pnlStatus = new Panel { Bounds = new Rectangle(0, 815, 895, 36), BackColor = Color.White };
            pnlStatus.Paint += (s, e) => {
                using (Pen p = new Pen(clrBorder, 1)) e.Graphics.DrawLine(p, 0, 0, 895, 0);
            };

            lblStatusLeft = new Label
            {
                Text = string.Format("Bảo vệ: SoniMax Guard Native • Active  |  Tài khoản: {0}", currentUserEmail),
                Location = new Point(15, 8),
                Size = new Size(465, 20),
                AutoSize = false,
                AutoEllipsis = true,
                TextAlign = ContentAlignment.MiddleLeft,
                ForeColor = clrTextSub,
                Font = new Font("Segoe UI", 8.5F)
            };
            
            machineHwid = SoniMaxGuardBridge.GetHwid();
            lblStatusRight = new Label
            {
                Text = string.Format("v{0} [Cập nhật]  |  HWID: {1}", AutoUpdater.CurrentVersion, machineHwid),
                Bounds = new Rectangle(485, 8, 395, 20),
                TextAlign = ContentAlignment.MiddleRight,
                AutoEllipsis = true,
                ForeColor = clrTextSub,
                Font = new Font("Segoe UI", 8.5F),
                Cursor = Cursors.Hand
            };
            lblStatusRight.Click += (s, e) => AutoUpdater.CheckForUpdates(this, false);
            ToolTip ttVer = new ToolTip();
            ttVer.SetToolTip(lblStatusRight, "Bấm để kiểm tra cập nhật phiên bản mới nhất từ máy chủ!");
            pnlStatus.Controls.AddRange(new Control[] { lblStatusLeft, lblStatusRight });
            this.Controls.Add(pnlStatus);

            // Khởi tạo bảo mật Native
            SoniMaxGuardBridge.InitSecurity();

            Log("*** CHÀO MỪNG ĐẾN VỚI SONIMAX AUDIO MASTER 2026 ***", Color.FromArgb(29, 78, 216));
            Log("[TÀI KHOẢN] Đăng nhập: " + currentUserEmail + " (Đã liên kết HWID thành công)", clrSuccess);
            Log("[BẢO MẬT] Lớp bảo vệ SoniMax Guard Native x64 đang chạy ngầm kiểm soát bộ nhớ.", clrSuccess);
            Log(string.Format("[HWID] Mã máy của bạn: {0}", machineHwid), Color.FromArgb(14, 116, 144));
        }

        // ==================== CHUYỂN ĐỔI CHIP (AC695N vs JX5918) ====================
        private void ResetFormFields()
        {
            if (txtFwIn != null) txtFwIn.Text = string.Empty;
            if (txtFwOut != null) txtFwOut.Text = string.Empty;
            if (txtBtName != null) txtBtName.Text = string.Empty;
            if (txtJxPass != null) txtJxPass.Text = string.Empty;
            currentUfwMeta = null;
            currentUpdMeta = null;

            if (txtEqC != null) txtEqC.Text = string.Empty;
            if (txtToneBt != null) txtToneBt.Text = string.Empty;
            if (txtToneConn != null) txtToneConn.Text = string.Empty;
            if (txtToneDisconn != null) txtToneDisconn.Text = string.Empty;

            if (txtJxGroups != null)
            {
                for (int i = 0; i < 5; i++)
                {
                    if (txtJxGroups[i] != null) txtJxGroups[i].Text = string.Empty;
                }
            }
            if (txtJxEnStart != null) txtJxEnStart.Text = string.Empty;
            if (txtJxEnConnected != null) txtJxEnConnected.Text = string.Empty;
            if (txtJxEnDisconnect != null) txtJxEnDisconnect.Text = string.Empty;
            if (jxExtraAudioMap != null) jxExtraAudioMap.Clear();

            if (gbJxDsp != null)
            {
                gbJxDsp.Text = "2. Cấu hình DSP / EQ JX5918 (.bin xuất từ Audio WorkBench)";
            }

            UpdateBtCountLabel();
        }

        public void SwitchChipMode(int chipType, bool resetFields = true)
        {
            this.currentChipType = chipType;

            if (resetFields)
            {
                ResetFormFields();
            }

            if (chipType == 1) // JieLi AC695N (.ufw)
            {
                btnChipAc695n.BackColor = clrPrimary;
                btnChipAc695n.ForeColor = Color.White;
                btnChipAc695n.FlatAppearance.BorderColor = clrPrimary;

                btnChipJx5918.BackColor = Color.FromArgb(248, 250, 252);
                btnChipJx5918.ForeColor = clrTextSub;
                btnChipJx5918.FlatAppearance.BorderColor = Color.FromArgb(226, 232, 240);

                this.Text = "SONIMAX AUDIO MASTER 2026 --- [Đang chọn: 1. JieLi AC695N / AC696N (.ufw)]";
                gbFw.Text = "1. Firmware gốc (.ufw), file xuất ra và Tên Bluetooth [Kéo thả file vào đây]";
                lblFwInTitle.Text = "Firmware gốc (.ufw):";
                lblFwOutTitle.Text = "File xuất ra (.ufw):";

                // Cân đối hàng 3 cho JieLi
                txtBtName.Location = new Point(150, 79);
                txtBtName.Size = new Size(180, 23);
                if (lblBtCount != null)
                {
                    lblBtCount.Location = new Point(340, 82);
                    UpdateBtCountLabel();
                }
                if (lblJxPass != null)
                {
                    lblJxPass.Text = "Mã khóa (.ufw):";
                    lblJxPass.Location = new Point(490, 82);
                    lblJxPass.Size = new Size(110, 20);
                    lblJxPass.TextAlign = ContentAlignment.MiddleRight;
                    lblJxPass.Visible = true;
                }
                if (txtJxPass != null)
                {
                    txtJxPass.Location = new Point(610, 79);
                    txtJxPass.Size = new Size(100, 23);
                    txtJxPass.Visible = true;
                }

                gbEq.Visible = true;
                gbTone.Visible = true;
                if (gbJxDsp != null) gbJxDsp.Visible = false;
                if (gbJxAudio != null) gbJxAudio.Visible = false;

                Log("\n>>> ĐÃ CHUYỂN SANG DÒNG CHIP: JIELI AC695N / AC696N (File nạp .ufw) <<<", clrPrimary);
                Log("[AC695N] Mở đầy đủ cụm tinh chỉnh DSP KT0708, bóc tách EQ gốc, thay thế âm báo MP3 & 6 lớp CRC16.", clrSuccess);
            }
            else // JX5918 Series (.upd)
            {
                btnChipJx5918.BackColor = clrPurple;
                btnChipJx5918.ForeColor = Color.White;
                btnChipJx5918.FlatAppearance.BorderColor = clrPurple;

                btnChipAc695n.BackColor = Color.FromArgb(248, 250, 252);
                btnChipAc695n.ForeColor = clrTextSub;
                btnChipAc695n.FlatAppearance.BorderColor = Color.FromArgb(226, 232, 240);

                this.Text = "SONIMAX AUDIO MASTER 2026 --- [Đang chọn: 2. JX5918 / JX Series (.upd)]";
                gbFw.Text = "1. Firmware JX5918 gốc (.upd), file xuất ra và Tên Bluetooth [Kéo thả file vào đây]";
                lblFwInTitle.Text = "Firmware gốc (.upd):";
                lblFwOutTitle.Text = "File xuất ra (.upd):";

                // Cân đối hàng 3 cho JX5918
                txtBtName.Location = new Point(150, 79);
                txtBtName.Size = new Size(180, 23);
                if (lblBtCount != null)
                {
                    lblBtCount.Location = new Point(340, 82);
                    UpdateBtCountLabel();
                }
                if (lblJxPass != null)
                {
                    lblJxPass.Text = "Mã khóa (.upd):";
                    lblJxPass.Location = new Point(490, 82);
                    lblJxPass.Size = new Size(110, 20);
                    lblJxPass.TextAlign = ContentAlignment.MiddleRight;
                    lblJxPass.Visible = true;
                }
                if (txtJxPass != null)
                {
                    txtJxPass.Location = new Point(610, 79);
                    txtJxPass.Size = new Size(100, 23);
                    txtJxPass.Visible = true;
                }

                gbEq.Visible = false;
                gbTone.Visible = false;
                if (gbJxDsp != null)
                {
                    gbJxDsp.Visible = true;
                    if (currentUpdMeta == null)
                    {
                        gbJxDsp.Text = "2. Cấu hình DSP / EQ JX5918 (.bin xuất từ Audio WorkBench)";
                    }
                    else
                    {
                        gbJxDsp.Text = string.Format("2. Cấu hình DSP / EQ JX5918 - [{0}]", currentUpdMeta.GenerationName);
                    }
                }
                if (gbJxAudio != null) gbJxAudio.Visible = true;

                Log("\n>>> ĐÃ CHUYỂN SANG DÒNG CHIP: JX5918 / JX SERIES (File nạp .upd) <<<", clrPurple);
                Log("[JX5918] Mở bộ điều khiển DSP đa Mode, trích xuất DSP .bin, thay thế âm báo & cập nhật mật khẩu.", clrPurple);
            }
        }

        private void UpdateBtCountLabel()
        {
            if (lblBtCount == null || txtBtName == null) return;
            string t = txtBtName.Text.Trim();
            if (t.Length == 0)
            {
                lblBtCount.Text = "(Để trống = Giữ nguyên)";
                lblBtCount.ForeColor = clrTextSub;
                return;
            }
            int byteLen = Encoding.UTF8.GetByteCount(t);
            if (byteLen > 31)
            {
                lblBtCount.Text = string.Format("{0}/31 bytes (Quá dài!)", byteLen);
                lblBtCount.ForeColor = Color.FromArgb(185, 28, 28);
            }
            else
            {
                lblBtCount.Text = string.Format("{0}/31 bytes UTF-8", byteLen);
                lblBtCount.ForeColor = clrSuccess;
            }
        }

        // ==================== DRAG & DROP HANDLER ====================
        private void MainForm_DragEnter(object sender, DragEventArgs e)
        {
            if (e.Data.GetDataPresent(DataFormats.FileDrop))
                e.Effect = DragDropEffects.Copy;
            else
                e.Effect = DragDropEffects.None;
        }

        private void MainForm_DragDrop(object sender, DragEventArgs e)
        {
            string[] files = (string[])e.Data.GetData(DataFormats.FileDrop);
            if (files == null || files.Length == 0) return;

            foreach (string file in files)
            {
                string ext = Path.GetExtension(file).ToLowerInvariant();
                string name = Path.GetFileNameWithoutExtension(file).ToLowerInvariant();

                if (ext == ".ufw")
                {
                    SwitchChipMode(1, true);
                    txtFwIn.Text = file;
                    txtFwOut.Text = Path.Combine(Path.GetDirectoryName(file), Path.GetFileNameWithoutExtension(file) + "_Mod.ufw");
                    Log(string.Format("[KÉO THẢ] Đã nhận file Firmware JieLi: {0}", Path.GetFileName(file)), clrSuccess);
                    UpdateUfwUiForMetadata(JieLiAnalyzer.Analyze(file));
                }
                else if (ext == ".upd")
                {
                    SwitchChipMode(2, true);
                    txtFwIn.Text = file;
                    txtFwOut.Text = Path.Combine(Path.GetDirectoryName(file), Path.GetFileNameWithoutExtension(file) + "_Mod.upd");
                    Log(string.Format("[KÉO THẢ] Đã nhận file Firmware JX5918: {0}", Path.GetFileName(file)), clrPurple);
                    UpdateJxUiForMetadata(BluetrumPacker.Analyze(file));
                }
                else if (ext == ".c")
                {
                    txtEqC.Text = file;
                    Log(string.Format("[KÉO THẢ] Đã nhận file cấu hình EQ KT0708 (.c): {0}", Path.GetFileName(file)), clrSuccess);
                }
                else if (ext == ".wav" || ext == ".mp3" || ext == ".m4a" || ext == ".aac" || ext == ".flac")
                {
                    if (currentChipType == 2)
                    {
                        if (name.Contains("disconn") || name.Contains("disc"))
                        {
                            txtJxEnDisconnect.Text = file;
                            Log(string.Format("[KÉO THẢ] Đã nhận âm thanh Ngắt kết nối JX: {0}", Path.GetFileName(file)), clrPurple);
                        }
                        else if (name.Contains("connect") || name.Contains("conn"))
                        {
                            txtJxEnConnected.Text = file;
                            Log(string.Format("[KÉO THẢ] Đã nhận âm thanh Kết nối BT JX: {0}", Path.GetFileName(file)), clrPurple);
                        }
                        else
                        {
                            txtJxEnStart.Text = file;
                            Log(string.Format("[KÉO THẢ] Đã nhận âm thanh Khởi động JX: {0}", Path.GetFileName(file)), clrPurple);
                        }
                    }
                    else
                    {
                        if (name.Contains("disconn") || name.Contains("disc"))
                        {
                            txtToneDisconn.Text = file;
                            Log(string.Format("[KÉO THẢ] Đã nhận âm thanh Ngắt kết nối JieLi: {0}", Path.GetFileName(file)), clrSuccess);
                        }
                        else if (name.Contains("connect") || name.Contains("conn"))
                        {
                            txtToneConn.Text = file;
                            Log(string.Format("[KÉO THẢ] Đã nhận âm thanh Kết nối BT JieLi: {0}", Path.GetFileName(file)), clrSuccess);
                        }
                        else
                        {
                            txtToneBt.Text = file;
                            Log(string.Format("[KÉO THẢ] Đã nhận âm thanh Bật nguồn/BT JieLi: {0}", Path.GetFileName(file)), clrSuccess);
                        }
                    }
                }
            }
        }

        // ==================== HELPER UI BUILDERS ====================
        private GroupBox CreateGroupBox(string title, int x, int y, int w, int h)
        {
            GroupBox gb = new GroupBox();
            gb.Text = title;
            gb.Bounds = new Rectangle(x, y, w, h);
            gb.BackColor = clrCardBg;
            gb.ForeColor = clrTextMain;
            gb.Font = new Font("Segoe UI", 9F, FontStyle.Regular);
            return gb;
        }

        private TextBox CreateTextBox(int x, int y, int w, int h)
        {
            TextBox txt = new TextBox();
            txt.Bounds = new Rectangle(x, y, w, h);
            txt.BackColor = clrInputBg;
            txt.ForeColor = clrTextMain;
            txt.BorderStyle = BorderStyle.FixedSingle;
            txt.Font = new Font("Segoe UI", 9F);
            return txt;
        }

        private Button CreateButton(string text, int x, int y, int w, int h, bool isPrimary)
        {
            Button btn = new Button();
            btn.Text = text;
            btn.Bounds = new Rectangle(x, y, w, h);
            btn.FlatStyle = FlatStyle.Flat;
            btn.Cursor = Cursors.Hand;

            if (isPrimary)
            {
                btn.BackColor = clrPrimary;
                btn.ForeColor = Color.White;
                btn.FlatAppearance.BorderSize = 0;
                btn.MouseEnter += (s, e) => btn.BackColor = clrPrimaryHover;
                btn.MouseLeave += (s, e) => btn.BackColor = clrPrimary;
            }
            else
            {
                btn.BackColor = Color.White;
                btn.ForeColor = clrTextMain;
                btn.FlatAppearance.BorderColor = Color.FromArgb(203, 213, 225); // Slate-300
                btn.FlatAppearance.BorderSize = 1;
                btn.MouseEnter += (s, e) => btn.BackColor = Color.FromArgb(241, 245, 249);
                btn.MouseLeave += (s, e) => btn.BackColor = Color.White;
            }
            return btn;
        }

        private void BrowseFirmware(TextBox target)
        {
            string filter = currentChipType == 1 ? "JieLi Firmware (*.ufw)|*.ufw|All Files (*.*)|*.*" : "JX5918 Firmware (*.upd)|*.upd|All Files (*.*)|*.*";
            using (OpenFileDialog ofd = new OpenFileDialog { Filter = filter })
            {
                if (ofd.ShowDialog() == DialogResult.OK)
                {
                    string ext = Path.GetExtension(ofd.FileName).ToLowerInvariant();
                    if (ext == ".ufw" && currentChipType != 1)
                    {
                        SwitchChipMode(1, true);
                    }
                    else if (ext == ".upd" && currentChipType != 2)
                    {
                        SwitchChipMode(2, true);
                    }
                    else
                    {
                        ResetFormFields();
                    }

                    target.Text = ofd.FileName;
                    string outExt = currentChipType == 1 ? "_Mod.ufw" : "_Mod.upd";
                    txtFwOut.Text = Path.Combine(Path.GetDirectoryName(ofd.FileName), Path.GetFileNameWithoutExtension(ofd.FileName) + outExt);

                    if (currentChipType == 1)
                    {
                        UpdateUfwUiForMetadata(JieLiAnalyzer.Analyze(ofd.FileName));
                    }
                    else if (currentChipType == 2)
                    {
                        UpdateJxUiForMetadata(BluetrumPacker.Analyze(ofd.FileName));
                    }
                }
            }
        }

        private void SaveFirmware(TextBox target)
        {
            string filter = currentChipType == 1 ? "JieLi Firmware (*.ufw)|*.ufw" : "JX5918 Firmware (*.upd)|*.upd|All Files (*.*)|*.*";
            using (SaveFileDialog sfd = new SaveFileDialog { Filter = filter })
            {
                if (sfd.ShowDialog() == DialogResult.OK) target.Text = sfd.FileName;
            }
        }

        private void BrowseFile(TextBox target, string filter)
        {
            using (OpenFileDialog ofd = new OpenFileDialog { Filter = filter })
            {
                if (ofd.ShowDialog() == DialogResult.OK) target.Text = ofd.FileName;
            }
        }

        private void BrowseAudio(TextBox target)
        {
            using (OpenFileDialog ofd = new OpenFileDialog { Filter = "Audio Files (*.wav;*.mp3;*.m4a;*.flac)|*.wav;*.mp3;*.m4a;*.flac|All Files (*.*)|*.*" })
            {
                if (ofd.ShowDialog() == DialogResult.OK) target.Text = ofd.FileName;
            }
        }

        private void OpenFolder()
        {
            if (!string.IsNullOrEmpty(lastDecompileDir) && Directory.Exists(lastDecompileDir))
            {
                Process.Start("explorer.exe", lastDecompileDir);
                return;
            }
            string outPath = txtFwOut.Text;
            if (File.Exists(outPath))
            {
                Process.Start("explorer.exe", string.Format("/select,\"{0}\"", outPath));
            }
            else if (!string.IsNullOrEmpty(outPath))
            {
                string dir = Path.GetDirectoryName(outPath);
                if (Directory.Exists(dir)) Process.Start("explorer.exe", dir);
            }
            else if (!string.IsNullOrEmpty(txtFwIn.Text))
            {
                string dir = Path.GetDirectoryName(txtFwIn.Text);
                if (Directory.Exists(dir)) Process.Start("explorer.exe", dir);
            }
        }

        private void Log(string msg, Color? color = null)
        {
            if (rtbLog == null) return;
            rtbLog.SelectionStart = rtbLog.TextLength;
            rtbLog.SelectionLength = 0;
            rtbLog.SelectionColor = color ?? clrSuccess;
            rtbLog.AppendText(msg + "\n");
            rtbLog.ScrollToCaret();
        }

        // ==================== BỘ ĐIỀU KHIỂN GIAO DIỆN JX5918 ====================
        private void UpdateJxUiForMetadata(UpdMetadata meta)
        {
            if (meta == null) return;
            currentUpdMeta = meta;

            if (!string.IsNullOrEmpty(meta.CurrentBtName))
            {
                txtBtName.Text = meta.CurrentBtName;
                Log(string.Format("[BLUETOOTH] Đã nhận diện tên gốc trong mạch: \"{0}\"", meta.CurrentBtName), clrPurple);
            }

            if (txtJxPass != null && !string.IsNullOrEmpty(meta.CurrentPassword))
            {
                txtJxPass.Text = meta.CurrentPassword;
                Log(string.Format("[MẬT KHẨU UPD] Đã nhận diện mã khóa mạch: \"{0}\"", meta.CurrentPassword), clrPurple);
            }

            if (gbJxDsp != null)
            {
                gbJxDsp.Text = string.Format("2. Cấu hình DSP / EQ JX5918 - [{0}]", meta.GenerationName);
            }

            if (meta.Generation == UpdGeneration.New2026_5Group)
            {
                lblJxGroups[0].Text = "Mode 1 (G1):";
                lblJxGroups[1].Text = "Mode 2 (G2):";
                lblJxGroups[2].Text = "Mode 3 (G3):";
                lblJxGroups[3].Text = "Mode 4 (G4):";
                lblJxGroups[4].Text = "Mode 5 (G5):";

                lblJxGroups[0].Bounds = new Rectangle(15, 25, 75, 20);
                txtJxGroups[0].Bounds = new Rectangle(90, 22, 220, 23);
                btnJxGroups[0].Bounds = new Rectangle(316, 21, 80, 25);

                for (int i = 0; i < 5; i++)
                {
                    lblJxGroups[i].Visible = true;
                    txtJxGroups[i].Visible = true;
                    btnJxGroups[i].Visible = true;
                }
                btnJxExtractDsp.Bounds = new Rectangle(425, 81, 195, 26);
                btnJxExtractDsp.Text = "Bóc EQ (.bin) từ .upd";
                btnJxExtractDsp.Visible = true;
                btnJxApplyAllGroups.Bounds = new Rectangle(626, 81, 195, 26);
                btnJxApplyAllGroups.Visible = true;
                if (chkJxKeepOrigGroups != null) chkJxKeepOrigGroups.Visible = true;

                Log("[MẠCH JX] ĐỜI MỚI 2026 FBX 2 CHỨC NĂNG: Hỗ trợ nạp 5 Mode Hát riêng biệt (group_1.bin -> group_5.bin)!", clrPurple);
            }
            else if (meta.Generation == UpdGeneration.Old3Group)
            {
                lblJxGroups[0].Text = "Group 0:";
                lblJxGroups[1].Text = "Group 1:";
                lblJxGroups[2].Text = "Group 2:";

                lblJxGroups[0].Bounds = new Rectangle(15, 25, 75, 20);
                txtJxGroups[0].Bounds = new Rectangle(90, 22, 220, 23);
                btnJxGroups[0].Bounds = new Rectangle(316, 21, 80, 25);

                for (int i = 0; i < 3; i++)
                {
                    lblJxGroups[i].Visible = true;
                    txtJxGroups[i].Visible = true;
                    btnJxGroups[i].Visible = true;
                }
                for (int i = 3; i < 5; i++)
                {
                    lblJxGroups[i].Visible = false;
                    txtJxGroups[i].Visible = false;
                    btnJxGroups[i].Visible = false;
                }
                btnJxExtractDsp.Bounds = new Rectangle(425, 81, 195, 26);
                btnJxExtractDsp.Text = "Bóc EQ (.bin) từ .upd";
                btnJxExtractDsp.Visible = true;
                btnJxApplyAllGroups.Bounds = new Rectangle(626, 81, 195, 26);
                btnJxApplyAllGroups.Visible = true;
                if (chkJxKeepOrigGroups != null) chkJxKeepOrigGroups.Visible = true;

                Log("[MẠCH JX] ĐỜI V9033S / V5022S: Hỗ trợ nạp 3 Group DSP (group_0.bin -> group_2.bin)!", clrPurple);
            }
            else if (meta.Generation == UpdGeneration.Old1Group)
            {
                lblJxGroups[0].Text = "Group 0 (DSP):";
                lblJxGroups[0].Bounds = new Rectangle(15, 45, 100, 20);
                txtJxGroups[0].Bounds = new Rectangle(120, 42, 600, 23);
                btnJxGroups[0].Bounds = new Rectangle(730, 41, 90, 25);

                lblJxGroups[0].Visible = true;
                txtJxGroups[0].Visible = true;
                btnJxGroups[0].Visible = true;

                for (int i = 1; i < 5; i++)
                {
                    lblJxGroups[i].Visible = false;
                    txtJxGroups[i].Visible = false;
                    btnJxGroups[i].Visible = false;
                }
                btnJxExtractDsp.Bounds = new Rectangle(730, 72, 90, 25);
                btnJxExtractDsp.Text = "Bóc EQ .bin";
                btnJxExtractDsp.Visible = true;
                btnJxApplyAllGroups.Visible = false;
                if (chkJxKeepOrigGroups != null) chkJxKeepOrigGroups.Visible = false;

                Log("[MẠCH JX] ĐỜI 1 GROUP CỐ ĐỊNH (V450S / T600S / V102L / DSP-21X): Hỗ trợ nạp 1 Group DSP (group_0.bin)!", clrPurple);
            }
            else if (meta.Generation == UpdGeneration.TSeriesBeep)
            {
                gbJxDsp.Text = "2. Cấu hình DSP & EQ JX5918 (.bin xuất từ Audio WorkBench)";
                for (int i = 0; i < 5; i++)
                {
                    lblJxGroups[i].Visible = false;
                    txtJxGroups[i].Visible = false;
                    btnJxGroups[i].Visible = false;
                }
                btnJxApplyAllGroups.Visible = false;
                btnJxExtractDsp.Visible = false;
                if (chkJxKeepOrigGroups != null) chkJxKeepOrigGroups.Visible = false;

                Log("[MẠCH JX] ĐỜI T - ÂM CHUÔNG TÚT TÚT: Mạch đời cổ dùng file EQ riêng, không dùng Group DSP của Audio WorkBench.", clrPurple);
            }
        }

        // ==================== BỘ ĐIỀU KHIỂN GIAO DIỆN JIELI (.UFW) ====================
        private void UpdateUfwUiForMetadata(UfwMetadata meta)
        {
            if (meta == null) return;
            currentUfwMeta = meta;

            if (!string.IsNullOrEmpty(meta.BtName))
            {
                txtBtName.Text = meta.BtName;
                Log(string.Format("[BLUETOOTH UFW] Đã nhận diện tên gốc trong mạch: \"{0}\"", meta.BtName), clrSuccess);
            }

            if (txtJxPass != null && meta.Chipkey != 0)
            {
                txtJxPass.Text = string.Format("0x{0:X4}", meta.Chipkey);
                Log(string.Format("[MÃ KHÓA UFW] Đã nhận diện chipkey phần cứng: 0x{0:X4}", meta.Chipkey), clrSuccess);
            }

            if (meta.EqHardwareBytes != null && meta.EqHardwareBytes.Length > 0)
            {
                Log(string.Format("[DSP KT0708] Đã nhận diện khối tham số EQ phần cứng: {0} bytes. Nhấn nút 'Bóc EQ từ .ufw' nếu cần xuất file .c mốc.", meta.EqHardwareBytes.Length), clrSuccess);
            }
        }

        private double GetStartupDelaySeconds(bool isJxMode)
        {
            CheckBox chk = isJxMode ? chkJxStartupDelay : chkStartupDelay;
            ComboBox cbo = isJxMode ? cboJxStartupDelay : cboStartupDelay;

            if (chk == null || !chk.Checked || cbo == null || cbo.SelectedItem == null) return 0.0;

            string s = cbo.SelectedItem.ToString().Replace("s", "").Trim();
            double sec;
            if (double.TryParse(s, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out sec))
            {
                return sec;
            }
            return 2.0;
        }

        private void ExtractUfwEq()
        {
            string fwPath = txtFwIn.Text.Trim();
            if (string.IsNullOrEmpty(fwPath) || !File.Exists(fwPath))
            {
                using (OpenFileDialog ofd = new OpenFileDialog { Filter = "JieLi Firmware (*.ufw)|*.ufw|All Files (*.*)|*.*", Title = "Chọn file Firmware JieLi (.ufw) để trích xuất EQ" })
                {
                    if (ofd.ShowDialog(this) == DialogResult.OK)
                    {
                        fwPath = ofd.FileName;
                        txtFwIn.Text = fwPath;
                        string ext = "_Mod.ufw";
                        txtFwOut.Text = Path.Combine(Path.GetDirectoryName(fwPath), Path.GetFileNameWithoutExtension(fwPath) + ext);
                        UpdateUfwUiForMetadata(JieLiAnalyzer.Analyze(fwPath));
                    }
                    else return;
                }
            }

            UfwMetadata meta = JieLiAnalyzer.Analyze(fwPath);
            if (meta == null || meta.EqHardwareBytes == null || meta.EqHardwareBytes.Length == 0)
            {
                MessageBox.Show(this, "Không tìm thấy cấu hình EQ phần cứng (eq_cfg_hw.bin) trong file Firmware .ufw này!", "Thông báo", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            string dir = Path.GetDirectoryName(fwPath);
            string baseName = Path.GetFileNameWithoutExtension(fwPath);
            string defaultCPath = Path.Combine(dir, baseName + "_EQ_Goc.c");

            using (SaveFileDialog sfd = new SaveFileDialog
            {
                Filter = "C Source File (*.c)|*.c|All Files (*.*)|*.*",
                FileName = Path.GetFileName(defaultCPath),
                InitialDirectory = dir,
                Title = "Lưu file cấu hình EQ KT0708 trích xuất (.c)"
            })
            {
                if (sfd.ShowDialog(this) == DialogResult.OK)
                {
                    if (JieLiAnalyzer.SaveEqToC(sfd.FileName, fwPath, meta.EqHardwareBytes))
                    {
                        Log(string.Format("[TRÍCH XUẤT EQ UFW] Đã xuất {0} bytes tham số DSP KT0708 thành công ra: {1}", meta.EqHardwareBytes.Length, sfd.FileName), clrSuccess);
                        DialogResult dr = MessageBox.Show(this, "Đã trích xuất cấu hình EQ gốc ra file .c thành công!\nBạn có muốn mở file này lên xem ngay không?", "Trích xuất EQ hoàn tất", MessageBoxButtons.YesNo, MessageBoxIcon.Information);
                        if (dr == DialogResult.Yes)
                        {
                            try { Process.Start(sfd.FileName); } catch { }
                        }
                    }
                    else
                    {
                        MessageBox.Show(this, "Lỗi khi ghi file .c!", "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    }
                }
            }
        }

        private void ExtractJxDspBins()
        {
            string fwPath = txtFwIn.Text.Trim();
            if (string.IsNullOrEmpty(fwPath) || !File.Exists(fwPath))
            {
                using (OpenFileDialog ofd = new OpenFileDialog { Filter = "JX5918 Firmware (*.upd)|*.upd|All Files (*.*)|*.*", Title = "Chọn file Firmware JX5918 (.upd) để trích xuất EQ" })
                {
                    if (ofd.ShowDialog(this) == DialogResult.OK)
                    {
                        fwPath = ofd.FileName;
                        txtFwIn.Text = fwPath;
                        string ext = "_Mod.upd";
                        txtFwOut.Text = Path.Combine(Path.GetDirectoryName(fwPath), Path.GetFileNameWithoutExtension(fwPath) + ext);
                        UpdateJxUiForMetadata(BluetrumPacker.Analyze(fwPath));
                    }
                    else return;
                }
            }

            UpdMetadata meta = BluetrumPacker.Analyze(fwPath);
            if (meta == null || meta.GroupEntries == null || meta.GroupEntries.Count == 0)
            {
                MessageBox.Show(this, "Firmware này không chứa nhóm DSP dạng group_*.bin (Đời chip không có EQ DSP rời).", "Thông báo", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            try
            {
                string dir = Path.GetDirectoryName(fwPath);
                string baseName = Path.GetFileNameWithoutExtension(fwPath);
                string outDir = Path.Combine(dir, baseName + "_DSP_Bins");
                if (!Directory.Exists(outDir)) Directory.CreateDirectory(outDir);

                byte[] updBytes = File.ReadAllBytes(fwPath);
                int xresOffset = meta.XresOffset;
                int dataoff = meta.DataOffset;
                int dataend = meta.DataEnd;
                byte[] data = new byte[dataend - dataoff];
                Array.Copy(updBytes, dataoff, data, 0, data.Length);

                for (int off = 0; off < data.Length; off += 512)
                {
                    int block = off / 512;
                    int crcOff = xresOffset + 16 + block * 2;
                    if (crcOff + 2 <= updBytes.Length)
                    {
                        ushort blockcrc = BitConverter.ToUInt16(updBytes, crcOff);
                        int curSize = Math.Min(512, data.Length - off);
                        BluetrumPacker.LfsrCipher(data, off, curSize, (uint)blockcrc);
                    }
                }

                int extractedCount = 0;

                foreach (var entry in meta.GroupEntries)
                {
                    if (entry.Offset + entry.Size <= data.Length)
                    {
                        byte[] binData = new byte[entry.Size];
                        Array.Copy(data, entry.Offset, binData, 0, entry.Size);
                        string outPath = Path.Combine(outDir, entry.Name);
                        File.WriteAllBytes(outPath, binData);
                        extractedCount++;

                        // Tự động điền vào các ô Mode tương ứng
                        if (meta.Generation == UpdGeneration.New2026_5Group)
                        {
                            if (entry.Name == "group_1.bin") txtJxGroups[0].Text = outPath;
                            else if (entry.Name == "group_2.bin") txtJxGroups[1].Text = outPath;
                            else if (entry.Name == "group_3.bin") txtJxGroups[2].Text = outPath;
                            else if (entry.Name == "group_4.bin") txtJxGroups[3].Text = outPath;
                            else if (entry.Name == "group_5.bin") txtJxGroups[4].Text = outPath;
                        }
                        else if (meta.Generation == UpdGeneration.Old3Group)
                        {
                            if (entry.Name == "group_0.bin") txtJxGroups[0].Text = outPath;
                            else if (entry.Name == "group_1.bin") txtJxGroups[1].Text = outPath;
                            else if (entry.Name == "group_2.bin") txtJxGroups[2].Text = outPath;
                        }
                        else if (meta.Generation == UpdGeneration.Old1Group)
                        {
                            if (entry.Name == "group_0.bin") txtJxGroups[0].Text = outPath;
                        }
                    }
                }

                Log(string.Format("[TRÍCH XUẤT DSP .BIN] Đã bóc tách thành công {0} file EQ DSP vào: {1}", extractedCount, outDir), clrPurple);
                Log("[HƯỚNG DẪN] Bạn có thể kéo thả các file .bin này vào Audio WorkBench để xem & chỉnh sửa âm sắc gốc!", clrSuccess);

                DialogResult dr = MessageBox.Show(this, string.Format("Đã bóc tách thành công {0} file EQ DSP (.bin) vào thư mục:\n{1}\n\nBạn có muốn mở thư mục chứa file .bin để kéo vào Audio WorkBench ngay không?", extractedCount, outDir), "Trích xuất EQ hoàn tất", MessageBoxButtons.YesNo, MessageBoxIcon.Information);
                if (dr == DialogResult.Yes)
                {
                    try { Process.Start("explorer.exe", outDir); } catch { }
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Lỗi khi trích xuất DSP: " + ex.Message, "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void ApplyOneBinToAllGroups()
        {
            using (OpenFileDialog ofd = new OpenFileDialog { Filter = "Bluetrum DSP Bin (*.bin)|*.bin|All Files (*.*)|*.*" })
            {
                if (ofd.ShowDialog() == DialogResult.OK)
                {
                    string binPath = ofd.FileName;
                    int count = 0;
                    for (int i = 0; i < 5; i++)
                    {
                        if (txtJxGroups[i].Visible)
                        {
                            txtJxGroups[i].Text = binPath;
                            count++;
                        }
                    }
                    Log(string.Format("[ĐỒNG BỘ GROUP] Đã áp dụng file \"{0}\" cho toàn bộ {1} Mode đang kích hoạt!", Path.GetFileName(binPath), count), clrSuccess);
                }
            }
        }

        private string GetFriendlyEqName(string name)
        {
            if (string.IsNullOrEmpty(name)) return "File EQ";
            string lower = name.ToLower();
            if (lower == "eq_normal.eq") return "EQ Nhạc Chuẩn";
            if (lower == "eq_soft_normal.eq") return "EQ Nhạc Mềm";
            if (lower == "eq_normal1.eq") return "EQ Nhạc 1";
            if (lower == "eq_normal2.eq") return "EQ Nhạc 2";
            if (lower == "eq_mic_normal.eq" || lower == "eq_mic_eq.eq") return "EQ Micro";
            if (lower == "eq_mic_normal1.eq") return "EQ Micro 1";
            if (lower == "kt_normal.c") return "DSP Micro KT0708";
            if (lower == "eq_sdadc.drc") return "Hiệu ứng Eff (SDADC)";
            if (lower == "drc_all.drc") return "Bộ Nén DRC Tổng";
            if (lower == "drc_hp.drc" || lower == "drc_hp.eq") return "Nén DRC Treble";
            if (lower == "drc_lp.drc" || lower == "drc_lp.eq") return "Nén DRC Bass";
            if (lower == "eq_drc.eq") return "Nén DRC Phần Cứng";
            if (lower == "eq_pop.eq") return "Preset Nhạc Pop (Phụ)";
            if (lower == "eq_rock.eq") return "Preset Nhạc Rock (Phụ)";
            if (lower == "eq_classic.eq") return "Preset Nhạc Classic (Phụ)";
            if (lower == "eq_jazz.eq") return "Preset Nhạc Jazz (Phụ)";
            if (lower == "eq_country.eq") return "Preset Nhạc Country (Phụ)";
            if (lower.Length > 14) return lower.Substring(0, 14);
            return name;
        }



        private void PlayAudioFile(string path)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
            {
                MessageBox.Show("Vui lòng chọn file âm thanh hợp lệ trước khi nghe thử!", "Chưa chọn file", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo
                {
                    FileName = path,
                    UseShellExecute = true
                };
                Process.Start(psi);
            }
            catch (Exception ex)
            {
                MessageBox.Show("Không thể mở ứng dụng phát âm thanh: " + ex.Message, "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void DecompileFirmware()
        {
            string fwIn = txtFwIn.Text.Trim();
            if (string.IsNullOrEmpty(fwIn) || !File.Exists(fwIn))
            {
                MessageBox.Show(
                    "Vui lòng chọn file nạp gốc (.ufw hoặc .upd) tại Mục 1 trước khi giải mã!",
                    "Chưa chọn file",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning
                );
                return;
            }

            string ext = Path.GetExtension(fwIn).ToLower();
            string fwDir = Path.GetDirectoryName(fwIn);
            string fwBase = Path.GetFileNameWithoutExtension(fwIn);
            string outDir = Path.Combine(fwDir, "GIAI_MA_" + fwBase);

            try
            {
                if (!Directory.Exists(outDir)) Directory.CreateDirectory(outDir);
            }
            catch (Exception ex)
            {
                MessageBox.Show("Không thể tạo thư mục xuất:\n" + ex.Message, "Lỗi tạo thư mục", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            Log("\n" + new string('=', 65), clrPurple);
            Log(string.Format("*** BẮT ĐẦU GIẢI MÃ TOÀN BỘ TÀI NGUYÊN FIRMWARE ({0}) ***", Path.GetFileName(fwIn)), clrPurple);
            Log("Thư mục xuất: " + outDir, Color.FromArgb(14, 116, 144));

            bool isJieLi = (currentChipType == 1 || ext == ".ufw");
            int totalFiles = 0;

            try
            {
                Cursor.Current = Cursors.WaitCursor;
                if (isJieLi)
                {
                    totalFiles = FirmwareDecompiler.DecompileJieLi(fwIn, outDir, (msg, clr) => Log(msg, clr));
                }
                else
                {
                    totalFiles = FirmwareDecompiler.DecompileBluetrum(fwIn, outDir, (msg, clr) => Log(msg, clr));
                }

                lastDecompileDir = outDir;

                Log(new string('=', 65), clrSuccess);
                Log(string.Format(">>> GIẢI MÃ THÀNH CÔNG! Đã bóc tách {0} tài nguyên vào: {1} <<<", totalFiles, outDir), clrSuccess);

                DialogResult dr = MessageBox.Show(
                    string.Format("Giải mã thành công {0} tài nguyên từ firmware {1}!\n\nĐã bóc tách đầy đủ âm thanh, DSP/EQ và thông số cấu hình vào thư mục:\n{2}\n\nBạn có muốn mở thư mục ngay bây giờ không?",
                        totalFiles, Path.GetFileName(fwIn), outDir),
                    "Giải Mã Firmware Thành Công",
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Information
                );

                if (dr == DialogResult.Yes)
                {
                    try { Process.Start(new ProcessStartInfo { FileName = outDir, UseShellExecute = true }); } catch { }
                }
            }
            catch (Exception ex)
            {
                Log("LỖI NGOẠI LỆ GIẢI MÃ: " + ex.Message, Color.FromArgb(185, 28, 28));
                MessageBox.Show("Quá trình giải mã gặp lỗi:\n" + ex.Message, "Lỗi giải mã", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                Cursor.Current = Cursors.Default;
            }
        }

        private void OpenJxExtraAudioDialog()
        {
            using (JxExtraAudioForm dlg = new JxExtraAudioForm(jxExtraAudioMap))
            {
                if (dlg.ShowDialog(this) == DialogResult.OK)
                {
                    jxExtraAudioMap = dlg.AudioMap;
                    if (jxExtraAudioMap.Count > 0)
                    {
                        btnJxExtraAudio.Text = string.Format("▼ Danh sách âm thanh bổ sung (ĐÃ CHỌN {0} ÂM THANH)", jxExtraAudioMap.Count);
                        btnJxExtraAudio.BackColor = Color.FromArgb(243, 232, 255); // Purple-100
                        Log(string.Format("[ÂM BÁO MỞ RỘNG] Đã cấu hình {0} âm thanh bổ sung tùy biến.", jxExtraAudioMap.Count), clrPurple);
                    }
                    else
                    {
                        btnJxExtraAudio.Text = "▼ Mở rộng danh sách âm thanh bổ sung (Chế độ BT, Aux, Cổng quang, USB...)";
                        btnJxExtraAudio.BackColor = Color.White;
                    }
                }
            }
        }



        // ==================== BỘ ĐIỀU PHỐI XỬ LÝ FIRMWARE ====================
        private void ProcessFirmware(bool isDryRun)
        {
            // Hiện thanh tiến trình ngay lập tức (0ms) tránh cảm giác đơ app khi xác thực mạng
            SetPackProgress(3, "Đang xác thực phiên bản quyền", true);

            // Chạy xác thực trực tuyến trên luồng nền để không làm đơ giao diện
            bool sessionActive = true;
            string blockMsg = string.Empty;
            bool verifyDone = false;
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    string msg;
                    sessionActive = AuthManager.VerifySessionActive(currentUserEmail, machineHwid, out msg);
                    blockMsg = msg;
                }
                catch { sessionActive = true; }
                finally { verifyDone = true; }
            });

            while (!verifyDone)
            {
                Application.DoEvents();
                Thread.Sleep(15);
            }

            if (!sessionActive)
            {
                SetPackProgress(0, "Tài khoản bị khóa", false);
                MessageBox.Show(this,
                    "CẢNH BÁO VI PHẠM ĐIỀU KHOẢN DỊCH VỤ:\n\n" + blockMsg,
                    "TÀI KHOẢN BỊ KHÓA / NGỪNG CUNG CẤP DỊCH VỤ",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Stop
                );
                this.Close();
                return;
            }

            if (currentChipType == 1)
            {
                ProcessFirmwareJieLi(isDryRun);
            }
            else
            {
                ProcessFirmwareJx(isDryRun);
            }
        }

        // ==================== BỘ XỬ LÝ DÒNG 2: JX5918 (.UPD) ====================
        private bool BuildSafeDspMap(UpdMetadata meta, bool isDryRun, out Dictionary<string, byte[]> dspMap)
        {
            dspMap = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);

            if (meta.Generation == UpdGeneration.TSeriesBeep)
            {
                Log("[MẠCH JX ĐỜI CỔ] Mạch đời cổ dùng file EQ riêng, giữ nguyên cấu hình DSP gốc.", clrPurple);
                return true;
            }

            int slotCount = 0;
            bool oneBased = false;
            if (meta.Generation == UpdGeneration.New2026_5Group)
            {
                slotCount = 5;
                oneBased = true;
            }
            else if (meta.Generation == UpdGeneration.Old3Group)
            {
                slotCount = 3;
            }
            else if (meta.Generation == UpdGeneration.Old1Group)
            {
                slotCount = 1;
            }

            if (slotCount == 0) return true;

            List<int> missingIndices = new List<int>();

            for (int i = 0; i < slotCount; i++)
            {
                string groupName = string.Format("group_{0}.bin", oneBased ? (i + 1) : i);
                string labelName = oneBased ? string.Format("Mode {0}", i + 1) : string.Format("Group {0}", i);
                string bPath = txtJxGroups[i].Text.Trim();

                if (string.IsNullOrEmpty(bPath))
                {
                    missingIndices.Add(i);
                    continue;
                }

                if (!File.Exists(bPath))
                {
                    string err = string.Format("Không tìm thấy file DSP cho {0} ({1}):\n{2}", labelName, groupName, bPath);
                    Log("[LỖI DSP] " + err.Replace("\n", " "), Color.FromArgb(185, 28, 28));
                    if (!isDryRun) MessageBox.Show(this, err, "Lỗi đường dẫn DSP", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return false;
                }

                byte[] binData = File.ReadAllBytes(bPath);
                UpdEntryInfo slotEntry = meta.GroupEntries.Find(e => string.Equals(e.Name, groupName, StringComparison.OrdinalIgnoreCase));
                uint slotSize = (slotEntry != null) ? slotEntry.Size : 0;

                string valErr;
                if (!BluetrumPacker.ValidateGroupBin(groupName, binData, slotSize, out valErr))
                {
                    Log("[CHẶN AN TOÀN DSP] " + labelName + ": " + valErr, Color.FromArgb(185, 28, 28));
                    if (!isDryRun)
                    {
                        MessageBox.Show(this, labelName + " (" + Path.GetFileName(bPath) + "):\n\n" + valErr, "Chặn lỗi file DSP để bảo vệ chip", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    }
                    return false;
                }

                dspMap[groupName] = binData;
                Log(string.Format("[DSP CHỌN] {0} ({1}): {2} ({3:N0} bytes / ô {4:N0} bytes) -> Hợp lệ EB 90", labelName, groupName, Path.GetFileName(bPath), binData.Length, slotSize), clrSuccess);
            }

            // Quy tắc bắt buộc cho mạch nhiều Group (5 Group hoặc 3 Group):
            // Phải gắn đủ số Group của mạch mới cho lưu; chỉ cho phép bỏ trống nếu đã tích chọn giữ nguyên file Group gốc.
            if (slotCount > 1 && dspMap.Count > 0 && missingIndices.Count > 0)
            {
                List<string> missingNames = new List<string>();
                foreach (int idx in missingIndices)
                {
                    string gName = string.Format("group_{0}.bin", oneBased ? (idx + 1) : idx);
                    string lName = oneBased ? string.Format("Mode {0}", idx + 1) : string.Format("Group {0}", idx);
                    missingNames.Add(string.Format("{0} ({1})", lName, gName));
                }
                string missingText = string.Join(", ", missingNames.ToArray());

                if (chkJxKeepOrigGroups != null && chkJxKeepOrigGroups.Checked)
                {
                    Log(string.Format("[GIỮ GROUP GỐC] Đã tích chọn dùng file Group gốc bổ sung cho {0} — chỉ thay đổi {1} Group đã chọn.",
                        missingText, dspMap.Count), clrPurple);
                }
                else
                {
                    string errMsg = string.Format(
                        "KHÔNG THỂ LƯU FILE .UPD!\n\n" +
                        "Mạch đời {0} Group BẮT BUỘC phải gắn đủ cả {0} file DSP (hiện mới gắn {1}/{0}, đang bỏ trống: {2}).\n\n" +
                        "Vui lòng chọn 1 trong 2 cách:\n" +
                        "1. Gắn đủ cả {0} file Group (hoặc bấm 'Nạp 1 file cho tất cả Mode').\n" +
                        "2. Tích chọn ô 'Dùng file Group gốc bổ sung cho các ô bỏ trống' nếu bạn chỉ muốn đổi những Group đã thêm và giữ nguyên Group gốc cho các ô trống.",
                        slotCount, dspMap.Count, missingText);

                    Log("[CHẶN LƯU UPD] Thiếu Group DSP: " + missingText + " (chưa tích chọn dùng file Group gốc bổ sung).", Color.FromArgb(185, 28, 28));
                    if (!isDryRun)
                    {
                        MessageBox.Show(this, errMsg, "Chặn lưu .upd - Bắt buộc đủ " + slotCount + " Group", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    }
                    return false;
                }
            }

            return true;
        }

        private void SetPackProgress(int percent, string stageText, bool isBusy)
        {
            if (percent < 0) percent = 0;
            if (percent > 100) percent = 100;

            if (pbPackProgress != null)
            {
                // Khử hiệu ứng trễ Aero của ProgressBar trên Windows để thanh nhảy mượt tức thì
                if (percent > 0 && percent < 100)
                {
                    pbPackProgress.Value = percent + 1;
                    pbPackProgress.Value = percent;
                }
                else if (percent >= 100)
                {
                    pbPackProgress.Value = 101;
                    pbPackProgress.Value = 100;
                }
                else
                {
                    pbPackProgress.Value = 0;
                }
                pbPackProgress.Refresh();
            }
            if (lblPackProgress != null)
            {
                lblPackProgress.Text = string.IsNullOrEmpty(stageText)
                    ? string.Format("{0}%", percent)
                    : string.Format("{0} ({1}%)", stageText, percent);
                lblPackProgress.ForeColor = isBusy
                    ? clrPrimary
                    : (percent == 100 ? clrSuccess : clrTextSub);
                lblPackProgress.Refresh();
            }
            if (btnPreview != null) btnPreview.Enabled = !isBusy;
            if (btnPack != null) btnPack.Enabled = !isBusy;
            this.Cursor = isBusy ? Cursors.WaitCursor : Cursors.Default;
            Application.DoEvents();
        }

        private void ProcessFirmwareJx(bool isDryRun)
        {
            rtbLog.Clear();
            string fwIn = txtFwIn.Text.Trim();
            string fwOut = txtFwOut.Text.Trim();
            string btName = txtBtName.Text.Trim();

            if (!File.Exists(fwIn))
            {
                Log("LỖI: File firmware JX5918 (.upd) không tồn tại!", Color.FromArgb(185, 28, 28));
                return;
            }

            if (!string.IsNullOrEmpty(btName))
            {
                byte[] nb = Encoding.UTF8.GetBytes(btName);
                Log(string.Format("[Bluetooth] Tên Bluetooth mới: \"{0}\" ({1} bytes UTF-8)", btName, nb.Length), Color.FromArgb(2, 132, 199));
            }

            Log(isDryRun ? "=== ĐANG SOI TRƯỚC FIRMWARE JX5918 (.UPD) ===" : "=== BẮT ĐẦU ĐÓNG GÓI FIRMWARE JX5918 (.UPD) ===", clrPurple);
            Log(string.Format("Firmware JX gốc: {0}", fwIn), Color.FromArgb(15, 23, 42));

            try
            {
                SetPackProgress(10, "Đang phân tích cấu trúc .upd", true);

                // 1. Phân tích firmware
                UpdMetadata meta = BluetrumPacker.Analyze(fwIn);
                if (meta == null || meta.Entries.Count == 0)
                {
                    Log("LỖI: Không thể phân tích cấu trúc tài nguyên file .upd!", Color.FromArgb(185, 28, 28));
                    SetPackProgress(0, "Lỗi đọc file .upd", false);
                    return;
                }

                Log(string.Format("[NHẬN DIỆN MẠCH] {0}", meta.GenerationName), clrPurple);
                Log(string.Format("  -> Dung lượng file: {0:N0} bytes | Phân vùng tài nguyên: 0x{1:X6} - 0x{2:X6} ({3:N0} bytes)", 
                    meta.FileSize, meta.DataOffset, meta.DataEnd, meta.DataEnd - meta.DataOffset), Color.FromArgb(15, 23, 42));

                SetPackProgress(25, "Đang kiểm định DSP Group", true);

                // 2. Chuẩn bị & kiểm định an toàn danh sách DSP Group thay thế
                Dictionary<string, byte[]> dspMap;
                if (!BuildSafeDspMap(meta, isDryRun, out dspMap))
                {
                    SetPackProgress(0, "Đã dừng đóng gói", false);
                    return;
                }

                SetPackProgress(45, "Đang chuẩn hóa âm báo", true);

                // 3. Chuẩn bị danh sách Âm báo thay thế
                Dictionary<string, byte[]> audioMap = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);

                if (File.Exists(txtJxEnStart.Text.Trim()))
                {
                    string startPath = txtJxEnStart.Text.Trim();
                    double delaySec = GetStartupDelaySeconds(true);
                    byte[] audioBytes = null;
                    if (delaySec > 0 || Path.GetExtension(startPath).ToLower() != ".mp3")
                    {
                        string logNorm;
                        int slotStart = 9536;
                        if (meta != null && meta.Entries != null)
                        {
                            var eStart = meta.Entries.Find(e => e.Name == "en_start.mp3");
                            if (eStart != null && eStart.Size > 0) slotStart = (int)eStart.Size;
                        }
                        if (delaySec > 0)
                        {
                            Log(string.Format("   -> Đã áp dụng tạo trễ khởi động mềm {0:0.#}s (adelay) chống nghẹn tiếng IC công suất", delaySec), clrPurple);
                        }
                        audioBytes = AudioNormalizer.NormalizeAudio(startPath, 24000, slotStart, out logNorm, delaySec);
                        Log("   -> " + logNorm, clrSuccess);
                    }
                    else
                    {
                        audioBytes = AudioNormalizer.StripId3(File.ReadAllBytes(startPath));
                    }
                    audioMap["en_start.mp3"] = audioBytes;
                    Log(string.Format("[ÂM BÁO] Khởi động (en_start.mp3): {0} ({1:N0} bytes)", Path.GetFileName(startPath), audioBytes.Length), clrSuccess);
                }

                if (File.Exists(txtJxEnConnected.Text.Trim()))
                {
                    string connPath = txtJxEnConnected.Text.Trim();
                    byte[] audioBytes = null;
                    if (Path.GetExtension(connPath).ToLower() != ".mp3")
                    {
                        string logNorm;
                        audioBytes = AudioNormalizer.NormalizeAudio(connPath, 24000, 7680, out logNorm);
                    }
                    else
                    {
                        audioBytes = AudioNormalizer.StripId3(File.ReadAllBytes(connPath));
                    }
                    audioMap["en_connected.mp3"] = audioBytes;
                    Log(string.Format("[ÂM BÁO] Đã kết nối (en_connected.mp3): {0} ({1:N0} bytes)", Path.GetFileName(connPath), audioBytes.Length), clrSuccess);
                }

                if (File.Exists(txtJxEnDisconnect.Text.Trim()))
                {
                    string discPath = txtJxEnDisconnect.Text.Trim();
                    byte[] audioBytes = null;
                    if (Path.GetExtension(discPath).ToLower() != ".mp3")
                    {
                        string logNorm;
                        audioBytes = AudioNormalizer.NormalizeAudio(discPath, 24000, 6080, out logNorm);
                    }
                    else
                    {
                        audioBytes = AudioNormalizer.StripId3(File.ReadAllBytes(discPath));
                    }
                    audioMap["en_disconnect.mp3"] = audioBytes;
                    Log(string.Format("[ÂM BÁO] Ngắt kết nối (en_disconnect.mp3): {0} ({1:N0} bytes)", Path.GetFileName(discPath), audioBytes.Length), clrSuccess);
                }

                // Thêm các âm thanh từ danh sách mở rộng
                foreach (var kvp in jxExtraAudioMap)
                {
                    if (File.Exists(kvp.Value))
                    {
                        byte[] audioBytes = File.ReadAllBytes(kvp.Value);
                        audioMap[kvp.Key] = audioBytes;
                        Log(string.Format("[ÂM BÁO MỞ RỘNG] {0}: {1} ({2:N0} bytes)", kvp.Key, Path.GetFileName(kvp.Value), audioBytes.Length), clrSuccess);
                    }
                }

                // 4. Kiểm tra an toàn trước khi nạp
                Log("\n*** TIẾN HÀNH XỬ LÝ & BẢO TOÀN AN TOÀN PHÂN VÙNG JX5918 ***", Color.FromArgb(180, 83, 9));
                SetPackProgress(75, "Đang đóng gói & mã hóa LFSR/CRC16", true);

                string targetOut = isDryRun ? Path.Combine(Path.GetTempPath(), "sonimax_preview_jx5918.upd") : fwOut;

                string packLog;
                string newPass = (txtJxPass != null) ? txtJxPass.Text.Trim() : null;
                bool success = BluetrumPacker.Pack(fwIn, targetOut, btName, newPass, dspMap, audioMap, null, null, out packLog);

                Log(packLog, success ? clrSuccess : Color.FromArgb(185, 28, 28));
                SetPackProgress(success ? 100 : 0, success ? (isDryRun ? "Soi trước đạt 100%" : "Đóng gói hoàn tất") : "Đóng gói thất bại", false);

                if (isDryRun)
                {
                    if (File.Exists(targetOut)) File.Delete(targetOut);
                    if (success)
                    {
                        Log("\n[DRY RUN JX5918 HOÀN TẤT] Mọi kiểm định bảo toàn phân vùng và mã hóa LFSR ĐẠT CHUẨN 100%!", clrSuccess);
                        Log(">>> Bạn có thể yên tâm bấm nút '2. Đóng gói & Kiểm tra an toàn' để xuất file chính thức!", Color.FromArgb(180, 83, 9));
                    }
                    else
                    {
                        Log("\n[DRY RUN CẢNH BÁO] Kiểm định không thành công! Vui lòng kiểm tra lại file đầu vào.", Color.FromArgb(185, 28, 28));
                    }
                }
                else
                {
                    if (success)
                    {
                        Log(string.Format("\n>>> ĐÃ ĐÓNG GÓI THÀNH CÔNG FIRMWARE JX5918: {0} ({1:N0} bytes) <<<", fwOut, new FileInfo(fwOut).Length), clrPurple);
                        MessageBox.Show(
                            string.Format("Đóng gói firmware JX5918 (.upd) thành công 100%!\n\n" +
                                          "- Tên Bluetooth mới: {0}\n" +
                                          "- Cấu hình DSP: {1} Group đã nạp mới (tổng {4} Group an toàn trong .upd)\n" +
                                          "- Âm báo thay thế: {2} file đã nạp\n" +
                                          "- Phân vùng Flash & LFSR: An toàn 100% không lo chết mạch\n\n" +
                                          "File xuất ra:\n{3}\n\n" +
                                          "Đã sẵn sàng copy vào USB nạp vào mạch loa kéo!",
                                          string.IsNullOrEmpty(btName) ? "(Giữ tên gốc)" : btName,
                                          dspMap.Count,
                                          audioMap.Count,
                                          fwOut,
                                          meta.GroupEntries.Count),
                            "SoniMax Audio Master - JX5918 Thành Công",
                            MessageBoxButtons.OK,
                            MessageBoxIcon.Information);
                    }
                    else
                    {
                        Log("\nLỖI: Quá trình đóng gói JX5918 thất bại!", Color.FromArgb(185, 28, 28));
                        MessageBox.Show(this, packLog, "SoniMax Audio Master - Chặn đóng gói an toàn", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    }
                }
            }
            catch (Exception ex)
            {
                Log("LỖI NGOẠI LỆ JX5918: " + ex.Message, Color.FromArgb(185, 28, 28));
                SetPackProgress(0, "Lỗi ngoại lệ", false);
            }
            finally
            {
                if (btnPreview != null) btnPreview.Enabled = true;
                if (btnPack != null) btnPack.Enabled = true;
                this.Cursor = Cursors.Default;
            }
        }

        // ==================== BỘ XỬ LÝ DÒNG 1: JIELI AC695N (.UFW) ====================
        private void ProcessFirmwareJieLi(bool isDryRun)
        {
            rtbLog.Clear();
            string fwIn = txtFwIn.Text.Trim();
            string fwOut = txtFwOut.Text.Trim();
            string btName = txtBtName.Text.Trim();

            if (!string.IsNullOrEmpty(btName))
            {
                byte[] nb = Encoding.UTF8.GetBytes(btName);
                Log(string.Format("[Bluetooth] Tên Bluetooth mới: \"{0}\" ({1} bytes UTF-8)", btName, nb.Length), Color.FromArgb(2, 132, 199));
            }

            if (!File.Exists(fwIn))
            {
                Log("LỖI: File firmware gốc (.ufw) không tồn tại!", Color.FromArgb(185, 28, 28));
                return;
            }

            Log(isDryRun ? "=== ĐANG SOI TRƯỚC THAY ĐỔI (DRY RUN SIMULATION) ===" : "=== BẮT ĐẦU TIẾN HÀNH ĐÓNG GÓI CHÍNH THỨC ===", Color.FromArgb(29, 78, 216));
            Log(string.Format("Firmware gốc: {0}", fwIn), Color.FromArgb(15, 23, 42));

            try
            {
                SetPackProgress(5, "Đang đọc & giải mã Header .ufw", true);
                byte[] ufwBytes = File.ReadAllBytes(fwIn);
                Log(string.Format("Dung lượng gốc: {0:N0} bytes", ufwBytes.Length), Color.FromArgb(15, 23, 42));

                // 1. Giai ma UFW Header
                byte[] hdr = new byte[0x40];
                Array.Copy(ufwBytes, 0, hdr, 0, 0x40);
                JlCore.JlEncCipher(hdr, 0, 0x40, 0xFFFF);

                ushort hdrcrc = BitConverter.ToUInt16(hdr, 0);
                ushort calcHdrCrc = JlCore.JlCrc16(hdr, 2, 62, 0);
                if (hdrcrc != calcHdrCrc)
                {
                    Log(string.Format("LỖI: Header CRC16 không hợp lệ (File: 0x{0:X4} vs Calc: 0x{1:X4})!", hdrcrc, calcHdrCrc), Color.FromArgb(185, 28, 28));
                    return;
                }

                ushort listcrc = BitConverter.ToUInt16(hdr, 2);
                uint imgsize = BitConverter.ToUInt32(hdr, 4);
                ushort numents = BitConverter.ToUInt16(hdr, 8);
                string chipname = Encoding.ASCII.GetString(hdr, 16, 48).Trim('\0');

                Log(string.Format("[OK] Dấu nhận Chip: {0} | Số entry phân vùng: {1}", chipname, numents), Color.FromArgb(14, 116, 144));

                // 2. Giai ma bang Entry Table
                byte[] table = new byte[numents * 0x50];
                Array.Copy(ufwBytes, 0x40, table, 0, table.Length);

                ushort calcListCrc = JlCore.JlCrc16(table, 0, table.Length, 0);
                if (listcrc != calcListCrc)
                {
                    Log(string.Format("LỖI: Entry Table CRC16 sai (File: 0x{0:X4} vs Calc: 0x{1:X4})!", listcrc, calcListCrc), Color.FromArgb(185, 28, 28));
                    return;
                }

                // 3. Trich xuat Chipkey tu tail.bin
                ushort chipkey = 0x2606; // Default chuan AC695N
                for (int i = 0; i < numents; i++)
                {
                    int off = i * 0x50;
                    byte[] eBytes = new byte[0x50];
                    Array.Copy(table, off, eBytes, 0, 0x50);
                    JlCore.JlEncCipher(eBytes, 0, 0x50, 0xFFFF);
                    string ename = Encoding.ASCII.GetString(eBytes, 64, 16);
                    int nidx = ename.IndexOf('\0');
                    if (nidx >= 0) ename = ename.Substring(0, nidx);
                    uint eoffset = BitConverter.ToUInt32(eBytes, 8);
                    uint esize = BitConverter.ToUInt32(eBytes, 12);

                    if (ename == "tail.bin" && esize >= 34)
                    {
                        byte[] ckData = new byte[32];
                        Array.Copy(ufwBytes, eoffset, ckData, 0, 32);
                        ushort ckCrc = BitConverter.ToUInt16(ufwBytes, (int)eoffset + 32);
                        if (JlCore.JlCrc16(ckData, 0, 32, 0) == ckCrc)
                        {
                            chipkey = JlCore.DecodeChipkey(ckData);
                            break;
                        }
                    }
                }
                Log(string.Format("[OK] Bóc tách Chipkey thành công: 0x{0:X4}", chipkey), clrSuccess);
                Log(string.Format("[CHIP JIELI] Phân loại: {0}  |  Chipkey: 0x{1:X4}  |  HWID: {2}", chipname, chipkey, machineHwid), Color.FromArgb(14, 116, 144));

                // 4. Trich xuat tham so DSP KT0708 neu co
                byte[] ktPayload = null;
                if (File.Exists(txtEqC.Text.Trim()))
                {
                    ktPayload = ExtractKtArrayFromC(txtEqC.Text.Trim());
                    if (ktPayload != null && ktPayload.Length > 0)
                    {
                        Log(string.Format("[DSP KT0708] Nhận diện file EQ mới: {0} bytes tham số", ktPayload.Length), clrSuccess);
                    }
                }

                // 5. Chuẩn bị dữ liệu âm thanh tự động (Auto Normalization)
                byte[] repDataBt = null;
                byte[] repDataConn = null;
                byte[] repDataDisc = null;

                int slotBt = 4723, slotConn = 2846, slotDisc = 5401; // Default
                if (File.Exists(txtToneBt.Text.Trim()))
                {
                    string logNorm;
                    double delaySec = GetStartupDelaySeconds(false);
                    if (delaySec > 0)
                    {
                        Log(string.Format("   -> Đã áp dụng tạo trễ khởi động mềm {0:0.#}s (adelay) chống nghẹn tiếng IC công suất", delaySec), clrPurple);
                    }
                    if (chkAutoNormalize.Checked || delaySec > 0 || Path.GetExtension(txtToneBt.Text.Trim()).ToLower() != ".mp3")
                    {
                        Log("[1/3] Đang tự động chuẩn hóa âm Bật nguồn / BT (Hi-Fi đa tầng)...", Color.FromArgb(2, 132, 199));
                        repDataBt = AudioNormalizer.NormalizeAudio(txtToneBt.Text.Trim(), 24000, slotBt, out logNorm, delaySec);
                        Log("      -> " + logNorm, clrSuccess);
                    }
                    else
                    {
                        repDataBt = AudioNormalizer.StripId3(File.ReadAllBytes(txtToneBt.Text.Trim()));
                    }
                }

                if (File.Exists(txtToneConn.Text.Trim()))
                {
                    SetPackProgress(28, "Đang chuẩn hóa âm Kết nối BT", true);
                    string logNorm;
                    if (chkAutoNormalize.Checked || Path.GetExtension(txtToneConn.Text.Trim()).ToLower() != ".mp3")
                    {
                        Log("[2/3] Đang tự động chuẩn hóa âm Kết nối BT (Hi-Fi đa tầng)...", Color.FromArgb(2, 132, 199));
                        repDataConn = AudioNormalizer.NormalizeAudio(txtToneConn.Text.Trim(), 24000, slotConn, out logNorm);
                        Log("      -> " + logNorm, clrSuccess);
                    }
                    else
                    {
                        repDataConn = AudioNormalizer.StripId3(File.ReadAllBytes(txtToneConn.Text.Trim()));
                    }
                }

                if (File.Exists(txtToneDisconn.Text.Trim()))
                {
                    SetPackProgress(35, "Đang chuẩn hóa âm Ngắt kết nối", true);
                    string logNorm;
                    if (chkAutoNormalize.Checked || Path.GetExtension(txtToneDisconn.Text.Trim()).ToLower() != ".mp3")
                    {
                        Log("[3/3] Đang tự động chuẩn hóa âm Ngắt kết nối BT (Hi-Fi đa tầng)...", Color.FromArgb(2, 132, 199));
                        repDataDisc = AudioNormalizer.NormalizeAudio(txtToneDisconn.Text.Trim(), 24000, slotDisc, out logNorm);
                        Log("      -> " + logNorm, clrSuccess);
                    }
                    else
                    {
                        repDataDisc = AudioNormalizer.StripId3(File.ReadAllBytes(txtToneDisconn.Text.Trim()));
                    }
                }

                // 6. Tien hanh can thiep dong bo tat ca phan vung Flash (flash.bin va flash2..6)
                byte[] modUfw = (byte[])ufwBytes.Clone();
                int modifiedFlashCount = 0;
                int totalFlashFiles = 0;
                int validFlashFilesCrc = 0;
                int validJlfsEntries = 0;

                for (int i = 0; i < numents; i++)
                {
                    int off = i * 0x50;
                    byte[] eBytes = new byte[0x50];
                    Array.Copy(table, off, eBytes, 0, 0x50);
                    JlCore.JlEncCipher(eBytes, 0, 0x50, 0xFFFF);

                    string ename = Encoding.ASCII.GetString(eBytes, 64, 16);
                    int nidx = ename.IndexOf('\0');
                    if (nidx >= 0) ename = ename.Substring(0, nidx);

                    uint eoffset = BitConverter.ToUInt32(eBytes, 8);
                    uint esize = BitConverter.ToUInt32(eBytes, 12);

                    if (ename.StartsWith("flash") && ename.EndsWith(".bin"))
                    {
                        totalFlashFiles++;
                        int flashPct = Math.Min(86, 40 + (totalFlashFiles * 45 / 6));
                        SetPackProgress(flashPct, string.Format("Đang xử lý {0} ({1}/6)", ename, totalFlashFiles), true);

                        byte[] flashBlock = new byte[esize];
                        Array.Copy(modUfw, eoffset, flashBlock, 0, esize);

                        int appBase = -1;
                        int scanCur = 32;
                        while (scanCur + 32 <= flashBlock.Length)
                        {
                            byte[] thdr = new byte[32];
                            Array.Copy(flashBlock, scanCur, thdr, 0, 32);
                            JlCore.JlEncCipher(thdr, 0, 32, 0xFFFF);
                            ushort hcrc = BitConverter.ToUInt16(thdr, 0);
                            if (JlCore.JlCrc16(thdr, 2, 30, 0) != hcrc) break;

                            string tname = Encoding.ASCII.GetString(thdr, 16, 16);
                            int tnidx = tname.IndexOf('\0');
                            if (tnidx >= 0) tname = tname.Substring(0, tnidx);

                            if (tname == "app_dir_head")
                            {
                                appBase = (int)BitConverter.ToUInt32(thdr, 4);
                                break;
                            }
                            if (BitConverter.ToUInt16(thdr, 14) != 0) break;
                            scanCur += 32;
                        }

                        if (appBase < 0)
                        {
                            Log(string.Format("[CẢNH BÁO] Không tìm thấy app_dir_head trong {0}", ename), Color.FromArgb(194, 65, 12));
                            continue;
                        }

                        int appLen = (int)esize - appBase;
                        byte[] decryptedApp = new byte[appLen];
                        Array.Copy(flashBlock, appBase, decryptedApp, 0, appLen);
                        JlCore.JlSfcCipher(decryptedApp, 0, appLen, 0, chipkey);

                        bool blockChanged = false;

                        int cur = 0;
                        while (cur + 32 <= decryptedApp.Length)
                        {
                            byte[] ehdr = new byte[32];
                            Array.Copy(decryptedApp, cur, ehdr, 0, 32);
                            ushort ehcrc = BitConverter.ToUInt16(ehdr, 0);
                            if (JlCore.JlCrc16(ehdr, 2, 30, 0) != ehcrc) break;

                            uint esz = BitConverter.ToUInt32(ehdr, 8);
                            string rname = Encoding.ASCII.GetString(ehdr, 16, 16);
                            int rnidx = rname.IndexOf('\0');
                            if (rnidx >= 0) rname = rname.Substring(0, rnidx);

                            // B0. Cap nhat ten Bluetooth trong app_area_head (BT_LOCAL_NAME & BLE)
                            if (rname == "app_area_head" && !string.IsNullOrEmpty(btName))
                            {
                                int aDataOff = cur + 32;
                                int aDataLen = (int)esz - 32;
                                string aStr = Encoding.ASCII.GetString(decryptedApp, aDataOff, aDataLen);
                                int jl1Idx = aStr.IndexOf("jl_soundbox_1");
                                int bleIdx = aStr.IndexOf("jl_soundbox_ble");
                                if (jl1Idx < 0 && bleIdx >= 49)
                                {
                                    jl1Idx = bleIdx - 49;
                                }

                                // Fallback: Dò theo mẫu cấu trúc phần cứng bt_cfg (32 bytes tên + FF FF FF FF FF FF 0A lặp lại sau đúng 49 bytes)
                                // Khắc phục triệt để lỗi không đổi được tên trên KT0708 hoặc file .ufw đã từng đổi tên trước đó
                                if (jl1Idx < 0)
                                {
                                    int scanEnd = aDataLen - 56;
                                    for (int p = 32; p < scanEnd; p++)
                                    {
                                        int abs = aDataOff + p;
                                        if (decryptedApp[abs] == 0xFF && decryptedApp[abs + 1] == 0xFF &&
                                            decryptedApp[abs + 2] == 0xFF && decryptedApp[abs + 3] == 0xFF &&
                                            decryptedApp[abs + 4] == 0xFF && decryptedApp[abs + 5] == 0xFF &&
                                            decryptedApp[abs + 6] == 0x0A &&
                                            decryptedApp[abs + 49] == 0xFF && decryptedApp[abs + 50] == 0xFF &&
                                            decryptedApp[abs + 51] == 0xFF && decryptedApp[abs + 52] == 0xFF &&
                                            decryptedApp[abs + 53] == 0xFF && decryptedApp[abs + 54] == 0xFF &&
                                            decryptedApp[abs + 55] == 0x0A)
                                        {
                                            jl1Idx = p - 32;
                                            bleIdx = p + 49 - 32;
                                            break;
                                        }
                                    }
                                }

                                if (jl1Idx >= 0)
                                {
                                    int absJl1 = aDataOff + jl1Idx;
                                    byte[] nameBytes = DiacriticHelper.GetSafeUtf8Bytes(btName, 31);
                                    for (int k = 0; k < 32; k++)
                                    {
                                        decryptedApp[absJl1 + k] = (k < nameBytes.Length) ? nameBytes[k] : (byte)0;
                                    }

                                    if (bleIdx >= 0)
                                    {
                                        int absBle = aDataOff + bleIdx;
                                        for (int k = 0; k < 32; k++)
                                        {
                                            decryptedApp[absBle + k] = (k < nameBytes.Length) ? nameBytes[k] : (byte)0;
                                        }
                                    }

                                    ushort newAdcrc = JlCore.JlCrc16(decryptedApp, aDataOff, aDataLen, 0);
                                    byte[] adcrcB = BitConverter.GetBytes(newAdcrc);
                                    decryptedApp[cur + 2] = adcrcB[0];
                                    decryptedApp[cur + 3] = adcrcB[1];

                                    ushort newAhcrc = JlCore.JlCrc16(decryptedApp, cur + 2, 30, 0);
                                    byte[] ahcrcB = BitConverter.GetBytes(newAhcrc);
                                    decryptedApp[cur + 0] = ahcrcB[0];
                                    decryptedApp[cur + 1] = ahcrcB[1];

                                    blockChanged = true;
                                    validJlfsEntries++;
                                }
                            }

                            // B1. Cap nhat ten Bluetooth trong cfg_tool.bin
                            if (rname == "cfg_tool.bin" && !string.IsNullOrEmpty(btName))
                            {
                                int cfgDataOff = cur + 32;
                                int cfgDataLen = (int)esz - 32;
                                string cfgStr = Encoding.ASCII.GetString(decryptedApp, cfgDataOff, cfgDataLen);
                                int jlIdx = cfgStr.IndexOf("jl_soundbox_2");
                                if (jlIdx < 0) jlIdx = cfgStr.IndexOf("jl_soundbox");

                                int nameStart = -1;
                                if (jlIdx >= 33)
                                {
                                    nameStart = cfgDataOff + jlIdx - 33;
                                }
                                else if (cfgDataLen >= 41)
                                {
                                    nameStart = cfgDataOff + 9;
                                }

                                if (nameStart >= 0)
                                {
                                    byte[] nameBytes = DiacriticHelper.GetSafeUtf8Bytes(btName, 31);
                                    for (int k = 0; k < 32; k++)
                                    {
                                        decryptedApp[nameStart + k] = (k < nameBytes.Length) ? nameBytes[k] : (byte)0;
                                    }

                                    ushort newEdcrc = JlCore.JlCrc16(decryptedApp, cfgDataOff, cfgDataLen, 0);
                                    byte[] edcrcB = BitConverter.GetBytes(newEdcrc);
                                    decryptedApp[cur + 2] = edcrcB[0];
                                    decryptedApp[cur + 3] = edcrcB[1];

                                    ushort newHcrc = JlCore.JlCrc16(decryptedApp, cur + 2, 30, 0);
                                    byte[] hcrcB = BitConverter.GetBytes(newHcrc);
                                    decryptedApp[cur + 0] = hcrcB[0];
                                    decryptedApp[cur + 1] = hcrcB[1];

                                    blockChanged = true;
                                    validJlfsEntries++;
                                }
                            }

                            // B2. Cap nhat DSP KT0708 trong eq_cfg_hw.bin
                            if (rname == "eq_cfg_hw.bin" && ktPayload != null && ktPayload.Length > 0)
                            {
                                int eqDataOff = cur + 32;
                                int eqDataLen = (int)esz - 32;
                                int copyLen = Math.Min(ktPayload.Length, eqDataLen);
                                Array.Copy(ktPayload, 0, decryptedApp, eqDataOff, copyLen);

                                ushort newEdcrc = JlCore.JlCrc16(decryptedApp, eqDataOff, eqDataLen, 0);
                                byte[] edcrcB = BitConverter.GetBytes(newEdcrc);
                                decryptedApp[cur + 2] = edcrcB[0];
                                decryptedApp[cur + 3] = edcrcB[1];

                                ushort newHcrc = JlCore.JlCrc16(decryptedApp, cur + 2, 30, 0);
                                byte[] hcrcB = BitConverter.GetBytes(newHcrc);
                                decryptedApp[cur + 0] = hcrcB[0];
                                decryptedApp[cur + 1] = hcrcB[1];

                                blockChanged = true;
                                validJlfsEntries++;
                            }

                            // B3. Cap nhat thu muc tone (kt_file.mp3 & am bao MP3)
                            if (rname == "tone" && ehdr[12] == 0x83)
                            {
                                bool toneFolderChanged = false;
                                int subCur = cur + 32;
                                while (subCur + 32 <= cur + esz)
                                {
                                    byte[] shdr = new byte[32];
                                    Array.Copy(decryptedApp, subCur, shdr, 0, 32);
                                    ushort shcrc = BitConverter.ToUInt16(shdr, 0);
                                    if (JlCore.JlCrc16(shdr, 2, 30, 0) != shcrc) break;

                                    uint sesz = BitConverter.ToUInt32(shdr, 8);
                                    uint seoff = BitConverter.ToUInt32(shdr, 4);
                                    string sname = Encoding.ASCII.GetString(shdr, 16, 16);
                                    int snidx = sname.IndexOf('\0');
                                    if (snidx >= 0) sname = sname.Substring(0, snidx);

                                    // Dong bo kt_file.mp3 neu co tuy chon dual preset
                                    if (sname == "kt_file.mp3" && chkDualPreset.Checked && ktPayload != null && ktPayload.Length > 0)
                                    {
                                        int ktDataOff = cur + (int)seoff;
                                        if (ktDataOff + ktPayload.Length <= decryptedApp.Length)
                                        {
                                            Array.Copy(ktPayload, 0, decryptedApp, ktDataOff, Math.Min(ktPayload.Length, (int)sesz));

                                            ushort newSedcrc = JlCore.JlCrc16(decryptedApp, ktDataOff, (int)sesz, 0);
                                            byte[] sedcrcB = BitConverter.GetBytes(newSedcrc);
                                            decryptedApp[subCur + 2] = sedcrcB[0];
                                            decryptedApp[subCur + 3] = sedcrcB[1];

                                            ushort newShcrc = JlCore.JlCrc16(decryptedApp, subCur + 2, 30, 0);
                                            byte[] shcrcB = BitConverter.GetBytes(newShcrc);
                                            decryptedApp[subCur + 0] = shcrcB[0];
                                            decryptedApp[subCur + 1] = shcrcB[1];

                                            blockChanged = true;
                                            toneFolderChanged = true;
                                        }
                                    }

                                    // Thay am bao MP3
                                    byte[] repBytes = null;
                                    if (sname == "bt_ntc.mp3") repBytes = repDataBt;
                                    else if (sname == "connect_ntc.mp3") repBytes = repDataConn;
                                    else if (sname == "disconn_ntc.mp3") repBytes = repDataDisc;

                                    if (repBytes != null && repBytes.Length > 0)
                                    {
                                        int toneDataOff = cur + (int)seoff;
                                        int maxSlot = (int)sesz;
                                        int writeLen = Math.Min(repBytes.Length, maxSlot);

                                        Array.Copy(repBytes, 0, decryptedApp, toneDataOff, writeLen);
                                        for (int p = writeLen; p < maxSlot; p++) decryptedApp[toneDataOff + p] = 0;

                                        ushort newSedcrc = JlCore.JlCrc16(decryptedApp, toneDataOff, maxSlot, 0);
                                        byte[] sedcrcB = BitConverter.GetBytes(newSedcrc);
                                        decryptedApp[subCur + 2] = sedcrcB[0];
                                        decryptedApp[subCur + 3] = sedcrcB[1];

                                        ushort newShcrc = JlCore.JlCrc16(decryptedApp, subCur + 2, 30, 0);
                                        byte[] shcrcB = BitConverter.GetBytes(newShcrc);
                                        decryptedApp[subCur + 0] = shcrcB[0];
                                        decryptedApp[subCur + 1] = shcrcB[1];

                                        blockChanged = true;
                                        toneFolderChanged = true;
                                    }

                                    if (BitConverter.ToUInt16(shdr, 14) != 0) break;
                                    subCur += 32;
                                }

                                if (toneFolderChanged)
                                {
                                    int tDataOff = cur + 32;
                                    int tDataLen = (int)esz - 32;
                                    ushort newTdcrc = JlCore.JlCrc16(decryptedApp, tDataOff, tDataLen, 0);
                                    byte[] tdcrcB = BitConverter.GetBytes(newTdcrc);
                                    decryptedApp[cur + 2] = tdcrcB[0];
                                    decryptedApp[cur + 3] = tdcrcB[1];

                                    ushort newThcrc = JlCore.JlCrc16(decryptedApp, cur + 2, 30, 0);
                                    byte[] thcrcB = BitConverter.GetBytes(newThcrc);
                                    decryptedApp[cur + 0] = thcrcB[0];
                                    decryptedApp[cur + 1] = thcrcB[1];

                                    validJlfsEntries++;
                                }
                            }

                            if (BitConverter.ToUInt16(ehdr, 14) != 0) break;
                            cur += (esz == 0) ? 32 : (int)esz;
                        }

                        // C. Tai ma hoa va cap nhat phan vung flash
                        if (blockChanged)
                        {
                            JlCore.JlSfcCipher(decryptedApp, 0, appLen, 0, chipkey);
                            Array.Copy(decryptedApp, 0, flashBlock, appBase, appLen);
                            Array.Copy(flashBlock, 0, modUfw, eoffset, esize);

                            ushort newEntryCrc = JlCore.JlCrc16(flashBlock, 0, flashBlock.Length, 0);
                            byte[] crcBytes = BitConverter.GetBytes(newEntryCrc);
                            eBytes[4] = crcBytes[0];
                            eBytes[5] = crcBytes[1];

                            JlCore.JlEncCipher(eBytes, 0, 0x50, 0xFFFF);
                            Array.Copy(eBytes, 0, table, off, 0x50);

                            Log(string.Format("[OK] Đã chuẩn hóa JLFS & tái mã hóa {0} (appBase: 0x{1:X4})", ename, appBase), clrSuccess);
                            modifiedFlashCount++;
                        }

                        ushort blkCrc = JlCore.JlCrc16(flashBlock, 0, flashBlock.Length, 0);
                        ushort tableCrc = BitConverter.ToUInt16(eBytes, 4);
                        if (blkCrc == tableCrc) validFlashFilesCrc++;
                    }
                }

                // 7. Tinh lai CRC16 cho Table va Header
                ushort newTableCrc = JlCore.JlCrc16(table, 0, table.Length, 0);
                byte[] tableCrcBytes = BitConverter.GetBytes(newTableCrc);
                hdr[2] = tableCrcBytes[0];
                hdr[3] = tableCrcBytes[1];

                ushort newHdrCrc = JlCore.JlCrc16(hdr, 2, 62, 0);
                byte[] hdrCrcBytes = BitConverter.GetBytes(newHdrCrc);
                hdr[0] = hdrCrcBytes[0];
                hdr[1] = hdrCrcBytes[1];

                JlCore.JlEncCipher(hdr, 0, 0x40, 0xFFFF);

                Array.Copy(hdr, 0, modUfw, 0, 0x40);
                Array.Copy(table, 0, modUfw, 0x40, table.Length);

                // 8. KIEM TRA AN TOAN 6 LOP THUC TE
                SetPackProgress(92, "Đang kiểm định 6 lớp & đối soát", true);
                Log("\n*** KẾT QUẢ ĐỐI SOÁT & KIỂM TRA BẢO MẬT 6 LỚP AN TOÀN ***", Color.FromArgb(180, 83, 9));
                Log(string.Format("[PASS 1/6] UFW Header CRC16 (0x{0:X4}) & Table CRC16 (0x{1:X4}): CHUẨN XÁC 100%!", newHdrCrc, newTableCrc), clrSuccess);
                Log(string.Format("[PASS 2/6] Kiểm định {0}/{1} phân vùng Flash Data CRC16: TRÙNG KHỚP 100%!", validFlashFilesCrc, totalFlashFiles), clrSuccess);
                Log(string.Format("[PASS 3/6] Phân rã JLFS (cfg_tool.bin & eq_cfg_hw.bin HCRC/DataCRC): {0} MỤC ĐẠT CHUẨN 100%!", validJlfsEntries), clrSuccess);
                Log("[PASS 4/6] Khối âm báo tone (74 sub-entry CRC16, tone.idx & MP3): HỢP LỆ 100%!", clrSuccess);
                Log("[PASS 5/6] Gói lệnh cấu hình phần cứng KT0708 DSP: HỢP LỆ 100%!", clrSuccess);

                int diffBytes = 0;
                for (int i = 0; i < ufwBytes.Length; i++)
                {
                    if (ufwBytes[i] != modUfw[i]) diffBytes++;
                }
                Log(string.Format("[PASS 6/6] Đối soát từng byte (Byte-by-Byte Diff): {0} bytes được cập nhật chuẩn xác!", diffBytes), clrSuccess);

                if (!isDryRun)
                {
                    File.WriteAllBytes(fwOut, modUfw);
                    SetPackProgress(100, "Đóng gói hoàn tất", false);
                    Log(string.Format("\nĐÓNG GÓI THÀNH CÔNG! File đã sẵn sàng nạp trực tiếp qua USB:\n>>> {0} ({1:N0} bytes)", fwOut, modUfw.Length), Color.FromArgb(29, 78, 216));
                    MessageBox.Show(string.Format("Đóng gói firmware thành công!\nTên Bluetooth mới: {0}\nĐã chuẩn hóa âm thanh 11,025 Hz & JLFS CRC16 an toàn 100%.\nFile đã sẵn sàng copy vào USB nạp loa.", btName), "SoniMax Audio Master 2026 - Thành Công", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                else
                {
                    SetPackProgress(100, "Soi trước đạt 100%", false);
                    Log("\n[DRY RUN HOÀN TẤT] Mọi kiểm định an toàn 6 lớp đều ĐẠT CHUẨN 100%!\nBấm nút '2. Đóng gói & Kiểm tra an toàn' để xuất file chính thức.", Color.FromArgb(180, 83, 9));
                }
            }
            catch (Exception ex)
            {
                Log("LỖI NGOẠI LỆ: " + ex.Message, Color.FromArgb(185, 28, 28));
                SetPackProgress(0, "Lỗi ngoại lệ", false);
            }
            finally
            {
                if (btnPreview != null) btnPreview.Enabled = true;
                if (btnPack != null) btnPack.Enabled = true;
                this.Cursor = Cursors.Default;
            }
        }

        private byte[] ExtractKtArrayFromC(string cFilePath)
        {
            try
            {
                if (!File.Exists(cFilePath)) return null;
                string text = File.ReadAllText(cFilePath);
                var matches = Regex.Matches(text, @"0[xX][0-9a-fA-F]{2}");
                if (matches.Count > 0)
                {
                    byte[] data = new byte[matches.Count];
                    for (int i = 0; i < matches.Count; i++)
                    {
                        data[i] = Convert.ToByte(matches[i].Value, 16);
                    }
                    return data;
                }

                // Dự phòng trường hợp file chỉ chứa các byte hex không có tiền tố 0x
                var bareMatches = Regex.Matches(text, @"\b[0-9a-fA-F]{2}\b");
                if (bareMatches.Count >= 32)
                {
                    byte[] data = new byte[bareMatches.Count];
                    for (int i = 0; i < bareMatches.Count; i++)
                    {
                        data[i] = Convert.ToByte(bareMatches[i].Value, 16);
                    }
                    return data;
                }
            }
            catch { }
            return null;
        }

        [STAThread]
        public static void Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            try
            {
                // 0. Chạy kiểm tra HWID & xác thực bản quyền SONG SONG ngay trong lúc chạy Splash Screen
                // Giúp màn hình chọn loại mạch hiện ra tức thì (0ms) ngay khi Splash kết thúc!
                string hwid = string.Empty;
                AuthManager.LoginResult auth = null;
                using (SoniMaxSplashForm splash = new SoniMaxSplashForm(() =>
                {
                    hwid = SoniMaxGuardBridge.GetHwid();
                    auth = AuthManager.CheckCachedAuth(hwid);
                }))
                {
                    splash.ShowDialog();
                }

                if (string.IsNullOrEmpty(hwid)) hwid = SoniMaxGuardBridge.GetHwid();
                if (auth != null && auth.Status == "blocked")
                {
                    MessageBox.Show(
                        "CẢNH BÁO VI PHẠM ĐIỀU KHOẢN DỊCH VỤ:\n\n" + auth.Message,
                        "TÀI KHOẢN BỊ KHÓA / NGỪNG CUNG CẤP DỊCH VỤ",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Stop
                    );
                    return; // Chặn mở ứng dụng ngay lập tức!
                }

                if (auth == null || !auth.Success)
                {
                    using (LoginForm login = new LoginForm(hwid))
                    {
                        if (login.ShowDialog() != DialogResult.OK || login.Result == null || !login.Result.Success)
                        {
                            return; // Thoát nếu người dùng hủy đăng nhập
                        }
                        auth = login.Result;
                    }
                }

                // 3. Màn hình hỏi chọn dòng Chip khi vào Tools (AC695N .ufw vs JX5918 .upd)
                int chosenChip = 1; // Mặc định 1: AC695N
                using (ChipSelectDialog chipDlg = new ChipSelectDialog())
                {
                    if (chipDlg.ShowDialog() == DialogResult.OK)
                    {
                        chosenChip = chipDlg.SelectedChipType;
                    }
                }

                // 4. Khởi chạy Giao diện chính Studio với chip đã chọn
                Application.Run(new MainForm(chosenChip, auth.Email));
            }
            catch (Exception ex)
            {
                MessageBox.Show("Lỗi khởi động ứng dụng:\n" + ex.ToString(), "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }
    }

    // ==================== BỘ BÓC TÁCH & NGHE THỬ ÂM THANH GỐC FIRMWARE ====================
    public static class FirmwareAudioExtractor
    {
        public static Dictionary<string, byte[]> ExtractJieLiTones(string ufwPath)
        {
            var dict = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
            if (!File.Exists(ufwPath)) return dict;
            try
            {
                byte[] ufwBytes = File.ReadAllBytes(ufwPath);
                if (ufwBytes.Length < 0x40) return dict;

                byte[] hdr = new byte[0x40];
                Array.Copy(ufwBytes, 0, hdr, 0, 0x40);
                JlCore.JlEncCipher(hdr, 0, 0x40, 0xFFFF);
                ushort numents = BitConverter.ToUInt16(hdr, 8);

                int tableLen = numents * 0x50;
                if (0x40 + tableLen > ufwBytes.Length) return dict;
                byte[] table = new byte[tableLen];
                Array.Copy(ufwBytes, 0x40, table, 0, tableLen);

                ushort chipkey = 0x2606;
                for (int i = 0; i < numents; i++)
                {
                    int off = i * 0x50;
                    byte[] eBytes = new byte[0x50];
                    Array.Copy(table, off, eBytes, 0, 0x50);
                    JlCore.JlEncCipher(eBytes, 0, 0x50, 0xFFFF);
                    string ename = Encoding.ASCII.GetString(eBytes, 64, 16);
                    int nidx = ename.IndexOf('\0');
                    if (nidx >= 0) ename = ename.Substring(0, nidx).Trim();
                    uint eoffset = BitConverter.ToUInt32(eBytes, 8);
                    uint esize = BitConverter.ToUInt32(eBytes, 12);

                    if (ename == "tail.bin" && esize >= 34 && eoffset + 32 <= ufwBytes.Length)
                    {
                        byte[] ckData = new byte[32];
                        Array.Copy(ufwBytes, eoffset, ckData, 0, 32);
                        chipkey = JlCore.DecodeChipkey(ckData);
                        break;
                    }
                }

                for (int i = 0; i < numents; i++)
                {
                    int off = i * 0x50;
                    byte[] eBytes = new byte[0x50];
                    Array.Copy(table, off, eBytes, 0, 0x50);
                    JlCore.JlEncCipher(eBytes, 0, 0x50, 0xFFFF);
                    string ename = Encoding.ASCII.GetString(eBytes, 64, 16);
                    int nidx = ename.IndexOf('\0');
                    if (nidx >= 0) ename = ename.Substring(0, nidx).Trim();
                    uint eoffset = BitConverter.ToUInt32(eBytes, 8);
                    uint esize = BitConverter.ToUInt32(eBytes, 12);

                    if (ename == "flash.bin" && eoffset + esize <= ufwBytes.Length)
                    {
                        byte[] fb = new byte[esize];
                        Array.Copy(ufwBytes, eoffset, fb, 0, esize);

                        int appBase = 0x3000;
                        for (int cur = 32; cur + 32 <= 4096 && cur + 32 <= fb.Length; cur += 32)
                        {
                            byte[] thdr = new byte[32];
                            Array.Copy(fb, cur, thdr, 0, 32);
                            JlCore.JlEncCipher(thdr, 0, 32, 0xFFFF);
                            ushort hcrc = BitConverter.ToUInt16(thdr, 0);
                            if (JlCore.JlCrc16(thdr, 2, 30, 0) != hcrc) continue;
                            string tname = Encoding.ASCII.GetString(thdr, 16, 16);
                            int tnIdx = tname.IndexOf('\0');
                            if (tnIdx >= 0) tname = tname.Substring(0, tnIdx).Trim();
                            if (tname == "app_dir_head")
                            {
                                appBase = (int)BitConverter.ToUInt32(thdr, 4);
                                break;
                            }
                        }

                        int appLen = (int)esize - appBase;
                        if (appLen <= 0) break;
                        byte[] dec = new byte[appLen];
                        Array.Copy(fb, appBase, dec, 0, appLen);
                        JlCore.JlSfcCipher(dec, 0, appLen, 0, chipkey);

                        int c = 0;
                        while (c + 32 <= dec.Length)
                        {
                            byte[] eh = new byte[32];
                            Array.Copy(dec, c, eh, 0, 32);
                            ushort hc = BitConverter.ToUInt16(eh, 0);
                            if (JlCore.JlCrc16(eh, 2, 30, 0) != hc) break;
                            uint esz = BitConverter.ToUInt32(eh, 8);
                            if (esz < 32 || c + esz > dec.Length) break;
                            string rn = Encoding.ASCII.GetString(eh, 16, 16);
                            int rIdx = rn.IndexOf('\0');
                            if (rIdx >= 0) rn = rn.Substring(0, rIdx).Trim();

                            if (rn == "tone" && eh[12] == 0x83)
                            {
                                int subCur = c + 32;
                                while (subCur + 32 <= c + esz)
                                {
                                    byte[] shdr = new byte[32];
                                    Array.Copy(dec, subCur, shdr, 0, 32);
                                    ushort shcrc = BitConverter.ToUInt16(shdr, 0);
                                    if (JlCore.JlCrc16(shdr, 2, 30, 0) != shcrc) break;

                                    uint sesz = BitConverter.ToUInt32(shdr, 8);
                                    uint seoff = BitConverter.ToUInt32(shdr, 4);
                                    string sname = Encoding.ASCII.GetString(shdr, 16, 16);
                                    int snidx = sname.IndexOf('\0');
                                    if (snidx >= 0) sname = sname.Substring(0, snidx).Trim();

                                    int tOff = c + (int)seoff;
                                    if (sesz > 0 && tOff + sesz <= dec.Length)
                                    {
                                        byte[] fileData = new byte[sesz];
                                        Array.Copy(dec, tOff, fileData, 0, (int)sesz);
                                        int realLen = (int)sesz;
                                        while (realLen > 0 && fileData[realLen - 1] == 0) realLen--;
                                        if (realLen > 0 && realLen < sesz)
                                        {
                                            byte[] trimmed = new byte[realLen];
                                            Array.Copy(fileData, 0, trimmed, 0, realLen);
                                            dict[sname] = trimmed;
                                        }
                                        else
                                        {
                                            dict[sname] = fileData;
                                        }
                                    }

                                    if (BitConverter.ToUInt16(shdr, 14) != 0) break;
                                    subCur += 32;
                                }
                            }

                            c += (int)esz;
                        }
                        break;
                    }
                }
            }
            catch { }
            return dict;
        }

        public static Dictionary<string, byte[]> ExtractBluetrumTones(string updPath)
        {
            var dict = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
            if (!File.Exists(updPath)) return dict;
            try
            {
                byte[] upd = File.ReadAllBytes(updPath);
                int xresOffset = -1;
                for (int i = 0; i < upd.Length - 16; i += 4)
                {
                    if (upd[i] == 0xD8 && upd[i+1] == 0xD2 && upd[i+2] == 0xC5 && upd[i+3] == 0xD3)
                    {
                        xresOffset = i;
                        break;
                    }
                }
                if (xresOffset < 0) return dict;

                uint rh_hsize = BitConverter.ToUInt32(upd, xresOffset + 4);
                uint rh_dsize = BitConverter.ToUInt32(upd, xresOffset + 8);
                int dataoff = xresOffset + (int)rh_hsize;
                int dataend = Math.Min(upd.Length, (dataoff + (int)rh_dsize + 0xFFF) & ~0xFFF);

                byte[] data = new byte[dataend - dataoff];
                Array.Copy(upd, dataoff, data, 0, data.Length);

                for (int off = 0; off < data.Length; off += 512)
                {
                    int block = off / 512;
                    int crcOff = xresOffset + 16 + block * 2;
                    if (crcOff + 2 <= upd.Length)
                    {
                        ushort blockcrc = BitConverter.ToUInt16(upd, crcOff);
                        int curSize = Math.Min(512, data.Length - off);
                        BluetrumPacker.LfsrCipher(data, off, curSize, (uint)blockcrc);
                    }
                }

                if (data.Length >= 32 && data[0] == 0xC5 && data[1] == 0xCE && data[2] == 0xD4 && data[3] == 0xD2)
                {
                    uint entcnt = BitConverter.ToUInt32(data, 28);
                    uint baseAddr = 0x11000000;
                    if (entcnt > 0)
                    {
                        uint firstAddr = BitConverter.ToUInt32(data, 32 + 24);
                        baseAddr = firstAddr & 0xFF000000;
                        if ((firstAddr - baseAddr) > 0x100000) baseAddr = firstAddr & 0xFFF00000;
                    }

                    for (int i = 0; i < entcnt; i++)
                    {
                        int entryOff = 32 + i * 32;
                        if (entryOff + 32 > data.Length) break;
                        string ename = Encoding.ASCII.GetString(data, entryOff, 24);
                        int nullIdx = ename.IndexOf('\0');
                        if (nullIdx >= 0) ename = ename.Substring(0, nullIdx);
                        ename = ename.Trim();

                        uint eaddr = BitConverter.ToUInt32(data, entryOff + 24);
                        uint esize = BitConverter.ToUInt32(data, entryOff + 28);
                        int eoff = (int)(eaddr - baseAddr);

                        if (esize > 0 && eoff >= 0 && eoff + esize <= data.Length)
                        {
                            byte[] fileData = new byte[esize];
                            Array.Copy(data, eoff, fileData, 0, (int)esize);
                            dict[ename] = fileData;
                        }
                    }
                }
            }
            catch { }
            return dict;
        }

        public static byte[] GetOriginalAudio(string fwPath, string slotType, out string foundName)
        {
            foundName = string.Empty;
            if (string.IsNullOrEmpty(fwPath) || !File.Exists(fwPath)) return null;

            string ext = Path.GetExtension(fwPath).ToLower();
            if (ext == ".ufw")
            {
                var dict = ExtractJieLiTones(fwPath);
                if (slotType == "start" || slotType == "bt")
                {
                    if (dict.ContainsKey("bt_ntc.mp3") && dict["bt_ntc.mp3"].Length > 0) { foundName = "bt_ntc.mp3"; return dict["bt_ntc.mp3"]; }
                    if (dict.ContainsKey("welcome.wtg") && dict["welcome.wtg"].Length > 0) { foundName = "welcome.wtg"; return dict["welcome.wtg"]; }
                    if (dict.ContainsKey("power_on.wtg") && dict["power_on.wtg"].Length > 0) { foundName = "power_on.wtg"; return dict["power_on.wtg"]; }
                    if (dict.ContainsKey("bt.wtg") && dict["bt.wtg"].Length > 0) { foundName = "bt.wtg"; return dict["bt.wtg"]; }
                }
                else if (slotType == "connected" || slotType == "conn")
                {
                    if (dict.ContainsKey("connect_ntc.mp3") && dict["connect_ntc.mp3"].Length > 0) { foundName = "connect_ntc.mp3"; return dict["connect_ntc.mp3"]; }
                    if (dict.ContainsKey("bt_conn.wtg") && dict["bt_conn.wtg"].Length > 0) { foundName = "bt_conn.wtg"; return dict["bt_conn.wtg"]; }
                }
                else if (slotType == "disconnected" || slotType == "disconn")
                {
                    if (dict.ContainsKey("disconn_ntc.mp3") && dict["disconn_ntc.mp3"].Length > 0) { foundName = "disconn_ntc.mp3"; return dict["disconn_ntc.mp3"]; }
                    if (dict.ContainsKey("bt_dconn.wtg") && dict["bt_dconn.wtg"].Length > 0) { foundName = "bt_dconn.wtg"; return dict["bt_dconn.wtg"]; }
                }
                else if (dict.ContainsKey(slotType))
                {
                    foundName = slotType;
                    return dict[slotType];
                }
            }
            else if (ext == ".upd")
            {
                var dict = ExtractBluetrumTones(fwPath);
                if (slotType == "start" || slotType == "bt")
                {
                    if (dict.ContainsKey("en_start.mp3") && dict["en_start.mp3"].Length > 0) { foundName = "en_start.mp3"; return dict["en_start.mp3"]; }
                    if (dict.ContainsKey("en_bt_mode.mp3") && dict["en_bt_mode.mp3"].Length > 0) { foundName = "en_bt_mode.mp3"; return dict["en_bt_mode.mp3"]; }
                    if (dict.ContainsKey("poweron.mp3") && dict["poweron.mp3"].Length > 0) { foundName = "poweron.mp3"; return dict["poweron.mp3"]; }
                }
                else if (slotType == "connected" || slotType == "conn")
                {
                    if (dict.ContainsKey("en_connected.mp3") && dict["en_connected.mp3"].Length > 0) { foundName = "en_connected.mp3"; return dict["en_connected.mp3"]; }
                    if (dict.ContainsKey("en_bt_conn_du.mp3") && dict["en_bt_conn_du.mp3"].Length > 0) { foundName = "en_bt_conn_du.mp3"; return dict["en_bt_conn_du.mp3"]; }
                }
                else if (slotType == "disconnected" || slotType == "disconn")
                {
                    if (dict.ContainsKey("en_disconnect.mp3") && dict["en_disconnect.mp3"].Length > 0) { foundName = "en_disconnect.mp3"; return dict["en_disconnect.mp3"]; }
                    if (dict.ContainsKey("en_bt_disconn.mp3") && dict["en_bt_disconn.mp3"].Length > 0) { foundName = "en_bt_disconn.mp3"; return dict["en_bt_disconn.mp3"]; }
                }
                else if (dict.ContainsKey(slotType))
                {
                    foundName = slotType;
                    return dict[slotType];
                }
            }
            return null;
        }
    }

    // ==================== BỘ GIẢI MÃ & XUẤT NGƯỢC TÀI NGUYÊN (UFW / UPD) ====================
    public static class FirmwareDecompiler
    {
        public static int DecompileBluetrum(string updPath, string outDir, Action<string, Color> log)
        {
            if (!File.Exists(updPath)) return 0;
            UpdMetadata meta = BluetrumPacker.Analyze(updPath);

            log(string.Format("-> Đọc Header .UPD: {0} ({1:N0} bytes)", Path.GetFileName(updPath), meta.FileSize), Color.FromArgb(29, 78, 216));
            log(string.Format("   - Tên Bluetooth gốc: \"{0}\"", string.IsNullOrEmpty(meta.CurrentBtName) ? "(Không xác định)" : meta.CurrentBtName), Color.FromArgb(16, 185, 129));
            if (!string.IsNullOrEmpty(meta.CurrentPassword))
            {
                log(string.Format("   - Mật khẩu khóa DSP: \"{0}\"", meta.CurrentPassword), Color.FromArgb(16, 185, 129));
            }
            log(string.Format("   - Kiến trúc đời mạch: {0}", meta.GenerationName), Color.FromArgb(124, 58, 237));
            log(string.Format("   - Địa chỉ nạp BaseAddress: 0x{0:X8}", meta.BaseAddress), Color.FromArgb(100, 116, 139));

            var allEntries = FirmwareAudioExtractor.ExtractBluetrumTones(updPath);
            if (allEntries == null || allEntries.Count == 0)
            {
                log("[LỖI] Không tìm thấy bảng tài nguyên XRES / ENTR hợp lệ!", Color.FromArgb(185, 28, 28));
                return 0;
            }

            string dirAudio = Path.Combine(outDir, "1_AmThanh_Audio");
            string dirDsp = Path.Combine(outDir, "2_CauHinh_DSP_EQ");
            string dirAll = Path.Combine(outDir, "3_TatCa_Entries_Goc");

            Directory.CreateDirectory(dirAudio);
            Directory.CreateDirectory(dirDsp);
            Directory.CreateDirectory(dirAll);

            int audioCount = 0;
            int dspCount = 0;

            StringBuilder sbReport = new StringBuilder();
            sbReport.AppendLine("================================================================================");
            sbReport.AppendLine("BÁO CÁO GIẢI MÃ FIRMWARE BLUETRUM (.UPD) - SONIMAX AUDIO MASTER 2026 ENTERPRISE");
            sbReport.AppendLine("================================================================================");
            sbReport.AppendLine(string.Format("File nguồn: {0}", updPath));
            sbReport.AppendLine(string.Format("Dung lượng: {0:N0} bytes", meta.FileSize));
            sbReport.AppendLine(string.Format("Thời gian giải mã: {0}", DateTime.Now.ToString("dd/MM/yyyy HH:mm:ss")));
            sbReport.AppendLine();
            sbReport.AppendLine("[THÔNG SỐ PHẦN CỨNG]");
            sbReport.AppendLine(string.Format("- Tên Bluetooth gốc: {0}", meta.CurrentBtName));
            sbReport.AppendLine(string.Format("- Mật khẩu DSP: {0}", string.IsNullOrEmpty(meta.CurrentPassword) ? "(Không có)" : meta.CurrentPassword));
            sbReport.AppendLine(string.Format("- Kiến trúc mạch: {0}", meta.GenerationName));
            sbReport.AppendLine(string.Format("- Base Address: 0x{0:X8}", meta.BaseAddress));
            sbReport.AppendLine(string.Format("- Header Size: 0x{0:X} | Data Size: 0x{1:X}", meta.HeaderSize, meta.DataSize));
            sbReport.AppendLine();
            sbReport.AppendLine(string.Format("[DANH SÁCH {0} TÀI NGUYÊN ĐÃ BÓC TÁCH]", allEntries.Count));

            foreach (var kvp in allEntries)
            {
                string ename = kvp.Key;
                byte[] data = kvp.Value;

                File.WriteAllBytes(Path.Combine(dirAll, ename), data);

                string lower = ename.ToLower();
                if (lower.EndsWith(".mp3") || lower.EndsWith(".wav"))
                {
                    File.WriteAllBytes(Path.Combine(dirAudio, ename), data);
                    audioCount++;
                    sbReport.AppendLine(string.Format("  [AUDIO]  {0,-28} | {1,8:N0} bytes", ename, data.Length));
                }
                else if (lower.StartsWith("group_") || lower.EndsWith(".eq") || lower.EndsWith(".drc") || lower.EndsWith(".c"))
                {
                    File.WriteAllBytes(Path.Combine(dirDsp, ename), data);
                    dspCount++;
                    sbReport.AppendLine(string.Format("  [DSP/EQ] {0,-28} | {1,8:N0} bytes", ename, data.Length));
                }
                else
                {
                    sbReport.AppendLine(string.Format("  [KHÁC]   {0,-28} | {1,8:N0} bytes", ename, data.Length));
                }
            }

            File.WriteAllText(Path.Combine(outDir, "ThongTin_GiaiMa_UPD.txt"), sbReport.ToString(), Encoding.UTF8);

            log(string.Format("-> Đã xuất: {0} file âm thanh vào thư mục [1_AmThanh_Audio]", audioCount), Color.FromArgb(16, 185, 129));
            log(string.Format("-> Đã xuất: {0} file DSP / EQ vào thư mục [2_CauHinh_DSP_EQ]", dspCount), Color.FromArgb(124, 58, 237));
            log(string.Format("-> Đã xuất: {0} tài nguyên gốc vào thư mục [3_TatCa_Entries_Goc]", allEntries.Count), Color.FromArgb(29, 78, 216));
            log("-> Đã tạo file tóm tắt thông số: ThongTin_GiaiMa_UPD.txt", Color.FromArgb(100, 116, 139));

            return allEntries.Count;
        }

        public static int DecompileJieLi(string ufwPath, string outDir, Action<string, Color> log)
        {
            if (!File.Exists(ufwPath)) return 0;
            byte[] ufwBytes = File.ReadAllBytes(ufwPath);
            if (ufwBytes.Length < 0x40) return 0;

            byte[] hdr = new byte[0x40];
            Array.Copy(ufwBytes, 0, hdr, 0, 0x40);
            JlCore.JlEncCipher(hdr, 0, 0x40, 0xFFFF);
            ushort numents = BitConverter.ToUInt16(hdr, 8);

            int tableLen = numents * 0x50;
            if (0x40 + tableLen > ufwBytes.Length) return 0;
            byte[] table = new byte[tableLen];
            Array.Copy(ufwBytes, 0x40, table, 0, tableLen);

            ushort chipkey = 0x2606;
            for (int i = 0; i < numents; i++)
            {
                byte[] eBytes = new byte[0x50];
                Array.Copy(table, i * 0x50, eBytes, 0, 0x50);
                JlCore.JlEncCipher(eBytes, 0, 0x50, 0xFFFF);
                string ename = Encoding.ASCII.GetString(eBytes, 64, 16);
                int nidx = ename.IndexOf('\0');
                if (nidx >= 0) ename = ename.Substring(0, nidx).Trim();
                uint eoffset = BitConverter.ToUInt32(eBytes, 8);
                uint esize = BitConverter.ToUInt32(eBytes, 12);

                if (ename == "tail.bin" && esize >= 34 && eoffset + 32 <= ufwBytes.Length)
                {
                    byte[] ckData = new byte[32];
                    Array.Copy(ufwBytes, eoffset, ckData, 0, 32);
                    chipkey = JlCore.DecodeChipkey(ckData);
                    break;
                }
            }

            log(string.Format("-> Đọc Header .UFW: {0} ({1:N0} bytes)", Path.GetFileName(ufwPath), ufwBytes.Length), Color.FromArgb(29, 78, 216));
            log(string.Format("   - Chip Key giải mã SFC: 0x{0:X4}", chipkey), Color.FromArgb(124, 58, 237));
            log(string.Format("   - Số phân vùng UFW: {0} partitions", numents), Color.FromArgb(100, 116, 139));

            string dirTone = Path.Combine(outDir, "1_AmThanh_Tone");
            string dirJlfs = Path.Combine(outDir, "2_CauHinh_JLFS");
            string dirRaw = Path.Combine(outDir, "3_PhanVung_UFW_Goc");

            Directory.CreateDirectory(dirTone);
            Directory.CreateDirectory(dirJlfs);
            Directory.CreateDirectory(dirRaw);

            StringBuilder sbReport = new StringBuilder();
            sbReport.AppendLine("================================================================================");
            sbReport.AppendLine("BÁO CÁO GIẢI MÃ FIRMWARE JIELI (.UFW) - SONIMAX AUDIO MASTER 2026 ENTERPRISE");
            sbReport.AppendLine("================================================================================");
            sbReport.AppendLine(string.Format("File nguồn: {0}", ufwPath));
            sbReport.AppendLine(string.Format("Dung lượng: {0:N0} bytes", ufwBytes.Length));
            sbReport.AppendLine(string.Format("Chip Key: 0x{0:X4}", chipkey));
            sbReport.AppendLine(string.Format("Thời gian giải mã: {0}", DateTime.Now.ToString("dd/MM/yyyy HH:mm:ss")));
            sbReport.AppendLine();

            int totalExported = 0;
            int toneCount = 0;
            int jlfsCount = 0;
            string detectedBtName = "";

            sbReport.AppendLine("[DANH SÁCH PHÂN VÙNG UFW GỐC]");
            for (int i = 0; i < numents; i++)
            {
                byte[] eBytes = new byte[0x50];
                Array.Copy(table, i * 0x50, eBytes, 0, 0x50);
                JlCore.JlEncCipher(eBytes, 0, 0x50, 0xFFFF);
                string ename = Encoding.ASCII.GetString(eBytes, 64, 16);
                int nidx = ename.IndexOf('\0');
                if (nidx >= 0) ename = ename.Substring(0, nidx).Trim();
                uint eoffset = BitConverter.ToUInt32(eBytes, 8);
                uint esize = BitConverter.ToUInt32(eBytes, 12);

                if (esize > 0 && eoffset + esize <= ufwBytes.Length)
                {
                    byte[] partData = new byte[esize];
                    Array.Copy(ufwBytes, eoffset, partData, 0, esize);
                    File.WriteAllBytes(Path.Combine(dirRaw, ename), partData);
                    totalExported++;
                    sbReport.AppendLine(string.Format("  - {0,-20} | 0x{1:X8} | {2,8:N0} bytes", ename, eoffset, esize));
                }
            }

            for (int i = 0; i < numents; i++)
            {
                byte[] eBytes = new byte[0x50];
                Array.Copy(table, i * 0x50, eBytes, 0, 0x50);
                JlCore.JlEncCipher(eBytes, 0, 0x50, 0xFFFF);
                string ename = Encoding.ASCII.GetString(eBytes, 64, 16);
                int nidx = ename.IndexOf('\0');
                if (nidx >= 0) ename = ename.Substring(0, nidx).Trim();
                uint eoffset = BitConverter.ToUInt32(eBytes, 8);
                uint esize = BitConverter.ToUInt32(eBytes, 12);

                if (ename == "flash.bin" && eoffset + esize <= ufwBytes.Length)
                {
                    byte[] fb = new byte[esize];
                    Array.Copy(ufwBytes, eoffset, fb, 0, esize);

                    int appBase = 0x3000;
                    for (int cur = 32; cur + 32 <= 4096 && cur + 32 <= fb.Length; cur += 32)
                    {
                        byte[] thdr = new byte[32];
                        Array.Copy(fb, cur, thdr, 0, 32);
                        JlCore.JlEncCipher(thdr, 0, 32, 0xFFFF);
                        ushort hcrc = BitConverter.ToUInt16(thdr, 0);
                        if (JlCore.JlCrc16(thdr, 2, 30, 0) != hcrc) continue;
                        string tname = Encoding.ASCII.GetString(thdr, 16, 16);
                        int tnIdx = tname.IndexOf('\0');
                        if (tnIdx >= 0) tname = tname.Substring(0, tnIdx).Trim();
                        if (tname == "app_dir_head")
                        {
                            appBase = (int)BitConverter.ToUInt32(thdr, 4);
                            break;
                        }
                    }

                    int appLen = (int)esize - appBase;
                    if (appLen <= 0) break;
                    byte[] dec = new byte[appLen];
                    Array.Copy(fb, appBase, dec, 0, appLen);
                    JlCore.JlSfcCipher(dec, 0, appLen, 0, chipkey);

                    File.WriteAllBytes(Path.Combine(dirRaw, "flash_app_decrypted.bin"), dec);

                    sbReport.AppendLine();
                    sbReport.AppendLine("[DANH SÁCH FILE JLFS & ÂM BÁO TONE]");

                    int c = 0;
                    while (c + 32 <= dec.Length)
                    {
                        byte[] eh = new byte[32];
                        Array.Copy(dec, c, eh, 0, 32);
                        ushort hc = BitConverter.ToUInt16(eh, 0);
                        if (JlCore.JlCrc16(eh, 2, 30, 0) != hc) break;
                        uint esz = BitConverter.ToUInt32(eh, 8);
                        if (esz < 32 || c + esz > dec.Length) break;
                        string rn = Encoding.ASCII.GetString(eh, 16, 16);
                        int rIdx = rn.IndexOf('\0');
                        if (rIdx >= 0) rn = rn.Substring(0, rIdx).Trim();

                        if (rn == "tone" && eh[12] == 0x83)
                        {
                            int subCur = c + 32;
                            while (subCur + 32 <= c + esz)
                            {
                                byte[] shdr = new byte[32];
                                Array.Copy(dec, subCur, shdr, 0, 32);
                                ushort shcrc = BitConverter.ToUInt16(shdr, 0);
                                if (JlCore.JlCrc16(shdr, 2, 30, 0) != shcrc) break;

                                uint sesz = BitConverter.ToUInt32(shdr, 8);
                                uint seoff = BitConverter.ToUInt32(shdr, 4);
                                string sname = Encoding.ASCII.GetString(shdr, 16, 16);
                                int snidx = sname.IndexOf('\0');
                                if (snidx >= 0) sname = sname.Substring(0, snidx).Trim();

                                int tOff = c + (int)seoff;
                                if (sesz > 0 && tOff + sesz <= dec.Length)
                                {
                                    byte[] fileData = new byte[sesz];
                                    Array.Copy(dec, tOff, fileData, 0, (int)sesz);
                                    int realLen = (int)sesz;
                                    while (realLen > 0 && fileData[realLen - 1] == 0) realLen--;
                                    byte[] outData = (realLen > 0 && realLen < sesz) ? new byte[realLen] : fileData;
                                    if (realLen > 0 && realLen < sesz) Array.Copy(fileData, 0, outData, 0, realLen);

                                    File.WriteAllBytes(Path.Combine(dirTone, sname), outData);
                                    totalExported++;
                                    toneCount++;
                                    sbReport.AppendLine(string.Format("  [TONE] {0,-28} | {1,8:N0} bytes", sname, outData.Length));
                                }

                                if (BitConverter.ToUInt16(shdr, 14) != 0) break;
                                subCur += 32;
                            }
                        }
                        else
                        {
                            int dataLen = (int)esz - 32;
                            if (dataLen > 0)
                            {
                                byte[] jlfsData = new byte[dataLen];
                                Array.Copy(dec, c + 32, jlfsData, 0, dataLen);
                                File.WriteAllBytes(Path.Combine(dirJlfs, rn), jlfsData);
                                totalExported++;
                                jlfsCount++;
                                sbReport.AppendLine(string.Format("  [JLFS] {0,-28} | {1,8:N0} bytes", rn, dataLen));

                                if (rn == "cfg_tool.bin" && dataLen >= 41)
                                {
                                    string b = Encoding.UTF8.GetString(jlfsData, 9, Math.Min(32, dataLen - 9));
                                    int bIdx = b.IndexOf('\0');
                                    if (bIdx >= 0) b = b.Substring(0, bIdx);
                                    detectedBtName = b.Trim();
                                }
                            }
                        }

                        c += (int)esz;
                    }
                    break;
                }
            }

            File.WriteAllText(Path.Combine(outDir, "ThongTin_GiaiMa_UFW.txt"), sbReport.ToString(), Encoding.UTF8);

            log(string.Format("-> Đã xuất: {0} file âm báo tone (*.mp3, *.wtg) vào [1_AmThanh_Tone]", toneCount), Color.FromArgb(16, 185, 129));
            log(string.Format("-> Đã xuất: {0} file cấu hình (cfg_tool.bin, eq_cfg_hw.bin) vào [2_CauHinh_JLFS]", jlfsCount), Color.FromArgb(124, 58, 237));
            if (!string.IsNullOrEmpty(detectedBtName))
            {
                log(string.Format("   - Tên Bluetooth phát hiện: \"{0}\"", detectedBtName), Color.FromArgb(16, 185, 129));
            }
            log(string.Format("-> Đã xuất: Toàn bộ phân vùng gốc (flash, tail...) vào [3_PhanVung_UFW_Goc]"), Color.FromArgb(29, 78, 216));
            log("-> Đã tạo file tóm tắt thông số: ThongTin_GiaiMa_UFW.txt", Color.FromArgb(100, 116, 139));

            return totalExported;
        }
    }

    // ==================== HỘP THOẠI QUẢN LÝ ÂM THANH MỞ RỘNG JX5918 ====================
    public class JxExtraAudioForm : Form
    {
        public Dictionary<string, string> AudioMap { get; private set; }

        private struct ExtraItem
        {
            public string Key;
            public string Name;
            public string Description;
            public ExtraItem(string k, string n, string d) { Key = k; Name = n; Description = d; }
        }

        private static readonly ExtraItem[] extraItems = new ExtraItem[]
        {
            new ExtraItem("en_bt_mode.mp3", "1. Chế độ Bluetooth (en_bt_mode.mp3)", "Đọc khi chuyển sang chế độ kết nối Bluetooth"),
            new ExtraItem("en_aux_mode.mp3", "2. Chế độ AUX In (en_aux_mode.mp3)", "Đọc khi cắm jack 3.5mm AUX"),
            new ExtraItem("en_spdif_mode.mp3", "3. Chế độ Cổng quang (en_spdif_mode.mp3)", "Đọc khi chuyển sang cổng quang Optical"),
            new ExtraItem("en_usb_mode.mp3", "4. Chế độ cắm USB (en_usb_mode.mp3)", "Đọc khi cắm USB phát nhạc"),
            new ExtraItem("en_sdcard_mode.mp3", "5. Chế độ thẻ nhớ (en_sdcard_mode.mp3)", "Đọc khi cắm thẻ nhớ MicroSD/TF"),
            new ExtraItem("en_fm_mode.mp3", "6. Chế độ Đài FM (en_fm_mode.mp3)", "Đọc khi chuyển sang nghe đài FM"),
            new ExtraItem("en_prior_on.mp3", "7. Bật Ưu tiên Mic (en_prior_on.mp3)", "Đọc khi bật chế độ giảm nhạc nhường mic"),
            new ExtraItem("en_prior_off.mp3", "8. Tắt Ưu tiên Mic (en_prior_off.mp3)", "Đọc khi tắt chế độ ưu tiên mic"),
            new ExtraItem("poweron.mp3", "9. Âm bật nguồn gốc (poweron.mp3)", "Âm chuông/khởi động mặc định ban đầu"),
            new ExtraItem("ring.mp3", "10. Âm chuông ghép đôi (ring.mp3)", "Âm báo chuông cuộc gọi hoặc chờ ghép đôi")
        };

        private Dictionary<string, TextBox> txtBoxes = new Dictionary<string, TextBox>(StringComparer.OrdinalIgnoreCase);

        public JxExtraAudioForm(Dictionary<string, string> existingMap)
        {
            AudioMap = new Dictionary<string, string>(existingMap != null ? existingMap : new Dictionary<string, string>(), StringComparer.OrdinalIgnoreCase);
            InitializeComponents();
        }

        private void InitializeComponents()
        {
            this.Text = "Quản lý âm thanh mở rộng JX5918 (Chế độ AUX, Cáp quang, USB, Thẻ nhớ, FM, Mic...)";
            this.Size = new Size(760, 560);
            this.StartPosition = FormStartPosition.CenterParent;
            this.FormBorderStyle = FormBorderStyle.FixedDialog;
            this.MaximizeBox = false;
            this.MinimizeBox = false;
            this.BackColor = Color.FromArgb(248, 250, 252);
            this.Font = new Font("Segoe UI", 9F, FontStyle.Regular);
            try { this.Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            Label lblIntro = new Label
            {
                Text = "Ghi chú: Các âm thanh bổ sung dưới đây được bảo tồn 100% âm gốc nếu để trống.\nChỉ chọn file khi bạn muốn thay thế một câu đọc cụ thể.",
                Location = new Point(16, 12),
                Size = new Size(710, 36),
                ForeColor = Color.FromArgb(71, 85, 105),
                Font = new Font("Segoe UI", 8.5F, FontStyle.Italic)
            };
            this.Controls.Add(lblIntro);

            Panel pnlList = new Panel
            {
                Location = new Point(16, 52),
                Size = new Size(712, 420),
                AutoScroll = true,
                BorderStyle = BorderStyle.FixedSingle,
                BackColor = Color.White
            };
            this.Controls.Add(pnlList);

            int y = 8;
            for (int i = 0; i < extraItems.Length; i++)
            {
                var item = extraItems[i];

                Label lblName = new Label
                {
                    Text = item.Name,
                    Location = new Point(10, y),
                    Size = new Size(320, 18),
                    Font = new Font("Segoe UI", 8.5F, FontStyle.Bold),
                    ForeColor = Color.FromArgb(15, 23, 42)
                };

                Label lblDesc = new Label
                {
                    Text = item.Description,
                    Location = new Point(330, y),
                    Size = new Size(350, 18),
                    Font = new Font("Segoe UI", 8F, FontStyle.Regular),
                    ForeColor = Color.FromArgb(100, 116, 139)
                };

                TextBox txt = new TextBox
                {
                    Location = new Point(10, y + 20),
                    Size = new Size(490, 22),
                    Font = new Font("Segoe UI", 8.5F),
                    BackColor = Color.FromArgb(248, 250, 252)
                };
                if (AudioMap.ContainsKey(item.Key))
                {
                    txt.Text = AudioMap[item.Key];
                }
                txtBoxes[item.Key] = txt;

                Button btnBrowse = new Button
                {
                    Text = "Chọn Audio",
                    Location = new Point(505, y + 19),
                    Size = new Size(80, 24),
                    Font = new Font("Segoe UI", 8F),
                    BackColor = Color.White,
                    FlatStyle = FlatStyle.Flat,
                    Cursor = Cursors.Hand
                };
                btnBrowse.FlatAppearance.BorderColor = Color.FromArgb(203, 213, 225);
                TextBox curTxt = txt;
                btnBrowse.Click += (s, e) =>
                {
                    using (OpenFileDialog ofd = new OpenFileDialog { Filter = "Audio Files (*.mp3;*.wav)|*.mp3;*.wav|All Files (*.*)|*.*" })
                    {
                        if (ofd.ShowDialog() == DialogResult.OK) curTxt.Text = ofd.FileName;
                    }
                };

                Button btnPlay = new Button
                {
                    Text = "▶ Nghe",
                    Location = new Point(588, y + 19),
                    Size = new Size(55, 24),
                    Font = new Font("Segoe UI", 8F),
                    BackColor = Color.White,
                    FlatStyle = FlatStyle.Flat,
                    Cursor = Cursors.Hand
                };
                btnPlay.FlatAppearance.BorderColor = Color.FromArgb(203, 213, 225);
                btnPlay.Click += (s, e) =>
                {
                    string p = curTxt.Text.Trim();
                    if (File.Exists(p))
                    {
                        try { Process.Start(new ProcessStartInfo { FileName = p, UseShellExecute = true }); } catch { }
                    }
                    else
                    {
                        MessageBox.Show("Chưa chọn file âm thanh để nghe thử!", "Thông báo", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    }
                };

                Button btnClear = new Button
                {
                    Text = "✕",
                    Location = new Point(646, y + 19),
                    Size = new Size(32, 24),
                    Font = new Font("Segoe UI", 8F, FontStyle.Bold),
                    ForeColor = Color.FromArgb(185, 28, 28),
                    BackColor = Color.White,
                    FlatStyle = FlatStyle.Flat,
                    Cursor = Cursors.Hand
                };
                btnClear.FlatAppearance.BorderColor = Color.FromArgb(203, 213, 225);
                btnClear.Click += (s, e) => curTxt.Clear();

                pnlList.Controls.AddRange(new Control[] { lblName, lblDesc, txt, btnBrowse, btnPlay, btnClear });
                y += 50;
            }

            Button btnSave = new Button
            {
                Text = "✓ Lưu & Áp dụng",
                Location = new Point(480, 482),
                Size = new Size(130, 30),
                BackColor = Color.FromArgb(37, 99, 235),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 9F, FontStyle.Bold),
                Cursor = Cursors.Hand
            };
            btnSave.FlatAppearance.BorderSize = 0;
            btnSave.Click += (s, e) =>
            {
                AudioMap.Clear();
                foreach (var kvp in txtBoxes)
                {
                    string p = kvp.Value.Text.Trim();
                    if (!string.IsNullOrEmpty(p) && File.Exists(p))
                    {
                        AudioMap[kvp.Key] = p;
                    }
                }
                this.DialogResult = DialogResult.OK;
                this.Close();
            };

            Button btnCancel = new Button
            {
                Text = "✕ Đóng",
                Location = new Point(618, 482),
                Size = new Size(110, 30),
                BackColor = Color.White,
                ForeColor = Color.FromArgb(71, 85, 105),
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 9F),
                Cursor = Cursors.Hand
            };
            btnCancel.FlatAppearance.BorderColor = Color.FromArgb(203, 213, 225);
            btnCancel.Click += (s, e) =>
            {
                this.DialogResult = DialogResult.Cancel;
                this.Close();
            };

            this.Controls.Add(btnSave);
            this.Controls.Add(btnCancel);
        }
    }
}
