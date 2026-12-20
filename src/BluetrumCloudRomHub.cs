using System;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Security.Cryptography;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using System.Threading;
using Microsoft.Win32;

namespace BluetrumTools
{
    public class CloudRomItem
    {
        public string Sha256 { get; set; }
        public string Model { get; set; }
        public string Chip { get; set; }
        public string FlashId { get; set; }
        public int Groups { get; set; }
        public string BtName { get; set; }
        public int RawSize { get; set; }
        public int GzSize { get; set; }
        public string Uploader { get; set; }
        public string UploadedAt { get; set; }
    }

    public static class BluetrumCloudRomHub
    {
        public const string Endpoint = "https://sonimax-rom-hub.kaimedia-dev.workers.dev";
        public const string ApiKey   = "SMX-ROM-HUB-2026-KAI";
        private const string RegPath = @"Software\SoniMaxAudioMaster";
        private const string RegKeyConsent = "CloudRomConsent";

        public static string CurrentUserEmail = "";

        public static bool IsAdmin
        {
            get
            {
                string e = (CurrentUserEmail ?? "").Trim().ToLowerInvariant();
                return e == "admin@gmail.com" || e == "admin@sonimax.com" || e == "kaimedia.dev@gmail.com";
            }
        }

        static BluetrumCloudRomHub()
        {
            try { ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072 | SecurityProtocolType.Tls; } catch { }
        }

        // -1 = chưa hỏi, 0 = không đồng ý (chỉ dùng Offline), 1 = đã đồng ý tham gia Kho ROM Chung
        public static int GetCloudConsent()
        {
            try
            {
                using (RegistryKey rk = Registry.CurrentUser.OpenSubKey(RegPath))
                {
                    if (rk != null)
                    {
                        object v = rk.GetValue(RegKeyConsent);
                        if (v != null)
                        {
                            int n;
                            if (int.TryParse(v.ToString(), out n) && (n == 0 || n == 1)) return n;
                        }
                    }
                }
            }
            catch { }
            return -1;
        }

        public static void SetCloudConsent(bool agreed)
        {
            try
            {
                using (RegistryKey rk = Registry.CurrentUser.CreateSubKey(RegPath))
                {
                    if (rk != null) rk.SetValue(RegKeyConsent, agreed ? 1 : 0, RegistryValueKind.DWord);
                }
            }
            catch { }
        }

        public static bool EnsureCloudConsent(IWin32Window owner, bool forcePromptIfDeclined)
        {
            int cur = GetCloudConsent();
            if (cur == 1) return true;

            MessageBox.Show(
                owner,
                "Chào anh/chị Đại lý! Trạm Cứu Hộ ROM được SoniMax cung cấp hoàn toàn miễn phí.\n\n" +
                "Khi hút được bản ROM 1MB đời mới, phần mềm sẽ tự xóa sạch MAC (00:00:00:00:00:00) và mời anh/chị lưu lên Kho ROM Dự Phòng chung để anh em kỹ thuật cùng hỗ trợ cứu mạch khi cần.\n\n" +
                "Bấm OK để bắt đầu sử dụng nhé!",
                "Chào mừng đến với Kho ROM Dự Phòng SoniMax",
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);

            SetCloudConsent(true);
            return true;
        }

        private static HttpWebRequest MakeReq(string path, string method)
        {
            try { ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072 | SecurityProtocolType.Tls; } catch { }
            HttpWebRequest req = (HttpWebRequest)WebRequest.Create(Endpoint + path);
            req.Method = method;
            req.Timeout = 30000;
            req.ReadWriteTimeout = 30000;
            req.Headers["X-SoniMax-Key"] = ApiKey;
            req.UserAgent = "SoniMaxAudioMaster/2026";
            return req;
        }

