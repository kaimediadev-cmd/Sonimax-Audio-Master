using System;
using System.IO;
using System.IO.Ports;
using System.IO.Compression;
using System.Text;
using System.Threading;
using System.Drawing;
using System.Windows.Forms;
using System.Collections.Generic;
using System.Diagnostics;
using Microsoft.Win32;

namespace BluetrumTools
{
    public class BluetrumChipInfo
    {
        public string ChipIdText { get; set; }
        public byte[] ChipIdRaw { get; set; }
        public bool IsCrwn { get; set; }
        public uint LoadAddress { get; set; }
        public uint InitCommKey { get; set; }
        public uint NewCommKey { get; set; }
        public uint CodeKey { get; set; }
        public uint FlashDeviceId { get; set; }
        public int FlashSize { get; set; }
    }

    public static class BluetrumUartFlasher
    {
        private static readonly byte[] SYNC_TOKEN  = new byte[] { 0xA5, 0x96, 0x87, 0x5A };
        private static readonly byte[] SYNC_RESP   = new byte[] { 0x5A, 0x69, 0x78, 0xA5 };
        private static readonly byte[] RESET_TOKEN = new byte[] { 0xF5, 0xA0 };

        private const byte RESP_ACK     = 0x1E;
        private const byte RESP_NAK     = 0x2D;
        private const byte RESP_NYET    = 0x3C;
        private const byte DATA_TOKEN   = 0x4B;
        private const byte DATA_REQUEST = 0xB4;
        private const byte PING_TOKEN   = 0xC3;

        // Bootloader commands
        private const byte CMD_IFACE_PARAM     = 0x50;
        private const byte CMD_AUTHORIZE       = 0x55;
        private const byte CMD_MEM_WRITE       = 0x57;
        private const byte CMD_SET_CMD_HANDLER = 0x58;
        private const byte CMD_GET_INFO        = 0x5A;
        private const byte CMD_REBOOT          = 0x5E;

        // PRAO blob commands
        private const byte PRAO_INIT      = 0x00;
        private const byte PRAO_DEV_READ  = 0x01;
        private const byte PRAO_DEV_WRITE = 0x02;
        private const byte PRAO_DEV_ERASE = 0x03;

        // CRWN (AB530x) blob commands
        private const byte CRWN_INIT      = 0x00;
        private const byte CRWN_DEV_READ  = 0x28;
        private const byte CRWN_DEV_WRITE = 0x2A;
        private const byte CRWN_DEV_ERASE = 0x2F;
        private const byte CRWN_GET_INFO  = 0x25;

        private const string PRAO_BLOB_B64 = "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";
        private const string CRWN_BLOB_B64 = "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";

        public static ushort AbCrc16(byte[] data, int offset, int length, ushort init)
        {
            ushort crc = init;
            for (int i = 0; i < length; i++)
            {
                crc ^= (ushort)(data[offset + i] << 8);
                for (int b = 0; b < 8; b++)
                {
                    if ((crc & 0x8000) != 0) crc = (ushort)((crc << 1) ^ 0x1021);
                    else crc <<= 1;
                }
            }
            return crc;
        }

        public static ushort AbCrc16(byte[] data)
        {
            return AbCrc16(data, 0, data.Length, 0xFFFF);
        }

        public static uint AbCalcKey(uint key)
        {
            uint k1 = key ^ 0x5555AAAAu;
            byte[] b1 = BitConverter.GetBytes(k1);
            ushort c1 = AbCrc16(b1, 0, 4, 0xFFFF);

            uint k2 = k1 ^ 0xFFFFFFFFu;
            byte[] b2 = BitConverter.GetBytes(k2);
            ushort c2 = AbCrc16(b2, 0, 4, 0xFFFF);

            return ((uint)c1 << 16) | c2;
        }

        private static byte[] MakeCb(byte cmd, uint arg1, byte arg2, ushort arg3)
        {
            byte[] cb = new byte[8];
            cb[0] = cmd;
            cb[1] = (byte)((arg1 >> 24) & 0xFF);
            cb[2] = (byte)((arg1 >> 16) & 0xFF);
            cb[3] = (byte)((arg1 >> 8) & 0xFF);
            cb[4] = (byte)(arg1 & 0xFF);
            cb[5] = arg2;
            cb[6] = (byte)((arg3 >> 8) & 0xFF);
            cb[7] = (byte)(arg3 & 0xFF);
            return cb;
        }

        private static byte[] PatchCrwnBlob(byte[] raw)
        {
            byte[] b = new byte[raw.Length];
            Array.Copy(raw, b, raw.Length);
            ApplyPatch(b, 0x0B3C, new byte[] { 0x63, 0xEE, 0x2A, 0x01 }, new byte[] { 0x13, 0x00, 0x00, 0x00 }, "P3");
            ApplyPatch(b, 0x04D6, new byte[] { 0x93, 0x87, 0xC7, 0xE3 }, new byte[] { 0x93, 0x87, 0x67, 0x2D }, "P4a");
            ApplyPatch(b, 0x04EA, new byte[] { 0x93, 0x87, 0xC7, 0xE3 }, new byte[] { 0x93, 0x87, 0x67, 0x26 }, "P4b");
            ApplyPatch(b, 0x0C40, new byte[] { 0xB9, 0xC3 },             new byte[] { 0x01, 0x00 },             "P5");
            ApplyPatch(b, 0x0C42, new byte[] { 0x83, 0x27, 0x8A, 0x00 }, new byte[] { 0x83, 0x27, 0x0A, 0x01 }, "P6");
            ApplyPatch(b, 0x0BB8, new byte[] { 0x99, 0xC7 },             new byte[] { 0x01, 0x00 },             "P7");
            ApplyPatch(b, 0x0C4E, new byte[] { 0x13, 0x05, 0x8C, 0x2B }, new byte[] { 0x13, 0x05, 0x80, 0x0D }, "P8");
            return b;
        }

        private static void ApplyPatch(byte[] b, int off, byte[] exp, byte[] rep, string name)
        {
            for (int i = 0; i < exp.Length; i++)
            {
                if (b[off + i] != exp[i])
                    throw new Exception("CRWN blob patch mismatch at " + name);
            }
            Array.Copy(rep, 0, b, off, rep.Length);
        }

        public static string[] ListAvailablePorts()
        {
            string[] names = SerialPort.GetPortNames();
            Array.Sort(names, (a, b) => {
                int na = 0, nb = 0;
                int.TryParse(a.Replace("COM", ""), out na);
                int.TryParse(b.Replace("COM", ""), out nb);
                return na.CompareTo(nb);
            });
            return names;
        }

        public static bool TestLoopback(string portName, out string detail)
        {
            try
            {
                using (SerialPort sp = new SerialPort(portName, 115200, Parity.None, 8, StopBits.One))
                {
                    sp.ReadTimeout = 250;
                    sp.WriteTimeout = 500;
                    sp.Open();
                    sp.DiscardInBuffer();
                    byte[] probe = Encoding.ASCII.GetBytes("SONIMAX_OK");
                    sp.Write(probe, 0, probe.Length);
                    Thread.Sleep(60);
                    byte[] rx = new byte[32];
                    int got = 0;
                    while (sp.BytesToRead > 0 && got < rx.Length)
                    {
                        got += sp.Read(rx, got, rx.Length - got);
                    }
                    string rxStr = Encoding.ASCII.GetString(rx, 0, got);
                    if (rxStr == "SONIMAX_OK")
                    {
                        detail = "CHUẨN 100%! Nhận lại nguyên vẹn: \"" + rxStr + "\" (Cầu trở TXD-RXD thông tốt).";
                        return true;
                    }
                    detail = (got == 0)
                        ? "KHÔNG CÓ PHẢN HỒI (0 byte). Kiểm tra lại điện trở 200-330 Ohm nối cầu giữa TXD và RXD!"
                        : "Phản hồi bị sai/nhiễu (" + got + " byte): \"" + rxStr + "\". Kiểm tra lại dây hoặc hạ trở xuống 200-330 Ohm.";
                    return false;
                }
            }
            catch (Exception ex)
            {
                detail = "Lỗi mở cổng " + portName + ": " + ex.Message;
                return false;
            }
        }

        private class UartSession : IDisposable
        {
            public SerialPort Port;
            public bool HasEcho;
            public byte Counter;
            public bool PingBeforeSend;

            public UartSession(string portName, int initBaud)
            {
                Port = new SerialPort(portName, initBaud, Parity.None, 8, StopBits.One);
                Port.ReadTimeout = 100;
                Port.WriteTimeout = 1000;
                Port.Open();
                Counter = 0;
                PingBeforeSend = false;
            }

            public void Dispose()
            {
                if (Port != null)
                {
                    try { if (Port.IsOpen) Port.Close(); } catch { }
                    try { Port.Dispose(); } catch { }
                }
            }

            public byte[] ReadExact(int count, int timeoutMs)
            {
                byte[] buf = new byte[count];
                int got = 0;
                Stopwatch sw = Stopwatch.StartNew();
                while (got < count)
                {
                    int avail = Port.BytesToRead;
                    if (avail > 0)
                    {
                        int n = Port.Read(buf, got, Math.Min(avail, count - got));
                        got += n;
                    }
                    else
                    {
                        if (sw.ElapsedMilliseconds >= timeoutMs)
                            throw new TimeoutException("Timeout reading " + count + " bytes (got " + got + ")");
                        Thread.Sleep(1);
                    }
                }
                return buf;
            }

            public void PortWrite(byte[] data)
            {
                Port.Write(data, 0, data.Length);
                if (HasEcho)
                {
                    try { ReadExact(data.Length, 150); } catch { }
                }
            }

            public void SendReset(bool hard)
            {
                if (!hard)
                {
                    PortWrite(RESET_TOKEN);
                }
                else
                {
                    byte[] pkt = new byte[6];
                    Array.Copy(RESET_TOKEN, 0, pkt, 0, 2);
                    Array.Copy(SYNC_TOKEN, 0, pkt, 2, 4);
                    PortWrite(pkt);
                }
                Counter = 0;
                PingBeforeSend = false;
            }

            private byte[] MakeTokenPacket(byte token)
            {
                Counter = (byte)((Counter + 1) & 0xFF);
                return new byte[] { token, Counter };
            }

            private byte RecvTokenPacket()
            {
                byte[] recv = ReadExact(2, 200);
                if (recv[1] != Counter)
                    throw new Exception(string.Format("Counter mismatch: got {0}, expected {1}", recv[1], Counter));
                return recv[0];
            }

            private byte[] MakeDataPayload(byte[] data)
            {
                ushort crc = AbCrc16(data);
                byte[] res = new byte[2 + data.Length + 2];
                res[0] = (byte)(data.Length & 0xFF);
                res[1] = (byte)((data.Length >> 8) & 0xFF);
                Array.Copy(data, 0, res, 2, data.Length);
                res[2 + data.Length] = (byte)(crc & 0xFF);
                res[3 + data.Length] = (byte)((crc >> 8) & 0xFF);
                return res;
            }

            private byte[] RecvDataPayload()
            {
                byte[] szB = ReadExact(2, 250);
                int sz = szB[0] | (szB[1] << 8);
                byte[] data = ReadExact(sz, 1000);
                byte[] crcB = ReadExact(2, 250);
                ushort crc = (ushort)(crcB[0] | (crcB[1] << 8));
                if (AbCrc16(data) != crc)
                    throw new Exception("Data packet CRC mismatch");
                return data;
            }

