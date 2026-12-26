// Milliton Desktop Launcher (GPL-3.0)
// Pure .NET Framework WinExe:
// - Loopback HTTP server on fixed preferred port 47291 (fallback to random free port)
// - Accepts a .mlt file path as command-line argument (supports double-click / default .mlt association)
// - Provides token-protected native Windows Open/Save/Silent-Overwrite endpoints so Ctrl+S has zero browser popups
// - Standalone Edge/Chrome app window with heartbeat lifecycle

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Windows.Forms;

[assembly: AssemblyTitle("Milliton")]
[assembly: AssemblyDescription("Milliton - Infinite Canvas compatible with Milton (.mlt)")]
[assembly: AssemblyProduct("Milliton")]
[assembly: AssemblyVersion("1.1.0.0")]
[assembly: AssemblyFileVersion("1.1.0.0")]

namespace Milliton
{
    internal static class Program
    {
        private static string _appDir;
        private static string _sessionToken;
        private static string _initialFilePath;
        private static volatile bool _running = true;
        private static volatile bool _hadClient = false;
        private static volatile bool _byeReceived = false;
        private static long _lastActivityTicks = DateTime.UtcNow.Ticks;

        [STAThread]
        private static void Main(string[] args)
        {
            Application.EnableVisualStyles();
            _appDir = Path.GetFullPath(AppDomain.CurrentDomain.BaseDirectory);
            _sessionToken = Guid.NewGuid().ToString("N");

            if (args != null && args.Length > 0 && !string.IsNullOrWhiteSpace(args[0]))
            {
                try
                {
                    string candidate = Path.GetFullPath(args[0]);
                    if (File.Exists(candidate))
                        _initialFilePath = candidate;
                }
                catch { }
            }

            TcpListener listener;
            try
            {
                listener = new TcpListener(IPAddress.Loopback, 47291);
                listener.Start();
            }
            catch
            {
                listener = new TcpListener(IPAddress.Loopback, 0);
                listener.Start();
            }
            int port = ((IPEndPoint)listener.LocalEndpoint).Port;

            Thread serverThread = new Thread(() => ServeLoop(listener));
            serverThread.IsBackground = true;
            serverThread.Start();

            string url = "http://127.0.0.1:" + port + "/index.html?app=1&token=" + _sessionToken;
            string browser = FindChromiumBrowser();
            DateTime launchTime = DateTime.UtcNow;

            if (browser != null)
            {
                string profileDir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "Milliton",
                    "BrowserProfile"
                );
                Directory.CreateDirectory(profileDir);

                ProcessStartInfo psi = new ProcessStartInfo
                {
                    FileName = browser,
                    Arguments = string.Format(
                        "--app=\"{0}\" --user-data-dir=\"{1}\" --window-size=1440,900 --no-first-run --no-default-browser-check --no-service-autorun --disable-features=msEdgeStartupBoost",
                        url,
                        profileDir
                    ),
                    UseShellExecute = false
                };

                Process proc = Process.Start(psi);

                while (_running)
                {
                    Thread.Sleep(500);

                    if (_byeReceived)
                    {
                        Thread.Sleep(400);
                        break;
                    }

                    DateTime lastAct = new DateTime(Interlocked.Read(ref _lastActivityTicks), DateTimeKind.Utc);
                    double sinceLast = (DateTime.UtcNow - lastAct).TotalSeconds;
                    double sinceLaunch = (DateTime.UtcNow - launchTime).TotalSeconds;

                    if (_hadClient)
                    {
                        if (sinceLast > 12.0)
                            break;
                    }
                    else
                    {
                        if (sinceLaunch > 25.0 && (proc == null || proc.HasExited))
                            break;
                    }
                }

                if (proc != null)
                {
                    try { proc.Dispose(); } catch { }
                }
            }
            else
            {
                Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
                while (_running && !_byeReceived)
                {
                    Thread.Sleep(1000);
                    if (_hadClient)
                    {
                        DateTime lastAct = new DateTime(Interlocked.Read(ref _lastActivityTicks), DateTimeKind.Utc);
                        if ((DateTime.UtcNow - lastAct).TotalSeconds > 12.0) break;
                    }
                }
            }

            _running = false;
            try { listener.Stop(); } catch { }
        }

