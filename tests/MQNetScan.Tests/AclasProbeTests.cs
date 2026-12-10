using System;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using MQNetScan.Engine;
using MQNetScan.Engine.Contracts;
using MQNetScan.Presentation.Pages;

namespace MQNetScan.Tests
{
    internal static class AclasProbeTests
    {
        public static void Run()
        {
            TestRequestPacket();
            TestFirmwareTokenExtraction();
            TestValidAndInvalidResponses();
            TestLoopbackProbe();
            TestSensitiveSerialMasking();
            TestTopjianDetailsDialog();
        }

        private static void TestRequestPacket()
        {
            Console.WriteLine();
            Console.WriteLine("[ACLAS-1] 探测请求格式");
            TestRunner.BeginCase("UDP 5002 使用固定的 21 字节探针");
            byte[] request = AclasProbeService.GetRequestForTest();
            byte[] expected = new byte[] { 0xAA,0,0,0,0,0x71,0x03,0,0,0,0,0x06,0x24,0x0F,0x41,0x43,0x4C,0x41,0x53,0xB7,0xDD };
            TestRunner.AssertEqual(AclasProbeService.TargetPort, 5002, "探测端口是 UDP 5002");
            TestRunner.AssertEqual(21, request.Length, "探针为 21 字节");
            TestRunner.AssertEqual(BitConverter.ToString(expected), BitConverter.ToString(request), "探针字节完全一致");
        }

        private static void TestFirmwareTokenExtraction()
        {
            Console.WriteLine();
            Console.WriteLine("[ACLAS-FW] 抓包固件版本 token 提取");
            TestRunner.BeginCase("从相邻 ASCII 字段中提取 UTS 版本，不包含噪声前缀");
            TestRunner.AssertEqual("UTS5", AclasProbeService.FindFirmwareToken("P)UTS5 "),
                "P)UTS5 解析为 UTS5");
            TestRunner.AssertEqual("FW2.3", AclasProbeService.FindFirmwareToken("model FW2.3 end"),
                "识别 FW 前缀版本");
            TestRunner.AssertEqual("", AclasProbeService.FindFirmwareToken("NOTUTS5X"),
                "不匹配夹在普通单词内的文本");
        }

        private static void TestValidAndInvalidResponses()
        {
            Console.WriteLine();
            Console.WriteLine("[ACLAS-2] 响应判定和字段解析");
            TestRunner.BeginCase("有效响应识别顶尖秤，错误帧不识别");
            byte[] response = MakeResponse();
            AclasProbeResult parsed = AclasProbeService.ParseResponse(response);
            TestRunner.AssertTrue(parsed.IsTopjian, "合法 ACLAS 帧确认为顶尖秤");
            TestRunner.AssertEqual(271, parsed.ResponseLength, "记录 UDP 响应长度");
            TestRunner.AssertEqual("M3", parsed.Model, "解析系列 M3");
            TestRunner.AssertEqual("UTS5", parsed.Firmware, "解析固件 UTS5");
            TestRunner.AssertEqual("22030677", parsed.SerialNumber, "解析候选序列号");

            byte[] noMagic = (byte[])response.Clone();
            byte[] magic = new byte[] { 0x41, 0x43, 0x4C, 0x41, 0x53 };
            for (int offset = 0; offset <= noMagic.Length - magic.Length; offset++)
            {
                bool match = true;
                for (int j = 0; j < magic.Length; j++) { if (noMagic[offset + j] != magic[j]) { match = false; break; } }
                if (match) { noMagic[offset] = 0x42; }
            }
            TestRunner.AssertTrue(!AclasProbeService.ParseResponse(noMagic).IsTopjian, "缺少 ACLAS 魔数不识别");
            byte[] wrongHeader = (byte[])response.Clone();
            wrongHeader[0] = 0;
            TestRunner.AssertTrue(!AclasProbeService.ParseResponse(wrongHeader).IsTopjian, "错误帧头不识别");
            byte[] wrongCommand = (byte[])response.Clone();
            wrongCommand[6] = 0x08;
            TestRunner.AssertTrue(!AclasProbeService.ParseResponse(wrongCommand).IsTopjian,
                "非基本信息命令不能使用271字节兼容判定");
            byte[] wrongMarker = (byte[])response.Clone();
            wrongMarker[10] = 0;
            TestRunner.AssertTrue(!AclasProbeService.ParseResponse(wrongMarker).IsTopjian, "请求回显不能冒充响应");
            byte[] legacyFrame = (byte[])response.Clone();
            legacyFrame[legacyFrame.Length - 1] = 0xDD;
            TestRunner.AssertTrue(AclasProbeService.ParseResponse(legacyFrame).IsTopjian, "保留DD帧尾形式兼容");
            TestRunner.AssertTrue(!AclasProbeService.Probe(0x7F000001, delegate { return false; }).IsTopjian,
                "取消时不发探针");
            byte[] shortFrame = new byte[63];
            shortFrame[0] = 0xAA; shortFrame[62] = 0xDD;
            TestRunner.AssertTrue(!AclasProbeService.ParseResponse(shortFrame).IsTopjian, "短包不识别");
        }