            public void SendPacket(byte[] data)
            {
                byte[] payload = MakeDataPayload(data);
                bool doPing = PingBeforeSend;
                int outerLoops = 0;

                while (true)
                {
                    if (++outerLoops > 200) throw new TimeoutException("SendPacket loop exceeded");
                    byte[] packet;
                    if (doPing)
                    {
                        packet = MakeTokenPacket(PING_TOKEN);
                    }
                    else
                    {
                        byte[] tok = MakeTokenPacket(DATA_TOKEN);
                        packet = new byte[2 + payload.Length];
                        packet[0] = tok[0];
                        packet[1] = tok[1];
                        Array.Copy(payload, 0, packet, 2, payload.Length);
                    }

                    byte resp = 0;
                    int tries = 0;
                    while (true)
                    {
                        PortWrite(packet);
                        try
                        {
                            resp = RecvTokenPacket();
                            break;
                        }
                        catch (TimeoutException)
                        {
                            if (tries > 10) throw new TimeoutException("Chip không phản hồi gói lệnh (kiểm tra trở 200-330 Ohm).");
                            tries++;
                        }
                    }

                    if (doPing)
                    {
                        if (resp == RESP_ACK) { doPing = false; }
                        else if (resp == RESP_NAK) { Thread.Sleep(2); }
                        else throw new Exception(string.Format("Ping unexpected token 0x{0:X2}", resp));
                    }
                    else
                    {
                        if (resp == RESP_ACK) { PingBeforeSend = false; return; }
                        else if (resp == RESP_NYET) { PingBeforeSend = true; return; }
                        else if (resp == RESP_NAK) { doPing = true; }
                        else throw new Exception(string.Format("Tx unexpected token 0x{0:X2}", resp));
                    }
                }
            }

            public byte[] RecvPacket()
            {
                byte[] req = MakeTokenPacket(DATA_REQUEST);
                int tries = 0;
                while (true)
                {
                    PortWrite(req);
                    byte resp;
                    try
                    {
                        resp = RecvTokenPacket();
                    }
                    catch (TimeoutException)
                    {
                        if (tries > 10) throw new TimeoutException("Không nhận được dữ liệu từ chip.");
                        tries++;
                        continue;
                    }

                    if (resp == DATA_TOKEN)
                    {
                        try
                        {
                            return RecvDataPayload();
                        }
                        catch
                        {
                            if (tries > 10) throw;
                            tries++;
                            continue;
                        }
                    }
                    else if (resp == RESP_NAK)
                    {
                        Thread.Sleep(2);
                        continue;
                    }
                    else
                    {
                        throw new Exception(string.Format("Rx unexpected token 0x{0:X2}", resp));
                    }
                }
            }

            public byte[] ExecCmd(byte[] cb, byte[] send, int recvLen, int switchBaud)
            {
                SendPacket(cb);
                if (switchBaud > 0)
                {
                    Port.BaudRate = switchBaud;
                }

                if (send != null)
                {
                    int sent = 0;
                    while (sent < send.Length)
                    {
                        int n = Math.Min(send.Length - sent, 512);
                        byte[] chunk = new byte[n];
                        Array.Copy(send, sent, chunk, 0, n);
                        SendPacket(chunk);
                        sent += n;
                    }
                    return null;
                }
                else if (recvLen > 0)
                {
                    using (MemoryStream ms = new MemoryStream())
                    {
                        while (ms.Length < recvLen)
                        {
                            int need = Math.Min(recvLen - (int)ms.Length, 512);
                            byte[] blk = RecvPacket();
                            ms.Write(blk, 0, blk.Length);
                            if (blk.Length != need) break;
                        }
                        return ms.ToArray();
                    }
                }
                return null;
            }
        }

        private static BluetrumChipInfo HandshakeAndLoadBlob(
            UartSession sess, int targetBaud,
            Action<string> log, Func<bool> isCancelled)
        {
            // 1. Auto-detect loopback
            sess.Port.BaudRate = 115200;
            sess.Port.DiscardInBuffer();
            sess.Port.Write(new byte[] { 0xFF }, 0, 1);
            Thread.Sleep(10);
            bool loopback = (sess.Port.BytesToRead >= 1 && sess.Port.ReadByte() == 0xFF);
            sess.Port.DiscardInBuffer();
            sess.HasEcho = loopback;
            log(loopback ? "-> Phát hiện mạch nạp 1 dây (Loopback Echo = ON)." : "-> Chế độ Half-Duplex (Echo = OFF).");

            // 2. Sync loop
            log("-> Đang chờ bắt tay BootROM... HÃY BẬT NGUỒN MẠCH LOA NGAY!");
            bool synced = false;
            int num = 0;
            int turn = 0;
            while (!synced)
            {
                if (isCancelled != null && isCancelled())
                    throw new OperationCanceledException("Người dùng đã hủy thao tác.");

                if (num < 10)
                {
                    sess.Port.DiscardInBuffer();
                    sess.Port.Write(SYNC_TOKEN, 0, 4);
                    Stopwatch sw = Stopwatch.StartNew();
                    byte[] ring = new byte[4];
                    int rpos = 0;
                    while (!synced && sw.ElapsedMilliseconds < 25)
                    {
                        while (sess.Port.BytesToRead > 0)
                        {
                            int b = sess.Port.ReadByte();
                            if (rpos < 4) { ring[rpos++] = (byte)b; }
                            else
                            {
                                ring[0] = ring[1]; ring[1] = ring[2]; ring[2] = ring[3]; ring[3] = (byte)b;
                            }
                            if (rpos == 4 && ring[0] == SYNC_RESP[0] && ring[1] == SYNC_RESP[1] && ring[2] == SYNC_RESP[2] && ring[3] == SYNC_RESP[3])
                            {
                                synced = true;
                                break;
                            }
                        }
                        if (!synced) Thread.Sleep(1);
                    }
                    num++;
                }
                else
                {
                    if (turn == 0)
                    {
                        sess.Port.BaudRate = 115200;
                        sess.SendReset(true);
                        turn = 1;
                    }
                    else
                    {
                        sess.Port.BaudRate = targetBaud;
                        sess.SendReset(true);
                        sess.Port.BaudRate = 115200;
                        turn = 0;
                    }
                    num = 0;
                }
            }

            sess.Port.DiscardInBuffer();
            log("-> Bắt tay BootROM thành công (SYNC DONE)!");

            // 3. GET_INFO
            byte[] respInfo = sess.ExecCmd(MakeCb(CMD_GET_INFO, 0x5259414Eu, 0, 0x67CA), null, 24, 0);
            if (respInfo == null || respInfo.Length < 20)
                throw new Exception("Phản hồi GET_INFO không hợp lệ.");

            BluetrumChipInfo info = new BluetrumChipInfo();
            info.ChipIdRaw = new byte[12];
            Array.Copy(respInfo, 0, info.ChipIdRaw, 0, 12);
            info.ChipIdText = Encoding.ASCII.GetString(info.ChipIdRaw).TrimEnd('\0', '\x01');
            info.IsCrwn = info.ChipIdText.IndexOf("CRWN", StringComparison.OrdinalIgnoreCase) >= 0;
            info.LoadAddress = ReadBE32(respInfo, 12);
            info.InitCommKey = ReadBE32(respInfo, 16);

            log(string.Format("   Chip ID       : {0} ({1})", info.ChipIdText, info.IsCrwn ? "Họ CRWN / AB530x" : "Họ PRAO / AB560x"));
            log(string.Format("   Load Address  : 0x{0:X8}", info.LoadAddress));
            log(string.Format("   Init CommKey  : 0x{0:X8}", info.InitCommKey));

            // 4. AUTHORIZE
            byte[] respAuth = sess.ExecCmd(MakeCb(CMD_AUTHORIZE, AbCalcKey(info.InitCommKey), 0, 0), null, 4, 0);
            info.NewCommKey = ReadBE32(respAuth, 0);
            log(string.Format("   New CommKey   : 0x{0:X8}", info.NewCommKey));

            // 5. Switch baud if requested
            if (targetBaud != 115200)
            {
                log("-> Đang chuyển tốc độ sang " + targetBaud + " baud...");
                sess.ExecCmd(MakeCb(CMD_IFACE_PARAM, 0, 0xF0, 0), null, 2, 0);
                sess.ExecCmd(MakeCb(CMD_IFACE_PARAM, (uint)targetBaud, 0x02, 0), null, 2, targetBaud);
            }

            // 6. Upload RAM blob
            byte[] rawBlob = info.IsCrwn
                ? PatchCrwnBlob(Convert.FromBase64String(CRWN_BLOB_B64))
                : Convert.FromBase64String(PRAO_BLOB_B64);

            int alignedLen = ((rawBlob.Length + 511) / 512) * 512;
            byte[] paddedBlob = new byte[alignedLen];
            Array.Copy(rawBlob, 0, paddedBlob, 0, rawBlob.Length);
            if (!info.IsCrwn)
            {
                Array.Copy(info.ChipIdRaw, 0, paddedBlob, 4, 12);
                byte[] ifaceBytes = Encoding.ASCII.GetBytes("uart");
                Array.Copy(ifaceBytes, 0, paddedBlob, 16, 4);
                byte[] bsBytes = BitConverter.GetBytes((uint)512);
                Array.Copy(bsBytes, 0, paddedBlob, 20, 4);
            }

            log("-> Đang nạp RAM loader (" + alignedLen + " bytes)...");
            sess.ExecCmd(MakeCb(CMD_MEM_WRITE, info.LoadAddress, 0, (ushort)(alignedLen / 512)), paddedBlob, 0, 0);
            sess.ExecCmd(MakeCb(CMD_SET_CMD_HANDLER, info.LoadAddress, 0, 0), null, 0, 0);

            // 7. Blob INIT & Flash info
            if (info.IsCrwn)
            {
                byte[] initResp = sess.ExecCmd(MakeCb(CRWN_INIT, 0, 0, 0), null, 4, 0);
                byte density = (initResp.Length >= 3 && initResp[2] != 0) ? initResp[2] : (initResp.Length >= 2 ? initResp[1] : (byte)0);
                info.FlashSize = (density > 0) ? (1 << (density + 6)) : 0x100000;

                byte[] rawCk = sess.ExecCmd(MakeCb(CRWN_DEV_READ, 0x1FCu, 0, 1), null, 512, 0);
                ushort val = (ushort)(rawCk[0] | (rawCk[1] << 8));
                info.CodeKey = ((uint)(~val & 0xFFFF) ^ ((uint)val << 16) ^ 0x594B5048u);

                try
                {
                    byte[] r25 = sess.ExecCmd(MakeCb(CRWN_GET_INFO, 0, 0, 0), null, 16, 0);
                    if (r25 != null && r25.Length >= 16)
                        info.FlashDeviceId = ReadBE32(r25, 12) & 0xFFFFFFu;
                }
                catch { }
            }
            else
            {
                byte[] initResp = sess.ExecCmd(MakeCb(PRAO_INIT, 0, 0, 0), null, 48, 0);
                info.CodeKey = BitConverter.ToUInt32(initResp, 0);
                info.FlashDeviceId = BitConverter.ToUInt32(initResp, 4);
                int density = (int)(info.FlashDeviceId & 0xFF);
                info.FlashSize = (density >= 0x10 && density <= 0x18) ? (1 << density) : 0x80000;
            }

            log(string.Format("   Code Key      : >>>> {0:X8} <<<<", info.CodeKey));
            log(string.Format("   Flash ID      : {0:X6}", info.FlashDeviceId));
            log(string.Format("   Dung lượng    : {0:N0} bytes ({1:F2} MB)", info.FlashSize, info.FlashSize / 1048576.0));
            return info;
        }

        private static uint ReadBE32(byte[] buf, int off)
        {
            return ((uint)buf[off] << 24) | ((uint)buf[off + 1] << 16) | ((uint)buf[off + 2] << 8) | buf[off + 3];
        }

        public static BluetrumChipInfo IdentifyChip(
            string portName, int baud, bool rebootAfter,
            Action<string> log, Func<bool> isCancelled)
        {
            using (UartSession sess = new UartSession(portName, 115200))
            {
                BluetrumChipInfo info = HandshakeAndLoadBlob(sess, baud, log, isCancelled);
                if (rebootAfter)
                {
                    try { sess.ExecCmd(MakeCb(CMD_REBOOT, 0, 0, 0), null, 0, 0); } catch { }
                }
                return info;
            }
        }

