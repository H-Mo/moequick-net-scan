using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;

namespace MQNetScan.Infrastructure
{
    internal sealed class LanShareSnapshot
    {
        public bool Running { get; private set; }
        public string Address { get; private set; }
        public int Port { get; private set; }
        public string Message { get; private set; }
        public int ClientCount { get; private set; }
        public LanShareSnapshot(bool running, string address, int port, string message, int clients)
        { Running = running; Address = address ?? ""; Port = port; Message = message ?? ""; ClientCount = clients; }
    }

    internal sealed class LanFileEntry
    {
        public string Id { get; private set; }
        public string Name { get; private set; }
        public long Length { get; private set; }
        public DateTime Modified { get; private set; }
        public bool IsDirectory { get; private set; }
        public LanFileEntry(string id, string name, long length, DateTime modified, bool directory)
        { Id = id; Name = name; Length = length; Modified = modified; IsDirectory = directory; }
    }

    /// <summary>Single-directory, read-only LAN HTTP share. No dependencies on WinForms.</summary>
    internal sealed class LanFileServer : IDisposable
    {
        internal const int DefaultPort = 8866;
        internal const int PortAttempts = 20;
        internal const int BufferSize = 65536;
        private const int MaxRequestLineBytes = 8192;
        private const int MaxHeaderBytes = 16384;
        private const int MaxClients = 32;
        private const int RequestTimeoutMs = 15000;
        private readonly object _gate = new object();
        private readonly List<TcpClient> _clients = new List<TcpClient>();
        private TcpListener _listener;
        private Thread _acceptThread;
        private string _root;
        private string _ipText;
        private int _port;
        private int _clientCount;
        private int _generation;
        private bool _running;
        private bool _disposed;
        private string _token;

        public LanShareSnapshot Start(string rootDirectory, uint ipAddress)
        {
            if (string.IsNullOrEmpty(rootDirectory) || !Directory.Exists(rootDirectory))
                throw new DirectoryNotFoundException("共享目录不存在或不可访问。");
            string root = NormalizeRoot(rootDirectory);
            IPAddress ip = IPAddress.Parse(Engine.Ipv4Util.Format(ipAddress));
            lock (_gate)
            {
                if (_disposed) throw new ObjectDisposedException("LanFileServer");
                if (_running) throw new InvalidOperationException("局域网快传已在运行。");
                TcpListener selected = null;
                int selectedPort = 0;
                for (int i = 0; i < PortAttempts; i++)
                {
                    int port = DefaultPort + i;
                    TcpListener candidate = new TcpListener(ip, port);
                    try
                    {
                        candidate.Start(128);
                        selected = candidate;
                        selectedPort = port;
                        break;
                    }
                    catch (SocketException ex)
                    {
                        candidate.Stop();
                        if (ex.SocketErrorCode != SocketError.AddressAlreadyInUse) throw;
                    }
                }
                if (selected == null) throw new SocketException((int)SocketError.AddressAlreadyInUse);
                _root = root;
                _ipText = ip.ToString();
                _port = selectedPort;
                _token = Guid.NewGuid().ToString("N");
                _listener = selected;
                _running = true;
                _clientCount = 0;
                int generation = ++_generation;
                _acceptThread = new Thread(delegate() { AcceptLoop(generation); });
                _acceptThread.IsBackground = true;
                _acceptThread.Name = "MQNetScan LAN share listener";
                try { _acceptThread.Start(); }
                catch
                {
                    _running = false; _listener = null; _acceptThread = null;
                    selected.Stop();
                    throw;
                }
                return SnapshotLocked("分享服务运行中；可访问此地址的设备均可下载。");
            }
        }

        public LanShareSnapshot GetSnapshot()
        { lock (_gate) { return SnapshotLocked(_running ? "分享服务运行中。" : "分享服务未开启。"); } }

        public void Stop()
        {
            StopCore(false);
        }

