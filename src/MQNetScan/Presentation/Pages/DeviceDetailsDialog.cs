using System;
using System.Drawing;
using System.Text;
using System.Windows.Forms;
using MQNetScan.Engine.Contracts;
using MQNetScan.Engine;

namespace MQNetScan.Presentation.Pages
{
    /// <summary>已识别顶尖秤的信息详情；默认对出厂序列号脱敏。</summary>
    internal sealed class DeviceDetailsDialog : Form
    {
        private readonly HostRecord _record;
        private readonly ListView _details;
        private readonly Button _toggleSerial;
        private bool _showFullSerial;

        public DeviceDetailsDialog(HostRecord record)
        {
            _record = record;
            Text = "设备详细信息 — " + record.IpText;
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ClientSize = new Size(580, 410);

            Label intro = new Label();
            intro.Text = record.IsTopjianScale
                ? "汇总扫描信息及 ACLAS 响应。系列、固件和序列号为解析候选值，可能因固件差异无法确认。"
                : "汇总本次扫描取得的设备名称、MAC 厂商、开放端口和识别依据。";
            intro.Location = new Point(14, 12);
            intro.Size = new Size(548, 34);

            _details = new ListView();
            _details.Location = new Point(14, 52);
            _details.Size = new Size(548, 292);
            _details.View = View.Details;
            _details.FullRowSelect = true;
            _details.GridLines = true;
            _details.HideSelection = false;
            _details.Columns.Add("项目", 135);
            _details.Columns.Add("信息", 390);

            Add("设备类别", record.Role);
            Add("设备 IP", record.IpText);
            Add("设备名称", string.IsNullOrEmpty(record.DeviceName) ? "—" : record.DeviceName);
            Add("MAC 地址", string.IsNullOrEmpty(record.MacAddress) ? "—" : record.MacAddress);
            Add("MAC 厂商", record.VendorDisplay);
            Add("开放 TCP 端口", string.IsNullOrEmpty(record.OpenPortsText) ? "—" : record.OpenPortsText);
            Add("识别依据", record.Evidence);
            Add("协议来源", record.DetectionSource);
            if (record.IsTopjianScale)
            {
                Add("UDP 响应长度", record.ProtocolResponseLength.ToString() + " 字节");
                Add("系列/型号（候选）", string.IsNullOrEmpty(record.DeviceModel) ? "未能从响应中确认" : record.DeviceModel);
                Add("固件版本（候选）", string.IsNullOrEmpty(record.FirmwareVersion) ? "未能从响应中确认" : record.FirmwareVersion);
                Add("出厂序列号", SerialDisplay());
            }

            _toggleSerial = new Button();
            _toggleSerial.Text = "显示完整 SN";
            _toggleSerial.Visible = record.IsTopjianScale && record.SerialNumber.Length > 0;
            _toggleSerial.Location = new Point(14, 360);
            _toggleSerial.Size = new Size(118, 28);
            _toggleSerial.Click += OnToggleSerialClick;

            Button close = new Button();
            close.Text = "关闭";
            close.Location = new Point(462, 360);
            close.Size = new Size(100, 28);
            close.DialogResult = DialogResult.Cancel;

            Controls.Add(intro);
            Controls.Add(_details);
            Controls.Add(_toggleSerial);
            Controls.Add(close);
            CancelButton = close;
        }

        private void Add(string name, string value)
        {
            ListViewItem item = new ListViewItem(name);
            item.SubItems.Add(string.IsNullOrEmpty(value) ? "—" : value);
            _details.Items.Add(item);
        }

        private string SerialDisplay()
        {
            if (string.IsNullOrEmpty(_record.SerialNumber)) { return "未能从响应中确认"; }
            return _showFullSerial ? _record.SerialNumber : AclasProbeService.MaskSerialNumber(_record.SerialNumber);
        }

        private void OnToggleSerialClick(object sender, EventArgs e)
        {
            _showFullSerial = !_showFullSerial;
            _toggleSerial.Text = _showFullSerial ? "隐藏 SN" : "显示完整 SN";
            _details.Items[_details.Items.Count - 1].SubItems[1].Text = SerialDisplay();
        }
    }
}
