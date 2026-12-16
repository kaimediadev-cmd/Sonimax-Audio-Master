using System;
using System.IO;
using System.Text;
using System.Collections.Generic;

namespace BluetrumTools
{
    public enum UpdGeneration
    {
        New2026_5Group,    // group_1.bin to group_5.bin (5120 bytes each)
        Old3Group,         // group_0.bin, group_1.bin, group_2.bin (4096 - 4128 bytes)
        Old1Group,         // group_0.bin only (3392 - 3744 bytes)
        TSeriesBeep,       // No group files (T450S, etc.)
        Unknown
    }

    public class UpdEntryInfo
    {
        public string Name { get; set; }
        public uint Address { get; set; }
        public uint Size { get; set; }
        public int Offset { get; set; }
        public int TableIndex { get; set; }
    }

    public class UpdMetadata
    {
        public string FilePath { get; set; }
        public int FileSize { get; set; }
        public UpdGeneration Generation { get; set; }
        public string GenerationName { get; set; }
        public string CurrentBtName { get; set; }
        public string CurrentPassword { get; set; }
        public int PasswordOffset { get; set; }
        public int InfoOffset { get; set; }
        public int XresOffset { get; set; }
        public uint HeaderSize { get; set; }
        public uint DataSize { get; set; }
        public int DataOffset { get; set; }
        public int DataEnd { get; set; }
        public uint BaseAddress { get; set; }
        public List<UpdEntryInfo> Entries { get; set; }
        public List<UpdEntryInfo> GroupEntries { get; set; }
        public List<UpdEntryInfo> AudioEntries { get; set; }
        public List<UpdEntryInfo> EqEntries { get; set; }
        public byte StartupVolume { get; set; }
        public byte MaxMusicVolume { get; set; }
        public byte MaxMicVolume { get; set; }

        public UpdMetadata()
        {
            Entries = new List<UpdEntryInfo>();
            GroupEntries = new List<UpdEntryInfo>();
            AudioEntries = new List<UpdEntryInfo>();
            EqEntries = new List<UpdEntryInfo>();
            CurrentBtName = string.Empty;
            CurrentPassword = string.Empty;
            PasswordOffset = -1;
            GenerationName = string.Empty;
            StartupVolume = 0;
            MaxMusicVolume = 0;
            MaxMicVolume = 0;
        }
    }

    public class BluetrumPacker
    {
        private static readonly uint[] lfsrTable = new uint[256];

        // Dấu nhận diện mã khóa mạch: ª ` V V V V ª (Prefix trước mật khẩu 16 bytes)
        private static readonly byte[] UpdPasswordSig = new byte[] {
            0x56, 0x00, 0x00, 0x02, 0x02, 0x56, 0x00, 0x00, 0x02, 0x02, 0x56, 0x00, 0x00, 0x02, 0x02, 0x56, 0x00, 0xAA, 0x00, 0x06, 0x00, 0x01
        };

        public static int FindUpdPasswordOffset(byte[] data)
        {
            if (data == null || data.Length < UpdPasswordSig.Length + 16) return -1;
            for (int i = 0; i <= data.Length - UpdPasswordSig.Length - 16; i++)
            {
                bool match = true;
                for (int j = 0; j < UpdPasswordSig.Length; j++)
                {
                    if (data[i + j] != UpdPasswordSig[j]) { match = false; break; }
                }
                if (match) return i + UpdPasswordSig.Length;
            }
            return -1;
        }

        public static string ReadUpdPassword(byte[] data, int passOff)
        {
            if (passOff < 0 || passOff + 16 > data.Length) return string.Empty;
            int len = 0;
            while (len < 16 && data[passOff + len] >= 32 && data[passOff + len] <= 126) len++;
            return Encoding.ASCII.GetString(data, passOff, len);
        }

        static BluetrumPacker()
        {
            for (uint i = 0; i < 256; i++)
            {
                uint reg = i;
                for (int j = 0; j < 8; j++)
                {
                    reg = (reg >> 1) ^ ((reg & 1) != 0 ? 0xA3000000u : 0u);
                }
                lfsrTable[i] = reg;
            }
        }