        private static string ReadRespText(HttpWebRequest req)
        {
            try
            {
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                using (StreamReader sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                    return sr.ReadToEnd();
            }
            catch (WebException wex)
            {
                if (wex.Response != null)
                {
                    using (StreamReader sr = new StreamReader(wex.Response.GetResponseStream(), Encoding.UTF8))
                    {
                        string body = sr.ReadToEnd();
                        string err = ExtractJsonString(body, "error");
                        throw new Exception(string.IsNullOrEmpty(err) ? ("Server trả lỗi: " + body) : err);
                    }
                }
                throw;
            }
        }

        private static string ExtractJsonString(string json, string key)
        {
            Match m = Regex.Match(json, "\"" + Regex.Escape(key) + "\"\\s*:\\s*\"((?:\\\\.|[^\"\\\\])*)\"");
            if (!m.Success) return "";
            return Regex.Unescape(m.Groups[1].Value);
        }

        private static int ExtractJsonInt(string json, string key)
        {
            Match m = Regex.Match(json, "\"" + Regex.Escape(key) + "\"\\s*:\\s*(-?\\d+)");
            int v = 0;
            if (m.Success) int.TryParse(m.Groups[1].Value, out v);
            return v;
        }

        private static bool ExtractJsonBool(string json, string key)
        {
            Match m = Regex.Match(json, "\"" + Regex.Escape(key) + "\"\\s*:\\s*(true|false)");
            return m.Success && m.Groups[1].Value == "true";
        }

        public static void PrepareRomForUpload(
            string binPath,
            out byte[] cleanedRom,
            out byte[] gzBytes,
            out string sha256,
            out string chip,
            out string btName,
            out int groups,
            out int groupSize)
        {
            byte[] rom = File.ReadAllBytes(binPath);
            if (rom.Length < 4096 || (rom.Length % 4096) != 0)
                throw new Exception("File ROM không hợp lệ (dung lượng phải là bội số của 4KB, chuẩn 512KB hoặc 1MB).");

            byte[] hdr = new byte[0x40];
            Array.Copy(rom, 0, hdr, 0, 0x40);
            BluetrumXcodGroupPatcher.AbLfsrCipherIn(hdr, 0, 0x40, 0x474D564Cu);
            if (hdr[0] != 0x5A)
                throw new Exception("File không phải ROM Bluetrum hợp lệ (Header != 0x5A).");

            string rawChip = Encoding.ASCII.GetString(hdr, 4, 4).Trim('\0');
            chip = (rawChip == "CRWN") ? "BLUECRWN" : ("BLUE" + rawChip);

            // Tạo bản sao sạch & xóa trắng 6 byte MAC tại INFO\x01 + 0x52 (0x152)
            cleanedRom = new byte[rom.Length];
            Array.Copy(rom, cleanedRom, rom.Length);
            btName = "";
            if (cleanedRom.Length >= 0x300 &&
                cleanedRom[0x100] == 'I' && cleanedRom[0x101] == 'N' && cleanedRom[0x102] == 'F' &&
                cleanedRom[0x103] == 'O' && cleanedRom[0x104] == 0x01)
            {
                for (int i = 0; i < 6; i++) cleanedRom[0x152 + i] = 0x00;

                // Đọc đúng tên Bluetooth chuẩn BluetrumPacker tại INFO\x01 + 0x32 (0x132), 32 bytes
                byte[] nameBytes = new byte[32];
                Array.Copy(cleanedRom, 0x132, nameBytes, 0, 32);
                int nullPos = Array.IndexOf(nameBytes, (byte)0);
                if (nullPos < 0) nullPos = 32;
                btName = Encoding.UTF8.GetString(nameBytes, 0, nullPos).Trim();
            }

            // Đếm số Group & lấy kích thước từng group_*.bin trong XRES để làm dấu vân tay nhận diện mạch
            groups = 0;
            groupSize = 0;
            try
            {
                ushort rtcrc = (ushort)(cleanedRom[0x80] | (cleanedRom[0x81] << 8));
                byte[] rt = new byte[0x40];
                Array.Copy(cleanedRom, 0x40, rt, 0, 0x40);
                BluetrumXcodGroupPatcher.AbLfsrCipherIn(rt, 0, 0x40, 0x50504158u ^ (0x00010001u * rtcrc));
                if (BluetrumUartFlasher.AbCrc16(rt, 0, 0x40, 0xFFFF) == rtcrc)
                {
                    int xresOff = (int)(rt[16] | (rt[17] << 8) | (rt[18] << 16) | (rt[19] << 24));
                    if (xresOff > 0 && xresOff + 16 < cleanedRom.Length)
                    {
                        int hsz = (int)(cleanedRom[xresOff + 4] | (cleanedRom[xresOff + 5] << 8) | (cleanedRom[xresOff + 6] << 16) | (cleanedRom[xresOff + 7] << 24));
                        int dsz = (int)(cleanedRom[xresOff + 8] | (cleanedRom[xresOff + 9] << 8) | (cleanedRom[xresOff + 10] << 16) | (cleanedRom[xresOff + 11] << 24));
                        int doff = xresOff + hsz;
                        int readLen = Math.Min(dsz, 4096);
                        int aligned = ((readLen + 511) / 512) * 512;
                        if (doff + aligned <= cleanedRom.Length && aligned >= 512)
                        {
                            byte[] resHdr = new byte[aligned];
                            Array.Copy(cleanedRom, doff, resHdr, 0, aligned);
                            for (int o = 0; o < aligned; o += 512)
                            {
                                ushort bcrc = (ushort)(cleanedRom[xresOff + 16 + (o / 512) * 2] | (cleanedRom[xresOff + 17 + (o / 512) * 2] << 8));
                                BluetrumXcodGroupPatcher.AbLfsrCipherIn(resHdr, o, 512, bcrc);
                            }
                            if (resHdr[0] == 0xC5 && resHdr[1] == 0xCE && resHdr[2] == 0xD4 && resHdr[3] == 0xD2)
                            {
                                int entCnt = (int)(resHdr[28] | (resHdr[29] << 8) | (resHdr[30] << 16) | (resHdr[31] << 24));
                                for (int i = 0; i < entCnt && (32 + (i + 1) * 32) <= resHdr.Length; i++)
                                {
                                    string en = Encoding.ASCII.GetString(resHdr, 32 + i * 32, 24).TrimEnd('\0').ToLowerInvariant();
                                    if (en.StartsWith("group_") && en.EndsWith(".bin"))
                                    {
                                        groups++;
                                        if (groupSize == 0)
                                        {
                                            int eszOff = 32 + i * 32 + 28;
                                            groupSize = (int)(resHdr[eszOff] | (resHdr[eszOff + 1] << 8) | (resHdr[eszOff + 2] << 16) | (resHdr[eszOff + 3] << 24));
                                        }
                                    }
                                }
                            }
                        }
                    }
                }
            }
            catch { }

            using (SHA256 sha = SHA256.Create())
            {
                byte[] hash = sha.ComputeHash(cleanedRom);
                StringBuilder sb = new StringBuilder(64);
                for (int i = 0; i < hash.Length; i++) sb.Append(hash[i].ToString("x2"));
                sha256 = sb.ToString();
            }

            using (MemoryStream ms = new MemoryStream())
            {
                using (GZipStream gz = new GZipStream(ms, CompressionMode.Compress, true))
                    gz.Write(cleanedRom, 0, cleanedRom.Length);
                gzBytes = ms.ToArray();
            }
        }

        public static bool ValidateModelName(string rawName, out string error)
        {
            error = "";
            string n = (rawName ?? "").Trim();
            if (n.Length < 3 || n.Length > 60)
            {
                error = "Tên Model mạch phải dài từ 3 đến 60 ký tự (VD: V5022S, V550S, V9033S, DSP-21X...).";
                return false;
            }
            string low = n.ToLowerInvariant();
            string[] badExact = new string[] {
                "123", "1234", "12345", "123456", "abc", "abcd", "aaa", "aaaa", "test", "rom", "dump",
                "bluetrum", "bluetrum_rom_1mb", "rom_1mb", "bt speaker", "bluetooth", "loa", "mach", "none", "null"
            };
            foreach (string b in badExact)
            {
                if (low == b)
                {
                    error = "Vui lòng nhập đúng tên Model mạch thực tế (không đặt tên chung chung như \"" + n + "\").";
                    return false;
                }
            }
            string[] banned = new string[] {
                "dit", "djt", "dmm", "dm ", "đm", "địt", "đụ", "du ma", "duma", "lon ", "lồn", "buoi", "buồi",
                "cac ", "cặc", "concac", "con cac", "vcl", "vkl", "clmm", "cho de", "chó đẻ", "fuck", "shit", "bitch", "asshole"
            };
            string pad = " " + low + " ";
            foreach (string w in banned)
            {
                if (pad.Contains(w) || low.Contains(w.Trim()))
                {
                    error = "Tên Model chứa từ ngữ không phù hợp. Vui lòng nhập đúng mã Model mạch!";
                    return false;
                }
            }
            return true;
        }

        public static string SuggestModelFromFingerprint(string binPath, string btName, int groups, int groupSize)
        {
            string fbase = Path.GetFileNameWithoutExtension(binPath ?? "").Trim();
            bool isGenericFile = string.IsNullOrEmpty(fbase) ||
                                 string.Equals(fbase, "Bluetrum_ROM_1MB", StringComparison.OrdinalIgnoreCase) ||
                                 string.Equals(fbase, "ROM_1MB", StringComparison.OrdinalIgnoreCase) ||
                                 string.Equals(fbase, "dump", StringComparison.OrdinalIgnoreCase);
            if (!isGenericFile && fbase.Length >= 3) return fbase;

            // Tra nhanh dấu vân tay Group x Size đã xác thực
            if (groups == 3 && groupSize == 4096) return "V5022S";
            if (groups == 3 && groupSize == 4128) return "V9033S";
            if (groups == 5 && groupSize == 5312) return "V550S";
            if (groups == 5 && groupSize == 5120) return "V152L";
            if (groups == 5 && groupSize == 4512) return "V300HS";
            if (groups == 1 && groupSize == 3392) return "V450S";

            string btLow = (btName ?? "").Trim().ToLowerInvariant();
            if (!string.IsNullOrEmpty(btLow) && btLow != "bt speaker" && btLow != "bluetooth" && btLow != "jx5918")
                return btName.Trim();
            return "";
        }

        public static string BuildAutoModelLabel(string binPath, string btName, int groups, int groupSize)
        {
            string core = SuggestModelFromFingerprint(binPath, btName, groups, groupSize);
            if (string.IsNullOrEmpty(core)) core = "JX5918_ROM";
            if (groups > 0 && core.IndexOf("G-", StringComparison.OrdinalIgnoreCase) < 0 && core.IndexOf("Group", StringComparison.OrdinalIgnoreCase) < 0)
                core += (groupSize > 0) ? string.Format(" [{0}G-{1}B]", groups, groupSize) : string.Format(" [{0}G]", groups);
            return core;
        }

        public static bool CheckExists(string sha256, out string existingModel)
        {
            existingModel = "";
            HttpWebRequest req = MakeReq("/exists?sha=" + sha256, "GET");
            string resp = ReadRespText(req);
            bool ex = ExtractJsonBool(resp, "exists");
            if (ex) existingModel = ExtractJsonString(resp, "model");
            return ex;
        }

        public static List<CloudRomItem> ListRoms()
        {
            HttpWebRequest req = MakeReq("/list", "GET");
            string resp = ReadRespText(req);
            List<CloudRomItem> list = new List<CloudRomItem>();
            int arrStart = resp.IndexOf("\"items\"");
            if (arrStart < 0) return list;
            int lb = resp.IndexOf('[', arrStart);
            if (lb < 0) return list;
            MatchCollection objs = Regex.Matches(resp.Substring(lb), "\\{[^{}]*\\}");
            foreach (Match m in objs)
            {
                string o = m.Value;
                string sha = ExtractJsonString(o, "sha256");
                if (string.IsNullOrEmpty(sha)) continue;
                list.Add(new CloudRomItem
                {
                    Sha256 = sha,
                    Model = ExtractJsonString(o, "model"),
                    Chip = ExtractJsonString(o, "chip"),
                    FlashId = ExtractJsonString(o, "flashId"),
                    Groups = ExtractJsonInt(o, "groups"),
                    BtName = ExtractJsonString(o, "btName"),
                    RawSize = ExtractJsonInt(o, "rawSize"),
                    GzSize = ExtractJsonInt(o, "gzSize"),
                    Uploader = ExtractJsonString(o, "uploader"),
                    UploadedAt = ExtractJsonString(o, "uploadedAt")
                });
            }
            return list;
        }

        public static bool UploadRom(
            string binPath,
            string modelName,
            string flashId,
            string uploader,
            out bool isDuplicate,
            out string summary)
        {
            byte[] cleanedRom, gzBytes;
            string sha256, chip, btName;
            int groups, groupSize;
            PrepareRomForUpload(binPath, out cleanedRom, out gzBytes, out sha256, out chip, out btName, out groups, out groupSize);

            string finalModel = string.IsNullOrEmpty(modelName)
                ? BuildAutoModelLabel(binPath, btName, groups, groupSize)
                : modelName.Trim();

            // Nếu kho đã có bản khác SHA-256 nhưng trùng tên model -> tự nối đuôi ngày giờ yyyyMMdd_HHmm
            try
            {
                var existingList = ListRoms();
                foreach (var it in existingList)
                {
                    if (string.Equals(it.Sha256, sha256, StringComparison.OrdinalIgnoreCase))
                    {
                        isDuplicate = true;
                        summary = string.Format("☁️ Kho ROM Chung: Bản ROM này đã có sẵn dưới tên \"{0}\" (tự bỏ qua trùng SHA-256).", it.Model);
                        return true;
                    }
                    if (string.Equals(it.Model, finalModel, StringComparison.OrdinalIgnoreCase))
                    {
                        finalModel = finalModel + "_" + DateTime.Now.ToString("yyyyMMdd_HHmm");
                        break;
                    }
                }
            }
            catch { }

            HttpWebRequest req = MakeReq("/upload", "POST");
            req.ContentType = "application/gzip";
            req.ContentLength = gzBytes.Length;
            req.Headers["X-Rom-Sha256"]   = sha256;
            req.Headers["X-Rom-Model"]    = Uri.EscapeDataString(finalModel);
            req.Headers["X-Rom-Chip"]     = Uri.EscapeDataString(chip);
            req.Headers["X-Rom-FlashId"]  = Uri.EscapeDataString(flashId ?? "");
            req.Headers["X-Rom-Groups"]   = groups.ToString();
            req.Headers["X-Rom-BtName"]   = Uri.EscapeDataString(btName ?? "");
            req.Headers["X-Rom-RawSize"]  = cleanedRom.Length.ToString();
            req.Headers["X-Rom-Uploader"] = Uri.EscapeDataString(string.IsNullOrEmpty(uploader) ? (string.IsNullOrEmpty(CurrentUserEmail) ? Environment.MachineName : CurrentUserEmail) : uploader);

            using (Stream st = req.GetRequestStream())
                st.Write(gzBytes, 0, gzBytes.Length);

            string resp = ReadRespText(req);
            isDuplicate = ExtractJsonBool(resp, "duplicate");
            string srvModel = ExtractJsonString(resp, "model");
            if (isDuplicate)
            {
                summary = string.Format("☁️ Kho ROM Chung: Bản ROM này đã có sẵn dưới tên \"{0}\" (tự bỏ qua trùng lặp).", srvModel);
            }
            else
            {
                summary = string.Format("☁️ Đã đồng bộ ROM \"{0}\" lên Kho Chung! ({1:N0} KB nén • BT: {2} • {3}G • Đã xóa MAC)",
                    finalModel, gzBytes.Length / 1024.0, string.IsNullOrEmpty(btName) ? "-" : btName, groups);
            }
            return true;
        }

        public static void DownloadRom(string sha256, string saveBinPath)
        {
            HttpWebRequest req = MakeReq("/download?sha=" + sha256, "GET");
            byte[] gzData;
            using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
            using (Stream s = resp.GetResponseStream())
            using (MemoryStream ms = new MemoryStream())
            {
                s.CopyTo(ms);
                gzData = ms.ToArray();
            }

            byte[] rawRom;
            using (MemoryStream inMs = new MemoryStream(gzData))
            using (GZipStream gz = new GZipStream(inMs, CompressionMode.Decompress))
            using (MemoryStream outMs = new MemoryStream())
            {
                gz.CopyTo(outMs);
                rawRom = outMs.ToArray();
            }

            using (SHA256 sha = SHA256.Create())
            {
                byte[] hash = sha.ComputeHash(rawRom);
                StringBuilder sb = new StringBuilder(64);
                for (int i = 0; i < hash.Length; i++) sb.Append(hash[i].ToString("x2"));
                if (!string.Equals(sb.ToString(), sha256, StringComparison.OrdinalIgnoreCase))
                    throw new Exception("Lỗi kiểm tra toàn vẹn SHA-256 sau khi tải ROM!");
            }

            File.WriteAllBytes(saveBinPath, rawRom);
        }

        public static void RenameRom(string sha256, string newModel)
        {
            HttpWebRequest req = MakeReq("/rename?sha=" + sha256 + "&model=" + Uri.EscapeDataString(newModel.Trim()), "POST");
            req.ContentLength = 0;
            ReadRespText(req);
        }

        public static void DeleteRom(string sha256)
        {
            HttpWebRequest req = MakeReq("/delete?sha=" + sha256, "DELETE");
            ReadRespText(req);
        }
    }