        public static BluetrumChipInfo ReadFullFlash(
            string portName, int baud, string outputBinPath, bool rebootAfter,
            Action<string> log, Action<int, string> onProgress, Func<bool> isCancelled)
        {
            using (UartSession sess = new UartSession(portName, 115200))
            {
                BluetrumChipInfo info = HandshakeAndLoadBlob(sess, baud, log, isCancelled);
                int total = info.FlashSize;
                int ioSize = Math.Min(0x2800, Math.Max(512, ((total / 100) / 512) * 512)); // ~10KB chunks
                if (ioSize < 512) ioSize = 512;

                log(string.Format("-> Bắt đầu hút {0:N0} bytes ra file \"{1}\"...", total, Path.GetFileName(outputBinPath)));
                Stopwatch sw = Stopwatch.StartNew();

                using (FileStream fs = new FileStream(outputBinPath, FileMode.Create, FileAccess.Write))
                {
                    int done = 0;
                    while (done < total)
                    {
                        if (isCancelled != null && isCancelled())
                            throw new OperationCanceledException("Đã hủy hút ROM.");

                        int n = Math.Min(ioSize, total - done);
                        ushort a3 = info.IsCrwn ? (ushort)(n / 512) : (ushort)n;
                        byte cmd = info.IsCrwn ? CRWN_DEV_READ : PRAO_DEV_READ;
                        byte[] chunk = sess.ExecCmd(MakeCb(cmd, (uint)done, 0, a3), null, n, 0);
                        fs.Write(chunk, 0, chunk.Length);
                        done += chunk.Length;

                        double sec = Math.Max(0.1, sw.Elapsed.TotalSeconds);
                        double kbps = (done / 1024.0) / sec;
                        int pct = (int)((done * 100L) / total);
                        if (onProgress != null)
                            onProgress(pct, string.Format("Đang hút ROM: {0}% ({1:N0}/{2:N0} B • {3:F1} KB/s)", pct, done, total, kbps));
                    }
                }

                // Auto-save info txt alongside .bin
                try
                {
                    string infoTxt = Path.ChangeExtension(outputBinPath, ".txt");
                    File.WriteAllText(infoTxt, string.Format(
                        "=== THÔNG TIN ROM BLUETRUM (SONIMAX AUDIO MASTER) ===\r\n" +
                        "Ngày hút        : {0:yyyy-MM-dd HH:mm:ss}\r\n" +
                        "File ROM        : {1}\r\n" +
                        "Chip ID         : {2}\r\n" +
                        "Code Key        : {3:X8}\r\n" +
                        "Flash Device ID : {4:X6}\r\n" +
                        "Dung lượng      : {5:N0} bytes\r\n",
                        DateTime.Now, Path.GetFileName(outputBinPath), info.ChipIdText, info.CodeKey, info.FlashDeviceId, info.FlashSize), Encoding.UTF8);
                }
                catch { }

                if (rebootAfter)
                {
                    log("-> Khởi động lại mạch loa...");
                    try { sess.ExecCmd(MakeCb(CMD_REBOOT, 0, 0, 0), null, 0, 0); } catch { }
                }

                log(string.Format("✔ HÚT ROM THÀNH CÔNG 100%! Thời gian: {0:F1}s", sw.Elapsed.TotalSeconds));
                return info;
            }
        }


        private const string CRWN_UPD_STUB_GZ_B64 = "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";

        private static byte[] LoadDefaultCrwnUpdStub()
        {
            byte[] gz = Convert.FromBase64String(CRWN_UPD_STUB_GZ_B64);
            using (MemoryStream msIn = new MemoryStream(gz))
            using (GZipStream gzs = new GZipStream(msIn, CompressionMode.Decompress))
            using (MemoryStream msOut = new MemoryStream())
            {
                byte[] buf = new byte[4096];
                int n;
                while ((n = gzs.Read(buf, 0, buf.Length)) > 0) msOut.Write(buf, 0, n);
                return msOut.ToArray();
            }
        }

        public static bool ConvertRomBinToUpd(string romBinPath, string outUpdPath, out string report)
        {
            StringBuilder sb = new StringBuilder();
            byte[] rom = File.ReadAllBytes(romBinPath);

            // 1. Kiểm tra dung lượng ROM hợp lệ (bội số 4KB, >= 512KB)
            if (rom.Length < 0x80000 || (rom.Length % 0x1000) != 0)
            {
                report = string.Format(
                    "File ROM không hợp lệ ({0:N0} bytes — không phải bội số 4KB chuẩn của Flash 512KB/1MB/2MB)!\n" +
                    "Lưu ý: Tuyệt đối không mở lưu file .bin bằng Notepad. Hãy hút lại bản ROM sạch từ mạch.", rom.Length);
                return false;
            }

            // 2. Giải mã Header Flash (64 bytes đầu với MAGICKEY_LVMG = 0x474D564C)
            byte[] hdr = new byte[64];
            Array.Copy(rom, 0, hdr, 0, 64);
            BluetrumPacker.LfsrCipher(hdr, 0, 64, 0x474D564Cu);
            if (hdr[0] != 0x5A)
            {
                report = "Không nhận diện được Header Flash Bluetrum (Magic 0x5A sai). File này không phải ROM Bluetrum chuẩn!";
                return false;
            }
            string chipTag = Encoding.ASCII.GetString(hdr, 4, 8).TrimEnd('\0', '\x01');
            if (chipTag.IndexOf("CRWN", StringComparison.OrdinalIgnoreCase) < 0)
            {
                report = "File ROM này thuộc dòng chip \"" + chipTag + "\" — hiện chỉ hỗ trợ chuyển đổi sang .UPD cho dòng CRWN (AB530x / JX5918).";
                return false;
            }

            // 3. Tìm vùng XRES (D8 D2 C5 D3) để xác định điểm kết thúc firmware chính xác
            int xresOff = -1;
            for (int i = 0x2000; i < rom.Length - 16; i += 4)
            {
                if (rom[i] == 0xD8 && rom[i + 1] == 0xD2 && rom[i + 2] == 0xC5 && rom[i + 3] == 0xD3)
                {
                    xresOff = i;
                    break;
                }
            }
            if (xresOff < 0)
            {
                report = "Không tìm thấy phân vùng tài nguyên XRES bên trong file ROM .bin!";
                return false;
            }

            uint rhHsize = BitConverter.ToUInt32(rom, xresOff + 4);
            uint rhDsize = BitConverter.ToUInt32(rom, xresOff + 8);
            long rawEnd = (long)xresOff + rhHsize + rhDsize;
            if (rhHsize > 0x10000 || rhDsize == 0 || rawEnd > rom.Length)
            {
                report = string.Format("Phân vùng XRES tại 0x{0:X6} bị lỗi kích thước (hsize=0x{1:X}, dsize=0x{2:X})!", xresOff, rhHsize, rhDsize);
                return false;
            }

            // Làm tròn lên bội số 4KB (sector Flash), chừa ít nhất 16KB cuối Flash bảo vệ vùng MAC/Calib của bo đích
            int flashPayloadLen = (int)((rawEnd + 0xFFFL) & ~0xFFFL);
            int maxSafeLen = rom.Length - 0x4000;
            if (flashPayloadLen > maxSafeLen) flashPayloadLen = maxSafeLen;

            // 4. Nạp bộ khung USB-Updater Stub chuẩn CRWN (0x0000..0xB7FF, flash_off = 0xB800)
            byte[] stub = LoadDefaultCrwnUpdStub();
            int flashOff = stub.Length; // 0xB800
            byte[] upd = new byte[flashOff + flashPayloadLen];
            Array.Copy(stub, 0, upd, 0, flashOff);
            Array.Copy(rom, 0, upd, flashOff, flashPayloadLen);

            // 4B. Xóa trắng 6 byte địa chỉ MAC trong khối INFO\x01 (offset +0x52) về 00:00:00:00:00:00 chuẩn hãng
            // để khi nạp file .upd qua USB cho nhiều mạch khác nhau, mỗi mạch tự giữ nguyên MAC zin của nó!
            string macNote = "Không tìm thấy ô MAC (giữ nguyên)";
            int infoOff = flashOff + 0x100;
            if (infoOff + 0x58 <= upd.Length &&
                upd[infoOff] == 'I' && upd[infoOff + 1] == 'N' && upd[infoOff + 2] == 'F' && upd[infoOff + 3] == 'O' && upd[infoOff + 4] == 0x01)
            {
                int macOff = infoOff + 0x52;
                string oldMac = string.Format("{0:X2}:{1:X2}:{2:X2}:{3:X2}:{4:X2}:{5:X2}",
                    upd[macOff], upd[macOff + 1], upd[macOff + 2], upd[macOff + 3], upd[macOff + 4], upd[macOff + 5]);
                for (int m = 0; m < 6; m++) upd[macOff + m] = 0x00;
                macNote = string.Format("Đã xóa trắng MAC gốc ({0}) → 00:00:00:00:00:00 chuẩn hãng (mạch đích tự giữ MAC zin).", oldMac);
            }

            // 5. Cập nhật kích thước tổng (0x04), kích thước Flash payload (0x4C) & tái tính CRC16 Header (0x1FE)
            byte[] bodyLenB = BitConverter.GetBytes((uint)(upd.Length - 8));
            Array.Copy(bodyLenB, 0, upd, 0x04, 4);

            byte[] flLenB = BitConverter.GetBytes((uint)flashPayloadLen);
            Array.Copy(flLenB, 0, upd, 0x4C, 4);

            ushort hdrCrc = AbCrc16(upd, 0, 0x1FE, 0xFFFF);
            upd[0x1FE] = (byte)(hdrCrc & 0xFF);
            upd[0x1FF] = (byte)((hdrCrc >> 8) & 0xFF);

            File.WriteAllBytes(outUpdPath, upd);

            // 6. Tự kiểm định lại bằng BluetrumPacker.AnalyzeUpd()
            UpdMetadata meta = BluetrumPacker.Analyze(outUpdPath);
            sb.AppendLine("✔ CHUYỂN ĐỔI ROM (.BIN) → (.UPD) THÀNH CÔNG 100%!");
            sb.AppendLine(string.Format("• File đầu ra   : {0} ({1:N0} bytes)", Path.GetFileName(outUpdPath), upd.Length));
            sb.AppendLine(string.Format("• Chip          : {0} | Vùng Flash nạp: 0x000000 → 0x{1:X6} ({2:N0} B)", chipTag, flashPayloadLen, flashPayloadLen));
            sb.AppendLine(string.Format("• Header CRC16  : 0x{0:X4} (Hợp lệ 100%)", hdrCrc));
            if (meta != null)
            {
                sb.AppendLine(string.Format("• Tên Bluetooth : {0}", string.IsNullOrEmpty(meta.CurrentBtName) ? "(Mặc định)" : meta.CurrentBtName));
                sb.AppendLine(string.Format("• Đời mạch      : {0} ({1} Group DSP • {2} Âm báo)", meta.GenerationName, meta.GroupEntries.Count, meta.AudioEntries.Count));
            }
            sb.AppendLine("• Bảo vệ MAC    : " + macNote);
            report = sb.ToString();
            return true;
        }

