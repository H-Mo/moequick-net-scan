using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;

namespace MQNetScan.Engine
{
    internal sealed class AclasProbeResult
    {
        public bool IsTopjian { get; private set; }
        public int ResponseLength { get; private set; }
        public string Model { get; private set; }
        public string Firmware { get; private set; }
        public string SerialNumber { get; private set; }
        public string Detail { get; private set; }

        public AclasProbeResult(bool isTopjian, int responseLength, string model,
            string firmware, string serialNumber, string detail)
        {
            IsTopjian = isTopjian;
            ResponseLength = responseLength;
            Model = model ?? "";
            Firmware = firmware ?? "";
            SerialNumber = serialNumber ?? "";
            Detail = detail ?? "";
        }

        public static AclasProbeResult NotRecognized(string detail)
        {
            return new AclasProbeResult(false, 0, "", "", "", detail);
        }
    }

    /// <summary>ACLAS/顶尖秤 UDP 5002 单次主动探测。只依赖显式协议响应进行识别。</summary>
    internal static class AclasProbeService
    {
        public const int TargetPort = 5002;
        public const int TimeoutMs = 300;
        public const int MaxDatagramBytes = 2048;
        private static readonly byte[] Request = new byte[]
        {
            0xAA, 0x00, 0x00, 0x00, 0x00, 0x71, 0x03, 0x00, 0x00, 0x00, 0x00,
            0x06, 0x24, 0x0F, 0x41, 0x43, 0x4C, 0x41, 0x53, 0xB7, 0xDD
        };

        public static AclasProbeResult Probe(uint address, Func<bool> shouldContinue)
        {
            if (shouldContinue != null && !shouldContinue()) { return AclasProbeResult.NotRecognized("探测已取消"); }
            try
            {
                IPAddress ip = IPAddress.Parse(Ipv4Util.Format(address));
                using (UdpClient client = new UdpClient(AddressFamily.InterNetwork))
                {
                    client.Client.SendTimeout = TimeoutMs;
                    client.Client.ReceiveTimeout = TimeoutMs;
                    client.Connect(ip, TargetPort);
                    client.Send(Request, Request.Length);
                    IPEndPoint remote = new IPEndPoint(IPAddress.Any, 0);
                    byte[] response = client.Receive(ref remote);
                    if (shouldContinue != null && !shouldContinue())
                    {
                        return AclasProbeResult.NotRecognized("探测已取消");
                    }
                    return ParseResponse(response);
                }
            }
            catch (SocketException ex)
            {
                return AclasProbeResult.NotRecognized(ex.SocketErrorCode == SocketError.TimedOut
                    ? "UDP 5002 未收到响应（超时，不代表设备离线）"
                    : "UDP 探测未收到有效响应：" + ex.SocketErrorCode);
            }
            catch (Exception ex) { return AclasProbeResult.NotRecognized("UDP 探测失败：" + ex.Message); }
        }

        internal static byte[] GetRequestForTest() { return (byte[])Request.Clone(); }

        internal static AclasProbeResult ParseResponse(byte[] response)
        {
            if (response == null) { return AclasProbeResult.NotRecognized("没有响应数据"); }
            if (response.Length < 64 || response.Length > MaxDatagramBytes || response[0] != 0xAA)
            {
                return AclasProbeResult.NotRecognized("响应帧头或长度不符合 ACLAS 特征");
            }
            // 实测基本信息结构体没有 DD 结束符；71 03 为查询命令，字节 10 为响应标记。
            bool capturedInfoFrame = response.Length == 271 && response[5] == 0x71
                && response[6] == 0x03 && response[10] == 0x01;
            if (response[response.Length - 1] != 0xDD && !capturedInfoFrame)
            {
                return AclasProbeResult.NotRecognized("响应不是受支持的 ACLAS 信息帧");
            }
            if (!Contains(response, new byte[] { 0x41, 0x43, 0x4C, 0x41, 0x53 }))
            {
                return AclasProbeResult.NotRecognized("响应未包含 ACLAS 标识");
            }

            List<string> strings = ExtractAsciiStrings(response, 3);
            string firmware = FindFirmware(strings);
            string model = FindModel(strings, firmware);
            if (model.Length == 0) { model = FindModelToken(response, firmware); }
            string serial = FindSerial(strings);
            string detail = "ACLAS UDP 5002 有效响应（" + response.Length + " 字节）";
            if (model.Length > 0) { detail += "；系列/型号 " + model; }
            if (firmware.Length > 0) { detail += "；固件 " + firmware; }
            return new AclasProbeResult(true, response.Length, model, firmware, serial, detail);
        }