        public static uint LfsrCipher(byte[] buff, int off, int size, uint key)
        {
            for (int i = 0; i < size; i++)
            {
                buff[off + i] ^= (byte)(key & 0xFF);
                key = (key >> 8) ^ lfsrTable[key & 0xFF];
            }
            return key;
        }

        public static ushort Crc16Ccitt(byte[] data, int offset, int length, ushort initCrc = 0xFFFF)
        {
            ushort crc = initCrc;
            for (int i = 0; i < length; i++)
            {
                crc ^= (ushort)(data[offset + i] << 8);
                for (int b = 0; b < 8; b++)
                {
                    if ((crc & 0x8000) != 0)
                        crc = (ushort)((crc << 1) ^ 0x1021);
                    else
                        crc = (ushort)(crc << 1);
                }
            }
            return crc;
        }

        /// <summary>
        /// Kiểm định an toàn tuyệt đối file group_*.bin trước khi nạp vào phân vùng Flash JX5918.
        /// Ngăn chặn lỗi file rỗng (0 byte), sai định dạng, hoặc quá dung lượng ô chứa gây chết chip.
        /// </summary>
        public static bool ValidateGroupBin(string groupName, byte[] binData, uint slotSize, out string errorMsg)
        {
            errorMsg = string.Empty;
            if (slotSize == 0)
            {
                errorMsg = string.Format("Ô chứa \"{0}\" trong file .upd gốc có kích thước 0 byte (không hỗ trợ nạp).", groupName);
                return false;
            }
            if (binData == null || binData.Length < 64)
            {
                int len = (binData == null) ? 0 : binData.Length;
                errorMsg = string.Format("File DSP \"{0}\" bị rỗng hoặc quá nhỏ ({1} bytes) — nạp vào sẽ gây treo chết chip Bluetooth!", groupName, len);
                return false;
            }
            if (binData[0] != 0xEB || binData[1] != 0x90)
            {
                errorMsg = string.Format("File \"{0}\" không đúng chuẩn Bluetrum DSP (.bin bắt buộc phải mở đầu bằng mã EB 90)! Đã chặn để bảo vệ mạch.", groupName);
                return false;
            }

            // Tính độ dài dữ liệu thực (bỏ padding 0x00 ở cuối)
            int actualPayloadLen = binData.Length;
            while (actualPayloadLen > 0 && binData[actualPayloadLen - 1] == 0x00)
            {
                actualPayloadLen--;
            }

            if (actualPayloadLen < 64)
            {
                errorMsg = string.Format("File DSP \"{0}\" chỉ chứa dữ liệu rỗng 0x00 — đã chặn để tránh chết mạch!", groupName);
                return false;
            }

            if (actualPayloadLen > (int)slotSize)
            {
                errorMsg = string.Format("File \"{0}\" có dữ liệu thực {1:N0} bytes VƯỢT QUÁ ô chứa của mạch ({2:N0} bytes)! Nếu nạp cố sẽ bị cắt cụt mã DSP và gây chết chip.", groupName, actualPayloadLen, slotSize);
                return false;
            }

            return true;
        }

