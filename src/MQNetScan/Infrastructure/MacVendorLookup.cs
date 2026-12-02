using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;

namespace MQNetScan.Infrastructure
{
    // Wireshark manuf 原格式；只读取地址块和第二列简称，不执行文件内容。
    internal sealed class MacVendorLookup
    {
        internal const int MaxFileBytes = 16 * 1024 * 1024;
        private readonly Dictionary<string, string> _entries = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private static MacVendorLookup _current = new MacVendorLookup();
        private static int _started;
        public static MacVendorLookup Current { get { return Interlocked.CompareExchange(ref _current, null, null); } }

        public static void LoadOnce(Action completed)
        {
            if (Interlocked.CompareExchange(ref _started, 1, 0) != 0) { return; }
            Thread worker = new Thread(delegate()
            {
                MacVendorLookup loaded = Load(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "mac-vendors.dat"));
                Interlocked.Exchange(ref _current, loaded);
                try { if (completed != null) { completed(); } }
                catch (InvalidOperationException) { /* 页面已关闭时忽略迟到通知。 */ }
            });
            worker.IsBackground = true;
            worker.Name = "MAC vendor data";
            worker.Start();
        }

        internal static MacVendorLookup Load(string path)
        {
            MacVendorLookup lookup = new MacVendorLookup();
            try
            {
                using (FileStream file = File.OpenRead(path))
                {
                    if (file.Length > MaxFileBytes) { return lookup; }
                    StringBuilder line = new StringBuilder();
                    int count;
                    int total = 0;
                    bool tooLong = false;
                    // 限制总读取量和单行长度，即使文件在读取期间增长也不无限分配。
                    using (StreamReader reader = new StreamReader(file, new UTF8Encoding(false, true), true))
                    {
                        char[] chars = new char[4096];
                        while ((count = reader.Read(chars, 0, chars.Length)) > 0)
                        {
                            total += count;
                            if (total > MaxFileBytes) { return new MacVendorLookup(); }
                            for (int i = 0; i < count; i++)
                            {
                                char ch = chars[i];
                                if (ch == '\n')
                                {
                                    if (!tooLong) { lookup.AddLine(line.ToString()); }
                                    line.Length = 0;
                                    tooLong = false;
                                }
                                else if (!tooLong)
                                {
                                    if (line.Length >= 4096) { tooLong = true; line.Length = 0; }
                                    else { line.Append(ch); }
                                }
                            }
                        }
                        if (!tooLong) { lookup.AddLine(line.ToString()); }
                    }
                }
            }
            catch (Exception) { return new MacVendorLookup(); }
            return lookup;
        }

        private void AddLine(string line)
        {
            string[] parts = line.Trim().Split(new char[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2 || parts[0].StartsWith("#")) { return; }
            string[] block = parts[0].Split('/');
            string raw = Normalize(block[0]);
            int bits = 24;
            if (block.Length > 2 || (block.Length == 2 && !int.TryParse(block[1], out bits))) { return; }
            if (bits != 24 && bits != 28 && bits != 36) { return; }
            if (raw == null || (block.Length == 1 ? raw.Length != 6 : raw.Length != 12)) { return; }
            int length = bits / 4;
            for (int i = length; i < raw.Length; i++) { if (raw[i] != '0') { return; } }
            string prefix = raw.Substring(0, length);
            // 重复地址块保留第一条，避免顺序变化造成不确定覆盖。
            if (!_entries.ContainsKey(prefix)) { _entries.Add(prefix, parts[1]); }
        }

        internal string Find(string mac)
        {
            string normalized = Normalize(mac);
            if (normalized == null || normalized.Length != 12) { return ""; }
            foreach (int length in new int[] { 9, 7, 6 })
            {
                string vendor;
                if (_entries.TryGetValue(normalized.Substring(0, length), out vendor)) { return vendor; }
            }
            // Supplemental project hint for the commonly used QEMU/KVM default MAC block.
            if (normalized.StartsWith("525400", StringComparison.OrdinalIgnoreCase))
            {
                return "QEMU/KVM virtual NIC";
            }
            return "";
        }

        private static string Normalize(string value)
        {
            if (string.IsNullOrEmpty(value)) { return null; }
            StringBuilder result = new StringBuilder();
            foreach (char ch in value)
            {
                if (ch == ':' || ch == '-') { continue; }
                if (!Uri.IsHexDigit(ch)) { return null; }
                result.Append(char.ToUpperInvariant(ch));
            }
            return result.ToString();
        }
    }
}
