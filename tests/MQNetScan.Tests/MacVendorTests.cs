using System;
using System.IO;
using System.Text;
using System.Reflection;
using System.Windows.Forms;
using MQNetScan.Infrastructure;
using MQNetScan.Presentation;
using MQNetScan.Presentation.Pages;

namespace MQNetScan.Tests
{
    internal static class MacVendorTests
    {
        public static void Run()
        {
            Console.WriteLine("[VENDOR] Wireshark 原格式与最长前缀匹配");
            string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".dat");
            try
            {
                File.WriteAllText(path, "# test\n00:11:22\tShort24\tFull Name\n00:11:22:30:00:00/28 Short28 Full\n00:11:22:33:40:00/36 Short36 Full\n00:11:22 Duplicate\nbad line\n00:11:22:30:00:00/27 Bad\n", Encoding.UTF8);
                MacVendorLookup lookup = MacVendorLookup.Load(path);
                TestRunner.AssertEqual("Short36", lookup.Find("00-11-22-33-44-55"), "36 位优先");
                TestRunner.AssertEqual("Short28", lookup.Find("0011223ABCDE"), "28 位优先");
                TestRunner.AssertEqual("Short24", lookup.Find("00:11:22:99:AA:BB"), "24 位与首次重复记录");
                TestRunner.AssertEqual("", lookup.Find("AA:BB:CC:00:00:00"), "未命中回退条件");
                TestRunner.AssertEqual("QEMU/KVM virtual NIC", lookup.Find("52:54:00:12:34:56"),
                    "Wireshark库未列出时项目补充识别QEMU/KVM前缀");
                TestRunner.AssertEqual("", lookup.Find("invalid"), "非法 MAC 无匹配");
                TestRunner.AssertEqual("", MacVendorLookup.Load(path + ".missing").Find("001122334455"), "缺库不影响运行");
                File.WriteAllBytes(path, new byte[] { 0xFF, 0xFF, 0xFF });
                TestRunner.AssertEqual("", MacVendorLookup.Load(path).Find("001122334455"), "损坏编码静默回退");
                using (FileStream file = File.Create(path)) { file.SetLength(MacVendorLookup.MaxFileBytes + 1); }
                TestRunner.AssertEqual("", MacVendorLookup.Load(path).Find("001122334455"), "超限数据文件拒绝加载");

                MQNetScan.Engine.Contracts.HostRecord record = new MQNetScan.Engine.Contracts.HostRecord(
                    0, "00:11:22:33:44:55", new int[0]);
                record.VendorDisplay = "Short36";
                ListViewItem row = MQNetScan.Presentation.Common.ListViewHelper.BuildItem(record, 1);
                TestRunner.AssertEqual("Short36", row.SubItems[MQNetScan.Presentation.Common.ListViewHelper.ColOui].Text,
                    "列表显示厂商简称");
                MQNetScan.Application.ReportInput input = new MQNetScan.Application.ReportInput();
                input.Hosts = new System.Collections.Generic.List<MQNetScan.Engine.Contracts.HostRecord>();
                input.Hosts.Add(record);
                TestRunner.AssertTrue(MQNetScan.Application.ReportBuilder.Build(input).Contains("Short36"), "报告保留厂商简称");
            }
            finally { if (File.Exists(path)) { File.Delete(path); } }

            Console.WriteLine("[JUMP] 单点测通按 TAB 对象跳转");
            using (MainForm form = new MainForm())
            {
                Type type = typeof(MainForm);
                TabControl tabs = (TabControl)type.GetField("tabMain", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(form);
                TabPage tools = (TabPage)type.GetField("tabTools", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(form);
                bool foundShare = false;
                foreach (TabPage tab in tabs.TabPages) { if (tab.Text == "局域网快传") foundShare = true; }
                TestRunner.AssertTrue(foundShare, "主界面包含局域网快传 TAB");
                // 调换顺序，确保不依赖任何固定位置。
                tabs.TabPages.Remove(tools);
                tabs.TabPages.Add(tools);
                type.GetMethod("OnSingleTestRequested", BindingFlags.Instance | BindingFlags.NonPublic)
                    .Invoke(form, new object[] { null, new SingleTestEventArgs("192.0.2.10", 9100) });
                TestRunner.AssertTrue(tabs.SelectedTab == tools, "正确跳到便捷功能");
            }
        }
    }
}