        public static BluetrumChipInfo WriteFlashFromFile(
            string portName, int baud, string inputBinPath, bool rebootAfter,
            Action<string> log, Action<int, string> onProgress, Func<bool> isCancelled)
        {
            byte[] raw = File.ReadAllBytes(inputBinPath);
            if (raw.Length < 4096)
                throw new Exception("File ROM quá nhỏ (" + raw.Length + " bytes), không hợp lệ!");

            if (raw.Length % 512 != 0)
            {
                int padded = ((raw.Length + 511) / 512) * 512;
                byte[] tmp = new byte[padded];
                for (int i = raw.Length; i < padded; i++) tmp[i] = 0xFF;
                Array.Copy(raw, 0, tmp, 0, raw.Length);
                raw = tmp;
            }

            using (UartSession sess = new UartSession(portName, 115200))
            {
                BluetrumChipInfo info = HandshakeAndLoadBlob(sess, baud, log, isCancelled);
                if (raw.Length > info.FlashSize)
                    throw new Exception(string.Format("File ROM ({0:N0} B) lớn hơn dung lượng Flash của chip ({1:N0} B)!", raw.Length, info.FlashSize));

                // 1. Erase
                int eraseEnd = ((raw.Length + 0xFFF) & ~0xFFF);
                log(string.Format("-> Đang xóa Flash ({0:N0} bytes)...", eraseEnd));
                int cur = 0;
                while (cur < eraseEnd)
                {
                    if (isCancelled != null && isCancelled())
                        throw new OperationCanceledException("Đã hủy nạp ROM.");

                    if (info.IsCrwn)
                    {
                        sess.ExecCmd(MakeCb(CRWN_DEV_ERASE, (uint)cur, 0x01, 1), null, 512, 0);
                        sess.ExecCmd(MakeCb(CRWN_DEV_READ, 0, 0, 1), null, 512, 0);
                        cur += 0x10000;
                    }
                    else
                    {
                        bool do64k = ((cur & 0xFFFF) == 0) && ((eraseEnd - cur) >= 0x10000);
                        sess.ExecCmd(MakeCb(PRAO_DEV_ERASE, (uint)cur, (byte)(do64k ? 0x00 : 0x02), 0), null, 0, 0);
                        cur += do64k ? 0x10000 : 0x1000;
                    }
                    int epct = Math.Min(100, (int)((cur * 100L) / eraseEnd));
                    if (onProgress != null)
                        onProgress(epct / 10, string.Format("Đang xóa Flash: {0}%...", epct));
                }
                log("-> Xóa Flash xong 100%!");

                // 2. Write
                log(string.Format("-> Đang nạp {0:N0} bytes từ \"{1}\"...", raw.Length, Path.GetFileName(inputBinPath)));
                Stopwatch sw = Stopwatch.StartNew();

                if (info.IsCrwn)
                {
                    int nBlocks = raw.Length / 512;
                    byte[] blk = new byte[512];
                    for (int i = 0; i < nBlocks; i++)
                    {
                        if (isCancelled != null && isCancelled())
                            throw new OperationCanceledException("Đã hủy nạp ROM.");

                        Array.Copy(raw, i * 512, blk, 0, 512);
                        sess.ExecCmd(MakeCb(CRWN_DEV_WRITE, (uint)(i * 512), 0x00, 1), blk, 1, 0);

                        if ((i & 7) == 0 || i == nBlocks - 1)
                        {
                            int done = (i + 1) * 512;
                            double sec = Math.Max(0.1, sw.Elapsed.TotalSeconds);
                            double kbps = (done / 1024.0) / sec;
                            int pct = 10 + (int)((done * 90L) / raw.Length);
                            if (onProgress != null)
                                onProgress(pct, string.Format("Đang nạp ROM: {0}% ({1:N0}/{2:N0} B • {3:F1} KB/s)", (done * 100L) / raw.Length, done, raw.Length, kbps));
                        }
                    }
                }
                else
                {
                    int ioSize = 0x2000;
                    int done = 0;
                    while (done < raw.Length)
                    {
                        if (isCancelled != null && isCancelled())
                            throw new OperationCanceledException("Đã hủy nạp ROM.");
                        int n = Math.Min(ioSize, raw.Length - done);
                        byte[] chunk = new byte[n];
                        Array.Copy(raw, done, chunk, 0, n);
                        sess.ExecCmd(MakeCb(PRAO_DEV_WRITE, (uint)done, 0, (ushort)n), chunk, 0, 0);
                        done += n;
                        int pct = 10 + (int)((done * 90L) / raw.Length);
                        if (onProgress != null)
                            onProgress(pct, string.Format("Đang nạp ROM: {0}%...", (done * 100L) / raw.Length));
                    }
                }

                if (rebootAfter)
                {
                    log("-> Khởi động lại mạch loa...");
                    try { sess.ExecCmd(MakeCb(CMD_REBOOT, 0, 0, 0), null, 0, 0); } catch { }
                }

                log(string.Format("✔ NẠP CỨU MẠCH THÀNH CÔNG 100%! Thời gian: {0:F1}s", sw.Elapsed.TotalSeconds));
                return info;
            }
        }
    }

    // ==================== BỘ TÁCH NHANH 1 FILE WAV (3 CÂU TTS) -> 3 ÂM BÁO ====================
    public static class TtsWavSplitter
    {
        public static string[] SplitThreePrompts(string wavPath, out string summary)
        {
            byte[] raw = File.ReadAllBytes(wavPath);
            if (raw.Length < 44 || Encoding.ASCII.GetString(raw, 0, 4) != "RIFF")
                throw new Exception("File không phải định dạng WAV PCM chuẩn!");

            int pos = 12;
            ushort audioFmt = 0, channels = 0, bitsPerSample = 0;
            int sampleRate = 0, dataOff = -1, dataLen = 0;
            while (pos + 8 <= raw.Length)
            {
                string id = Encoding.ASCII.GetString(raw, pos, 4);
                int sz = BitConverter.ToInt32(raw, pos + 4);
                if (id == "fmt ")
                {
                    audioFmt = BitConverter.ToUInt16(raw, pos + 8);
                    channels = BitConverter.ToUInt16(raw, pos + 10);
                    sampleRate = BitConverter.ToInt32(raw, pos + 12);
                    bitsPerSample = BitConverter.ToUInt16(raw, pos + 22);
                }
                else if (id == "data")
                {
                    dataOff = pos + 8;
                    dataLen = Math.Min(sz, raw.Length - dataOff);
                    break;
                }
                pos += 8 + sz + (sz & 1);
            }

            if (audioFmt != 1 || bitsPerSample != 16 || dataOff < 0 || sampleRate <= 0)
                throw new Exception("Chỉ hỗ trợ file WAV PCM 16-bit (định dạng chuẩn xuất từ Google AI Studio TTS)!");

            int bytesPerFrame = channels * 2;
            int totalFrames = dataLen / bytesPerFrame;
            int winFrames = Math.Max(1, sampleRate / 100); // 10ms
            int numWins = totalFrames / winFrames;
            double[] rms = new double[numWins];
            double maxRms = 0;

            for (int w = 0; w < numWins; w++)
            {
                double sumSq = 0;
                int fStart = w * winFrames;
                for (int f = 0; f < winFrames; f++)
                {
                    short s = BitConverter.ToInt16(raw, dataOff + (fStart + f) * bytesPerFrame);
                    double norm = s / 32768.0;
                    sumSq += norm * norm;
                }
                rms[w] = Math.Sqrt(sumSq / winFrames);
                if (rms[w] > maxRms) maxRms = rms[w];
            }

            // Adaptive gap threshold to reliably isolate 3 sentences
            List<int[]> finalSegs = null;
            int[] gapCandidates = new int[] { 65, 50, 40, 80, 30 };
            double thresh = Math.Max(0.008, maxRms * 0.03);

            foreach (int gapWin in gapCandidates)
            {
                var rawSegs = new List<int[]>();
                bool inSpeech = false;
                int segStart = 0;
                for (int w = 0; w < numWins; w++)
                {
                    if (!inSpeech && rms[w] >= thresh) { inSpeech = true; segStart = w; }
                    else if (inSpeech && rms[w] < thresh) { inSpeech = false; rawSegs.Add(new[] { segStart, w }); }
                }
                if (inSpeech) rawSegs.Add(new[] { segStart, numWins });

                var merged = new List<int[]>();
                foreach (var seg in rawSegs)
                {
                    if (merged.Count == 0) merged.Add(new[] { seg[0], seg[1] });
                    else
                    {
                        var prev = merged[merged.Count - 1];
                        if (seg[0] - prev[1] < gapWin) prev[1] = seg[1];
                        else merged.Add(new[] { seg[0], seg[1] });
                    }
                }

                var filtered = new List<int[]>();
                foreach (var seg in merged)
                {
                    if (seg[1] - seg[0] >= 15) filtered.Add(seg);
                }

                if (filtered.Count == 3)
                {
                    finalSegs = filtered;
                    break;
                }
            }

            if (finalSegs == null || finalSegs.Count != 3)
                throw new Exception("Không nhận diện đủ 3 câu riêng biệt trong file WAV! Hãy đảm bảo có khoảng nghỉ im lặng ~1-2 giây giữa 3 câu.");

            double softThresh = 0.0015;
            int[] startFrame = new int[3];
            int[] endFrame = new int[3];
            for (int i = 0; i < 3; i++)
            {
                int minWin = (i == 0) ? 0 : (finalSegs[i - 1][1] + finalSegs[i][0]) / 2;
                int maxWin = (i == 2) ? numWins : (finalSegs[i][1] + finalSegs[i + 1][0]) / 2;

                int w0 = finalSegs[i][0];
                while (w0 > minWin && rms[w0 - 1] >= softThresh) w0--;
                int w1 = finalSegs[i][1];
                while (w1 < maxWin && rms[w1] >= softThresh) w1++;

                startFrame[i] = Math.Max(minWin * winFrames, (w0 - 10) * winFrames);
                endFrame[i] = (i == 2) ? totalFrames : Math.Min(maxWin * winFrames, (w1 + 25) * winFrames);
            }

            short globalPeak = 1;
            for (int i = 0; i < 3; i++)
            {
                for (int f = startFrame[i]; f < endFrame[i]; f++)
                {
                    short s = BitConverter.ToInt16(raw, dataOff + f * bytesPerFrame);
                    short a = (s == short.MinValue) ? short.MaxValue : Math.Abs(s);
                    if (a > globalPeak) globalPeak = a;
                }
            }
            double gain = (32767.0 * 0.891) / globalPeak; // -1.0 dBFS

            string dir = Path.GetDirectoryName(wavPath);
            string[] names = new[] { "bt_ntc.wav", "connect_ntc.wav", "disconn_ntc.wav" };
            string[] outPaths = new string[3];
            StringBuilder sb = new StringBuilder();

            for (int i = 0; i < 3; i++)
            {
                int segFrames = endFrame[i] - startFrame[i];
                int padTail = sampleRate / 5; // 200ms silence pad
                int outFrames = segFrames + padTail;
                byte[] pcm = new byte[outFrames * bytesPerFrame];
                int fadeFrames = Math.Min(sampleRate / 200, segFrames / 8); // 5ms anti-click

                for (int f = 0; f < segFrames; f++)
                {
                    double env = 1.0;
                    if (f < fadeFrames) env = (double)f / fadeFrames;
                    else if (f >= segFrames - fadeFrames) env = (double)(segFrames - 1 - f) / fadeFrames;

                    for (int c = 0; c < channels; c++)
                    {
                        short s = BitConverter.ToInt16(raw, dataOff + (startFrame[i] + f) * bytesPerFrame + c * 2);
                        int vOut = (int)Math.Round(s * gain * env);
                        if (vOut > 32767) vOut = 32767;
                        if (vOut < -32768) vOut = -32768;
                        int dstOff = f * bytesPerFrame + c * 2;
                        pcm[dstOff] = (byte)(vOut & 0xFF);
                        pcm[dstOff + 1] = (byte)((vOut >> 8) & 0xFF);
                    }
                }

                string outPath = Path.Combine(dir, names[i]);
                using (FileStream fs = new FileStream(outPath, FileMode.Create, FileAccess.Write))
                using (BinaryWriter bw = new BinaryWriter(fs))
                {
                    bw.Write(Encoding.ASCII.GetBytes("RIFF"));
                    bw.Write(36 + pcm.Length);
                    bw.Write(Encoding.ASCII.GetBytes("WAVE"));
                    bw.Write(Encoding.ASCII.GetBytes("fmt "));
                    bw.Write(16);
                    bw.Write((ushort)1);
                    bw.Write(channels);
                    bw.Write(sampleRate);
                    bw.Write(sampleRate * bytesPerFrame);
                    bw.Write((ushort)bytesPerFrame);
                    bw.Write(bitsPerSample);
                    bw.Write(Encoding.ASCII.GetBytes("data"));
                    bw.Write(pcm.Length);
                    bw.Write(pcm);
                }

                outPaths[i] = outPath;
                sb.AppendLine(string.Format("• {0} ({1:F2}s)", names[i], (double)outFrames / sampleRate));
            }

            summary = sb.ToString();
            return outPaths;
        }
    }