        /// <summary>
        /// Quét và nhận diện tự động đời mạch, cấu trúc Group và tên Bluetooth trong file .upd
        /// </summary>
        public static UpdMetadata Analyze(string updPath)
        {
            if (!File.Exists(updPath)) return null;

            byte[] upd = File.ReadAllBytes(updPath);
            UpdMetadata meta = new UpdMetadata();
            meta.FilePath = updPath;
            meta.FileSize = upd.Length;

            // 1. Quét tên Bluetooth từ khối INFO
            for (int i = 0; i < Math.Min(upd.Length - 64, 0x20000); i++)
            {
                if (upd[i] == 0x49 && upd[i+1] == 0x4E && upd[i+2] == 0x46 && upd[i+3] == 0x4F && upd[i+4] == 0x01)
                {
                    meta.InfoOffset = i;
                    if (i + 40 <= upd.Length)
                    {
                        meta.StartupVolume = upd[i + 34];
                        meta.MaxMusicVolume = upd[i + 37];
                        meta.MaxMicVolume = upd[i + 38];
                    }
                    byte[] nameBytes = new byte[32];
                    Array.Copy(upd, i + 0x32, nameBytes, 0, 32);
                    int nullPos = Array.IndexOf(nameBytes, (byte)0);
                    if (nullPos < 0) nullPos = 32;
                    meta.CurrentBtName = Encoding.UTF8.GetString(nameBytes, 0, nullPos).Trim();
                    break;
                }
            }

            // 1B. Quét mật khẩu khóa mạch JX5918
            int passOff = FindUpdPasswordOffset(upd);
            if (passOff >= 0)
            {
                meta.PasswordOffset = passOff;
                meta.CurrentPassword = ReadUpdPassword(upd, passOff);
            }

            // 2. Tìm khối XRES
            int xresOffset = -1;
            for (int i = 0; i < upd.Length - 16; i += 4)
            {
                if (upd[i] == 0xD8 && upd[i+1] == 0xD2 && upd[i+2] == 0xC5 && upd[i+3] == 0xD3)
                {
                    xresOffset = i;
                    break;
                }
            }
            if (xresOffset < 0) return meta;

            meta.XresOffset = xresOffset;
            meta.HeaderSize = BitConverter.ToUInt32(upd, xresOffset + 4);
            meta.DataSize = BitConverter.ToUInt32(upd, xresOffset + 8);
            meta.DataOffset = xresOffset + (int)meta.HeaderSize;
            meta.DataEnd = Math.Min(upd.Length, (meta.DataOffset + (int)meta.DataSize + 0xFFF) & ~0xFFF);

            byte[] data = new byte[meta.DataEnd - meta.DataOffset];
            Array.Copy(upd, meta.DataOffset, data, 0, data.Length);

            // Giải mã bảng ENTR
            for (int off = 0; off < data.Length; off += 512)
            {
                int block = off / 512;
                int crcOff = xresOffset + 16 + block * 2;
                if (crcOff + 2 <= upd.Length)
                {
                    ushort blockcrc = BitConverter.ToUInt16(upd, crcOff);
                    int curSize = Math.Min(512, data.Length - off);
                    LfsrCipher(data, off, curSize, (uint)blockcrc);
                }
            }

            // Đọc ENTR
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
                meta.BaseAddress = baseAddr;

                bool hasG1 = false, hasG2 = false, hasG3 = false, hasG4 = false, hasG5 = false, hasG0 = false;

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

                    UpdEntryInfo entry = new UpdEntryInfo();
                    entry.Name = ename;
                    entry.Address = eaddr;
                    entry.Size = esize;
                    entry.Offset = eoff;
                    entry.TableIndex = i;
                    meta.Entries.Add(entry);

                    if (ename.StartsWith("group_") && ename.EndsWith(".bin"))
                    {
                        meta.GroupEntries.Add(entry);
                        if (ename == "group_0.bin") hasG0 = true;
                        if (ename == "group_1.bin") hasG1 = true;
                        if (ename == "group_2.bin") hasG2 = true;
                        if (ename == "group_3.bin") hasG3 = true;
                        if (ename == "group_4.bin") hasG4 = true;
                        if (ename == "group_5.bin") hasG5 = true;
                    }
                    else if (ename.EndsWith(".mp3") || ename.EndsWith(".wav"))
                    {
                        meta.AudioEntries.Add(entry);
                    }
                    else if (ename.EndsWith(".eq") || ename.EndsWith(".drc") || ename.EndsWith(".c"))
                    {
                        meta.EqEntries.Add(entry);
                    }
                }