        private void StopCore(bool disposing)
        {
            TcpListener listener;
            TcpClient[] clients;
            Thread accept;
            lock (_gate)
            {
                if (disposing) _disposed = true;
                if (!_running && _listener == null) return;
                _running = false;
                _generation++;
                _clientCount = 0;
                listener = _listener; _listener = null;
                accept = _acceptThread; _acceptThread = null;
                clients = _clients.ToArray();
                _clients.Clear();
                _token = null; _root = null; _ipText = ""; _port = 0;
            }
            try { if (listener != null) listener.Stop(); } catch (Exception) { }
            for (int i = 0; i < clients.Length; i++) { try { clients[i].Close(); } catch (Exception) { } }
            if (accept != null && accept != Thread.CurrentThread) { try { accept.Join(500); } catch (Exception) { } }
        }

        private LanShareSnapshot SnapshotLocked(string message)
        { return new LanShareSnapshot(_running, _ipText, _port, message, _clientCount); }

        private void AcceptLoop(int generation)
        {
            while (true)
            {
                TcpListener listener;
                lock (_gate) { if (!_running || _generation != generation) return; listener = _listener; }
                TcpClient client;
                try { client = listener.AcceptTcpClient(); }
                catch (SocketException) { return; }
                catch (ObjectDisposedException) { return; }
                lock (_gate)
                {
                    if (!_running || _generation != generation || _clientCount >= MaxClients)
                    { try { client.Close(); } catch (Exception) { } continue; }
                    _clientCount++;
                    _clients.Add(client);
                }
                Thread worker = new Thread(delegate() { HandleClient(client, generation); });
                worker.IsBackground = true;
                worker.Name = "MQNetScan LAN share client";
                try { worker.Start(); }
                catch (Exception) { try { client.Close(); } catch (Exception) { } lock (_gate) { _clients.Remove(client); if (generation == _generation && _clientCount > 0) _clientCount--; } }
            }
        }

        private void HandleClient(TcpClient client, int generation)
        {
            try
            {
                client.ReceiveTimeout = RequestTimeoutMs;
                client.SendTimeout = RequestTimeoutMs;
                using (NetworkStream stream = client.GetStream())
                {
                    HttpRequest request = ReadRequest(stream);
                    if (request == null) { WriteError(stream, 400, "Bad Request"); return; }
                    if (request.Method != "GET" && request.Method != "HEAD")
                    { WriteError(stream, 405, "Method Not Allowed"); return; }
                    string root; string token;
                    lock (_gate) { if (!_running || _generation != generation) return; root = _root; token = _token; }
                    string[] segments;
                    if (!TryDecodePath(request.Target, token, out segments))
                    { WriteError(stream, 404, "Not Found"); return; }
                    if (segments.Length == 0) { WriteIndex(stream, root, token, new string[0], request.Method == "HEAD"); return; }
                    if (segments.Length == 1 && segments[0] == "__file")
                    { WriteError(stream, 400, "Bad Request"); return; }
                    string target = root;
                    for (int i = 0; i < segments.Length; i++)
                    {
                        target = Path.Combine(target, segments[i]);
                        if (!File.Exists(target) && !Directory.Exists(target)) { WriteError(stream, 404, "Not Found"); return; }
                        try { if ((File.GetAttributes(target) & FileAttributes.ReparsePoint) != 0) { WriteError(stream, 403, "Forbidden"); return; } }
                        catch (Exception) { WriteError(stream, 404, "Not Found"); return; }
                    }
                    target = Path.GetFullPath(target);
                    if (!IsWithinRoot(root, target)) { WriteError(stream, 403, "Forbidden"); return; }
                    if (Directory.Exists(target)) { WriteIndex(stream, root, token, segments, request.Method == "HEAD"); return; }
                    if (!File.Exists(target)) { WriteError(stream, 404, "Not Found"); return; }
                    WriteFile(stream, target, request.Method == "HEAD", request.UserAgent);
                }
            }
            catch (Exception) { }
            finally
            {
                try { client.Close(); } catch (Exception) { }
                lock (_gate)
                {
                    _clients.Remove(client);
                    if (generation == _generation && _clientCount > 0) _clientCount--;
                }
            }
        }