    // ==================== BỘ GIẢI MÃ & ĐỔI SỐ GROUP (1..5) TRONG XCOD (CRWN / JX5918) ====================
    public class BluetrumXcodGroupInfo
    {
        public string FilePath { get; set; }
        public bool IsUpd { get; set; }
        public int FlashOffset { get; set; }
        public int PhysicalGroupCount { get; set; }
        public int CurrentGroupCount { get; set; }
        public List<int> PatchOffsets { get; set; }
        public int XcodSize { get; set; }
        public ushort XcodCrc { get; set; }
        public string SummaryText { get; set; }
    }

    public static class BluetrumXcodGroupPatcher
    {
        public const uint CRWN_TRUE_CODEKEY = 0xC382720Au;
        private const uint MAGICKEY_LVMG    = 0x474D564Cu;
        private const uint MAGICKEY_XAPP    = 0x50504158u;
        private static readonly uint[] LfsrTable;

        static BluetrumXcodGroupPatcher()
        {
            LfsrTable = new uint[256];
            for (int i = 0; i < 256; i++)
            {
                uint reg = (uint)i;
                for (int j = 0; j < 8; j++)
                    reg = (reg >> 1) ^ ((reg & 1u) != 0 ? 0xA3000000u : 0u);
                LfsrTable[i] = reg;
            }
        }

        public static void AbLfsrCipherIn(byte[] buf, int off, int size, uint key)
        {
            for (int i = 0; i < size; i++)
            {
                buf[off + i] ^= (byte)(key & 0xFFu);
                key = (key >> 8) ^ LfsrTable[key & 0xFFu];
            }
        }

        private static int FindBytes(byte[] hay, int start, int len, byte[] needle)
        {
            int end = Math.Min(hay.Length, start + len) - needle.Length;
            for (int i = start; i <= end; i++)
            {
                bool ok = true;
                for (int j = 0; j < needle.Length; j++)
                {
                    if (hay[i + j] != needle[j]) { ok = false; break; }
                }
                if (ok) return i;
            }
            return -1;
        }

        private static ushort ReadU16(byte[] b, int o) { return (ushort)(b[o] | (b[o + 1] << 8)); }
        private static uint ReadU32(byte[] b, int o) { return (uint)(b[o] | (b[o + 1] << 8) | (b[o + 2] << 16) | (b[o + 3] << 24)); }
        private static void WriteU16(byte[] b, int o, ushort v) { b[o] = (byte)(v & 0xFF); b[o + 1] = (byte)((v >> 8) & 0xFF); }

        private static int LocateFlashOffset(byte[] raw, out bool isUpd)
        {
            if (raw.Length >= 0x200 && raw[0] == 'U' && raw[1] == 'P' && raw[2] == 'D' && raw[3] == 0x01)
            {
                isUpd = true;
                byte[] infoSig = new byte[] { (byte)'I', (byte)'N', (byte)'F', (byte)'O', 0x01 };
                int ip = FindBytes(raw, 0x200, Math.Min(raw.Length - 0x200, 0x20000), infoSig);
                if (ip < 0x100) throw new Exception("Không tìm thấy vùng Flash (INFO\\x01) bên trong file .UPD!");
                return ip - 0x100;
            }
            isUpd = false;
            return 0;
        }

        private static void ParseAndDecrypt(
            byte[] flash,
            out ushort bootcrc,
            out byte[] rtDec,
            out int xcodOff,
            out int xcodHSize,
            out int xcodDSize,
            out int xcodDataOff,
            out int xcodDataEnd,
            out ushort xcodCrc,
            out byte[] appDec,
            out int physicalGroups)
        {
            if (flash.Length < 0x3000) throw new Exception("Dữ liệu Flash quá nhỏ, không hợp lệ!");

            byte[] hdr = new byte[0x40];
            Array.Copy(flash, 0, hdr, 0, 0x40);
            AbLfsrCipherIn(hdr, 0, 0x40, MAGICKEY_LVMG);
            if (hdr[0] != 0x5A) throw new Exception("Header Flash không phải chuẩn Bluetrum (byte 0 != 0x5A)!");
            string chip = Encoding.ASCII.GetString(hdr, 4, 4);
            if (chip != "CRWN") throw new Exception("Chỉ hỗ trợ dòng chip CRWN (JX5918 / AB5301A), chip hiện tại: " + chip);
            bootcrc = ReadU16(hdr, 28);

            ushort rtcrc = ReadU16(flash, 0x80);
            rtDec = new byte[0x40];
            Array.Copy(flash, 0x40, rtDec, 0, 0x40);
            AbLfsrCipherIn(rtDec, 0, 0x40, MAGICKEY_XAPP ^ (0x00010001u * rtcrc));
            if (BluetrumUartFlasher.AbCrc16(rtDec, 0, 0x40, 0xFFFF) != rtcrc)
                throw new Exception("Lỗi CRC bảng phân vùng (Region Table)!");

            xcodOff = (int)ReadU32(rtDec, 0);
            int rsize = (int)ReadU32(rtDec, 4);
            xcodCrc = ReadU16(rtDec, 12);
            if (xcodOff <= 0 || xcodOff + 16 > flash.Length) throw new Exception("Offset vùng XCOD không hợp lệ!");

            xcodHSize = (int)ReadU32(flash, xcodOff + 4);
            xcodDSize = (int)ReadU32(flash, xcodOff + 8);
            if (xcodDSize != rsize) throw new Exception("Kích thước XCOD không khớp bảng phân vùng!");

            xcodDataOff = xcodOff + xcodHSize;
            xcodDataEnd = (xcodDataOff + xcodDSize + 0x1FF) & ~0x1FF;
            if (xcodDataEnd > flash.Length) throw new Exception("File bị cắt cụt trước hết vùng XCOD!");

            int appLen = xcodDataEnd - xcodDataOff;
            appDec = new byte[appLen];
            Array.Copy(flash, xcodDataOff, appDec, 0, appLen);
            uint baseKey = MAGICKEY_XAPP ^ (0x00010001u * bootcrc) ^ CRWN_TRUE_CODEKEY;

            for (int off = 0; off < appLen; off += 512)
            {
                int blk = off / 512;
                ushort bcrc = ReadU16(flash, xcodOff + 16 + blk * 2);
                AbLfsrCipherIn(appDec, off, 512, baseKey ^ bcrc);
                if (off < xcodDSize && BluetrumUartFlasher.AbCrc16(appDec, off, 512, (ushort)(blk + 1)) != bcrc)
                    throw new Exception(string.Format("Giải mã XCOD thất bại tại block #{0} (sai chìa khóa hoặc file hỏng)!", blk));
            }
            if (BluetrumUartFlasher.AbCrc16(appDec, 0, appLen, 0xFFFF) != xcodCrc)
                throw new Exception("Lỗi CRC tổng vùng XCOD!");

            // Count physical group_*.bin files in XRES (region 1)
            physicalGroups = 0;
            int xresOff = (int)ReadU32(rtDec, 16);
            if (xresOff > 0 && xresOff + 16 < flash.Length)
            {
                int xresHSize = (int)ReadU32(flash, xresOff + 4);
                int xresDSize = (int)ReadU32(flash, xresOff + 8);
                int xresDataOff = xresOff + xresHSize;
                if (xresDataOff + 512 <= flash.Length && xresDSize >= 64)
                {
                    int readLen = Math.Min(xresDSize, 4096);
                    int alignedRead = ((readLen + 511) / 512) * 512;
                    if (xresDataOff + alignedRead <= flash.Length)
                    {
                        byte[] resHdr = new byte[alignedRead];
                        Array.Copy(flash, xresDataOff, resHdr, 0, alignedRead);
                        for (int off = 0; off < alignedRead; off += 512)
                        {
                            ushort bcrc = ReadU16(flash, xresOff + 16 + (off / 512) * 2);
                            AbLfsrCipherIn(resHdr, off, 512, bcrc);
                        }
                        if (resHdr[0] == 0xC5 && resHdr[1] == 0xCE && resHdr[2] == 0xD4 && resHdr[3] == 0xD2)
                        {
                            int entCnt = (int)ReadU32(resHdr, 28);
                            for (int i = 0; i < entCnt && (32 + (i + 1) * 32) <= resHdr.Length; i++)
                            {
                                string ename = Encoding.ASCII.GetString(resHdr, 32 + i * 32, 24).TrimEnd('\0').ToLowerInvariant();
                                if (ename.StartsWith("group_") && ename.EndsWith(".bin"))
                                    physicalGroups++;
                            }
                        }
                    }
                }
            }
        }

        private static List<int> FindGroupWrapOffsets(byte[] app, out int currentMax)
        {
            List<int> found = new List<int>();
            currentMax = 0;
            byte[] addi80 = new byte[] { 0x13, 0x05, 0x00, 0x05 }; // addi a0, zero, 80 (0x05000513)

            for (int pc = 6; pc < app.Length - 56; pc += 2)
            {
                // Match: c.addi a5, 1 (0x0785) + andi a5, a5, 0xff (0x0ff7f793)
                if (app[pc] != 0x85 || app[pc + 1] != 0x07) continue;
                if (app[pc + 2] != 0x93 || app[pc + 3] != 0xF7 || app[pc + 4] != 0xF7 || app[pc + 5] != 0x0F) continue;

                ushort prev2 = ReadU16(app, pc - 2);
                // c.li a4, N (rd=14, imm5 in 1..15)
                if ((prev2 & 0xEF83) != 0x4701) continue;
                int nVal = (prev2 >> 2) & 0x1F;
                if (nVal < 1 || nVal > 10) continue;

                uint nxt4 = ReadU32(app, pc + 6);
                // bltu a4, a5, target (opcode=0x63, funct3=6, rs1=14, rs2=15)
                if ((nxt4 & 0x01FFF07Fu) != 0x00F76063u) continue;

                uint lbu4 = ReadU32(app, pc - 6);
                uint sb4  = ReadU32(app, pc + 10);
                // Verify lbu a5, imm(s0) and sb a5, imm(s0) use same struct offset
                if ((lbu4 & 0x000FFFFFu) != 0x00044783u) continue;
                int lbuImm = (int)((lbu4 >> 20) & 0xFFFu);
                int sbImm  = (int)((((sb4 >> 25) << 5) | ((sb4 >> 7) & 0x1Fu)) & 0xFFFu);
                if (lbuImm != sbImm) continue;

                // Decode bltu target and verify it loads a5 = 1 (c.li a5, 1 == 0x4785)
                int immB = (int)((((nxt4 >> 31) & 1u) << 12) | (((nxt4 >> 7) & 1u) << 11) | (((nxt4 >> 25) & 0x3Fu) << 5) | (((nxt4 >> 8) & 0xFu) << 1));
                if ((immB & (1 << 12)) != 0) immB -= (1 << 13);
                int wrapPc = pc + 6 + immB;
                if (wrapPc < 0 || wrapPc + 2 > app.Length) continue;
                ushort wrapH = ReadU16(app, wrapPc);
                if (wrapH != 0x4785) continue; // must wrap to 1 (1-based group_1..N)

                // Verify DSP group-switch pre-call (addi a0, zero, 80) appears right after sb
                if (FindBytes(app, pc + 14, 44, addi80) < 0) continue;

                found.Add(pc - 2);
                if (currentMax == 0) currentMax = nVal;
            }
            return found;
        }