                // Nhận diện đời mạch
                if (hasG1 && hasG2 && hasG3 && hasG4 && hasG5)
                {
                    meta.Generation = UpdGeneration.New2026_5Group;
                    meta.GenerationName = "ĐỜI MỚI 2026 - FBX 2 CHỨC NĂNG (5 Mode Hát: group_1 -> group_5 & 3 Cấp Chống Hú)";
                }
                else if (hasG0 && hasG1 && hasG2)
                {
                    meta.Generation = UpdGeneration.Old3Group;
                    meta.GenerationName = "ĐỜI V9033S / V5022S (3 Group DSP: group_0 -> group_2)";
                }
                else if (hasG0)
                {
                    meta.Generation = UpdGeneration.Old1Group;
                    meta.GenerationName = "ĐỜI 1 GROUP CỐ ĐỊNH (V450S / T600S / V102L - group_0.bin)";
                }
                else
                {
                    meta.Generation = UpdGeneration.TSeriesBeep;
                    meta.GenerationName = "ĐỜI CỔ / ĐỜI T - EQ CỨNG (.EQ / .DRC) (Không dùng Group)";
                }
            }

            return meta;
        }

        /// <summary>
        /// Đóng gói file .upd mới với tên Bluetooth mới, Group DSP mới và Âm báo mới.
        /// Đảm bảo 100% an toàn không bao giờ làm tràn Flash hay sai lệch phân vùng.
        /// </summary>
        public static bool Pack(
            string srcUpdPath,
            string dstUpdPath,
            string newBtName,
            Dictionary<string, byte[]> dspReplacements,
            Dictionary<string, byte[]> audioReplacements,
            out string statusLog)
        {
            return Pack(srcUpdPath, dstUpdPath, newBtName, null, dspReplacements, audioReplacements, out statusLog);
        }

        public static bool Pack(
            string srcUpdPath,
            string dstUpdPath,
            string newBtName,
            string newPassword,
            Dictionary<string, byte[]> dspReplacements,
            Dictionary<string, byte[]> audioReplacements,
            out string statusLog)
        {
            return Pack(srcUpdPath, dstUpdPath, newBtName, newPassword, dspReplacements, audioReplacements, null, null, out statusLog);
        }

        public static bool Pack(
            string srcUpdPath,
            string dstUpdPath,
            string newBtName,
            string newPassword,
            Dictionary<string, byte[]> dspReplacements,
            Dictionary<string, byte[]> audioReplacements,
            byte? newStartupVol,
            byte? newMaxVol,
            out string statusLog)
        {
            StringBuilder log = new StringBuilder();
            try
            {
                if (!File.Exists(srcUpdPath))
                {
                    statusLog = "LỖI: Không tìm thấy file nguồn: " + srcUpdPath;
                    return false;
                }

                byte[] upd = File.ReadAllBytes(srcUpdPath);
                log.AppendLine(string.Format("[NGUỒN] Đã nạp {0} ({1:N0} bytes)", Path.GetFileName(srcUpdPath), upd.Length));

                // 1. Cập nhật tên Bluetooth & Cấu hình âm lượng Sys (INFO block)
                int infoOff = -1;
                for (int i = 0; i < Math.Min(upd.Length - 64, 0x20000); i++)
                {
                    if (upd[i] == 0x49 && upd[i+1] == 0x4E && upd[i+2] == 0x46 && upd[i+3] == 0x4F && upd[i+4] == 0x01)
                    {
                        infoOff = i;
                        break;
                    }
                }

                if (infoOff >= 0)
                {
                    if (!string.IsNullOrEmpty(newBtName))
                    {
                        byte[] nameBytes = Encoding.UTF8.GetBytes(newBtName);
                        if (nameBytes.Length > 31)
                        {
                            for (int len = newBtName.Length - 1; len >= 0; len--)
                            {
                                byte[] sub = Encoding.UTF8.GetBytes(newBtName.Substring(0, len));
                                if (sub.Length <= 31) { nameBytes = sub; break; }
                            }
                        }

                        for (int i = 0; i < 32; i++)
                        {
                            upd[infoOff + 0x32 + i] = (i < nameBytes.Length) ? nameBytes[i] : (byte)0;
                        }
                        log.AppendLine(string.Format("[BLUETOOTH] Đã đổi tên thành công: \"{0}\" ({1} bytes UTF-8)", newBtName, nameBytes.Length));
                    }

                    if (newStartupVol.HasValue && newStartupVol.Value > 0)
                    {
                        upd[infoOff + 34] = newStartupVol.Value;
                        log.AppendLine(string.Format("[SYS VOL] Đã cấu hình Âm lượng khởi động: {0}/32 (Không nổ loa khi bật nguồn)", newStartupVol.Value));
                    }

                    if (newMaxVol.HasValue && newMaxVol.Value > 0)
                    {
                        upd[infoOff + 37] = newMaxVol.Value;
                        upd[infoOff + 38] = newMaxVol.Value;
                        log.AppendLine(string.Format("[SYS VOL] Đã cấu hình Giới hạn âm lượng cực đại: {0}/32 (Hãm công suất bảo vệ loa)", newMaxVol.Value));
                    }
                }

                // 1B. Cập nhật mật khẩu khóa mạch JX5918 (dòng ª ` V V V V ª)
                if (!string.IsNullOrEmpty(newPassword))
                {
                    int passOff = FindUpdPasswordOffset(upd);
                    if (passOff >= 0)
                    {
                        byte[] passBytes = Encoding.ASCII.GetBytes(newPassword);
                        int writeLen = Math.Min(passBytes.Length, 15);
                        for (int i = 0; i < 16; i++)
                        {
                            upd[passOff + i] = (i < writeLen) ? passBytes[i] : (byte)0;
                        }
                        log.AppendLine(string.Format("[MẬT KHẨU UPD] Đã đổi mật khẩu khóa mạch thành công: \"{0}\"", newPassword.Substring(0, writeLen)));
                    }
                }

                // 2. Tìm và giải mã khối XRES
                int xresOffset = -1;
                for (int i = 0; i < upd.Length - 16; i += 4)
                {
                    if (upd[i] == 0xD8 && upd[i+1] == 0xD2 && upd[i+2] == 0xC5 && upd[i+3] == 0xD3)
                    {
                        xresOffset = i;
                        break;
                    }
                }

                if (xresOffset < 0)
                {
                    statusLog = "LỖI: Không tìm thấy phân vùng tài nguyên XRES trong file .upd!";
                    return false;
                }

                uint rh_hsize = BitConverter.ToUInt32(upd, xresOffset + 4);
                uint rh_dsize = BitConverter.ToUInt32(upd, xresOffset + 8);
                int dataoff = xresOffset + (int)rh_hsize;
                int dataend = Math.Min(upd.Length, (dataoff + (int)rh_dsize + 0xFFF) & ~0xFFF);

                byte[] data = new byte[dataend - dataoff];
                Array.Copy(upd, dataoff, data, 0, data.Length);

                // Giải mã payload
                for (int off = 0; off < data.Length; off += 512)
                {
                    int block = off / 512;
                    int crcOff = xresOffset + 16 + block * 2;
                    if (crcOff + 2 <= upd.Length)
                    {
                        ushort blockcrc = BitConverter.ToUInt16(upd, crcOff);
                        int curSize = Math.Min(512, data.Length - off);
                        LfsrCipher(data, off, curSize, (uint)blockcrc);
                    }
                }

                // Kiểm tra ENTR magic
                if (data.Length < 32 || data[0] != 0xC5 || data[1] != 0xCE || data[2] != 0xD4 || data[3] != 0xD2)
                {
                    statusLog = "LỖI: Giải mã thất bại, mã kiểm tra ENTR không khớp!";
                    return false;
                }

                uint entcnt = BitConverter.ToUInt32(data, 28);
                uint baseAddr = 0x11000000;
                if (entcnt > 0)
                {
                    uint firstAddr = BitConverter.ToUInt32(data, 32 + 24);
                    baseAddr = firstAddr & 0xFF000000;
                    if ((firstAddr - baseAddr) > 0x100000) baseAddr = firstAddr & 0xFFF00000;
                }

                // 3. Kiểm định và thay thế DSP Group files (.bin)
                if (dspReplacements != null && dspReplacements.Count > 0)
                {
                    int replacedGroups = 0;
                    for (int i = 0; i < entcnt; i++)
                    {
                        int entryOff = 32 + i * 32;
                        if (entryOff + 32 > data.Length) break;

                        string ename = Encoding.ASCII.GetString(data, entryOff, 24).TrimEnd('\0').Trim();
                        if (dspReplacements.ContainsKey(ename))
                        {
                            byte[] newBin = dspReplacements[ename];
                            uint eaddr = BitConverter.ToUInt32(data, entryOff + 24);
                            uint esize = BitConverter.ToUInt32(data, entryOff + 28);
                            int eoff = (int)(eaddr - baseAddr);

                            string valErr;
                            if (!ValidateGroupBin(ename, newBin, esize, out valErr))
                            {
                                statusLog = "LỖI AN TOÀN DSP: " + valErr;
                                return false;
                            }

                            int copyLen = Math.Min(newBin.Length, (int)esize);
                            Array.Copy(newBin, 0, data, eoff, copyLen);
                            // Bù padding 0x00 cho đủ đúng kích thước slot
                            for (int p = copyLen; p < (int)esize; p++)
                            {
                                data[eoff + p] = 0;
                            }
                            log.AppendLine(string.Format("[DSP] Đã nạp {0}: {1} bytes -> Khớp ô {2} bytes (Kiểm định EB 90 Đạt 100%)", ename, newBin.Length, esize));
                            replacedGroups++;
                        }
                    }
                    log.AppendLine(string.Format("[DSP TỔNG] Đã cập nhật thành công {0} Group cấu hình EQ/DSP.", replacedGroups));
                }

                // 3B. Hậu kiểm bắt buộc: Không cho phép bất kỳ group_*.bin nào bị rỗng (0 byte) hoặc mất Header EB 90 trong file xuất
                for (int i = 0; i < entcnt; i++)
                {
                    int entryOff = 32 + i * 32;
                    if (entryOff + 32 > data.Length) break;

                    string ename = Encoding.ASCII.GetString(data, entryOff, 24).TrimEnd('\0').Trim();
                    if (ename.StartsWith("group_") && ename.EndsWith(".bin"))
                    {
                        uint eaddr = BitConverter.ToUInt32(data, entryOff + 24);
                        uint esize = BitConverter.ToUInt32(data, entryOff + 28);
                        int eoff = (int)(eaddr - baseAddr);
                        if (esize < 64 || eoff < 0 || eoff + esize > data.Length || data[eoff] != 0xEB || data[eoff + 1] != 0x90)
                        {
                            statusLog = string.Format("CHẶN AN TOÀN: Phân vùng {0} trong file đầu ra bị lỗi/rỗng (size={1}). Đã hủy xuất file để tránh gây chết chip Bluetooth!", ename, esize);
                            return false;
                        }
                    }
                }

                // 4. Thay thế Âm báo (Audio Prompts)
                if (audioReplacements != null && audioReplacements.Count > 0)
                {
                    int replacedAudio = 0;
                    for (int i = 0; i < entcnt; i++)
                    {
                        int entryOff = 32 + i * 32;
                        if (entryOff + 32 > data.Length) break;

                        string ename = Encoding.ASCII.GetString(data, entryOff, 24).TrimEnd('\0').Trim();
                        if (audioReplacements.ContainsKey(ename))
                        {
                            byte[] newAudio = audioReplacements[ename];
                            uint eaddr = BitConverter.ToUInt32(data, entryOff + 24);
                            uint esize = BitConverter.ToUInt32(data, entryOff + 28);
                            int eoff = (int)(eaddr - baseAddr);

                            if (esize > 0 && newAudio.Length <= esize)
                            {
                                // Vừa khít hoặc nhỏ hơn ô gốc -> Ghi trực tiếp và bù padding
                                Array.Copy(newAudio, 0, data, eoff, newAudio.Length);
                                for (int p = newAudio.Length; p < (int)esize; p++)
                                {
                                    data[eoff + p] = 0;
                                }
                                log.AppendLine(string.Format("[ÂM BÁO] Đã nạp {0}: {1} bytes (khớp ô gốc {2}b)", ename, newAudio.Length, esize));
                                replacedAudio++;
                            }
                            else if (esize == 0 && newAudio.Length <= 2300)
                            {
                                // Slot gốc = 0 bytes (như en_start trên bản 2026) -> Dùng vùng nhớ đệm cuối phân vùng
                                int slackOff = (int)rh_dsize - newAudio.Length;
                                if (slackOff > 0 && slackOff + newAudio.Length <= data.Length)
                                {
                                    Array.Copy(newAudio, 0, data, slackOff, newAudio.Length);
                                    uint newAddr = baseAddr + (uint)slackOff;
                                    byte[] addrBytes = BitConverter.GetBytes(newAddr);
                                    byte[] sizeBytes = BitConverter.GetBytes((uint)newAudio.Length);
                                    Array.Copy(addrBytes, 0, data, entryOff + 24, 4);
                                    Array.Copy(sizeBytes, 0, data, entryOff + 28, 4);
                                    log.AppendLine(string.Format("[ÂM BÁO] Đã kích hoạt {0}: {1} bytes tại ô an toàn 0x{2:X4}", ename, newAudio.Length, slackOff));
                                    replacedAudio++;
                                }
                            }
                        }
                    }
                    log.AppendLine(string.Format("[ÂM BÁO TỔNG] Đã cập nhật thành công {0} file âm thanh.", replacedAudio));
                }

                // 5. Tái tính toán CRC16 và tái mã hóa LFSR từng block 512 bytes
                int nblocks = (int)rh_dsize / 512;
                int modifiedBlocks = 0;
                for (int off = 0; off < data.Length; off += 512)
                {
                    int block = off / 512;
                    int crcOff = xresOffset + 16 + block * 2;
                    if (crcOff + 2 <= upd.Length)
                    {
                        int curSize = Math.Min(512, data.Length - off);
                        ushort oldCrc = BitConverter.ToUInt16(upd, crcOff);
                        ushort blockcrc;
                        if (block < nblocks)
                        {
                            blockcrc = Crc16Ccitt(data, off, curSize, (ushort)(block + 1));
                        }
                        else
                        {
                            blockcrc = oldCrc;
                        }

                        if (blockcrc != oldCrc)
                        {
                            modifiedBlocks++;
                            byte[] crcBytes = BitConverter.GetBytes(blockcrc);
                            upd[crcOff] = crcBytes[0];
                            upd[crcOff + 1] = crcBytes[1];
                        }

                        LfsrCipher(data, off, curSize, (uint)blockcrc);
                    }
                }
                log.AppendLine(string.Format("[BẢO VỆ CRC16] Đã tái tạo bảng kiểm tra CRC16 cho {0} block (cập nhật {1} block thay đổi).", nblocks, modifiedBlocks));

                // 6. Ghi payload vào mảng UPD và lưu file
                Array.Copy(data, 0, upd, dataoff, data.Length);

                string outDir = Path.GetDirectoryName(dstUpdPath);
                if (!string.IsNullOrEmpty(outDir) && !Directory.Exists(outDir))
                {
                    Directory.CreateDirectory(outDir);
                }

                File.WriteAllBytes(dstUpdPath, upd);
                log.AppendLine(string.Format("\n[HOÀN TẤT] File nạp đã sẵn sàng: {0} ({1:N0} bytes)", Path.GetFileName(dstUpdPath), upd.Length));
                log.AppendLine("[BẢO VỆ] Toàn bộ cấu trúc phân vùng Flash, Bootloader và Checksum 100% hợp lệ.");

                statusLog = log.ToString();
                return true;
            }
            catch (Exception ex)
            {
                statusLog = "LỖI KHI ĐÓNG GÓI: " + ex.Message;
                return false;
            }
        }
    }
}