        private static string FindChromiumBrowser()
        {
            string localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string[] candidates = new string[]
            {
                @"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe",
                @"C:\Program Files\Microsoft\Edge\Application\msedge.exe",
                @"C:\Program Files\Google\Chrome\Application\chrome.exe",
                @"C:\Program Files (x86)\Google\Chrome\Application\chrome.exe",
                Path.Combine(localApp, @"Google\Chrome\Application\chrome.exe"),
                Path.Combine(localApp, @"Microsoft\Edge\Application\msedge.exe")
            };

            foreach (string c in candidates)
            {
                if (!string.IsNullOrEmpty(c) && File.Exists(c))
                    return c;
            }
            return null;
        }

        private static void ServeLoop(TcpListener listener)
        {
            while (_running)
            {
                try
                {
                    TcpClient client = listener.AcceptTcpClient();
                    ThreadPool.QueueUserWorkItem(_ => HandleClient(client));
                }
                catch
                {
                    if (!_running) break;
                }
            }
        }

        private static byte[] ReadHeaderBlock(NetworkStream stream)
        {
            using (MemoryStream ms = new MemoryStream())
            {
                int b;
                int state = 0;
                while ((b = stream.ReadByte()) != -1)
                {
                    ms.WriteByte((byte)b);
                    if (ms.Length > 65536) return null;
                    if (state == 0 && b == '\r') state = 1;
                    else if (state == 1 && b == '\n') state = 2;
                    else if (state == 2 && b == '\r') state = 3;
                    else if (state == 3 && b == '\n') return ms.ToArray();
                    else state = (b == '\r') ? 1 : 0;
                }
                return null;
            }
        }

        private static byte[] ReadExactBytes(NetworkStream stream, int count)
        {
            byte[] buf = new byte[count];
            int offset = 0;
            while (offset < count)
            {
                int n = stream.Read(buf, offset, count - offset);
                if (n <= 0) break;
                offset += n;
            }
            if (offset == count) return buf;
            byte[] trimmed = new byte[offset];
            Buffer.BlockCopy(buf, 0, trimmed, 0, offset);
            return trimmed;
        }

        private static string ToB64(string s)
        {
            return Convert.ToBase64String(Encoding.UTF8.GetBytes(s ?? ""));
        }

        private static string FromB64(string b64)
        {
            if (string.IsNullOrEmpty(b64)) return "";
            return Encoding.UTF8.GetString(Convert.FromBase64String(b64));
        }

        private static T RunOnSta<T>(Func<T> fn)
        {
            T result = default(T);
            Exception ex = null;
            Thread t = new Thread(() =>
            {
                try { result = fn(); }
                catch (Exception e) { ex = e; }
            });
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
            t.Join();
            if (ex != null) throw ex;
            return result;
        }

        private static void WriteAtomicFile(string path, byte[] data)
        {
            string dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                Directory.CreateDirectory(dir);
            string tmp = path + ".milliton_tmp";
            File.WriteAllBytes(tmp, data);
            if (File.Exists(path))
            {
                File.Copy(tmp, path, true);
                File.Delete(tmp);
            }
            else
            {
                File.Move(tmp, path);
            }
        }