        private static HttpRequest ReadRequest(NetworkStream stream)
        {
            byte[] bytes = new byte[MaxHeaderBytes]; int length = 0; int matched = 0;
            System.Diagnostics.Stopwatch elapsed = System.Diagnostics.Stopwatch.StartNew();
            while (length < bytes.Length)
            {
                int remaining = RequestTimeoutMs - (int)elapsed.ElapsedMilliseconds;
                if (remaining <= 0) return null;
                stream.ReadTimeout = remaining;
                int value = stream.ReadByte(); if (value < 0) return null;
                bytes[length++] = (byte)value;
                if ((matched == 0 && value == 13) || (matched == 1 && value == 10)
                    || (matched == 2 && value == 13) || (matched == 3 && value == 10)) matched++;
                else matched = value == 13 ? 1 : 0;
                if (matched == 4) break;
            }
            if (matched != 4 || length > MaxRequestLineBytes + MaxHeaderBytes) return null;
            string text = Encoding.ASCII.GetString(bytes, 0, length);
            int firstLineEnd = text.IndexOf("\r\n", StringComparison.Ordinal);
            if (firstLineEnd < 0 || firstLineEnd > MaxRequestLineBytes) return null;
            string[] lines = text.Split(new string[] { "\r\n" }, StringSplitOptions.None);
            if (lines.Length == 0) return null;
            string[] first = lines[0].Split(' ');
            if (first.Length != 3 || first[1].Length == 0 || first[1][0] != '/'
                || first[1].IndexOf('#') >= 0 || first[2].IndexOf("HTTP/1.", StringComparison.Ordinal) != 0) return null;
            string userAgent = "";
            for (int i = 1; i < lines.Length; i++)
            {
                if (lines[i].IndexOf("Transfer-Encoding:", StringComparison.OrdinalIgnoreCase) == 0) return null;
                if (lines[i].IndexOf("User-Agent:", StringComparison.OrdinalIgnoreCase) == 0)
                    userAgent = lines[i].Substring(lines[i].IndexOf(':') + 1).Trim();
            }
            return new HttpRequest(first[0].ToUpperInvariant(), first[1], userAgent);
        }

        private bool TryDecodePath(string target, string token, out string[] segments)
        {
            segments = new string[0];
            if (string.IsNullOrEmpty(target) || target.IndexOf('#') >= 0) return false;
            int query = target.IndexOf('?'); if (query >= 0) target = target.Substring(0, query);
            if (target == "/") return true;
            string prefix = "/" + token;
            if (target != prefix && target != prefix + "/"
                && !target.StartsWith(prefix + "/", StringComparison.Ordinal)) return false;
            string rest = target.Length == prefix.Length ? ""
                : (target == prefix + "/" ? "" : target.Substring(prefix.Length + 1));
            if (rest.EndsWith("/", StringComparison.Ordinal)) rest = rest.Substring(0, rest.Length - 1);
            if (rest.Length == 0) return true;
            for (int index = 0; index < rest.Length; index++)
            {
                if (rest[index] != '%') continue;
                if (index + 2 >= rest.Length || !Uri.IsHexDigit(rest[index + 1]) || !Uri.IsHexDigit(rest[index + 2])) return false;
                index += 2;
            }
            if (rest.IndexOf('\\') >= 0 || rest.IndexOf('%') >= 0 && HasEncodedSeparatorOrDotDot(rest)) return false;
            string[] raw = rest.Split('/'); List<string> decoded = new List<string>();
            for (int i = 0; i < raw.Length; i++)
            {
                if (raw[i].Length == 0) return false;
                string segment;
                try { segment = Uri.UnescapeDataString(raw[i]); } catch (Exception) { return false; }
                if (segment == ".") continue;
                if (segment == ".." || segment.IndexOf('/') >= 0 || segment.IndexOf('\\') >= 0
                    || segment.IndexOf(':') >= 0 || segment.IndexOf('\0') >= 0) return false;
                decoded.Add(segment);
            }
            segments = decoded.ToArray(); return true;
        }

        private static bool HasEncodedSeparatorOrDotDot(string value)
        {
            string lower = value.ToLowerInvariant();
            return lower.Contains("%2f") || lower.Contains("%5c") || lower.Contains("%2e") || lower.Contains("%00");
        }

        private static string NormalizeRoot(string path)
        {
            string full = Path.GetFullPath(path);
            string volume = Path.GetPathRoot(full);
            return string.Equals(full, volume, StringComparison.OrdinalIgnoreCase)
                ? full : full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }

        private static bool IsWithinRoot(string root, string path)
        {
            string normalizedRoot = NormalizeRoot(root);
            string candidate = Path.GetFullPath(path);
            if (string.Equals(normalizedRoot, candidate, StringComparison.OrdinalIgnoreCase)) return true;
            string prefix = normalizedRoot.EndsWith(Path.DirectorySeparatorChar.ToString(), StringComparison.Ordinal)
                || normalizedRoot.EndsWith(Path.AltDirectorySeparatorChar.ToString(), StringComparison.Ordinal)
                ? normalizedRoot : normalizedRoot + Path.DirectorySeparatorChar;
            return candidate.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
        }

        private void WriteIndex(NetworkStream stream, string root, string token, string[] segments, bool headOnly)
        {
            string current = root;
            for (int i = 0; i < segments.Length; i++) current = Path.Combine(current, segments[i]);
            if (!IsWithinRoot(root, current) || !Directory.Exists(current)) { WriteError(stream, 404, "Not Found"); return; }
            WriteCloseDelimitedHead(stream, 200, "OK", "text/html; charset=utf-8");
            if (headOnly) return;
            WriteUtf8(stream, "<!DOCTYPE HTML PUBLIC \"-//W3C//DTD HTML 4.01 Transitional//EN\"><html><head><meta http-equiv=\"Content-Type\" content=\"text/html; charset=utf-8\"><title>Index of /");
            WriteUtf8(stream, Html(Path.GetFileName(current)) + "</title></head><body><h1>Index of /");
            WriteUtf8(stream, Html(Path.GetFileName(current)) + "</h1><hr><pre>");
            if (segments.Length > 0)
            {
                string parentPath = BuildPath(segments, segments.Length - 1);
                WriteUtf8(stream, "<a href=\"" + Html("/" + token + "/" + parentPath) + "\">../</a>\r\n");
            }
            foreach (string entry in Directory.EnumerateFileSystemEntries(current))
            {
                string row = BuildEntryRow(entry, token, segments);
                if (row.Length > 0) WriteUtf8(stream, row);
            }
            WriteUtf8(stream, "</pre><hr></body></html>");
        }

        private static string BuildEntryRow(string entry, string token, string[] segments)
        {
            FileAttributes attrs;
            try { attrs = File.GetAttributes(entry); } catch (Exception) { return ""; }
            if ((attrs & FileAttributes.ReparsePoint) != 0) return "";
            bool directory = (attrs & FileAttributes.Directory) != 0;
            string name = Path.GetFileName(entry);
            string url = "/" + token + "/" + BuildPath(segments, segments.Length)
                + Uri.EscapeDataString(name) + (directory ? "/" : "");
            string modified = "-"; string size = "-";
            try { modified = File.GetLastWriteTime(entry).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture); } catch (Exception) { }
            if (!directory) try { size = FormatSize(new FileInfo(entry).Length); } catch (Exception) { }
            return "<a href=\"" + Html(url) + "\">" + Html(name) + (directory ? "/" : "")
                + "</a>" + new string(' ', Math.Max(1, 42 - Math.Min(41, name.Length)))
                + modified.PadRight(18) + size + "\r\n";
        }

        private static string BuildPath(string[] segments, int count)
        {
            StringBuilder result = new StringBuilder();
            for (int i = 0; i < count; i++) result.Append(Uri.EscapeDataString(segments[i])).Append('/');
            return result.ToString();
        }