        public static BluetrumXcodGroupInfo Inspect(string filePath)
        {
            byte[] raw = File.ReadAllBytes(filePath);
            bool isUpd;
            int flashOff = LocateFlashOffset(raw, out isUpd);
            byte[] flash = new byte[raw.Length - flashOff];
            Array.Copy(raw, flashOff, flash, 0, flash.Length);

            ushort bootcrc, xcodCrc;
            byte[] rtDec, appDec;
            int xcodOff, xcodHSize, xcodDSize, xcodDataOff, xcodDataEnd, physGroups;
            ParseAndDecrypt(flash, out bootcrc, out rtDec, out xcodOff, out xcodHSize, out xcodDSize, out xcodDataOff, out xcodDataEnd, out xcodCrc, out appDec, out physGroups);

            int curMax;
            List<int> offs = FindGroupWrapOffsets(appDec, out curMax);
            if (offs.Count == 0)
                throw new Exception("Không tìm thấy vòng đếm Group (1..N) chuẩn 5-Group trong file này! (Các đời mạch 1 Group hoặc 3 Group gốc đánh số từ 0 không cần đổi.)");

            StringBuilder sb = new StringBuilder();
            sb.AppendFormat("• Định dạng      : {0}\r\n", isUpd ? "File nạp USB (.UPD)" : "ROM Dump 1MB (.BIN)");
            sb.AppendFormat("• Mã máy XCOD    : {0:N0} bytes (CRC 0x{1:X4} — Hợp lệ)\r\n", xcodDSize, xcodCrc);
            sb.AppendFormat("• Số Group vật lý: {0} Group trong ROM\r\n", physGroups);
            sb.AppendFormat("• Đang cài đặt   : {0} Group (vòng 1→...→{0}→1)\r\n", curMax);
            sb.AppendFormat("• Vị trí lệnh vá : {0} vị trí (Nút mặt máy{1})", offs.Count, offs.Count >= 2 ? " + Remote" : "");

            return new BluetrumXcodGroupInfo
            {
                FilePath = filePath,
                IsUpd = isUpd,
                FlashOffset = flashOff,
                PhysicalGroupCount = physGroups,
                CurrentGroupCount = curMax,
                PatchOffsets = offs,
                XcodSize = xcodDSize,
                XcodCrc = xcodCrc,
                SummaryText = sb.ToString()
            };
        }

        public static bool Patch(string inputPath, string outputPath, int targetGroupCount, out string report)
        {
            byte[] raw = File.ReadAllBytes(inputPath);
            bool isUpd;
            int flashOff = LocateFlashOffset(raw, out isUpd);
            byte[] flash = new byte[raw.Length - flashOff];
            Array.Copy(raw, flashOff, flash, 0, flash.Length);

            ushort bootcrc, oldXcodCrc;
            byte[] rtDec, appDec;
            int xcodOff, xcodHSize, xcodDSize, xcodDataOff, xcodDataEnd, physGroups;
            ParseAndDecrypt(flash, out bootcrc, out rtDec, out xcodOff, out xcodHSize, out xcodDSize, out xcodDataOff, out xcodDataEnd, out oldXcodCrc, out appDec, out physGroups);

            int curMax;
            List<int> offs = FindGroupWrapOffsets(appDec, out curMax);
            if (offs.Count == 0)
                throw new Exception("Không tìm thấy lệnh đếm Group để vá trong file này!");

            int maxAllowed = Math.Max(physGroups, curMax);
            if (targetGroupCount < 1 || targetGroupCount > maxAllowed)
                throw new Exception(string.Format("Số Group chọn ({0}) vượt quá giới hạn cho phép (1..{1})!", targetGroupCount, maxAllowed));

            uint baseKey = MAGICKEY_XAPP ^ (0x00010001u * bootcrc) ^ CRWN_TRUE_CODEKEY;
            ushort newInsn = (ushort)((2 << 13) | (14 << 7) | ((targetGroupCount & 0x1F) << 2) | 1); // c.li a4, targetGroupCount

            HashSet<int> touchedBlocks = new HashSet<int>();
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("✔ ĐỔI SỐ GROUP TRONG MÃ MÁY XCOD THÀNH CÔNG 100%!");
            sb.AppendFormat("• Chuyển vòng lặp: {0} Group → {1} Group (", curMax, targetGroupCount);
            for (int g = 1; g <= targetGroupCount; g++) sb.Append(g + "→");
            sb.AppendLine("1)");

            foreach (int pOff in offs)
            {
                ushort oldInsn = ReadU16(appDec, pOff);
                WriteU16(appDec, pOff, newInsn);
                touchedBlocks.Add(pOff / 512);
                sb.AppendFormat("• Vá lệnh @0x{0:X5}: 0x{1:X4} → 0x{2:X4} (c.li a4, {3})\r\n", pOff, oldInsn, newInsn, targetGroupCount);
            }

            foreach (int blk in touchedBlocks)
            {
                int boff = blk * 512;
                ushort newBcrc = BluetrumUartFlasher.AbCrc16(appDec, boff, 512, (ushort)(blk + 1));
                WriteU16(flash, xcodOff + 16 + blk * 2, newBcrc);

                byte[] encBlk = new byte[512];
                Array.Copy(appDec, boff, encBlk, 0, 512);
                AbLfsrCipherIn(encBlk, 0, 512, baseKey ^ newBcrc);
                Array.Copy(encBlk, 0, flash, xcodDataOff + boff, 512);
            }

            ushort newXcodCrc = BluetrumUartFlasher.AbCrc16(appDec, 0, appDec.Length, 0xFFFF);
            WriteU16(rtDec, 12, newXcodCrc);
            ushort newRtCrc = BluetrumUartFlasher.AbCrc16(rtDec, 0, 0x40, 0xFFFF);
            WriteU16(flash, 0x80, newRtCrc);

            byte[] rtEnc = new byte[0x40];
            Array.Copy(rtDec, 0, rtEnc, 0, 0x40);
            AbLfsrCipherIn(rtEnc, 0, 0x40, MAGICKEY_XAPP ^ (0x00010001u * newRtCrc));
            Array.Copy(rtEnc, 0, flash, 0x40, 0x40);

            byte[] outBytes = new byte[raw.Length];
            Array.Copy(raw, 0, outBytes, 0, flashOff);
            Array.Copy(flash, 0, outBytes, flashOff, flash.Length);
            File.WriteAllBytes(outputPath, outBytes);

            // Self-verify output file!
            BluetrumXcodGroupInfo verify = Inspect(outputPath);
            if (verify.CurrentGroupCount != targetGroupCount)
                throw new Exception("Tự kiểm định sau khi lưu thất bại!");

            sb.AppendFormat("• XCOD CRC16     : 0x{0:X4} → 0x{1:X4} (Tự kiểm định OK)\r\n", oldXcodCrc, newXcodCrc);
            sb.AppendFormat("• File đầu ra    : {0}", Path.GetFileName(outputPath));
            report = sb.ToString();
            return true;
        }
    }

    // ==================== GIAO DIỆN TRẠM CỨU HỘ ROM BLUETRUM (UART) ====================
    public class BluetrumUartRescueForm : Form
    {
        private ComboBox cboPort;
        private ComboBox cboBaud;
        private CheckBox chkAutoReboot;
        private Button btnRefresh, btnTestWire, btnInfo, btnReadRom, btnWriteRom, btnConvertUpd, btnModGroup, btnCloudHub, btnStop;
        private ProgressBar pbWork;
        private Label lblStatus;
        private RichTextBox rtbLog;

        private volatile bool cancelFlag = false;
        private volatile bool isBusy = false;