        private static void HandleClient(TcpClient client)
        {
            using (client)
            {
                try
                {
                    client.ReceiveTimeout = 60000;
                    client.SendTimeout = 60000;
                    NetworkStream stream = client.GetStream();

                    byte[] headerBytes = ReadHeaderBlock(stream);
                    if (headerBytes == null) return;

                    string headerText = Encoding.ASCII.GetString(headerBytes);
                    string[] lines = headerText.Split(new string[] { "\r\n" }, StringSplitOptions.None);
                    if (lines.Length == 0) return;

                    string[] reqParts = lines[0].Split(' ');
                    if (reqParts.Length < 2) return;

                    string method = reqParts[0].ToUpperInvariant();
                    string rawPath = reqParts[1];
                    int qIdx = rawPath.IndexOf('?');
                    if (qIdx >= 0) rawPath = rawPath.Substring(0, qIdx);

                    Dictionary<string, string> headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    for (int i = 1; i < lines.Length; i++)
                    {
                        int colon = lines[i].IndexOf(':');
                        if (colon > 0)
                        {
                            string k = lines[i].Substring(0, colon).Trim();
                            string v = lines[i].Substring(colon + 1).Trim();
                            headers[k] = v;
                        }
                    }

                    int contentLen = 0;
                    if (headers.ContainsKey("Content-Length"))
                        int.TryParse(headers["Content-Length"], out contentLen);

                    byte[] body = contentLen > 0 ? ReadExactBytes(stream, contentLen) : new byte[0];

                    _hadClient = true;
                    Interlocked.Exchange(ref _lastActivityTicks, DateTime.UtcNow.Ticks);

                    if (rawPath == "/__ping")
                    {
                        WriteResponse(stream, "200 OK", "text/plain", Encoding.ASCII.GetBytes("ok"), null);
                        return;
                    }
                    if (rawPath == "/__bye")
                    {
                        _byeReceived = true;
                        WriteResponse(stream, "200 OK", "text/plain", Encoding.ASCII.GetBytes("bye"), null);
                        return;
                    }

                    // Token-protected native desktop file endpoints
                    if (rawPath.StartsWith("/__api/", StringComparison.Ordinal))
                    {
                        string tok = headers.ContainsKey("X-Milliton-Token") ? headers["X-Milliton-Token"] : "";
                        if (!string.Equals(tok, _sessionToken, StringComparison.Ordinal))
                        {
                            WriteResponse(stream, "403 Forbidden", "text/plain", Encoding.ASCII.GetBytes("Forbidden"), null);
                            return;
                        }

                        if (rawPath == "/__api/initial")
                        {
                            if (!string.IsNullOrEmpty(_initialFilePath) && File.Exists(_initialFilePath))
                            {
                                byte[] data = File.ReadAllBytes(_initialFilePath);
                                var extra = new Dictionary<string, string>
                                {
                                    { "X-File-Path", ToB64(_initialFilePath) },
                                    { "X-File-Name", ToB64(Path.GetFileName(_initialFilePath)) }
                                };
                                WriteResponse(stream, "200 OK", "application/octet-stream", data, extra);
                            }
                            else
                            {
                                WriteResponse(stream, "204 No Content", "text/plain", new byte[0], null);
                            }
                            return;
                        }

                        if (rawPath == "/__api/open" && method == "POST")
                        {
                            string picked = RunOnSta(() =>
                            {
                                using (OpenFileDialog dlg = new OpenFileDialog())
                                {
                                    dlg.Title = "Abrir archivo Milton (.mlt)";
                                    dlg.Filter = "Archivo Milton (*.mlt)|*.mlt|Todos los archivos (*.*)|*.*";
                                    dlg.CheckFileExists = true;
                                    using (Form top = new Form { TopMost = true, ShowInTaskbar = false, Opacity = 0 })
                                    {
                                        return dlg.ShowDialog(top) == DialogResult.OK ? dlg.FileName : null;
                                    }
                                }
                            });

                            Interlocked.Exchange(ref _lastActivityTicks, DateTime.UtcNow.Ticks);
                            if (string.IsNullOrEmpty(picked) || !File.Exists(picked))
                            {
                                WriteResponse(stream, "204 No Content", "text/plain", new byte[0], null);
                                return;
                            }
                            byte[] data = File.ReadAllBytes(picked);
                            var extra = new Dictionary<string, string>
                            {
                                { "X-File-Path", ToB64(picked) },
                                { "X-File-Name", ToB64(Path.GetFileName(picked)) }
                            };
                            WriteResponse(stream, "200 OK", "application/octet-stream", data, extra);
                            return;
                        }

                        if (rawPath == "/__api/save" && method == "POST")
                        {
                            string path = headers.ContainsKey("X-File-Path") ? FromB64(headers["X-File-Path"]) : "";
                            if (string.IsNullOrEmpty(path))
                            {
                                WriteResponse(stream, "400 Bad Request", "text/plain", Encoding.ASCII.GetBytes("Missing path"), null);
                                return;
                            }
                            WriteAtomicFile(path, body);
                            var extra = new Dictionary<string, string>
                            {
                                { "X-File-Path", ToB64(path) },
                                { "X-File-Name", ToB64(Path.GetFileName(path)) }
                            };
                            WriteResponse(stream, "200 OK", "text/plain", Encoding.ASCII.GetBytes("saved"), extra);
                            return;
                        }

                        if (rawPath == "/__api/save-as" && method == "POST")
                        {
                            string suggested = headers.ContainsKey("X-Suggested-Name") ? FromB64(headers["X-Suggested-Name"]) : "Sin titulo.mlt";
                            string picked = RunOnSta(() =>
                            {
                                using (SaveFileDialog dlg = new SaveFileDialog())
                                {
                                    dlg.Title = "Guardar archivo Milton (.mlt)";
                                    dlg.Filter = "Archivo Milton (*.mlt)|*.mlt";
                                    dlg.FileName = suggested;
                                    dlg.AddExtension = true;
                                    dlg.DefaultExt = "mlt";
                                    using (Form top = new Form { TopMost = true, ShowInTaskbar = false, Opacity = 0 })
                                    {
                                        return dlg.ShowDialog(top) == DialogResult.OK ? dlg.FileName : null;
                                    }
                                }
                            });

                            Interlocked.Exchange(ref _lastActivityTicks, DateTime.UtcNow.Ticks);
                            if (string.IsNullOrEmpty(picked))
                            {
                                WriteResponse(stream, "204 No Content", "text/plain", new byte[0], null);
                                return;
                            }
                            WriteAtomicFile(picked, body);
                            var extra = new Dictionary<string, string>
                            {
                                { "X-File-Path", ToB64(picked) },
                                { "X-File-Name", ToB64(Path.GetFileName(picked)) }
                            };
                            WriteResponse(stream, "200 OK", "text/plain", Encoding.ASCII.GetBytes("saved"), extra);
                            return;
                        }

                        WriteResponse(stream, "404 Not Found", "text/plain", Encoding.ASCII.GetBytes("Unknown API"), null);
                        return;
                    }

                    // Static file serving
                    rawPath = Uri.UnescapeDataString(rawPath).TrimStart('/');
                    if (string.IsNullOrEmpty(rawPath)) rawPath = "index.html";

                    string fullPath = Path.GetFullPath(Path.Combine(_appDir, rawPath.Replace('/', Path.DirectorySeparatorChar)));
                    if (!fullPath.StartsWith(_appDir, StringComparison.OrdinalIgnoreCase) || !File.Exists(fullPath))
                    {
                        WriteResponse(stream, "404 Not Found", "text/plain; charset=utf-8", Encoding.UTF8.GetBytes("Not Found"), null);
                        return;
                    }

                    byte[] content = File.ReadAllBytes(fullPath);
                    WriteResponse(stream, "200 OK", GetMimeType(fullPath), content, null);
                }
                catch { }
            }
        }