        private static string Html(string value)
        { return (value ?? "").Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;").Replace("'", "&#39;"); }

        private static string FormatSize(long length)
        {
            if (length < 1024) return length.ToString(CultureInfo.InvariantCulture) + " B";
            double size = length / 1024.0; string[] units = new string[] { "KB", "MB", "GB", "TB" }; int i = 0;
            while (size >= 1024 && i < units.Length - 1) { size /= 1024; i++; }
            return size.ToString("0.##", CultureInfo.InvariantCulture) + " " + units[i];
        }

        private static void WriteFile(NetworkStream stream, string path, bool headOnly, string userAgent)
        {
            string name = Path.GetFileName(path);
            string fallback = ToAsciiFallback(name);
            string disposition;
            if (IsLegacyInternetExplorer(userAgent))
                disposition = "attachment; filename=\"" + PercentEncode(Encoding.UTF8.GetBytes(name)) + "\"";
            else
                disposition = "attachment; filename=\"" + fallback + "\"; filename*=UTF-8''" + Uri.EscapeDataString(name);
            using (FileStream file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                long remaining = file.Length;
                WriteResponseHead(stream, 200, "OK", "application/octet-stream", remaining, disposition);
                if (headOnly) return;
                byte[] buffer = new byte[BufferSize];
                while (remaining > 0)
                {
                    int read = file.Read(buffer, 0, (int)Math.Min(remaining, buffer.Length));
                    if (read == 0) throw new EndOfStreamException();
                    stream.Write(buffer, 0, read);
                    remaining -= read;
                }
            }
        }

        private static bool IsLegacyInternetExplorer(string userAgent)
        {
            if (string.IsNullOrEmpty(userAgent)) return false;
            return userAgent.IndexOf("MSIE 6.", StringComparison.OrdinalIgnoreCase) >= 0
                || userAgent.IndexOf("MSIE 7.", StringComparison.OrdinalIgnoreCase) >= 0
                || userAgent.IndexOf("MSIE 8.", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static string PercentEncode(byte[] bytes)
        {
            StringBuilder result = new StringBuilder(bytes.Length * 3);
            for (int i = 0; i < bytes.Length; i++) result.Append('%').Append(bytes[i].ToString("X2", CultureInfo.InvariantCulture));
            return result.ToString();
        }

        private static string ToAsciiFallback(string name)
        {
            StringBuilder result = new StringBuilder();
            for (int i = 0; i < name.Length; i++)
            {
                char c = name[i];
                if (c < 32 || c == 127 || c == '"' || c == '\\' || c == '/') result.Append('_');
                else result.Append(c <= 126 ? c : '_');
            }
            return result.Length == 0 ? "download" : result.ToString();
        }

        private static void WriteUtf8(NetworkStream stream, string value)
        {
            byte[] data = Encoding.UTF8.GetBytes(value);
            stream.Write(data, 0, data.Length);
        }

        private static void WriteCloseDelimitedHead(NetworkStream stream, int code, string reason, string contentType)
        {
            string header = "HTTP/1.0 " + code + " " + reason + "\r\nServer: MQNetScan-LanShare\r\nConnection: close\r\nContent-Type: " + contentType + "\r\n\r\n";
            byte[] bytes = Encoding.ASCII.GetBytes(header);
            stream.Write(bytes, 0, bytes.Length);
        }

        private static void WriteError(NetworkStream stream, int code, string reason)
        {
            byte[] body = Encoding.UTF8.GetBytes("<!DOCTYPE HTML PUBLIC \"-//W3C//DTD HTML 4.01 Transitional//EN\"><html><body><h1>" + code + " " + Html(reason) + "</h1></body></html>");
            WriteResponseHead(stream, code, reason, "text/html; charset=utf-8", body.Length, null);
            stream.Write(body, 0, body.Length);
        }

        private static void WriteResponseHead(NetworkStream stream, int code, string reason, string contentType, long length, string disposition)
        {
            StringBuilder header = new StringBuilder();
            header.Append("HTTP/1.1 ").Append(code).Append(' ').Append(reason).Append("\r\nServer: MQNetScan-LanShare\r\nConnection: close\r\nContent-Type: ").Append(contentType)
                .Append("\r\nContent-Length: ").Append(length.ToString(CultureInfo.InvariantCulture)).Append("\r\n");
            if (disposition != null) header.Append("Content-Disposition: ").Append(disposition).Append("\r\n");
            header.Append("X-Content-Type-Options: nosniff\r\n\r\n");
            byte[] bytes = Encoding.ASCII.GetBytes(header.ToString()); stream.Write(bytes, 0, bytes.Length);
        }

        private sealed class HttpRequest
        {
            public string Method; public string Target; public string UserAgent;
            public HttpRequest(string method, string target, string userAgent)
            { Method = method; Target = target; UserAgent = userAgent ?? ""; }
        }

        public void Dispose()
        {
            StopCore(true);
        }
    }
}
