using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using MQNetScan.Engine;
using MQNetScan.Infrastructure;

namespace MQNetScan.Tests
{
    internal static class LanFileServerTests
    {
        public static void Run()
        {
            TestDirectoryNavigationDownloadAndStop();
            TestTraversalAndMethods();
            TestPortFallbackAndRestart();
        }

        private static void TestDirectoryNavigationDownloadAndStop()
        {
            Console.WriteLine();
            Console.WriteLine("[LAN-SHARE-1] 局域网目录分享、中文下载与停止");
            TestRunner.BeginCase("目录列表可浏览子目录，文件流和停止行为正常");
            string temp = Path.Combine(Path.GetTempPath(), "MQShare_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(temp);
            Directory.CreateDirectory(Path.Combine(temp, "子目录"));
            File.WriteAllText(Path.Combine(temp, "中文 文件.txt"), "hello-share", new UTF8Encoding(false));
            File.WriteAllText(Path.Combine(temp, "子目录", "内层.txt"), "nested", new UTF8Encoding(false));
            LanFileServer server = new LanFileServer();
            try
            {
                uint loopback;
                Ipv4Util.TryParse("127.0.0.1", out loopback);
                LanShareSnapshot state = server.Start(temp, loopback);
                TestRunner.AssertTrue(state.Running && state.Port >= LanFileServer.DefaultPort
                    && state.Port < LanFileServer.DefaultPort + LanFileServer.PortAttempts, "自动绑定可用顺延端口");
                string rootPath = GetPath(Http("GET", state, "/", ""));
                TestRunner.AssertTrue(rootPath.Contains("<!DOCTYPE HTML PUBLIC"), "使用传统静态目录索引");
                TestRunner.AssertTrue(rootPath.Contains("中文 文件.txt") && rootPath.Contains("子目录/"), "显示中文文件与子目录");

                string folderHref = FindHref(rootPath, "子目录/");
                TestRunner.AssertTrue(folderHref.Length > 0, "生成子目录相对链接");
                string nestedHtml = GetPath(Http("GET", state, folderHref, ""));
                TestRunner.AssertTrue(nestedHtml.Contains("内层.txt") && nestedHtml.Contains("../"), "子目录显示文件和上级链接");
                string parentHref = FindHref(nestedHtml, "../");
                TestRunner.AssertTrue(parentHref.Length > 0 && GetPath(Http("GET", state, parentHref, "")).Contains("子目录/"), "../ 返回共享根");

                string fileHref = FindHref(rootPath, "中文 文件.txt");
                HttpResult modern = Http("GET", state, fileHref, "Mozilla/5.0");
                TestRunner.AssertTrue(modern.Header.Contains("filename*=UTF-8''"), "现代浏览器收到 UTF-8 filename*");
                TestRunner.AssertEqual("hello-share", Encoding.UTF8.GetString(modern.Body), "文件采用字节流完整下载");
                HttpResult ie = Http("GET", state, fileHref, "Mozilla/4.0 (compatible; MSIE 8.0; Windows NT 5.1)");
                TestRunner.AssertTrue(ie.Header.Contains("filename=\"%E4%B8%AD%E6%96%87%20"), "IE8 UA 分支返回 UTF-8 百分号编码文件名（非实机验收）");

                HttpResult head = Http("HEAD", state, fileHref, "");
                TestRunner.AssertTrue(head.Header.Contains("Content-Length: 11") && head.Body.Length == 0, "HEAD 有长度但无文件正文");
                server.Stop();
                TestRunner.AssertTrue(!server.GetSnapshot().Running, "停止后分享状态关闭");
                TestRunner.AssertTrue(!CanConnect(state), "停止后监听端口关闭");
            }
            finally
            {
                server.Dispose();
                try { Directory.Delete(temp, true); } catch (Exception) { }
            }
        }

        private static void TestTraversalAndMethods()
        {
            Console.WriteLine();
            Console.WriteLine("[LAN-SHARE-2] 路径越界和 HTTP 方法限制");
            TestRunner.BeginCase("路径遍历、未知路由与上传请求被拒绝");
            string temp = Path.Combine(Path.GetTempPath(), "MQShareSafe_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(temp);
            LanFileServer server = new LanFileServer();
            try
            {
                uint loopback;
                Ipv4Util.TryParse("127.0.0.1", out loopback);
                LanShareSnapshot state = server.Start(temp, loopback);
                string html = GetPath(Http("GET", state, "/", ""));
                string parent = FindHref(html, "../");
                TestRunner.AssertEqual("", parent, "共享根目录不显示 ../ 父目录");
                File.WriteAllText(Path.Combine(temp, "route.txt"), "route");
                html = GetPath(Http("GET", state, "/", ""));
                string filePath = FindHref(html, "route.txt");
                string tokenPath = filePath.Substring(0, filePath.LastIndexOf('/') + 1);
                TestRunner.AssertTrue(tokenPath.Length > 2, "取得真实会话路径以测试边界");
                HttpResult traversal = Http("GET", state, tokenPath + "%2e%2e/secret.txt", "");
                TestRunner.AssertTrue(traversal.Header.Contains("404") || traversal.Header.Contains("400"), "编码目录穿越请求被拒绝");
                HttpResult malformed = Http("GET", state, tokenPath + "%GG", "");
                TestRunner.AssertTrue(malformed.Header.Contains("404") || malformed.Header.Contains("400"), "畸形百分号编码被拒绝");
                HttpResult upload = Http("POST", state, "/", "");
                TestRunner.AssertTrue(upload.Header.Contains("405"), "POST 上传方法被拒绝");
            }
            finally
            {
                server.Dispose();
                try { Directory.Delete(temp, true); } catch (Exception) { }
            }
        }

        private static void TestPortFallbackAndRestart()
        {
            Console.WriteLine("[LAN-SHARE-3] 端口顺延、活动连接停止及重启");
            string temp = Path.Combine(Path.GetTempPath(), "MQShareLife_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(temp);
            using (LanFileServer first = new LanFileServer())
            using (LanFileServer second = new LanFileServer())
            {
                try
                {
                    uint ip; Ipv4Util.TryParse("127.0.0.1", out ip);
                    LanShareSnapshot a = first.Start(temp, ip);
                    LanShareSnapshot b = second.Start(temp, ip);
                    TestRunner.AssertTrue(b.Port > a.Port, "同一IP已有监听时自动顺延");
                    using (TcpClient incomplete = new TcpClient())
                    {
                        incomplete.Connect(IPAddress.Loopback, b.Port);
                        incomplete.ReceiveTimeout = 2000;
                        byte[] fragment = Encoding.ASCII.GetBytes("GET / HTTP/1.1\r\n");
                        incomplete.GetStream().Write(fragment, 0, fragment.Length);
                        second.Stop();
                        TestRunner.AssertTrue(!second.GetSnapshot().Running && !CanConnect(b), "未完成请求也可立即停止监听");
                    }
                    LanShareSnapshot restarted = second.Start(temp, ip);
                    TestRunner.AssertTrue(Http("GET", restarted, "/", "").Header.Contains("200 OK"), "停止后重新启动可浏览");
                    second.Dispose();
                    bool rejected = false;
                    try { second.Start(temp, ip); } catch (ObjectDisposedException) { rejected = true; }
                    TestRunner.AssertTrue(rejected, "释放后禁止启动残留服务");
                }
                finally { try { Directory.Delete(temp, true); } catch (IOException) { } }
            }
        }

        private static HttpResult Http(string method, LanShareSnapshot state, string path, string userAgent)
        {
            using (TcpClient client = new TcpClient())
            {
                client.ReceiveTimeout = 5000; client.SendTimeout = 5000;
                client.Connect(IPAddress.Parse(state.Address), state.Port);
                using (NetworkStream stream = client.GetStream())
                {
                    string request = method + " " + path + " HTTP/1.1\r\nHost: " + state.Address + "\r\nConnection: close\r\n";
                    if (!string.IsNullOrEmpty(userAgent)) request += "User-Agent: " + userAgent + "\r\n";
                    request += "\r\n";
                    byte[] bytes = Encoding.ASCII.GetBytes(request); stream.Write(bytes, 0, bytes.Length);
                    using (MemoryStream output = new MemoryStream())
                    {
                        byte[] buffer = new byte[4096]; int read;
                        while ((read = stream.Read(buffer, 0, buffer.Length)) > 0) output.Write(buffer, 0, read);
                        byte[] all = output.ToArray(); string raw = Encoding.UTF8.GetString(all);
                        int split = raw.IndexOf("\r\n\r\n", StringComparison.Ordinal);
                        int headerBytes = split < 0 ? all.Length : Encoding.UTF8.GetByteCount(raw.Substring(0, split + 4));
                        string header = Encoding.UTF8.GetString(all, 0, Math.Min(headerBytes, all.Length));
                        byte[] body = new byte[Math.Max(0, all.Length - headerBytes)];
                        if (body.Length > 0) Array.Copy(all, headerBytes, body, 0, body.Length);
                        return new HttpResult(header, body);
                    }
                }
            }
        }

        private static string GetPath(HttpResult response) { return Encoding.UTF8.GetString(response.Body); }
        private static string FindHref(string html, string label)
        {
            MatchCollection matches = Regex.Matches(html, "<a href=\\\"([^\\\"]*)\\\">([^<]*)</a>", RegexOptions.IgnoreCase);
            for (int i = 0; i < matches.Count; i++)
            {
                string decoded = WebUtilityHtmlDecode(matches[i].Groups[2].Value);
                if (decoded == label) return WebUtilityHtmlDecode(matches[i].Groups[1].Value);
            }
            return "";
        }
        private static string ExtractRootPath(string html)
        {
            Match match = Regex.Match(html, "href=\\\"(/[^\\\"]*)\\\"", RegexOptions.IgnoreCase);
            return match.Success ? WebUtilityHtmlDecode(match.Groups[1].Value) : "";
        }
        private static string WebUtilityHtmlDecode(string value)
        { return value.Replace("&amp;", "&").Replace("&quot;", "\"").Replace("&#39;", "'").Replace("&lt;", "<").Replace("&gt;", ">"); }
        private static bool CanConnect(LanShareSnapshot state)
        {
            try { using (TcpClient c = new TcpClient()) { c.Connect(IPAddress.Parse(state.Address), state.Port); return true; } }
            catch (SocketException) { return false; }
        }
        private sealed class HttpResult
        { public string Header; public byte[] Body; public HttpResult(string header, byte[] body) { Header = header; Body = body; } }
    }
}
