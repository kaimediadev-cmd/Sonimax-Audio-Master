using System;
using System.IO;
using System.Text;
using System.Collections.Generic;

namespace BluetrumTools
{
    public class BluetrumExtractor
    {
        private static uint[] lfsrTable = new uint[256];

        static BluetrumExtractor()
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

        public static void Extract(string updPath, string outDir)
        {
            if (!File.Exists(updPath))
            {
                Console.WriteLine("File not found: " + updPath);
                return;
            }

            byte[] upd = File.ReadAllBytes(updPath);
            Console.WriteLine("Reading: " + Path.GetFileName(updPath) + " (" + upd.Length + " bytes)");

            // 1. Find XRES tag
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
                Console.WriteLine("ERROR: XRES tag not found!");
                return;
            }

            uint rh_hsize = BitConverter.ToUInt32(upd, xresOffset + 4);
            uint rh_dsize = BitConverter.ToUInt32(upd, xresOffset + 8);
            int dataoff = xresOffset + (int)rh_hsize;
            int dataend = (dataoff + (int)rh_dsize + 0xFFF) & ~0xFFF;
            if (dataend > upd.Length) dataend = upd.Length;

            Console.WriteLine(string.Format("Found XRES at 0x{0:X6}: Header={1} bytes, Data={2} bytes, DataEnd=0x{3:X6}",
                xresOffset, rh_hsize, rh_dsize, dataend));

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
                    LfsrCipher(data, off, curSize, (uint)blockcrc);
                }
            }

            Directory.CreateDirectory(outDir);

            // Check for ENTR magic (\xC5\xCE\xD4\xD2)
            if (data.Length >= 32 && data[0] == 0xC5 && data[1] == 0xCE && data[2] == 0xD4 && data[3] == 0xD2)
            {
                uint entcnt = BitConverter.ToUInt32(data, 28);
                Console.WriteLine("ENTR Magic matched! Total entries: " + entcnt);

                uint baseAddr = 0x11000000;
                if (entcnt > 0)
                {
                    uint firstAddr = BitConverter.ToUInt32(data, 32 + 24);
                    baseAddr = firstAddr & 0xFF000000;
                    if ((firstAddr - baseAddr) > 0x100000) baseAddr = firstAddr & 0xFFF00000;
                }

                Console.WriteLine(string.Format("Using base address: 0x{0:X8}", baseAddr));

                List<string> orderLines = new List<string>();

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

                    if (string.IsNullOrEmpty(ename)) continue;

                    orderLines.Add(string.Format("{0},{1},{2}", ename, eoff, esize));
                    Console.WriteLine(string.Format("  #{0:D2}: [{1,-24}] @0x{2:X6}, Size: {3,6:N0} bytes", i, ename, eoff, esize));

                    if (esize > 0 && eoff >= 0 && eoff + esize <= data.Length)
                    {
                        byte[] fileData = new byte[esize];
                        Array.Copy(data, eoff, fileData, 0, (int)esize);
                        string outFile = Path.Combine(outDir, ename);
                        File.WriteAllBytes(outFile, fileData);
                    }
                }

                File.WriteAllLines(Path.Combine(outDir, "00__order__00.txt"), orderLines.ToArray());
                Console.WriteLine("SUCCESS! All audio resources extracted to: " + outDir);
            }
            else
            {
                Console.WriteLine(string.Format("ENTR Magic mismatch: 0x{0:X2} 0x{1:X2} 0x{2:X2} 0x{3:X2}",
                    data[0], data[1], data[2], data[3]));
                File.WriteAllBytes(Path.Combine(outDir, "decrypted_res.bin"), data);
            }
        }

        public static void ExtractCli(string[] args)
        {
            if (args.Length < 2)
            {
                Console.WriteLine("Usage: BluetrumExtractor.exe <input.upd> <output_dir>");
                return;
            }
            Extract(args[0], args[1]);
        }
    }
}