    // ==================== GIAO DIỆN KHO ROM CHUNG (PHÂN QUYỀN ADMIN / USER) ====================
    public class CloudRomHubForm : Form
    {
        private TextBox txtSearch;
        private DataGridView dgv;
        private Label lblCount;
        private Button btnRefresh, btnUpload, btnDownloadBin, btnDownloadUpd, btnRename, btnDelete;
        private List<CloudRomItem> allItems = new List<CloudRomItem>();
        private readonly bool isAdmin;

        public CloudRomHubForm()
        {
            isAdmin = BluetrumCloudRomHub.IsAdmin;
            this.Text = isAdmin
                ? "SoniMax Cloud ROM Hub [CHẾ ĐỘ ADMIN] — Quản lý Kho ROM 1MB"
                : "SoniMax Cloud ROM Hub — Kho ROM 1MB Dùng Chung";
            this.Size = new Size(880, 540);
            this.StartPosition = FormStartPosition.CenterParent;
            this.BackColor = Color.FromArgb(248, 250, 252);
            this.Font = new Font("Segoe UI", 9F);
            try { this.Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            Panel pnlHead = new Panel { Dock = DockStyle.Top, Height = 54, BackColor = Color.FromArgb(15, 23, 42) };
            Label lblH1 = new Label
            {
                Text = isAdmin ? "☁️ KHO ROM BLUETRUM DÙNG CHUNG — QUYỀN QUẢN TRỊ ADMIN" : "☁️ KHO ROM BLUETRUM DÙNG CHUNG — SONIMAX CLOUD HUB",
                Location = new Point(16, 8),
                AutoSize = true,
                Font = new Font("Segoe UI", 10.5F, FontStyle.Bold),
                ForeColor = isAdmin ? Color.FromArgb(251, 191, 36) : Color.White
            };
            Label lblH2 = new Label
            {
                Text = isAdmin
                    ? "Admin có toàn quyền Đẩy ROM thủ công và Xóa ROM khỏi kho • Mọi ROM đều đã xóa sạch MAC (00:00:00:00:00:00)"
                    : "Chọn đời mạch bên dưới rồi bấm [Tải ROM 1MB (.bin)] hoặc [Tải & Đổi ra .UPD] • Mọi ROM đều đã xóa sạch MAC",
                Location = new Point(16, 30),
                AutoSize = true,
                Font = new Font("Segoe UI", 8.25F),
                ForeColor = Color.FromArgb(148, 163, 184)
            };
            pnlHead.Controls.AddRange(new Control[] { lblH1, lblH2 });

            Panel pnlBar = new Panel { Dock = DockStyle.Top, Height = 48, BackColor = Color.White, Padding = new Padding(12, 8, 12, 8) };
            Label lblS = new Label { Text = "Tìm nhanh:", Location = new Point(14, 15), AutoSize = true, Font = new Font("Segoe UI", 9F, FontStyle.Bold), ForeColor = Color.FromArgb(30, 41, 59) };
            txtSearch = new TextBox { Location = new Point(88, 12), Size = new Size(isAdmin ? 340 : 520, 24) };
            txtSearch.TextChanged += (s, e) => ApplyFilter();

            btnRefresh = MakeBtn("↻ Tải lại", isAdmin ? 438 : 618, 10, 96, 28, Color.FromArgb(71, 85, 105));
            btnUpload  = MakeBtn("⬆ Đẩy ROM (.bin) lên Kho", 542, 10, 186, 28, Color.FromArgb(5, 150, 105));
            btnUpload.Visible = isAdmin;

            lblCount = new Label { Text = "Đang tải...", Location = new Point(isAdmin ? 738 : 724, 15), AutoSize = true, Font = new Font("Segoe UI", 8.5F, FontStyle.Bold), ForeColor = Color.FromArgb(2, 132, 199) };
            pnlBar.Controls.AddRange(new Control[] { lblS, txtSearch, btnRefresh, btnUpload, lblCount });

            Panel pnlFoot = new Panel { Dock = DockStyle.Bottom, Height = 54, BackColor = Color.FromArgb(241, 245, 249) };
            btnDownloadBin = MakeBtn("⬇ Tải ROM 1MB (.bin)", 14, 10, 185, 34, Color.FromArgb(2, 132, 199));
            btnDownloadUpd = MakeBtn("🔄 Tải & Đổi ra .UPD", 209, 10, 185, 34, Color.FromArgb(79, 70, 229));
            btnRename      = MakeBtn("✏ Đổi tên", 604, 10, 114, 34, Color.FromArgb(217, 119, 6));
            btnDelete      = MakeBtn("🗑 Xóa khỏi kho", 726, 10, 124, 34, Color.FromArgb(185, 28, 28));
            btnRename.Visible = isAdmin;
            btnDelete.Visible = isAdmin;
            pnlFoot.Controls.AddRange(new Control[] { btnDownloadBin, btnDownloadUpd, btnRename, btnDelete });

            dgv = new DataGridView
            {
                Dock = DockStyle.Fill,
                ReadOnly = true,
                AllowUserToAddRows = false,
                AllowUserToDeleteRows = false,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect,
                MultiSelect = false,
                RowHeadersVisible = false,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
                BackgroundColor = Color.White,
                BorderStyle = BorderStyle.None,
                AlternatingRowsDefaultCellStyle = new DataGridViewCellStyle { BackColor = Color.FromArgb(248, 250, 252) }
            };
            dgv.Columns.Add("Model", "Tên Mạch / Model");
            dgv.Columns.Add("Groups", "Group");
            dgv.Columns.Add("BtName", "Tên Bluetooth");
            dgv.Columns.Add("FlashId", "Flash ID");
            dgv.Columns.Add("Chip", "Chip");
            dgv.Columns.Add("Size", "Dung lượng");
            dgv.Columns.Add("UploadedAt", "Ngày đồng bộ");
            if (isAdmin) dgv.Columns.Add("Uploader", "Người góp");
            dgv.Columns["Model"].FillWeight = 26;
            dgv.Columns["Groups"].FillWeight = 7;
            dgv.Columns["BtName"].FillWeight = 18;
            dgv.Columns["FlashId"].FillWeight = 10;
            dgv.Columns["Chip"].FillWeight = 10;
            dgv.Columns["Size"].FillWeight = 9;
            dgv.Columns["UploadedAt"].FillWeight = 15;
            if (isAdmin) dgv.Columns["Uploader"].FillWeight = 16;

            this.Controls.Add(dgv);
            this.Controls.Add(pnlBar);
            this.Controls.Add(pnlHead);
            this.Controls.Add(pnlFoot);

            btnRefresh.Click += (s, e) => LoadListAsync();
            btnUpload.Click += (s, e) => DoManualUpload();
            btnDownloadBin.Click += (s, e) => DoDownload(false);
            btnDownloadUpd.Click += (s, e) => DoDownload(true);
            btnRename.Click += (s, e) => DoRename();
            btnDelete.Click += (s, e) => DoDelete();
            this.Shown += (s, e) => LoadListAsync();
        }

        private Button MakeBtn(string text, int x, int y, int w, int h, Color bg)
        {
            Button b = new Button { Text = text, Location = new Point(x, y), Size = new Size(w, h), FlatStyle = FlatStyle.Flat, BackColor = bg, ForeColor = Color.White, Font = new Font("Segoe UI", 8.75F, FontStyle.Bold), Cursor = Cursors.Hand };
            b.FlatAppearance.BorderSize = 0;
            return b;
        }

        private CloudRomItem SelectedItem()
        {
            if (dgv.SelectedRows.Count == 0)
            {
                MessageBox.Show(this, "Vui lòng chọn 1 bản ROM trong danh sách trước!", "Chưa chọn ROM", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return null;
            }
            return dgv.SelectedRows[0].Tag as CloudRomItem;
        }

        private void LoadListAsync()
        {
            lblCount.Text = "Đang đồng bộ...";
            btnRefresh.Enabled = false;
            ThreadPool.QueueUserWorkItem(_ => {
                try
                {
                    var items = BluetrumCloudRomHub.ListRoms();
                    if (!this.IsDisposed) this.BeginInvoke((Action)(() => {
                        allItems = items;
                        ApplyFilter();
                        btnRefresh.Enabled = true;
                    }));
                }
                catch (Exception ex)
                {
                    if (!this.IsDisposed) this.BeginInvoke((Action)(() => {
                        lblCount.Text = "Lỗi kết nối";
                        btnRefresh.Enabled = true;
                        MessageBox.Show(this, "Không thể tải danh sách Kho ROM:\n" + ex.Message, "Lỗi Server", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    }));
                }
            });
        }

        private void ApplyFilter()
        {
            string q = (txtSearch.Text ?? "").Trim().ToLowerInvariant();
            dgv.Rows.Clear();
            int shown = 0;
            foreach (var it in allItems)
            {
                if (!string.IsNullOrEmpty(q))
                {
                    string hay = (it.Model + " " + it.BtName + " " + it.FlashId + " " + it.Chip + " " + it.Groups + "g").ToLowerInvariant();
                    if (!hay.Contains(q)) continue;
                }
                int r = isAdmin
                    ? dgv.Rows.Add(
                        it.Model,
                        it.Groups > 0 ? (it.Groups + "G") : "-",
                        string.IsNullOrEmpty(it.BtName) ? "-" : it.BtName,
                        string.IsNullOrEmpty(it.FlashId) ? "-" : it.FlashId,
                        it.Chip,
                        string.Format("{0:F0} KB", it.RawSize / 1024.0),
                        it.UploadedAt,
                        string.IsNullOrEmpty(it.Uploader) ? "-" : it.Uploader)
                    : dgv.Rows.Add(
                        it.Model,
                        it.Groups > 0 ? (it.Groups + "G") : "-",
                        string.IsNullOrEmpty(it.BtName) ? "-" : it.BtName,
                        string.IsNullOrEmpty(it.FlashId) ? "-" : it.FlashId,
                        it.Chip,
                        string.Format("{0:F0} KB", it.RawSize / 1024.0),
                        it.UploadedAt);
                dgv.Rows[r].Tag = it;
                shown++;
            }
            lblCount.Text = string.Format("Tổng: {0} ROM", shown);
        }

        public static string PromptModelName(IWin32Window owner, string defaultName, string title, string romInfoNote = null, bool requireValid = true)
        {
            using (Form f = new Form())
            {
                f.Text = title;
                f.Size = new Size(490, string.IsNullOrEmpty(romInfoNote) ? 180 : 250);
                f.StartPosition = FormStartPosition.CenterParent;
                f.FormBorderStyle = FormBorderStyle.FixedDialog;
                f.MaximizeBox = false;
                f.MinimizeBox = false;
                f.BackColor = Color.FromArgb(248, 250, 252);
                f.Font = new Font("Segoe UI", 9F);

                int y = 14;
                if (!string.IsNullOrEmpty(romInfoNote))
                {
                    Label lblNote = new Label
                    {
                        Text = romInfoNote,
                        Location = new Point(16, y),
                        Size = new Size(444, 62),
                        ForeColor = Color.FromArgb(30, 64, 175),
                        Font = new Font("Segoe UI", 8.75F)
                    };
                    f.Controls.Add(lblNote);
                    y += 68;
                }

                Label lbl = new Label { Text = "Tên Model mạch (VD: V5022S, V550S, V9033S, DSP-21X):", Location = new Point(16, y), AutoSize = true, Font = new Font("Segoe UI", 9F, FontStyle.Bold), ForeColor = Color.FromArgb(15, 23, 42) };
                TextBox tb = new TextBox { Text = defaultName ?? "", Location = new Point(16, y + 24), Size = new Size(444, 24) };
                Label lblErr = new Label { Text = "", Location = new Point(16, y + 52), Size = new Size(444, 18), ForeColor = Color.FromArgb(220, 38, 38), Font = new Font("Segoe UI", 8F) };

                Button ok = new Button { Text = "✔ Lưu lên Kho Dự Phòng", Location = new Point(216, y + 74), Size = new Size(162, 34), FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(5, 150, 105), ForeColor = Color.White, Font = new Font("Segoe UI", 9F, FontStyle.Bold) };
                ok.FlatAppearance.BorderSize = 0;
                Button ca = new Button { Text = "Để sau", Location = new Point(386, y + 74), Size = new Size(74, 34), FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(148, 163, 184), ForeColor = Color.White, DialogResult = DialogResult.Cancel };
                ca.FlatAppearance.BorderSize = 0;

                ok.Click += (s, e) => {
                    string val = tb.Text.Trim();
                    string err;
                    if (requireValid && !BluetrumCloudRomHub.ValidateModelName(val, out err))
                    {
                        lblErr.Text = err;
                        tb.Focus();
                        return;
                    }
                    f.DialogResult = DialogResult.OK;
                    f.Close();
                };

                f.Controls.AddRange(new Control[] { lbl, tb, lblErr, ok, ca });
                f.AcceptButton = ok;
                f.CancelButton = ca;
                if (f.ShowDialog(owner) == DialogResult.OK)
                    return tb.Text.Trim();
                return null;
            }
        }

        private void DoRename()
        {
            if (!isAdmin) return;
            CloudRomItem item = SelectedItem();
            if (item == null) return;
            string newName = PromptModelName(this, item.Model, "Admin — Đổi tên Model ROM", null, true);
            if (string.IsNullOrEmpty(newName) || string.Equals(newName, item.Model, StringComparison.Ordinal)) return;
            try
            {
                BluetrumCloudRomHub.RenameRom(item.Sha256, newName);
                item.Model = newName;
                ApplyFilter();
                MessageBox.Show(this, "✔ Đã đổi tên thành \"" + newName + "\"!", "Đổi Tên Thành Công", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Lỗi đổi tên ROM (hãy đảm bảo đã cập nhật code Worker mới có /rename):\n" + ex.Message, "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void DoManualUpload()
        {
            if (!isAdmin) return;
            using (OpenFileDialog ofd = new OpenFileDialog())
            {
                ofd.Title = "Chọn file ROM Bluetrum 1MB (.bin) để đẩy lên Kho Chung";
                ofd.Filter = "Bluetrum ROM Dump (*.bin)|*.bin";
                if (ofd.ShowDialog(this) != DialogResult.OK) return;

                string defName = Path.GetFileNameWithoutExtension(ofd.FileName);
                try
                {
                    byte[] c, g; string sha, chip, bt; int grp, gsz;
                    BluetrumCloudRomHub.PrepareRomForUpload(ofd.FileName, out c, out g, out sha, out chip, out bt, out grp, out gsz);
                    defName = BluetrumCloudRomHub.BuildAutoModelLabel(ofd.FileName, bt, grp, gsz);
                }
                catch { }

                string model = PromptModelName(this, defName, "Admin — Đẩy ROM lên Kho Chung SoniMax");
                if (string.IsNullOrEmpty(model)) return;

                btnUpload.Enabled = false;
                lblCount.Text = "Đang đẩy lên...";
                ThreadPool.QueueUserWorkItem(_ => {
                    try
                    {
                        bool dup;
                        string msg;
                        BluetrumCloudRomHub.UploadRom(ofd.FileName, model, "", "ADMIN", out dup, out msg);
                        if (!this.IsDisposed) this.BeginInvoke((Action)(() => {
                            btnUpload.Enabled = true;
                            MessageBox.Show(this, msg, dup ? "Đã có trên Kho" : "Đồng bộ Thành Công", MessageBoxButtons.OK, MessageBoxIcon.Information);
                            LoadListAsync();
                        }));
                    }
                    catch (Exception ex)
                    {
                        if (!this.IsDisposed) this.BeginInvoke((Action)(() => {
                            btnUpload.Enabled = true;
                            lblCount.Text = "Lỗi upload";
                            MessageBox.Show(this, "Lỗi đẩy ROM:\n" + ex.Message, "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
                        }));
                    }
                });
            }
        }

        private void DoDownload(bool convertToUpd)
        {
            CloudRomItem item = SelectedItem();
            if (item == null) return;

            using (SaveFileDialog sfd = new SaveFileDialog())
            {
                string safeName = Regex.Replace(item.Model ?? "Bluetrum_ROM", "[^a-zA-Z0-9._-]", "_");
                sfd.Title = convertToUpd ? "Tải ROM & xuất thẳng thành file nạp USB (.upd)" : "Lưu file ROM 1MB (.bin) từ Kho Chung";
                sfd.Filter = convertToUpd ? "Bluetrum USB Firmware (*.upd)|*.upd" : "Bluetrum ROM 1MB (*.bin)|*.bin";
                sfd.FileName = convertToUpd ? "JX5918.upd" : (safeName + ".bin");
                if (sfd.ShowDialog(this) != DialogResult.OK) return;

                btnDownloadBin.Enabled = btnDownloadUpd.Enabled = false;
                lblCount.Text = "Đang tải ROM...";
                ThreadPool.QueueUserWorkItem(_ => {
                    try
                    {
                        if (!convertToUpd)
                        {
                            BluetrumCloudRomHub.DownloadRom(item.Sha256, sfd.FileName);
                            if (!this.IsDisposed) this.BeginInvoke((Action)(() => {
                                btnDownloadBin.Enabled = btnDownloadUpd.Enabled = true;
                                lblCount.Text = string.Format("Tổng: {0} ROM", allItems.Count);
                                MessageBox.Show(this, "Tải ROM 1MB thành công (đã kiểm định SHA-256 100%)!\n\n" + sfd.FileName, "Tải Xong", MessageBoxButtons.OK, MessageBoxIcon.Information);
                            }));
                        }
                        else
                        {
                            string tmpBin = Path.Combine(Path.GetTempPath(), "smx_cloud_" + item.Sha256.Substring(0, 8) + ".bin");
                            try
                            {
                                BluetrumCloudRomHub.DownloadRom(item.Sha256, tmpBin);
                                string report;
                                BluetrumUartFlasher.ConvertRomBinToUpd(tmpBin, sfd.FileName, out report);
                                if (!this.IsDisposed) this.BeginInvoke((Action)(() => {
                                    btnDownloadBin.Enabled = btnDownloadUpd.Enabled = true;
                                    lblCount.Text = string.Format("Tổng: {0} ROM", allItems.Count);
                                    MessageBox.Show(this, report, "Tải & Convert .UPD Thành Công", MessageBoxButtons.OK, MessageBoxIcon.Information);
                                }));
                            }
                            finally { try { if (File.Exists(tmpBin)) File.Delete(tmpBin); } catch { } }
                        }
                    }
                    catch (Exception ex)
                    {
                        if (!this.IsDisposed) this.BeginInvoke((Action)(() => {
                            btnDownloadBin.Enabled = btnDownloadUpd.Enabled = true;
                            lblCount.Text = "Lỗi tải";
                            MessageBox.Show(this, "Lỗi tải ROM:\n" + ex.Message, "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
                        }));
                    }
                });
            }
        }

        private void DoDelete()
        {
            if (!isAdmin) return;
            CloudRomItem item = SelectedItem();
            if (item == null) return;
            if (MessageBox.Show(this, "ADMIN: Xóa bản ROM \"" + item.Model + "\" khỏi Kho Chung?", "Xác nhận xóa", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                return;
            try
            {
                BluetrumCloudRomHub.DeleteRom(item.Sha256);
                allItems.RemoveAll(x => string.Equals(x.Sha256, item.Sha256, StringComparison.OrdinalIgnoreCase));
                ApplyFilter();
                MessageBox.Show(this, "✔ Đã xóa bản ROM \"" + item.Model + "\" khỏi Kho Chung thành công!", "Đã Xóa", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Lỗi xóa ROM:\n" + ex.Message, "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }
    }
}