        private static byte[] MakeResponse()
        {
            // 用户实测 frame 184 的完整 UDP 负载，尾部为 09 99 而不是 DD。
            string hex = "aa000004d271030000000100f5aa4d3301502955545335200032323033303637370048eb523212c0a801e30202030001010800040004005452414345204e554c4c000000000ab123c000088ed00000000000000000000000004d330000a80300000000000000000000000000000000000000000000000000000000000000e00000000000000000000000000000000041434c4153ae00000000000000000000a1080000000000000000000000000000000000000000000000000000000000009797000ec687921b0000000000000030ffd805424b313129761557000000000c015469355a33014551f9ff00000000000000000000000000000000000000000000000000000000000000000000000999";
            byte[] bytes = new byte[hex.Length / 2];
            for (int i = 0; i < bytes.Length; i++) { bytes[i] = Convert.ToByte(hex.Substring(i * 2, 2), 16); }
            return bytes;
        }

        private static void PutAscii(byte[] target, int offset, string value)
        {
            byte[] bytes = System.Text.Encoding.ASCII.GetBytes(value);
            Array.Copy(bytes, 0, target, offset, bytes.Length);
        }

        private static void TestLoopbackProbe()
        {
            Console.WriteLine("[ACLAS-NET] 本机 UDP 请求/响应闭环");
            using (UdpClient server = new UdpClient(new IPEndPoint(IPAddress.Loopback, 5002)))
            {
                server.Client.ReceiveTimeout = 2000;
                Exception failure = null;
                byte[] request = null;
                System.Threading.Thread worker = new System.Threading.Thread(delegate()
                {
                    try
                    {
                        IPEndPoint peer = new IPEndPoint(IPAddress.Any, 0);
                        request = server.Receive(ref peer);
                        byte[] response = MakeResponse();
                        server.Send(response, response.Length, peer);
                    }
                    catch (Exception ex) { failure = ex; }
                });
                worker.IsBackground = true;
                worker.Start();
                uint ip;
                Ipv4Util.TryParse("127.0.0.1", out ip);
                AclasProbeResult result = AclasProbeService.Probe(ip, delegate { return true; });
                worker.Join(2500);
                TestRunner.AssertTrue(failure == null && request != null, "正确IP字节序收到UDP探针");
                TestRunner.AssertTrue(request != null && BitConverter.ToString(request) == BitConverter.ToString(AclasProbeService.GetRequestForTest()), "网络探针字节一致");
                TestRunner.AssertTrue(result.IsTopjian, "网络接收真实271字节响应后识别顶尖秤");
            }
        }

        private static void TestSensitiveSerialMasking()
        {
            Console.WriteLine();
            Console.WriteLine("[ACLAS-3] 序列号默认脱敏");
            TestRunner.BeginCase("详情展示掩码，不默认公开 SN");
            TestRunner.AssertEqual("****0677", AclasProbeService.MaskSerialNumber("22030677"), "仅露出末四位");
            TestRunner.AssertEqual("***", AclasProbeService.MaskSerialNumber("123"), "短序列全掩码");
            TestRunner.AssertEqual("", AclasProbeService.MaskSerialNumber(""), "空序列为空");
        }

        private static void TestTopjianDetailsDialog()
        {
            Console.WriteLine();
            Console.WriteLine("[ACLAS-4] 顶尖秤详细信息窗口");
            TestRunner.BeginCase("展示解析字段并默认隐藏完整序列号");
            uint ip = 0x0A01A8C0;
            HostRecord record = new HostRecord(ip, "00:0E:C6:87:92:1B", new int[] { 5002 });
            record.DeviceName = "SCALE-01";
            record.Role = RolePriority.RoleTopjianScale;
            record.IsTopjianScale = true;
            record.DeviceModel = "M3";
            record.FirmwareVersion = "UTS5";
            record.SerialNumber = "22030677";
            record.ProtocolResponseLength = 271;
            record.ProtocolDetail = "ACLAS UDP 5002 有效响应（271 字节）";
            using (DeviceDetailsDialog dialog = new DeviceDetailsDialog(record))
            {
                FieldInfo f = typeof(DeviceDetailsDialog).GetField("_details", BindingFlags.Instance | BindingFlags.NonPublic);
                System.Windows.Forms.ListView list = (System.Windows.Forms.ListView)f.GetValue(dialog);
                bool serialMasked = false;
                for (int i = 0; i < list.Items.Count; i++)
                {
                    if (list.Items[i].Text == "出厂序列号")
                    {
                        serialMasked = list.Items[i].SubItems[1].Text == "****0677";
                    }
                }
                TestRunner.AssertTrue(serialMasked, "SN 默认显示掩码");
                TestRunner.AssertEqual(12, list.Items.Count, "详细信息含设备概况与协议字段");
            }
        }
    }
}
