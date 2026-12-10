using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Net.Sockets;
using System.Threading;
using System.Windows.Forms;
using MQNetScan.Infrastructure;

namespace MQNetScan.Presentation.Pages
{
    /// <summary>单向局域网目录分享控制页。</summary>
    internal sealed class LanTransferPage : UserControl
    {
        private readonly TextBox _directory;
        private readonly ComboBox _adapter;
        private readonly Button _browse;
        private readonly Button _startStop;
        private readonly TextBox _address;
        private readonly Button _copy;
        private readonly Label _status;
        private readonly Label _fileCount;
        private readonly LanFileServer _server = new LanFileServer();
        private bool _busy;
        private volatile bool _disposed;
        private readonly object _countGate = new object();
        private bool _countWorkerRunning;
        private string _pendingCountPath;
        private int _countGeneration;
        private IList<AdapterInfo> _adapters = new List<AdapterInfo>();

        public LanTransferPage()
        {
            Dock = DockStyle.Fill;
            BackColor = Color.White;
            Label heading = new Label(); heading.Text = "局域网快传"; heading.Font = new Font(Font, FontStyle.Bold); heading.Location = new Point(20, 20); heading.Size = new Size(500, 26);
            Label guide = new Label(); guide.Text = "选择共享目录并开启服务。能访问下方 IP 和端口的局域网设备均可浏览和下载文件；本服务不接收上传。"; guide.Location = new Point(20, 54); guide.Size = new Size(820, 36);

            Label dirLabel = new Label(); dirLabel.Text = "共享目录："; dirLabel.Location = new Point(20, 112); dirLabel.Size = new Size(80, 24);
            _directory = new TextBox(); _directory.Location = new Point(102, 108); _directory.Size = new Size(620, 24); _directory.ReadOnly = true; _directory.AllowDrop = true;
            _directory.DragEnter += OnDragEnter; _directory.DragDrop += OnDragDrop;
            _browse = new Button(); _browse.Text = "浏览..."; _browse.Location = new Point(736, 106); _browse.Size = new Size(90, 28); _browse.Click += OnBrowse;

            Label adapterLabel = new Label(); adapterLabel.Text = "绑定网卡："; adapterLabel.Location = new Point(20, 160); adapterLabel.Size = new Size(80, 24);
            _adapter = new ComboBox(); _adapter.DropDownStyle = ComboBoxStyle.DropDownList; _adapter.Location = new Point(102, 156); _adapter.Size = new Size(620, 24); _adapter.SelectedIndexChanged += OnAdapterChanged;
            _startStop = new Button(); _startStop.Text = "开启分享"; _startStop.Location = new Point(736, 154); _startStop.Size = new Size(90, 30); _startStop.Click += OnStartStop;

            Label addressLabel = new Label(); addressLabel.Text = "访问地址："; addressLabel.Location = new Point(20, 210); addressLabel.Size = new Size(80, 24);
            _address = new TextBox(); _address.Location = new Point(102, 206); _address.Size = new Size(620, 24); _address.ReadOnly = true;
            _copy = new Button(); _copy.Text = "复制链接"; _copy.Location = new Point(736, 204); _copy.Size = new Size(90, 28); _copy.Click += OnCopy;
            _status = new Label(); _status.Text = "服务未开启。"; _status.Location = new Point(20, 252); _status.Size = new Size(806, 42); _status.ForeColor = Color.FromArgb(70,70,70);
            _fileCount = new Label(); _fileCount.Text = "当前目录文件：0 个"; _fileCount.Location = new Point(20, 300); _fileCount.Size = new Size(806, 24);
            Label note = new Label(); note.Text = "仅列出当前目录及子目录中的文件；返回上级不会越过共享根目录。大文件采用流式下载。"; note.Location = new Point(20, 332); note.Size = new Size(806, 30); note.ForeColor = Color.FromArgb(100,100,100);

            Controls.Add(heading); Controls.Add(guide); Controls.Add(dirLabel); Controls.Add(_directory); Controls.Add(_browse);
            Controls.Add(adapterLabel); Controls.Add(_adapter); Controls.Add(_startStop); Controls.Add(addressLabel); Controls.Add(_address); Controls.Add(_copy);
            Controls.Add(_status); Controls.Add(_fileCount); Controls.Add(note);
            _directory.Text = AppDomain.CurrentDomain.BaseDirectory;
            ApplyState();
        }