        internal static string MaskSerialNumber(string serial)
        {
            if (string.IsNullOrEmpty(serial)) { return ""; }
            if (serial.Length <= 4) { return new string('*', serial.Length); }
            return new string('*', serial.Length - 4) + serial.Substring(serial.Length - 4);
        }

        private static bool Contains(byte[] data, byte[] token)
        {
            return IndexOf(data, token) >= 0;
        }

        private static int IndexOf(byte[] data, byte[] token)
        {
            for (int i = 0; i <= data.Length - token.Length; i++)
            {
                int j;
                for (j = 0; j < token.Length; j++) { if (data[i + j] != token[j]) { break; } }
                if (j == token.Length) { return i; }
            }
            return -1;
        }

        private static List<string> ExtractAsciiStrings(byte[] data, int minLength)
        {
            List<string> result = new List<string>();
            int start = -1;
            for (int i = 0; i <= data.Length; i++)
            {
                bool printable = i < data.Length && data[i] >= 32 && data[i] <= 126;
                if (printable && start < 0) { start = i; }
                if (!printable && start >= 0)
                {
                    if (i - start >= minLength) { result.Add(Encoding.ASCII.GetString(data, start, i - start).Trim()); }
                    start = -1;
                }
            }
            return result;
        }

        internal static string FindFirmwareToken(string value)
        {
            if (string.IsNullOrEmpty(value)) { return ""; }
            Match match = Regex.Match(value, @"(?:^|[^A-Za-z0-9])(UTS[0-9A-Za-z._-]{1,12}|FW[0-9A-Za-z._-]{1,12})(?=$|[^A-Za-z0-9._-])",
                RegexOptions.IgnoreCase);
            return match.Success ? match.Groups[1].Value : "";
        }

        private static string FindFirmware(IList<string> strings)
        {
            for (int i = 0; i < strings.Count; i++)
            {
                string token = FindFirmwareToken(strings[i]);
                if (token.Length > 0) { return token; }
            }
            return "";
        }

        private static string FindModel(IList<string> strings, string firmware)
        {
            for (int i = 0; i < strings.Count; i++)
            {
                string value = strings[i];
                if (value == "ACLAS" || value == firmware) { continue; }
                if (Regex.IsMatch(value, @"^(M\d+|LS\d+[A-Z0-9]*)$", RegexOptions.IgnoreCase)) { return value; }
            }
            return "";
        }

        private static string FindModelToken(byte[] data, string firmware)
        {
            int magic = IndexOf(data, new byte[] { 0x41, 0x43, 0x4C, 0x41, 0x53 });
            if (magic < 0) { return ""; }
            for (int i = 12; i + 1 < magic; i++)
            {
                if (data[i] == (byte)'M' && data[i + 1] >= (byte)'1' && data[i + 1] <= (byte)'9')
                {
                    return Encoding.ASCII.GetString(data, i, 2);
                }
                if (i + 3 < data.Length && data[i] == (byte)'L' && data[i + 1] == (byte)'S'
                    && data[i + 2] >= (byte)'1' && data[i + 2] <= (byte)'9'
                    && (data[i + 3] == (byte)'X' || data[i + 3] == (byte)'x'))
                {
                    int length = i + 4 < data.Length && char.IsLetterOrDigit((char)data[i + 4]) ? 5 : 4;
                    return Encoding.ASCII.GetString(data, i, length);
                }
            }
            return "";
        }

        private static string FindSerial(IList<string> strings)
        {
            for (int i = 0; i < strings.Count; i++)
            {
                if (Regex.IsMatch(strings[i], @"^\d{6,20}$")) { return strings[i]; }
            }
            return "";
        }
    }
}