        public BluetrumUartRescueForm()
        {
            this.Text = "SoniMax Bluetrum CRWN Rescue Studio — Hút / Nạp Cứu ROM 1MB (UART)";
            this.Size = new Size(760, 560);
            this.StartPosition = FormStartPosition.CenterScreen;
            this.FormBorderStyle = FormBorderStyle.FixedSingle;
            this.MaximizeBox = false;
            this.MinimizeBox = true;
            this.ShowInTaskbar = true;
            this.BackColor = Color.FromArgb(248, 250, 252);
            this.Font = new Font("Segoe UI", 9F);
            try { this.Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            // Header
            Panel pnlHead = new Panel { Bounds = new Rectangle(0, 0, 760, 58), BackColor = Color.FromArgb(15, 23, 42) };
            Label lblH1 = new Label { Text = "TRẠM CỨU HỘ ROM BLUETRUM (BLUECRWN / AB530x) & KHO ROM CHUNG", Location = new Point(18, 9), AutoSize = true, Font = new Font("Segoe UI", 10.5F, FontStyle.Bold), ForeColor = Color.White };
            Label lblH2 = new Label { Text = "Đấu dây CP2102/CH340 (3.3V): Trở 200-330Ω nối TXD-RXD  •  Dây RXD → D+ USB-A (Chân 28 PB3)  •  GND → GND", Location = new Point(18, 33), AutoSize = true, Font = new Font("Segoe UI", 8.25F), ForeColor = Color.FromArgb(148, 163, 184) };
            pnlHead.Controls.AddRange(new Control[] { lblH1, lblH2 });
            this.Controls.Add(pnlHead);

            // Port & Settings Bar
            Panel pnlCfg = new Panel { Bounds = new Rectangle(16, 70, 712, 46), BackColor = Color.White };
            pnlCfg.Paint += (s, e) => { using (Pen p = new Pen(Color.FromArgb(226, 232, 240))) e.Graphics.DrawRectangle(p, 0, 0, 711, 45); };

            Label lblP = new Label { Text = "Cổng COM:", Location = new Point(12, 14), AutoSize = true, Font = new Font("Segoe UI", 9F, FontStyle.Bold), ForeColor = Color.FromArgb(30, 41, 59) };
            cboPort = new ComboBox { Location = new Point(88, 11), Size = new Size(110, 24), DropDownStyle = ComboBoxStyle.DropDownList };
            btnRefresh = new Button { Text = "↻ Quét lại", Location = new Point(204, 10), Size = new Size(78, 26), FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(241, 245, 249), Cursor = Cursors.Hand };
            btnRefresh.FlatAppearance.BorderColor = Color.FromArgb(203, 213, 225);
            btnRefresh.Click += (s, e) => RefreshPorts();

            Label lblB = new Label { Text = "Tốc độ:", Location = new Point(298, 14), AutoSize = true, Font = new Font("Segoe UI", 9F, FontStyle.Bold), ForeColor = Color.FromArgb(30, 41, 59) };
            cboBaud = new ComboBox { Location = new Point(352, 11), Size = new Size(92, 24), DropDownStyle = ComboBoxStyle.DropDownList };
            cboBaud.Items.AddRange(new object[] { "115200", "460800", "921600" });
            cboBaud.SelectedIndex = 2;

            chkAutoReboot = new CheckBox { Text = "Tự khởi động lại mạch sau khi xong (-r)", Location = new Point(458, 13), AutoSize = true, Checked = true, ForeColor = Color.FromArgb(51, 65, 85) };

            pnlCfg.Controls.AddRange(new Control[] { lblP, cboPort, btnRefresh, lblB, cboBaud, chkAutoReboot });
            this.Controls.Add(pnlCfg);

            // Action Buttons Row 1 (Bluetrum Flash Ops)
            btnTestWire = MakeBtn("🔍 Test Dây (Loopback)", 16, 126, 170, 38, Color.FromArgb(71, 85, 105));
            btnInfo     = MakeBtn("🆔 Đọc Chip ID & Key", 196, 126, 170, 38, Color.FromArgb(2, 132, 199));
            btnReadRom  = MakeBtn("📥 HÚT ROM 1MB (.bin)", 376, 126, 170, 38, Color.FromArgb(5, 150, 105));
            btnWriteRom = MakeBtn("📤 NẠP CỨU MẠCH (.bin)", 556, 126, 172, 38, Color.FromArgb(220, 38, 38));

            // Row 2 (Convert + Mod Group + Cloud ROM Hub + Stop)
            btnConvertUpd = MakeBtn("🔄 Convert .BIN → .UPD", 16, 172, 170, 34, Color.FromArgb(79, 70, 229));
            btnModGroup   = MakeBtn("🎚️ Đổi Số Group (1..5)", 196, 172, 170, 34, Color.FromArgb(217, 119, 6));
            btnCloudHub   = MakeBtn("☁️ Kho ROM Chung", 376, 172, 170, 34, Color.FromArgb(14, 165, 233));
            btnStop     = MakeBtn("⏹ DỪNG / HỦY", 556, 172, 172, 34, Color.FromArgb(100, 116, 139));
            btnStop.Enabled = false;

            btnTestWire.Click += (s, e) => RunTestWire();
            btnInfo.Click     += (s, e) => RunIdentify();
            btnReadRom.Click  += (s, e) => RunReadRom();
            btnWriteRom.Click += (s, e) => RunWriteRom();
            btnConvertUpd.Click += (s, e) => RunConvertBinToUpd();
            btnModGroup.Click   += (s, e) => RunModGroupCount();
            btnCloudHub.Click   += (s, e) => OpenCloudRomHub();
            btnStop.Click     += (s, e) => { cancelFlag = true; AppendLog("-> Đang gửi lệnh dừng...", Color.Orange); };

            this.Controls.AddRange(new Control[] { btnTestWire, btnInfo, btnReadRom, btnWriteRom, btnConvertUpd, btnModGroup, btnCloudHub, btnStop });

            // Progress Bar
            lblStatus = new Label { Text = "Sẵn sàng. Chọn cổng COM rồi bấm chức năng cần thao tác.", Location = new Point(16, 214), Size = new Size(712, 20), Font = new Font("Segoe UI", 8.75F, FontStyle.Bold), ForeColor = Color.FromArgb(15, 23, 42) };
            pbWork = new ProgressBar { Location = new Point(16, 236), Size = new Size(712, 16), Minimum = 0, Maximum = 101, Value = 0 };
            this.Controls.AddRange(new Control[] { lblStatus, pbWork });

            // Console Log
            rtbLog = new RichTextBox
            {
                Location = new Point(16, 260),
                Size = new Size(712, 248),
                BackColor = Color.FromArgb(15, 23, 42),
                ForeColor = Color.FromArgb(226, 232, 240),
                Font = new Font("Consolas", 9F),
                ReadOnly = true,
                BorderStyle = BorderStyle.FixedSingle
            };
            this.Controls.Add(rtbLog);

            this.FormClosing += (s, e) => { cancelFlag = true; };
            this.Shown += (s, e) => { BluetrumCloudRomHub.EnsureCloudConsent(this, false); };
            RefreshPorts();
            AppendLog("=== SoniMax Bluetrum CRWN Rescue Studio (Native C# — Không cần Python) ===", Color.FromArgb(56, 189, 248));
            AppendLog("• Bước 1: Cắm CP2102/CH340 (trở 200-330Ω nối TXD-RXD, dây RXD vào D+ USB-A, GND vào GND).", Color.FromArgb(148, 163, 184));
            AppendLog("• Bước 2: Tắt nguồn mạch loa → Bấm [HÚT ROM] hoặc [NẠP CỨU MẠCH] → Bật nguồn mạch loa ON!", Color.FromArgb(148, 163, 184));
        }

        private Button MakeBtn(string text, int x, int y, int w, int h, Color bg)
        {
            Button b = new Button
            {
                Text = text,
                Location = new Point(x, y),
                Size = new Size(w, h),
                FlatStyle = FlatStyle.Flat,
                BackColor = bg,
                ForeColor = Color.White,
                Font = new Font("Segoe UI", 8.75F, FontStyle.Bold),
                Cursor = Cursors.Hand
            };
            b.FlatAppearance.BorderSize = 0;
            return b;
        }

        private void RefreshPorts()
        {
            string prev = cboPort.SelectedItem as string;
            cboPort.Items.Clear();
            string[] ports = BluetrumUartFlasher.ListAvailablePorts();
            foreach (string p in ports) cboPort.Items.Add(p);
            if (cboPort.Items.Count > 0)
            {
                int idx = (prev != null) ? cboPort.Items.IndexOf(prev) : -1;
                if (idx >= 0) cboPort.SelectedIndex = idx;
                else
                {
                    // Prefer non-COM1 port automatically
                    int pick = 0;
                    for (int i = 0; i < cboPort.Items.Count; i++)
                    {
                        if (!string.Equals(cboPort.Items[i].ToString(), "COM1", StringComparison.OrdinalIgnoreCase)) { pick = i; break; }
                    }
                    cboPort.SelectedIndex = pick;
                }
            }
        }

        private string SelectedPort()
        {
            if (cboPort.SelectedItem == null)
            {
                MessageBox.Show("Chưa phát hiện cổng COM nào! Hãy cắm mạch CP2102 / CH340 rồi bấm [Quét lại].", "Thiếu cổng COM", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return null;
            }
            return cboPort.SelectedItem.ToString();
        }

        private int SelectedBaud()
        {
            int b = 115200;
            if (cboBaud.SelectedItem != null) int.TryParse(cboBaud.SelectedItem.ToString(), out b);
            return b;
        }

        private void SetUiBusy(bool busy)
        {
            if (this.InvokeRequired) { this.BeginInvoke((Action)(() => SetUiBusy(busy))); return; }
            isBusy = busy;
            cboPort.Enabled = !busy;
            cboBaud.Enabled = !busy;
            btnRefresh.Enabled = !busy;
            btnTestWire.Enabled = !busy;
            btnInfo.Enabled = !busy;
            btnReadRom.Enabled = !busy;
            btnWriteRom.Enabled = !busy;
            btnConvertUpd.Enabled = !busy;
            btnModGroup.Enabled = !busy;
            btnCloudHub.Enabled = !busy;
            btnStop.Enabled = busy;
            if (!busy) { SetProgress(0, "Sẵn sàng."); }
        }

        private void SetProgress(int pct, string text)
        {
            if (this.InvokeRequired) { this.BeginInvoke((Action)(() => SetProgress(pct, text))); return; }
            int v = Math.Max(0, Math.Min(100, pct));
            pbWork.Value = Math.Min(101, v + 1);
            pbWork.Value = v;
            lblStatus.Text = text;
        }

        private void AppendLog(string line, Color color)
        {
            if (this.InvokeRequired) { this.BeginInvoke((Action)(() => AppendLog(line, color))); return; }
            if (rtbLog.IsDisposed) return;
            rtbLog.SelectionStart = rtbLog.TextLength;
            rtbLog.SelectionColor = color;
            rtbLog.AppendText(line + "\r\n");
            rtbLog.ScrollToCaret();
        }


        private void RunModGroupCount()
        {
            using (OpenFileDialog ofd = new OpenFileDialog())
            {
                ofd.Title = "Chọn file JX5918 (.upd hoặc ROM 1MB .bin) muốn đổi số Group";
                ofd.Filter = "Firmware JX5918 (*.upd;*.bin)|*.upd;*.bin|File nạp USB (*.upd)|*.upd|ROM 1MB (*.bin)|*.bin";
                if (ofd.ShowDialog(this) != DialogResult.OK) return;

                AppendLog("\r\n--- PHÂN TÍCH SỐ GROUP TRONG MÃ MÁY XCOD ---", Color.FromArgb(251, 191, 36));
                BluetrumXcodGroupInfo info;
                try
                {
                    info = BluetrumXcodGroupPatcher.Inspect(ofd.FileName);
                    AppendLog(info.SummaryText, Color.FromArgb(226, 232, 240));
                }
                catch (Exception ex)
                {
                    AppendLog("✖ LỖI: " + ex.Message, Color.FromArgb(248, 113, 113));
                    MessageBox.Show(this, ex.Message, "Không thể đổi số Group", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }

                int maxGroups = Math.Max(info.PhysicalGroupCount, info.CurrentGroupCount);
                if (maxGroups < 2) maxGroups = 5;

                int chosen = -1;
                using (Form dlg = new Form())
                {
                    dlg.Text = "Chọn Số Group Muốn Chạy (JX5918 / AB5301A)";
                    dlg.Size = new Size(440, 260);
                    dlg.StartPosition = FormStartPosition.CenterParent;
                    dlg.FormBorderStyle = FormBorderStyle.FixedDialog;
                    dlg.MaximizeBox = false;
                    dlg.MinimizeBox = false;
                    dlg.BackColor = Color.FromArgb(248, 250, 252);
                    dlg.Font = new Font("Segoe UI", 9F);

                    Label lblInfo = new Label
                    {
                        Text = "File: " + Path.GetFileName(info.FilePath) + "\r\n" + info.SummaryText,
                        Location = new Point(16, 14),
                        Size = new Size(396, 106),
                        ForeColor = Color.FromArgb(30, 41, 59)
                    };
                    Label lblPick = new Label
                    {
                        Text = "Chọn số Group mới:",
                        Location = new Point(16, 132),
                        AutoSize = true,
                        Font = new Font("Segoe UI", 9F, FontStyle.Bold),
                        ForeColor = Color.FromArgb(15, 23, 42)
                    };
                    ComboBox cboG = new ComboBox
                    {
                        Location = new Point(155, 129),
                        Size = new Size(252, 26),
                        DropDownStyle = ComboBoxStyle.DropDownList
                    };
                    for (int g = 1; g <= maxGroups; g++)
                    {
                        StringBuilder cycle = new StringBuilder();
                        for (int k = 1; k <= g; k++) cycle.Append(k + " → ");
                        cycle.Append("1");
                        cboG.Items.Add(string.Format("{0} Group  ({1})", g, cycle.ToString()));
                    }
                    cboG.SelectedIndex = Math.Min(maxGroups - 1, Math.Max(0, (info.CurrentGroupCount == 5 && maxGroups >= 3) ? 2 : info.CurrentGroupCount - 1));

                    Button btnOk = new Button
                    {
                        Text = "✔ Tạo File Mới",
                        Location = new Point(195, 174),
                        Size = new Size(120, 34),
                        FlatStyle = FlatStyle.Flat,
                        BackColor = Color.FromArgb(5, 150, 105),
                        ForeColor = Color.White,
                        Font = new Font("Segoe UI", 9F, FontStyle.Bold),
                        DialogResult = DialogResult.OK
                    };
                    btnOk.FlatAppearance.BorderSize = 0;

                    Button btnCancel = new Button
                    {
                        Text = "Hủy",
                        Location = new Point(323, 174),
                        Size = new Size(84, 34),
                        FlatStyle = FlatStyle.Flat,
                        BackColor = Color.FromArgb(148, 163, 184),
                        ForeColor = Color.White,
                        DialogResult = DialogResult.Cancel
                    };
                    btnCancel.FlatAppearance.BorderSize = 0;

                    dlg.Controls.AddRange(new Control[] { lblInfo, lblPick, cboG, btnOk, btnCancel });
                    dlg.AcceptButton = btnOk;
                    dlg.CancelButton = btnCancel;
                    if (dlg.ShowDialog(this) != DialogResult.OK) return;
                    chosen = cboG.SelectedIndex + 1;
                }

                using (SaveFileDialog sfd = new SaveFileDialog())
                {
                    string ext = Path.GetExtension(ofd.FileName);
                    string baseName = Path.GetFileNameWithoutExtension(ofd.FileName);
                    sfd.Title = string.Format("Lưu file đã đổi thành {0} Group", chosen);
                    sfd.Filter = info.IsUpd ? "Bluetrum USB Firmware (*.upd)|*.upd" : "Bluetrum ROM 1MB (*.bin)|*.bin";
                    sfd.FileName = info.IsUpd ? "JX5918.upd" : (baseName + "_" + chosen + "GROUP" + ext);
                    sfd.InitialDirectory = Path.GetDirectoryName(ofd.FileName);
                    if (sfd.ShowDialog(this) != DialogResult.OK) return;

                    try
                    {
                        string report;
                        bool ok = BluetrumXcodGroupPatcher.Patch(ofd.FileName, sfd.FileName, chosen, out report);
                        AppendLog(report, Color.FromArgb(74, 222, 128));
                        lblStatus.Text = string.Format("Đã đổi thành {0} Group & tự kiểm định CRC thành công 100%!", chosen);
                        MessageBox.Show(this, report, "Đổi Số Group Thành Công", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    }
                    catch (Exception ex)
                    {
                        AppendLog("✖ LỖI: " + ex.Message, Color.FromArgb(248, 113, 113));
                        MessageBox.Show(this, "Lỗi khi vá số Group:\n" + ex.Message, "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    }
                }
            }
        }

        private void RunConvertBinToUpd()
        {
            using (OpenFileDialog ofd = new OpenFileDialog())
            {
                ofd.Title = "Chọn file ROM Bluetrum 1MB (.bin) đã hút từ mạch";
                ofd.Filter = "Bluetrum ROM Dump (*.bin)|*.bin";
                if (ofd.ShowDialog(this) != DialogResult.OK) return;

                using (SaveFileDialog sfd = new SaveFileDialog())
                {
                    sfd.Title = "Lưu file nạp USB (.upd)";
                    sfd.Filter = "Bluetrum USB Firmware (*.upd)|*.upd";
                    sfd.FileName = "JX5918.upd";
                    sfd.InitialDirectory = Path.GetDirectoryName(ofd.FileName);
                    if (sfd.ShowDialog(this) != DialogResult.OK) return;

                    AppendLog("\r\n--- CONVERT ROM (.BIN) → (.UPD) ---", Color.FromArgb(129, 140, 248));
                    try
                    {
                        string report;
                        bool ok = BluetrumUartFlasher.ConvertRomBinToUpd(ofd.FileName, sfd.FileName, out report);
                        AppendLog(report, ok ? Color.FromArgb(74, 222, 128) : Color.FromArgb(248, 113, 113));
                        lblStatus.Text = ok ? "Convert .BIN → .UPD thành công 100%!" : "Convert thất bại (xem nhật ký).";
                        MessageBox.Show(this, report, ok ? "Convert .BIN → .UPD Thành Công" : "Lỗi Convert",
                            MessageBoxButtons.OK, ok ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
                    }
                    catch (Exception ex)
                    {
                        AppendLog("✖ LỖI: " + ex.Message, Color.FromArgb(248, 113, 113));
                        MessageBox.Show(this, "Lỗi khi chuyển đổi:\n" + ex.Message, "Lỗi Convert", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    }
                }
            }
        }

        private void RunTestWire()
        {
            string port = SelectedPort();
            if (port == null) return;
            string detail;
            bool ok = BluetrumUartFlasher.TestLoopback(port, out detail);
            AppendLog("[TEST " + port + "] " + detail, ok ? Color.FromArgb(74, 222, 128) : Color.FromArgb(248, 113, 113));
            lblStatus.Text = ok ? "Mạch nạp 1 dây OK 100%!" : "Kiểm tra lại trở TXD-RXD!";
        }

        private void RunIdentify()
        {
            string port = SelectedPort();
            if (port == null) return;
            int baud = SelectedBaud();
            bool reboot = chkAutoReboot.Checked;
            cancelFlag = false;
            SetUiBusy(true);
            SetProgress(15, "Đang chờ bắt tay BootROM trên " + port + "... Hãy BẬT NGUỒN mạch loa!");
            AppendLog("\r\n--- ĐỌC THÔNG TIN CHIP (" + port + " @ " + baud + ") ---", Color.FromArgb(56, 189, 248));

            ThreadPool.QueueUserWorkItem(_ => {
                try
                {
                    var info = BluetrumUartFlasher.IdentifyChip(port, baud, reboot,
                        msg => AppendLog(msg, Color.FromArgb(226, 232, 240)),
                        () => cancelFlag);
                    SetProgress(100, string.Format("Đọc xong: {0} • Code Key: {1:X8} • Flash {2:N0} B", info.ChipIdText, info.CodeKey, info.FlashSize));
                    AppendLog("✔ HOÀN TẤT ĐỌC THÔNG TIN CHIP!", Color.FromArgb(74, 222, 128));
                }
                catch (OperationCanceledException)
                {
                    AppendLog("⏹ Đã dừng thao tác.", Color.Orange);
                }
                catch (Exception ex)
                {
                    AppendLog("✖ LỖI: " + ex.Message, Color.FromArgb(248, 113, 113));
                }
                finally { SetUiBusy(false); }
            });
        }

        private void RunReadRom()
        {
            string port = SelectedPort();
            if (port == null) return;
            using (SaveFileDialog sfd = new SaveFileDialog())
            {
                sfd.Title = "Chọn nơi lưu file ROM Bluetrum (.bin)";
                sfd.Filter = "Bluetrum ROM Dump (*.bin)|*.bin";
                sfd.FileName = "Bluetrum_ROM_1MB.bin";
                if (sfd.ShowDialog(this) != DialogResult.OK) return;

                string outPath = sfd.FileName;
                int baud = SelectedBaud();
                bool reboot = chkAutoReboot.Checked;
                cancelFlag = false;
                SetUiBusy(true);
                SetProgress(2, "Đang chờ bắt tay trên " + port + "... Hãy BẬT NGUỒN mạch loa!");
                AppendLog("\r\n--- HÚT FULL ROM (" + port + " @ " + baud + ") ---", Color.FromArgb(74, 222, 128));

                ThreadPool.QueueUserWorkItem(_ => {
                    try
                    {
                        var info = BluetrumUartFlasher.ReadFullFlash(port, baud, outPath, reboot,
                            msg => AppendLog(msg, Color.FromArgb(226, 232, 240)),
                            (p, txt) => SetProgress(p, txt),
                            () => cancelFlag);
                        this.BeginInvoke((Action)(() => {
                            MessageBox.Show(this,
                                string.Format("Hút ROM thành công 100%!\n\n• File: {0}\n• Chip: {1}\n• Code Key: {2:X8}\n• Dung lượng: {3:N0} bytes\n(Đã tự lưu kèm file .txt ghi chú Code Key)",
                                outPath, info.ChipIdText, info.CodeKey, info.FlashSize),
                                "Hút ROM Thành Công", MessageBoxButtons.OK, MessageBoxIcon.Information);
                            TrySyncRomToCloudAsync(outPath, string.Format("{0:X6}", info.FlashDeviceId));
                        }));
                    }
                    catch (OperationCanceledException)
                    {
                        AppendLog("⏹ Đã hủy hút ROM.", Color.Orange);
                    }
                    catch (Exception ex)
                    {
                        AppendLog("✖ LỖI: " + ex.Message, Color.FromArgb(248, 113, 113));
                    }
                    finally { SetUiBusy(false); }
                });
            }
        }

        private void OpenCloudRomHub()
        {
            if (!BluetrumCloudRomHub.EnsureCloudConsent(this, true))
            {
                AppendLog("☁️ Bạn đang dùng chế độ Offline. Chọn [Yes] để tham gia Kho ROM Chung và tải ROM.", Color.Orange);
                return;
            }
            using (CloudRomHubForm hub = new CloudRomHubForm())
                hub.ShowDialog(this);
        }

        private void TrySyncRomToCloudAsync(string binPath, string flashId)
        {
            if (BluetrumCloudRomHub.GetCloudConsent() != 1) return;
            ThreadPool.QueueUserWorkItem(_ => {
                try
                {
                    byte[] cleaned, gz;
                    string sha, chip, btName;
                    int groups, groupSize;
                    BluetrumCloudRomHub.PrepareRomForUpload(binPath, out cleaned, out gz, out sha, out chip, out btName, out groups, out groupSize);

                    string existingModel;
                    if (BluetrumCloudRomHub.CheckExists(sha, out existingModel))
                    {
                        AppendLog("☁️ Kho ROM Chung: Bản ROM này đã có sẵn trên Server (" + existingModel + "), tự bỏ qua trùng lặp.", Color.FromArgb(56, 189, 248));
                        return;
                    }

                    if (this.IsDisposed) return;
                    this.BeginInvoke((Action)(() => {
                        string suggested = BluetrumCloudRomHub.SuggestModelFromFingerprint(binPath, btName, groups, groupSize);
                        string note = string.Format("Đại lý ơi! Bản ROM này là đời mạch mới và rất hữu ích — hãy đặt đúng tên Model để góp lên Kho ROM Dự Phòng cứu mạch cho anh em nhé!\r\n(Chip: {0}  •  Flash: {1}  •  {2} Group ({3}B)  •  BT: {4})",
                            chip, string.IsNullOrEmpty(flashId) ? "-" : flashId, groups, groupSize, string.IsNullOrEmpty(btName) ? "-" : btName);
                        string model = CloudRomHubForm.PromptModelName(this, suggested, "Đóng góp ROM mới vào Kho Dự Phòng SoniMax", note, true);
                        if (string.IsNullOrEmpty(model))
                        {
                            AppendLog("☁️ Đã bỏ qua đồng bộ bản ROM này lên Kho Chung.", Color.FromArgb(148, 163, 184));
                            return;
                        }
                        if (groups > 0 && model.IndexOf("G-", StringComparison.OrdinalIgnoreCase) < 0 && model.IndexOf("Group", StringComparison.OrdinalIgnoreCase) < 0)
                            model += (groupSize > 0) ? string.Format(" [{0}G-{1}B]", groups, groupSize) : string.Format(" [{0}G]", groups);

                        ThreadPool.QueueUserWorkItem(__ => {
                            try
                            {
                                bool dup;
                                string msg;
                                BluetrumCloudRomHub.UploadRom(binPath, model, flashId, null, out dup, out msg);
                                AppendLog(msg, dup ? Color.FromArgb(56, 189, 248) : Color.FromArgb(74, 222, 128));
                            }
                            catch (Exception uex)
                            {
                                AppendLog("☁️ Không thể đồng bộ lên Kho ROM Chung: " + uex.Message, Color.Orange);
                            }
                        });
                    }));
                }
                catch (Exception uex)
                {
                    AppendLog("☁️ Không thể kiểm tra Kho ROM Chung: " + uex.Message, Color.Orange);
                }
            });
        }

        private void RunWriteRom()
        {
            string port = SelectedPort();
            if (port == null) return;
            using (OpenFileDialog ofd = new OpenFileDialog())
            {
                ofd.Title = "Chọn file ROM Bluetrum (.bin) để nạp cứu mạch";
                ofd.Filter = "Bluetrum ROM Dump (*.bin)|*.bin|All Files (*.*)|*.*";
                if (ofd.ShowDialog(this) != DialogResult.OK) return;

                string inPath = ofd.FileName;
                if (MessageBox.Show(this,
                    "Xác nhận XÓA Flash cũ và NẠP file ROM này vào chip Bluetrum trên " + port + "?\n\n" + Path.GetFileName(inPath),
                    "Xác nhận Nạp Cứu ROM", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
                    return;

                int baud = SelectedBaud();
                bool reboot = chkAutoReboot.Checked;
                cancelFlag = false;
                SetUiBusy(true);
                SetProgress(2, "Đang chờ bắt tay trên " + port + "... Hãy BẬT NGUỒN mạch loa!");
                AppendLog("\r\n--- NẠP CỨU MẠCH (" + port + " @ " + baud + ") ---", Color.FromArgb(248, 113, 113));

                ThreadPool.QueueUserWorkItem(_ => {
                    try
                    {
                        var info = BluetrumUartFlasher.WriteFlashFromFile(port, baud, inPath, reboot,
                            msg => AppendLog(msg, Color.FromArgb(226, 232, 240)),
                            (p, txt) => SetProgress(p, txt),
                            () => cancelFlag);
                        this.BeginInvoke((Action)(() => {
                            MessageBox.Show(this,
                                string.Format("Nạp cứu mạch thành công 100%!\n\n• Chip: {0}\n• Code Key: {1:X8}\nMạch đã sẵn sàng hoạt động!",
                                info.ChipIdText, info.CodeKey),
                                "Nạp Cứu Mạch Thành Công", MessageBoxButtons.OK, MessageBoxIcon.Information);
                        }));
                    }
                    catch (OperationCanceledException)
                    {
                        AppendLog("⏹ Đã hủy nạp ROM.", Color.Orange);
                    }
                    catch (Exception ex)
                    {
                        AppendLog("✖ LỖI: " + ex.Message, Color.FromArgb(248, 113, 113));
                    }
                    finally { SetUiBusy(false); }
                });
            }
        }

    }
}