        private static void WriteResponse(NetworkStream stream, string status, string contentType, byte[] body, Dictionary<string, string> extraHeaders)
        {
            StringBuilder sb = new StringBuilder();
            sb.Append("HTTP/1.1 ").Append(status).Append("\r\n");
            sb.Append("Content-Type: ").Append(contentType).Append("\r\n");
            sb.Append("Content-Length: ").Append(body.Length).Append("\r\n");
            sb.Append("Cache-Control: no-store\r\n");
            if (extraHeaders != null)
            {
                foreach (var kv in extraHeaders)
                    sb.Append(kv.Key).Append(": ").Append(kv.Value).Append("\r\n");
            }
            sb.Append("Connection: close\r\n\r\n");
            byte[] headerBytes = Encoding.ASCII.GetBytes(sb.ToString());
            stream.Write(headerBytes, 0, headerBytes.Length);
            if (body.Length > 0)
                stream.Write(body, 0, body.Length);
            stream.Flush();
        }

        private static string GetMimeType(string path)
        {
            switch (Path.GetExtension(path).ToLowerInvariant())
            {
                case ".html": return "text/html; charset=utf-8";
                case ".css":  return "text/css; charset=utf-8";
                case ".js":   return "application/javascript; charset=utf-8";
                case ".json": return "application/json; charset=utf-8";
                case ".svg":  return "image/svg+xml";
                case ".png":  return "image/png";
                case ".jpg":
                case ".jpeg": return "image/jpeg";
                case ".webp": return "image/webp";
                case ".ico":  return "image/x-icon";
                default:      return "application/octet-stream";
            }
        }
    }
}