        public void BindAdapters(IList<AdapterInfo> adapters, uint preferredAddress)
        {
            if (_disposed || _busy || _server.GetSnapshot().Running) return;
            _adapters = adapters ?? new List<AdapterInfo>();
            _adapter.BeginUpdate(); _adapter.Items.Clear();
            for (int i = 0; i < _adapters.Count; i++) _adapter.Items.Add(_adapters[i]);
            _adapter.EndUpdate();
            int selected = -1;
            for (int i = 0; i < _adapters.Count; i++) if (_adapters[i].IpAddress == preferredAddress) { selected = i; break; }
            if (selected < 0 && _adapter.Items.Count > 0) selected = 0;
            _adapter.SelectedIndex = selected;
            ApplyState();
            if (selected < 0) _status.Text = "没有可用于局域网分享的 IPv4 网卡。";
        }

        private void OnBrowse(object sender, EventArgs e)
        {
            if (_disposed || _busy || _server.GetSnapshot().Running) return;
            using (FolderBrowserDialog dialog = new FolderBrowserDialog())
            {
                dialog.Description = "选择要分享的根目录"; dialog.ShowNewFolderButton = false;
                if (Directory.Exists(_directory.Text)) dialog.SelectedPath = _directory.Text;
                if (dialog.ShowDialog(this) == DialogResult.OK) { _directory.Text = dialog.SelectedPath; UpdateFileCount(); }
            }
        }

        private void OnDragEnter(object sender, DragEventArgs e)
        {
            e.Effect = !_disposed && !_busy && !_server.GetSnapshot().Running && e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        }

        private void OnDragDrop(object sender, DragEventArgs e)
        {
            if (_disposed || _busy || _server.GetSnapshot().Running) return;
            string[] paths = (string[])e.Data.GetData(DataFormats.FileDrop);
            if (paths != null && paths.Length == 1 && Directory.Exists(paths[0]) && !_server.GetSnapshot().Running)
            { _directory.Text = paths[0]; UpdateFileCount(); }
        }

        private void OnAdapterChanged(object sender, EventArgs e)
        {
            if (!_server.GetSnapshot().Running) { _address.Text = ""; }
        }

        private void OnStartStop(object sender, EventArgs e)
        {
            if (_disposed || _busy) return;
            LanShareSnapshot snapshot = _server.GetSnapshot();
            if (snapshot.Running) { StopSharing(); return; }
            if (!Directory.Exists(_directory.Text)) { _status.Text = "请选择一个存在且可读取的共享目录。"; return; }
            AdapterInfo adapter = _adapter.SelectedItem as AdapterInfo;
            if (adapter == null) { _status.Text = "请选择要绑定的 IPv4 网卡。"; return; }
            SetBusy(true); _status.Text = "正在启动局域网分享...";
            string path = _directory.Text; uint ip = adapter.IpAddress;
            Thread worker = new Thread(delegate()
            {
                try
                {
                    if (_disposed) { _server.Dispose(); return; }
                    LanShareSnapshot started = _server.Start(path, ip);
                    if (_disposed) { _server.Dispose(); return; }
                    PostUi(delegate
                    {
                        _address.Text = "http://" + started.Address + ":" + started.Port + "/";
                        _status.Text = "服务运行中，无需访问码；任何能访问该地址的设备均可下载。防火墙或网络隔离可能阻止连接。";
                        UpdateFileCount(); SetBusy(false);
                    });
                }
                catch (Exception ex)
                {
                    PostUi(delegate
                    {
                        _address.Text = "";
                        _status.Text = "启动失败：" + ex.Message;
                        UpdateFileCount();
                        SetBusy(false);
                    });
                }
            });
            worker.IsBackground = true; worker.Name = "MQNetScan LAN share start"; worker.Start();
        }

        public void Shutdown()
        {
            _disposed = true;
            lock (_countGate) { _pendingCountPath = null; _countGeneration++; }
            _server.Dispose();
        }

        public void StopSharing()
        {
            if (_disposed || _busy) return;
            SetBusy(true); _status.Text = "正在停止分享并关闭活动连接...";
            Thread worker = new Thread(delegate()
            {
                try { _server.Stop(); }
                finally
                {
                    PostUi(delegate
                    {
                        _address.Text = "";
                        _status.Text = "分享已停止。";
                        SetBusy(false);
                        UpdateFileCount();
                    });
                }
            });
            worker.IsBackground = true; worker.Name = "MQNetScan LAN share stop"; worker.Start();
        }

        private void OnCopy(object sender, EventArgs e)
        {
            if (_address.Text.Length == 0) return;
            try { Clipboard.SetText(_address.Text); _status.Text = "访问链接已复制。"; }
            catch (Exception ex) { _status.Text = "复制失败：" + ex.Message; }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            if (!_disposed) UpdateFileCount();
        }

        private void UpdateFileCount()
        {
            if (_disposed) return;
            _fileCount.Text = "正在统计共享根目录文件...";
            bool start;
            lock (_countGate)
            {
                _pendingCountPath = _directory.Text;
                _countGeneration++;
                start = !_countWorkerRunning;
                if (start) _countWorkerRunning = true;
            }
            if (!start) return;
            Thread worker = new Thread(CountFilesWorker);
            worker.IsBackground = true;
            worker.Name = "MQNetScan LAN share count";
            try { worker.Start(); }
            catch (Exception)
            {
                lock (_countGate) { _countWorkerRunning = false; }
                _fileCount.Text = "当前目录文件：无法启动统计";
            }
        }

        private void CountFilesWorker()
        {
            while (!_disposed)
            {
                string path; int generation;
                lock (_countGate)
                {
                    path = _pendingCountPath; generation = _countGeneration;
                    _pendingCountPath = null;
                    if (path == null) { _countWorkerRunning = false; return; }
                }
                long count = 0; bool partial = false; bool superseded = false;
                string result;
                System.Diagnostics.Stopwatch watch = System.Diagnostics.Stopwatch.StartNew();
                try
                {
                    foreach (string file in Directory.EnumerateFiles(path))
                    {
                        if (_disposed) break;
                        lock (_countGate) { superseded = generation != _countGeneration; }
                        if (superseded) break;
                        if ((File.GetAttributes(file) & FileAttributes.ReparsePoint) == 0) count++;
                        // 只限制 UI 预览统计耗时，不限制实际分享文件数量。
                        if (watch.ElapsedMilliseconds >= 2000) { partial = true; break; }
                    }
                    result = "当前共享根目录第一层文件：" + (partial ? "至少 " : "") + count
                        + " 个（子目录可在网页中浏览）";
                }
                catch (Exception) { result = "当前目录文件：无法读取"; }
                if (!_disposed && !superseded)
                {
                    string text = result; int resultGeneration = generation;
                    PostUi(delegate
                    {
                        lock (_countGate) { if (resultGeneration != _countGeneration) return; }
                        _fileCount.Text = text;
                    });
                }
            }
            lock (_countGate) { _countWorkerRunning = false; }
        }

        private void ApplyState()
        {
            bool running = _server.GetSnapshot().Running;
            bool editable = !_disposed && !_busy && !running;
            _directory.Enabled = editable;
            _browse.Enabled = editable;
            _adapter.Enabled = editable;
            _startStop.Text = running ? "停止分享" : "开启分享";
            _startStop.Enabled = !_disposed && !_busy && (running || _adapter.SelectedIndex >= 0);
            _copy.Enabled = !_disposed && !_busy && running && _address.Text.Length > 0;
        }

        private void SetBusy(bool value)
        {
            _busy = value;
            ApplyState();
        }

        private void PostUi(MethodInvoker action)
        {
            if (_disposed || IsDisposed || !IsHandleCreated) return;
            try
            {
                BeginInvoke(new MethodInvoker(delegate
                {
                    if (!_disposed && !IsDisposed) action();
                }));
            }
            catch (InvalidOperationException) { }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && !_disposed)
            {
                _disposed = true;
                _server.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
