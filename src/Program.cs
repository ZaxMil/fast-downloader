using System;
using System.Globalization;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Win32;

namespace FastDownloader
{
    public static class JsonHelper
    {
        private static JavaScriptSerializer serializer = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
        public static string Serialize(object obj) { return serializer.Serialize(obj); }
        public static Dictionary<string, object> ParseDict(string json) { return serializer.Deserialize<Dictionary<string, object>>(json); }
        public static object DeserializeObject(string json) { return serializer.DeserializeObject(json); }
    }

    public class Ef2Item
    {
        public string Url { get; set; }
        public string Referer { get; set; }
        public string Cookies { get; set; }
        public string UserAgent { get; set; }
        public string FileName { get; set; }
        public string Description { get; set; }

        public Ef2Item()
        {
            Url = "";
            Referer = "";
            Cookies = "";
            UserAgent = "";
            FileName = "";
            Description = "";
        }
    }

    public static class Ef2Helper
    {
        public static List<Ef2Item> Parse(string text)
        {
            var list = new List<Ef2Item>();
            if (string.IsNullOrEmpty(text)) return list;

            Ef2Item cur = null;
            using (var reader = new StringReader(text))
            {
                string line;
                while ((line = reader.ReadLine()) != null)
                {
                    line = line.Trim();
                    if (string.IsNullOrEmpty(line)) continue;

                    if (line == "<")
                    {
                        cur = new Ef2Item();
                        continue;
                    }
                    if (line == ">")
                    {
                        if (cur != null && !string.IsNullOrEmpty(cur.Url))
                        {
                            list.Add(cur);
                        }
                        cur = null;
                        continue;
                    }

                    if (cur == null)
                    {
                        if (line.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                            line.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
                            line.StartsWith("ftp://", StringComparison.OrdinalIgnoreCase) ||
                            line.StartsWith("magnet:", StringComparison.OrdinalIgnoreCase))
                        {
                            list.Add(new Ef2Item { Url = line });
                        }
                        continue;
                    }

                    if (string.IsNullOrEmpty(cur.Url) &&
                        (line.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                         line.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
                         line.StartsWith("ftp://", StringComparison.OrdinalIgnoreCase) ||
                         line.StartsWith("magnet:", StringComparison.OrdinalIgnoreCase)))
                    {
                        cur.Url = line;
                        continue;
                    }

                    int colonIdx = line.IndexOf(':');
                    if (colonIdx > 0)
                    {
                        string key = line.Substring(0, colonIdx).Trim().ToLowerInvariant();
                        string val = line.Substring(colonIdx + 1).Trim();
                        if (!string.IsNullOrEmpty(val))
                        {
                            if (key == "referer") cur.Referer = val;
                            else if (key == "cookie" || key == "cookies") cur.Cookies = val;
                            else if (key == "user-agent" || key == "useragent") cur.UserAgent = val;
                            else if (key == "filename" || key == "file name") cur.FileName = val;
                            else if (key == "description") cur.Description = val;
                        }
                    }
                }
            }

            if (cur != null && !string.IsNullOrEmpty(cur.Url))
            {
                list.Add(cur);
            }

            return list;
        }

        public static string Write(IEnumerable<Ef2Item> items)
        {
            var sb = new StringBuilder();
            if (items == null) return "";

            foreach (var item in items)
            {
                if (item == null || string.IsNullOrEmpty(item.Url)) continue;
                sb.AppendLine("<");
                sb.AppendLine(item.Url);
                if (!string.IsNullOrEmpty(item.Referer)) sb.AppendLine("referer: " + item.Referer);
                if (!string.IsNullOrEmpty(item.Cookies)) sb.AppendLine("cookie: " + item.Cookies);
                if (!string.IsNullOrEmpty(item.UserAgent)) sb.AppendLine("User-Agent: " + item.UserAgent);
                if (!string.IsNullOrEmpty(item.FileName)) sb.AppendLine("filename: " + item.FileName);
                if (!string.IsNullOrEmpty(item.Description)) sb.AppendLine("description: " + item.Description);
                sb.AppendLine(">");
            }
            return sb.ToString();
        }
    }

    public static class SiteGrabberHelper
    {
        public class GrabItem
        {
            public string url { get; set; }
            public string name { get; set; }
            public string ext { get; set; }
            public string category { get; set; }
            public string title { get; set; }
        }

        public class SniffResult
        {
            public bool ok { get; set; }
            public string error { get; set; }
            public string pageUrl { get; set; }
            public string pageTitle { get; set; }
            public int totalFound { get; set; }
            public List<GrabItem> items { get; set; }
        }

        public static SniffResult SniffUrl(string pageUrl)
        {
            var res = new SniffResult { ok = false, pageUrl = pageUrl, items = new List<GrabItem>() };
            if (string.IsNullOrEmpty(pageUrl) || (!pageUrl.StartsWith("http://", StringComparison.OrdinalIgnoreCase) && !pageUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase)))
            {
                res.error = "Invalid URL. Please enter an http:// or https:// web page.";
                return res;
            }

            try
            {
                Uri baseUri = new Uri(pageUrl);
                string host = baseUri.Host.ToLowerInvariant();
                if (host == "localhost" || host == "127.0.0.1" || host == "::1" || host == "0.0.0.0" ||
                    host.StartsWith("127.") || host == "169.254.169.254" || host.EndsWith(".local") || host.EndsWith(".internal"))
                {
                    res.error = "Fetching loopback, internal, or metadata IP addresses is forbidden.";
                    return res;
                }
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(baseUri);
                req.UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/128.0.0.0 Safari/537.36";
                req.Timeout = 12000;
                req.ReadWriteTimeout = 12000;
                req.AllowAutoRedirect = true;
                req.MaximumAutomaticRedirections = 5;

                string html = "";
                using (var resp = req.GetResponse())
                {
                    baseUri = resp.ResponseUri;
                    using (var stream = resp.GetResponseStream())
                    using (var reader = new StreamReader(stream, Encoding.UTF8))
                    {
                        char[] buffer = new char[65536];
                        StringBuilder sb = new StringBuilder();
                        int read;
                        while ((read = reader.Read(buffer, 0, buffer.Length)) > 0 && sb.Length < 4194304)
                        {
                            sb.Append(buffer, 0, read);
                        }
                        html = sb.ToString();
                    }
                }

                Match mTitle = Regex.Match(html, @"<title[^>]*>(.*?)</title>", RegexOptions.IgnoreCase | RegexOptions.Singleline);
                if (mTitle.Success)
                {
                    res.pageTitle = WebUtility.HtmlDecode(mTitle.Groups[1].Value.Trim());
                }
                else
                {
                    res.pageTitle = baseUri.Host;
                }

                var patterns = new string[]
                {
                    @"(?:href|src|data-src|data-url)\s*=\s*[""']([^""'#>\s]+)[""']",
                    @"url\(\s*[""']?([^""'\)\s]+)[""']?\s*\)"
                };

                HashSet<string> seenUrls = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                foreach (var pattern in patterns)
                {
                    MatchCollection matches = Regex.Matches(html, pattern, RegexOptions.IgnoreCase);
                    foreach (Match m in matches)
                    {
                        string rawLink = m.Groups[1].Value.Trim();
                        if (string.IsNullOrEmpty(rawLink)) continue;
                        if (rawLink.StartsWith("javascript:", StringComparison.OrdinalIgnoreCase) ||
                            rawLink.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase) ||
                            rawLink.StartsWith("tel:", StringComparison.OrdinalIgnoreCase) ||
                            rawLink.StartsWith("data:", StringComparison.OrdinalIgnoreCase) ||
                            rawLink.StartsWith("#")) continue;

                        try
                        {
                            Uri fullUri = new Uri(baseUri, rawLink);
                            string fullUrl = fullUri.AbsoluteUri;
                            if (!fullUrl.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
                                !fullUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) continue;

                            if (seenUrls.Add(fullUrl))
                            {
                                string fileName = Path.GetFileName(fullUri.LocalPath);
                                string ext = "";
                                int dotIdx = fileName.LastIndexOf('.');
                                if (dotIdx >= 0 && dotIdx < fileName.Length - 1)
                                {
                                    ext = fileName.Substring(dotIdx + 1).ToLowerInvariant();
                                }

                                string category = CategorizeExt(ext);
                                
                                if (string.IsNullOrEmpty(fileName) || fileName.Length <= 1)
                                {
                                    fileName = fullUri.Segments.Length > 1 ? fullUri.Segments[fullUri.Segments.Length - 1].Trim('/') : "download";
                                }

                                res.items.Add(new GrabItem
                                {
                                    url = fullUrl,
                                    name = fileName,
                                    ext = ext,
                                    category = category,
                                    title = fileName
                                });
                            }
                        }
                        catch { }
                    }
                }

                res.items.Sort((a, b) =>
                {
                    int prioA = GetCategoryPriority(a.category);
                    int prioB = GetCategoryPriority(b.category);
                    if (prioA != prioB) return prioA.CompareTo(prioB);
                    return string.Compare(a.name, b.name, StringComparison.OrdinalIgnoreCase);
                });

                res.totalFound = res.items.Count;
                res.ok = true;
                return res;
            }
            catch (Exception ex)
            {
                res.error = ex.Message;
                return res;
            }
        }

        private static int GetCategoryPriority(string cat)
        {
            switch (cat)
            {
                case "videos": return 1;
                case "archives": return 2;
                case "documents": return 3;
                case "audio": return 4;
                case "programs": return 5;
                case "images": return 6;
                default: return 7;
            }
        }

        private static string CategorizeExt(string ext)
        {
            switch (ext)
            {
                case "mp4": case "mkv": case "webm": case "avi": case "mov": case "flv": case "wmv": case "m4v": case "ts": case "m3u8":
                    return "videos";
                case "mp3": case "m4a": case "flac": case "wav": case "aac": case "ogg": case "wma": case "opus":
                    return "audio";
                case "zip": case "rar": case "7z": case "tar": case "gz": case "bz2": case "iso": case "xz": case "tgz":
                    return "archives";
                case "pdf": case "doc": case "docx": case "xls": case "xlsx": case "ppt": case "pptx": case "txt": case "epub": case "csv": case "rtf":
                    return "documents";
                case "jpg": case "jpeg": case "png": case "gif": case "webp": case "svg": case "bmp": case "ico": case "tiff":
                    return "images";
                case "exe": case "msi": case "apk": case "dmg": case "pkg": case "deb": case "rpm": case "appimage":
                    return "programs";
                default:
                    return "other";
            }
        }
    }

    public static class MediaUrlHelper
    {
        public static bool IsMediaPlatformUrl(string url)
        {
            if (string.IsNullOrEmpty(url)) return false;
            string lower = url.ToLowerInvariant();
            return lower.Contains("youtube.com") || lower.Contains("youtu.be") ||
                   lower.Contains("facebook.com") || lower.Contains("fb.watch") || lower.Contains("fb.com") ||
                   lower.Contains("instagram.com") ||
                   lower.Contains("tiktok.com") ||
                   lower.Contains("twitter.com") || lower.Contains("x.com") ||
                   lower.Contains("reddit.com") || lower.Contains("v.redd.it") ||
                   lower.Contains("vimeo.com") ||
                   lower.Contains("dailymotion.com") ||
                   lower.Contains("twitch.tv") ||
                   lower.Contains("pinterest.com") ||
                   lower.Contains("threads.net") ||
                   lower.Contains("bilibili.com") ||
                   lower.Contains("rumble.com") ||
                   lower.Contains("streamable.com");
        }

        public static bool HasDirectFileExtension(string url)
        {
            if (string.IsNullOrEmpty(url)) return false;
            try
            {
                Uri u = new Uri(url);
                string path = u.LocalPath.ToLowerInvariant();
                string[] directExts = new string[] { ".zip", ".rar", ".7z", ".tar", ".gz", ".iso", ".exe", ".msi", ".dmg", ".pdf", ".apk", ".bin", ".mp4", ".mkv", ".webm", ".avi", ".mp3", ".wav" };
                foreach (var ext in directExts)
                {
                    if (path.EndsWith(ext)) return true;
                }
            }
            catch { }
            return false;
        }
    }

    public static class MagicBytesDetector
    {
        public static string FixExtension(string filePath)
        {
            try
            {
                if (string.IsNullOrEmpty(filePath) || !File.Exists(filePath)) return filePath;

                string currentExt = Path.GetExtension(filePath);
                if (!string.IsNullOrEmpty(currentExt) && currentExt.Length >= 3 && currentExt.ToLowerInvariant() != ".tmp")
                {
                    return filePath;
                }

                byte[] buffer = new byte[64];
                int read = 0;
                using (var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    read = fs.Read(buffer, 0, buffer.Length);
                }
                if (read < 4) return filePath;

                string newExt = null;

                // 0. Windows Installer MSI / OLE2 Compound Document (0xD0 0xCF 0x11 0xE0)
                if (read >= 8 && buffer[0] == 0xD0 && buffer[1] == 0xCF && buffer[2] == 0x11 && buffer[3] == 0xE0 &&
                                 buffer[4] == 0xA1 && buffer[5] == 0xB1 && buffer[6] == 0x1A && buffer[7] == 0xE1)
                {
                    newExt = ".msi";
                }
                // 0.1 Windows Executable PE / MZ (0x4D 0x5A)
                else if (buffer[0] == 0x4D && buffer[1] == 0x5A)
                {
                    newExt = ".exe";
                }
                // 1. MP4 / MOV / M4V (ftyp box at offset 4)
                else if (read >= 12 && buffer[4] == 0x66 && buffer[5] == 0x74 && buffer[6] == 0x79 && buffer[7] == 0x70)
                {
                    newExt = ".mp4";
                }
                // 2. WebM / Matroska (0x1A 0x45 0xDF 0xA3)
                else if (buffer[0] == 0x1A && buffer[1] == 0x45 && buffer[2] == 0xDF && buffer[3] == 0xA3)
                {
                    newExt = ".webm";
                }
                // 3. JPEG (0xFF 0xD8 0xFF)
                else if (buffer[0] == 0xFF && buffer[1] == 0xD8 && buffer[2] == 0xFF)
                {
                    newExt = ".jpg";
                }
                // 4. PNG (0x89 'P' 'N' 'G')
                else if (buffer[0] == 0x89 && buffer[1] == 0x50 && buffer[2] == 0x4E && buffer[3] == 0x47)
                {
                    newExt = ".png";
                }
                // 5. WebP (RIFF....WEBP)
                else if (read >= 12 && buffer[0] == 0x52 && buffer[1] == 0x49 && buffer[2] == 0x46 && buffer[3] == 0x46 &&
                         buffer[8] == 0x57 && buffer[9] == 0x45 && buffer[10] == 0x42 && buffer[11] == 0x50)
                {
                    newExt = ".webp";
                }
                // 6. GIF ('G' 'I' 'F')
                else if (buffer[0] == 0x47 && buffer[1] == 0x49 && buffer[2] == 0x46)
                {
                    newExt = ".gif";
                }
                // 7. ZIP / Office formats (PK 0x03 0x04)
                else if (buffer[0] == 0x50 && buffer[1] == 0x4B && buffer[2] == 0x03 && buffer[3] == 0x04)
                {
                    newExt = ".zip";
                }
                // 8. RAR (Rar! 0x1A 0x07)
                else if (read >= 6 && buffer[0] == 0x52 && buffer[1] == 0x61 && buffer[2] == 0x72 && buffer[3] == 0x21 && buffer[4] == 0x1A && buffer[5] == 0x07)
                {
                    newExt = ".rar";
                }
                // 9. 7-Zip (7z 0xBC 0xAF 0x27 0x1C)
                else if (read >= 6 && buffer[0] == 0x37 && buffer[1] == 0x7A && buffer[2] == 0xBC && buffer[3] == 0xAF && buffer[4] == 0x27 && buffer[5] == 0x1C)
                {
                    newExt = ".7z";
                }
                // 10. PDF (%PDF)
                else if (buffer[0] == 0x25 && buffer[1] == 0x50 && buffer[2] == 0x44 && buffer[3] == 0x46)
                {
                    newExt = ".pdf";
                }
                // 11. MP3 (ID3 or 0xFF 0xFB)
                else if ((buffer[0] == 0x49 && buffer[1] == 0x44 && buffer[2] == 0x33) || (buffer[0] == 0xFF && (buffer[1] == 0xFB || buffer[1] == 0xF3)))
                {
                    newExt = ".mp3";
                }
                // 12. HTML page (<!DOCTYPE or <html)
                else
                {
                    string textStart = Encoding.ASCII.GetString(buffer, 0, Math.Min(read, 24)).TrimStart();
                    if (textStart.StartsWith("<!DOCTYPE", StringComparison.OrdinalIgnoreCase) || textStart.StartsWith("<html", StringComparison.OrdinalIgnoreCase))
                    {
                        newExt = ".html";
                    }
                }

                if (!string.IsNullOrEmpty(newExt))
                {
                    string targetPath = filePath + newExt;
                    if (!File.Exists(targetPath))
                    {
                        File.Move(filePath, targetPath);
                        return targetPath;
                    }
                }
            }
            catch { }
            return filePath;
        }
    }


    public class ProbeResult
    {
        public bool ok { get; set; }
        public string type { get; set; }
        public string filename { get; set; }
        public long size { get; set; }
        public string sizeFormatted { get; set; }
        public string category { get; set; }
        public bool resumable { get; set; }
        public string finalUrl { get; set; }
        public string error { get; set; }
    }

    public static class UrlProbeHelper
    {
        public static ProbeResult Probe(string url, string appDir, string cookies, string userAgent, Dictionary<string, object> customHeaders)
        {
            var res = new ProbeResult
            {
                ok = false,
                type = "unknown",
                filename = "",
                size = 0,
                sizeFormatted = "Unknown size",
                category = "General",
                resumable = false,
                finalUrl = url,
                error = ""
            };

            if (string.IsNullOrEmpty(url))
            {
                res.error = "Empty URL";
                return res;
            }

            url = url.Trim();

            if (!url.StartsWith("magnet:", StringComparison.OrdinalIgnoreCase))
            {
                Uri testUri;
                if (!Uri.TryCreate(url, UriKind.Absolute, out testUri) || (testUri.Scheme != Uri.UriSchemeHttp && testUri.Scheme != Uri.UriSchemeHttps))
                {
                    res.error = "Invalid or unsupported URL scheme";
                    return res;
                }
            }

            if (url.StartsWith("magnet:", StringComparison.OrdinalIgnoreCase))
            {
                res.ok = true;
                res.type = "magnet";
                res.category = "Compressed";
                res.resumable = true;
                res.size = 0;
                res.sizeFormatted = "Torrent / Magnet";
                res.filename = "Torrent_Download";

                try
                {
                    var match = Regex.Match(url, @"dn=([^&]+)");
                    if (match.Success)
                    {
                        res.filename = Uri.UnescapeDataString(match.Groups[1].Value).Replace("+", " ");
                    }
                }
                catch { }

                return res;
            }

            if (url.Contains("fbcdn.net") && customHeaders != null)
            {
                string refHeader = "";
                if (customHeaders.ContainsKey("Referer") && customHeaders["Referer"] != null) refHeader = customHeaders["Referer"].ToString();
                else if (customHeaders.ContainsKey("referer") && customHeaders["referer"] != null) refHeader = customHeaders["referer"].ToString();
                if (!string.IsNullOrEmpty(refHeader) && (refHeader.Contains("facebook.com") || refHeader.Contains("fb.watch")))
                {
                    if (!VideoCookieFile.SameHttpsHost(url, refHeader)) cookies = null;
                    url = refHeader;
                }
            }

            if (MediaUrlHelper.IsMediaPlatformUrl(url))
            {
                res.type = "video";
                res.category = "Video";
                res.resumable = true;

                string ytExe = Path.Combine(appDir, "bin", "yt-dlp.exe");
                if (!File.Exists(ytExe)) ytExe = Path.Combine(appDir, "yt-dlp.exe");

                if (File.Exists(ytExe))
                {
                    VideoCookieFile probeCookieLease = null;
                    try
                    {
                        string extraArgs = "--encoding utf-8 --print \"%(title)s---FD---%(ext)s---FD---%(filesize,filesize_approx)s\" --no-playlist --skip-download --no-warnings";
                        if (url.Contains("youtube.com") || url.Contains("youtu.be"))
                        {
                            extraArgs += " --extractor-args \"youtube:player_client=android,web\"";
                        }
                        probeCookieLease = VideoCookieFile.Create(VideoCookieFile.BuildJar(url, cookies));
                        if (probeCookieLease != null)
                            extraArgs += " --cookies \"" + probeCookieLease.FilePath + "\"";
                        if (!string.IsNullOrEmpty(userAgent))
                        {
                            extraArgs += " --user-agent \"" + userAgent.Replace("\"", "\\\"") + "\"";
                        }

                        ProcessStartInfo psi = new ProcessStartInfo
                        {
                            FileName = ytExe,
                            Arguments = string.Format("{0} -- \"{1}\"", extraArgs, url.Replace("\"", "\\\"")),
                            CreateNoWindow = true,
                            UseShellExecute = false,
                            RedirectStandardOutput = true,
                            RedirectStandardError = true,
                            StandardOutputEncoding = Encoding.UTF8,
                            StandardErrorEncoding = Encoding.UTF8,
                            WindowStyle = ProcessWindowStyle.Hidden
                        };

                        using (Process proc = Process.Start(psi))
                        {
                            string lastLine = "";
                            proc.OutputDataReceived += (s, e) =>
                            {
                                if (!string.IsNullOrEmpty(e.Data))
                                {
                                    lastLine = e.Data.Trim();
                                }
                            };
                            proc.ErrorDataReceived += (s, e) => { };
                            proc.BeginOutputReadLine();
                            proc.BeginErrorReadLine();
                            if (!proc.WaitForExit(15000))
                            {
                                try { proc.Kill(); proc.WaitForExit(3000); } catch { }
                                throw new TimeoutException("Video metadata probe timed out.");
                            }
                            proc.WaitForExit();

                            if (!string.IsNullOrEmpty(lastLine))
                            {
                                string[] parts = lastLine.Split(new string[] { "---FD---" }, StringSplitOptions.None);
                                string title = parts.Length > 0 && !string.IsNullOrEmpty(parts[0]) ? parts[0] : "Online Video";
                                string ext = parts.Length > 1 && !string.IsNullOrEmpty(parts[1]) && parts[1] != "NA" ? parts[1] : "mp4";
                                long fSize = 0;
                                if (parts.Length > 2 && !string.IsNullOrEmpty(parts[2]) && parts[2] != "NA")
                                {
                                    long.TryParse(parts[2], out fSize);
                                }

                                foreach (char c in Path.GetInvalidFileNameChars())
                                {
                                    title = title.Replace(c, '_');
                                }

                                res.ok = true;
                                res.filename = title + "." + ext;
                                res.size = fSize;
                                res.sizeFormatted = fSize > 0 ? FormatBytes(fSize) : "Dynamic Video Stream";
                                return res;
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        res.error = string.IsNullOrEmpty(cookies) ? ex.Message : "Authenticated video metadata probe failed.";
                    }
                    finally
                    {
                        if (probeCookieLease != null) probeCookieLease.Dispose();
                    }
                }

                res.ok = true;
                res.filename = "Online_Video.mp4";
                res.sizeFormatted = "Video Stream (yt-dlp)";
                return res;
            }

            try
            {
                using (HttpWebResponse resp = GetDirectProbeResponse(url, cookies, userAgent, customHeaders))
                {
                    res.ok = true;
                    res.finalUrl = resp.ResponseUri.ToString();
                    res.size = resp.ContentLength > 0 ? resp.ContentLength : 0;
                    res.sizeFormatted = res.size > 0 ? FormatBytes(res.size) : "Unknown size";

                    string acceptRanges = resp.Headers["Accept-Ranges"];
                    res.resumable = !string.IsNullOrEmpty(acceptRanges) && acceptRanges.IndexOf("bytes", StringComparison.OrdinalIgnoreCase) >= 0;

                    string disposition = resp.Headers["Content-Disposition"];
                    string fname = "";
                    if (!string.IsNullOrEmpty(disposition))
                    {
                        var mUtf = Regex.Match(disposition, @"filename\*=UTF-8''([^;\r\n""']+)", RegexOptions.IgnoreCase);
                        if (mUtf.Success)
                        {
                            fname = Uri.UnescapeDataString(mUtf.Groups[1].Value.Trim('"', '\''));
                        }
                        else
                        {
                            var mStd = Regex.Match(disposition, @"filename\s*=\s*""?([^;""\r\n]+)""?", RegexOptions.IgnoreCase);
                            if (mStd.Success)
                            {
                                fname = mStd.Groups[1].Value.Trim('"', '\'');
                            }
                        }
                    }

                    if (string.IsNullOrEmpty(fname))
                    {
                        try
                        {
                            fname = Path.GetFileName(resp.ResponseUri.LocalPath);
                        }
                        catch { }
                    }

                    if (string.IsNullOrEmpty(fname) || fname.Trim() == "/" || fname.Trim() == "")
                    {
                        fname = "download";
                    }

                    // If filename lacks extension, derive from Content-Type
                    if (string.IsNullOrEmpty(Path.GetExtension(fname)))
                    {
                        string ct = resp.ContentType != null ? resp.ContentType.ToLowerInvariant() : "";
                        if (ct.Contains("application/x-msi") || ct.Contains("application/x-msdownload")) fname += ".msi";
                        else if (ct.Contains("application/zip")) fname += ".zip";
                        else if (ct.Contains("application/pdf")) fname += ".pdf";
                        else if (ct.Contains("application/x-7z")) fname += ".7z";
                        else if (ct.Contains("application/x-rar")) fname += ".rar";
                        else if (ct.Contains("image/jpeg")) fname += ".jpg";
                        else if (ct.Contains("image/png")) fname += ".png";
                        else if (ct.Contains("video/mp4")) fname += ".mp4";
                        else if (ct.Contains("audio/mpeg")) fname += ".mp3";
                    }

                    res.filename = fname;
                    res.category = DetermineCategory(fname, resp.ContentType);
                    res.type = "direct";
                    return res;
                }
            }
            catch
            {
                try
                {
                    Uri uri = new Uri(url);
                    string fname = Path.GetFileName(uri.LocalPath);
                    if (!string.IsNullOrEmpty(fname))
                    {
                        res.ok = true;
                        res.type = "direct";
                        res.filename = fname;
                        res.category = DetermineCategory(fname, "");
                        res.sizeFormatted = "Direct Stream";
                        return res;
                    }
                }
                catch { }

                res.ok = true;
                res.type = "direct";
                res.filename = "download";
                res.category = "General";
                return res;
            }
        }

        // Never forward caller-supplied headers after leaving the original HTTPS origin.
        private static bool CanForwardProbeHeaders(Uri previous, Uri next, bool stillTrusted)
        {
            return stillTrusted && previous.Scheme == Uri.UriSchemeHttps &&
                next.Scheme == Uri.UriSchemeHttps &&
                string.Equals(previous.IdnHost, next.IdnHost, StringComparison.OrdinalIgnoreCase) &&
                previous.Port == next.Port && string.IsNullOrEmpty(next.UserInfo);
        }

        private static HttpWebResponse GetDirectProbeResponse(string url, string cookies, string userAgent, Dictionary<string, object> customHeaders)
        {
            Uri current = new Uri(url);
            bool trusted = current.Scheme == Uri.UriSchemeHttps;
            for (int hop = 0; hop <= 5; hop++)
            {
                if ((current.Scheme != Uri.UriSchemeHttp && current.Scheme != Uri.UriSchemeHttps) ||
                    !string.IsNullOrEmpty(current.UserInfo))
                    throw new IOException("Unsupported probe destination.");
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(current);
                req.Method = "HEAD";
                req.Timeout = 6000;
                req.ReadWriteTimeout = 6000;
                req.AllowAutoRedirect = false;
                req.UserAgent = trusted && !string.IsNullOrEmpty(userAgent) ? userAgent :
                    "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 Chrome/120.0.0.0 Safari/537.36";
                if (trusted)
                {
                    if (!string.IsNullOrEmpty(cookies)) req.Headers[HttpRequestHeader.Cookie] = cookies;
                    if (customHeaders != null)
                    {
                        foreach (var kvp in customHeaders)
                        {
                            try
                            {
                                if (kvp.Value == null) continue;
                                string k = kvp.Key;
                                string v = kvp.Value.ToString();
                                if (string.Equals(k, "referer", StringComparison.OrdinalIgnoreCase)) req.Referer = v;
                                else if (!string.Equals(k, "cookie", StringComparison.OrdinalIgnoreCase) &&
                                         !string.Equals(k, "user-agent", StringComparison.OrdinalIgnoreCase))
                                    req.Headers[k] = v;
                            }
                            catch { }
                        }
                    }
                }
                HttpWebResponse response = (HttpWebResponse)req.GetResponse();
                int status = (int)response.StatusCode;
                if (status != 301 && status != 302 && status != 303 && status != 307 && status != 308)
                    return response;
                string location;
                using (response) { location = response.Headers["Location"]; }
                Uri next;
                if (hop == 5 || string.IsNullOrEmpty(location) || !Uri.TryCreate(current, location, out next))
                    throw new IOException("Invalid or excessive probe redirects.");
                trusted = CanForwardProbeHeaders(current, next, trusted);
                current = next;
            }
            throw new IOException("Excessive probe redirects.");
        }

        public static string DetermineCategory(string filename, string contentType)
        {
            string ext = "";
            try { ext = Path.GetExtension(filename).ToLowerInvariant(); } catch { }
            string ct = contentType != null ? contentType.ToLowerInvariant() : "";

            if (ext == ".mp4" || ext == ".mkv" || ext == ".webm" || ext == ".avi" || ext == ".mov" || ext == ".flv" || ext == ".wmv" || ct.Contains("video/"))
                return "Video";
            if (ext == ".mp3" || ext == ".wav" || ext == ".flac" || ext == ".m4a" || ext == ".aac" || ext == ".ogg" || ct.Contains("audio/"))
                return "Music";
            if (ext == ".zip" || ext == ".rar" || ext == ".7z" || ext == ".tar" || ext == ".gz" || ext == ".iso" || ext == ".bz2" || ext == ".xz")
                return "Compressed";
            if (ext == ".exe" || ext == ".msi" || ext == ".apk" || ext == ".dmg" || ext == ".bin" || ext == ".bat" || ext == ".cmd")
                return "Programs";
            if (ext == ".pdf" || ext == ".doc" || ext == ".docx" || ext == ".xls" || ext == ".xlsx" || ext == ".ppt" || ext == ".pptx" || ext == ".txt" || ext == ".epub" || ct.Contains("pdf") || ct.Contains("word") || ct.Contains("text/"))
                return "Documents";

            return "General";
        }

        public static string FormatBytes(long bytes)
        {
            if (bytes <= 0) return "0 B";
            string[] sizes = { "B", "KB", "MB", "GB", "TB" };
            double len = (double)bytes;
            int order = 0;
            while (len >= 1024 && order < sizes.Length - 1)
            {
                order++;
                len /= 1024;
            }
            return string.Format("{0:0.##} {1}", len, sizes[order]);
        }

        public static string FormatEta(long sec)
        {
            if (sec <= 0) return "00:00";
            if (sec < 60) return string.Format("{0:D2}s", sec);
            if (sec < 3600) return string.Format("{0:D2}:{1:D2}", sec / 60, sec % 60);
            return string.Format("{0:D2}:{1:D2}:{2:D2}", sec / 3600, (sec % 3600) / 60, sec % 60);
        }
    }

    public class BrowserInfo
    {
        public string id { get; set; }
        public string name { get; set; }
        public string exePath { get; set; }
        public string extensionsUrl { get; set; }
        public string icon { get; set; }
        public bool installed { get; set; }
    }

    public static class BrowserInstaller
    {
        public const string ExtensionId = "gofdohcbjeiggejfkdhbpgddoejjdafg";

        public static List<BrowserInfo> DetectBrowsers()
        {
            var list = new List<BrowserInfo>();

            string localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string progFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            string progFilesX86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);

            // 1. Microsoft Edge
            string edgePath = Path.Combine(progFilesX86, @"Microsoft\Edge\Application\msedge.exe");
            if (!File.Exists(edgePath)) edgePath = Path.Combine(progFiles, @"Microsoft\Edge\Application\msedge.exe");
            list.Add(new BrowserInfo
            {
                id = "edge",
                name = "Microsoft Edge",
                exePath = edgePath,
                extensionsUrl = "edge://extensions",
                icon = "🌐",
                installed = File.Exists(edgePath)
            });

            // 2. Google Chrome
            string chromePath = Path.Combine(progFiles, @"Google\Chrome\Application\chrome.exe");
            if (!File.Exists(chromePath)) chromePath = Path.Combine(progFilesX86, @"Google\Chrome\Application\chrome.exe");
            if (!File.Exists(chromePath)) chromePath = Path.Combine(localApp, @"Google\Chrome\Application\chrome.exe");
            list.Add(new BrowserInfo
            {
                id = "chrome",
                name = "Google Chrome",
                exePath = chromePath,
                extensionsUrl = "chrome://extensions",
                icon = "🟡",
                installed = File.Exists(chromePath)
            });

            // 3. Brave Browser
            string bravePath = Path.Combine(progFiles, @"BraveSoftware\Brave-Browser\Application\brave.exe");
            if (!File.Exists(bravePath)) bravePath = Path.Combine(progFilesX86, @"BraveSoftware\Brave-Browser\Application\brave.exe");
            if (!File.Exists(bravePath)) bravePath = Path.Combine(localApp, @"BraveSoftware\Brave-Browser\Application\brave.exe");
            list.Add(new BrowserInfo
            {
                id = "brave",
                name = "Brave Browser",
                exePath = bravePath,
                extensionsUrl = "brave://extensions",
                icon = "🦁",
                installed = File.Exists(bravePath)
            });

            // 4. Opera
            string operaPath = Path.Combine(localApp, @"Programs\Opera\launcher.exe");
            if (!File.Exists(operaPath)) operaPath = Path.Combine(progFiles, @"Opera\launcher.exe");
            list.Add(new BrowserInfo
            {
                id = "opera",
                name = "Opera",
                exePath = operaPath,
                extensionsUrl = "opera://extensions",
                icon = "🔴",
                installed = File.Exists(operaPath)
            });

            // 5. Vivaldi
            string vivaldiPath = Path.Combine(localApp, @"Vivaldi\Application\vivaldi.exe");
            if (!File.Exists(vivaldiPath)) vivaldiPath = Path.Combine(progFiles, @"Vivaldi\Application\vivaldi.exe");
            list.Add(new BrowserInfo
            {
                id = "vivaldi",
                name = "Vivaldi",
                exePath = vivaldiPath,
                extensionsUrl = "vivaldi://extensions",
                icon = "🔴",
                installed = File.Exists(vivaldiPath)
            });

            return list;
        }

        public static bool InstallToBrowser(string browserId, string appDir, out string browserName, out string error)
        {
            browserName = browserId;
            error = null;
            try
            {
                var browsers = DetectBrowsers();
                var target = browsers.Find(b => b.id.Equals(browserId, StringComparison.OrdinalIgnoreCase));
                if (target == null || !target.installed)
                {
                    error = "Browser is not detected on this system.";
                    return false;
                }

                browserName = target.name;
                string extDir = Path.Combine(appDir, "extension");

                // 1. Registry Keys for external extension
                string regSubKey = null;
                if (target.id == "edge") regSubKey = @"Software\Microsoft\Edge\Extensions\" + ExtensionId;
                else if (target.id == "chrome") regSubKey = @"Software\Google\Chrome\Extensions\" + ExtensionId;
                else if (target.id == "brave") regSubKey = @"Software\BraveSoftware\Brave-Browser\Extensions\" + ExtensionId;
                else if (target.id == "opera") regSubKey = @"Software\Opera Software\Opera Stable\Extensions\" + ExtensionId;
                else if (target.id == "vivaldi") regSubKey = @"Software\Vivaldi\Extensions\" + ExtensionId;

                if (!string.IsNullOrEmpty(regSubKey))
                {
                    try
                    {
                        using (RegistryKey k = Registry.CurrentUser.CreateSubKey(regSubKey))
                        {
                            if (k != null)
                            {
                                k.SetValue("path", extDir);
                                k.SetValue("version", "1.0.0");
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        error = "Registry notice: " + ex.Message;
                    }
                }

                // 2. Put extension directory path in Clipboard & open Explorer
                try
                {
                    Thread staThread = new Thread(() =>
                    {
                        try { Clipboard.SetText(extDir); } catch { }
                    });
                    staThread.SetApartmentState(ApartmentState.STA);
                    staThread.Start();
                    staThread.Join(400);

                    Process.Start("explorer.exe", extDir);
                }
                catch { }

                // 3. Launch browser with --load-extension
                try
                {
                    ProcessStartInfo psi = new ProcessStartInfo
                    {
                        FileName = target.exePath,
                        Arguments = string.Format("--load-extension=\"{0}\" \"{1}\"", extDir, target.extensionsUrl),
                        UseShellExecute = true
                    };
                    Process.Start(psi);
                }
                catch (Exception ex)
                {
                    error = "Could not launch browser: " + ex.Message;
                    return false;
                }

                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }

        public static void RegisterNativeMessagingHost(string appDir)
        {
            try
            {
                string exePath = Path.Combine(appDir, "FastDownloader.exe");
                string manifestPath = Path.Combine(appDir, "com.fastdownloader.app.json");

                string manifestContent = "{\n" +
                    "  \"name\": \"com.fastdownloader.app\",\n" +
                    "  \"description\": \"FastDownloader Native Messaging Host\",\n" +
                    "  \"path\": \"" + exePath.Replace("\\", "\\\\") + "\",\n" +
                    "  \"type\": \"stdio\",\n" +
                    "  \"allowed_origins\": [\n" +
                    "    \"chrome-extension://" + ExtensionId + "/\"\n" +
                    "  ]\n" +
                    "}";

                File.WriteAllText(manifestPath, manifestContent, Encoding.UTF8);

                string[] keys = new string[]
                {
                    @"Software\Google\Chrome\NativeMessagingHosts\com.fastdownloader.app",
                    @"Software\Microsoft\Edge\NativeMessagingHosts\com.fastdownloader.app",
                    @"Software\BraveSoftware\Brave-Browser\NativeMessagingHosts\com.fastdownloader.app"
                };

                foreach (string keyPath in keys)
                {
                    try
                    {
                        using (RegistryKey key = Registry.CurrentUser.CreateSubKey(keyPath))
                        {
                            if (key != null)
                            {
                                key.SetValue("", manifestPath);
                            }
                        }
                    }
                    catch { }
                }
            }
            catch { }
        }
    }

    // yt-dlp needs a readable cookie jar. Keep it user-private and scoped to one run.
    internal sealed class VideoCookieFile : IDisposable
    {
        private readonly string folder;
        internal string FilePath { get; private set; }
        private VideoCookieFile(string directory) { folder = directory; FilePath = Path.Combine(directory, "cookies.txt"); }

        private static string Root
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FastDownloader", "VideoCookieSessions"); }
        }

        internal static bool SameHttpsHost(string first, string second)
        {
            Uri a, b;
            return Uri.TryCreate(first, UriKind.Absolute, out a) && Uri.TryCreate(second, UriKind.Absolute, out b) &&
                a.Scheme == "https" && b.Scheme == "https" &&
                string.Equals(a.IdnHost, b.IdnHost, StringComparison.OrdinalIgnoreCase);
        }

        internal static string BuildJar(string url, string cookies)
        {
            if (string.IsNullOrEmpty(cookies)) return null;
            Uri target;
            if (!Uri.TryCreate(url, UriKind.Absolute, out target) || target.Scheme != "https" || string.IsNullOrEmpty(target.IdnHost))
                throw new InvalidOperationException("Authenticated video requires an HTTPS source.");
            var sb = new StringBuilder("# Netscape HTTP Cookie File\n");
            int count = 0;
            foreach (string pair in cookies.Split(new char[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
            {
                int eq = pair.IndexOf('=');
                if (eq <= 0) continue;
                string name = pair.Substring(0, eq).Trim();
                string value = pair.Substring(eq + 1).Trim();
                if (name.Length == 0 || name.Any(c => c <= 32 || c >= 127 || c == '=') ||
                    value.Any(c => char.IsControl(c))) continue;
                // The browser supplies flattened cookies, not their original scope.
                // Never broaden them to sibling or unrelated hosts.
                sb.Append(target.IdnHost).Append("\tFALSE\t/\tTRUE\t0\t").Append(name).Append('\t').Append(value).Append('\n');
                count++;
            }
            if (count == 0) throw new InvalidOperationException("No valid session cookies.");
            return sb.ToString();
        }

        internal static VideoCookieFile Create(string jar)
        {
            if (string.IsNullOrEmpty(jar)) return null;
            Directory.CreateDirectory(Root);
            if ((File.GetAttributes(Root) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("Video cookie directory must not be a reparse point.");
            string directory = Path.Combine(Root, "run-" + Process.GetCurrentProcess().Id.ToString(CultureInfo.InvariantCulture) + "-" + Guid.NewGuid().ToString("N"));
            var identity = System.Security.Principal.WindowsIdentity.GetCurrent();
            var security = new System.Security.AccessControl.DirectorySecurity();
            security.SetAccessRuleProtection(true, false);
            security.AddAccessRule(new System.Security.AccessControl.FileSystemAccessRule(identity.User,
                System.Security.AccessControl.FileSystemRights.FullControl,
                System.Security.AccessControl.InheritanceFlags.ContainerInherit | System.Security.AccessControl.InheritanceFlags.ObjectInherit,
                System.Security.AccessControl.PropagationFlags.None,
                System.Security.AccessControl.AccessControlType.Allow));
            identity.Dispose();
            Directory.CreateDirectory(directory, security);
            var lease = new VideoCookieFile(directory);
            try
            {
                using (var file = new FileStream(lease.FilePath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                using (var writer = new StreamWriter(file, new UTF8Encoding(false))) writer.Write(jar);
                return lease;
            }
            catch { lease.Dispose(); throw; }
        }

        public void Dispose()
        {
            try
            {
                if (Directory.Exists(folder) && (File.GetAttributes(folder) & FileAttributes.ReparsePoint) == 0)
                {
                    if (File.Exists(FilePath)) File.Delete(FilePath);
                    Directory.Delete(folder, false);
                }
            }
            catch (Exception ex) { Debug.WriteLine("Video cookie cleanup failed: " + ex.GetType().Name); }
        }

        internal static void CleanupStale(string appDir)
        {
            // Old versions wrote cookie_yt_<8 hex>.txt directly into the install folder.
            try
            {
                foreach (string file in Directory.GetFiles(appDir, "cookie_yt_*.txt"))
                {
                    if (Regex.IsMatch(Path.GetFileName(file), @"^cookie_yt_[0-9a-f]{8}\.txt$", RegexOptions.IgnoreCase) &&
                        (File.GetAttributes(file) & FileAttributes.ReparsePoint) == 0)
                    {
                        try { File.Delete(file); } catch (Exception ex) { Debug.WriteLine(ex.GetType().Name); }
                    }
                }
            }
            catch (Exception ex) { Debug.WriteLine(ex.GetType().Name); }
            try
            {
                if (!Directory.Exists(Root) || (File.GetAttributes(Root) & FileAttributes.ReparsePoint) != 0) return;
                foreach (string directory in Directory.GetDirectories(Root, "run-*"))
                {
                    Match match = Regex.Match(Path.GetFileName(directory), @"^run-([0-9]+)-[0-9a-f]{32}$");
                    int pid;
                    if (!match.Success || !int.TryParse(match.Groups[1].Value, out pid)) continue;
                    // Never remove a session directory owned by a live process.
                    try { using (Process process = Process.GetProcessById(pid)) { if (!process.HasExited) continue; } }
                    catch (ArgumentException) { }
                    catch { continue; }
                    new VideoCookieFile(directory).Dispose();
                }
            }
            catch (Exception ex) { Debug.WriteLine(ex.GetType().Name); }
        }
    }

    public class YtTaskInfo
    {
        public string Gid { get; set; }
        public string Url { get; set; }
        public string Name { get; set; }
        public string Quality { get; set; }
        public string Queue { get; set; }
        public int Progress { get; set; }
        public double ProgressExact { get; set; }
        public string Status { get; set; } // "downloading", "paused", "completed", "error"
        public string StatusMessage { get; set; }
        public DateTime LastOutputUtc { get; set; }
        public DateTime StartedAtUtc { get; set; }
        public DateTime FinishedAtUtc { get; set; }
        public long DownloadSpeed { get; set; }
        public long TotalLength { get; set; }
        public long CompletedLength { get; set; }
        public long Eta { get; set; }
        public Process Process { get; set; }
        public int RunGeneration;
        public int WatchdogTimedOutGeneration;
        public DateTime LastProgressUtc;
        public string YtExe { get; set; }
        public string FfmpegDir { get; set; }
        public string FormatArg { get; set; }
        public string ExtraHeaders { get; set; }
        internal string VideoCookieJar { get; set; }
        public string SaveDir { get; set; }
        public bool IsYouTube { get; set; }
    }

    public class QueueConfig
    {
        public bool Enabled { get; set; }
        public string StartTime { get; set; } // "02:00"
        public string StopTime { get; set; }  // "07:00"
        public int MaxConcurrent { get; set; }
        public bool Shutdown { get; set; }
        public bool Active { get; set; }

        public QueueConfig()
        {
            MaxConcurrent = 3;
            Active = true;
        }
    }

    public class PendingDownloadInfo
    {
        public string pendingId { get; set; }
        public bool automaticIntercept { get; set; }
        public string url { get; set; }
        public string title { get; set; }
        public string filename { get; set; }
        public long size { get; set; }
        public string sizeFormatted { get; set; }
        public string type { get; set; }
        public string category { get; set; }
        public bool resumable { get; set; }
        public string quality { get; set; }
        public string cookies { get; set; }
        public string userAgent { get; set; }
        public string referer { get; set; }
        public Dictionary<string, object> headers { get; set; }
        public string thumbnail { get; set; }
        public string createdAt { get; set; }
    }

    public class PendingRefreshInfo
    {
        public string Gid { get; set; }
        public string OldUrl { get; set; }
        public string Filename { get; set; }
        public string Referer { get; set; }
        public DateTime ArmedAt { get; set; }
    }

    public class TaskDateInfo
    {
        public string DateAdded { get; set; }
        public string DateFinished { get; set; }
    }

    public class EngineManager
    {
        private Process ariaProcess;
        public string DownloadsFolder { get; private set; }
        public string AppDir { get; private set; }
        private readonly object ytLock = new object();
        // Assigned after construction; the updater does not own the download engine.
        public UpdateManager VideoUpdateService { get; set; }

        private readonly object queueLock = new object();
        public List<YtTaskInfo> YtTasks { get; private set; }
        public Dictionary<string, QueueConfig> Queues { get; private set; }
        private string taskDatesFilePath;
        private readonly object dateLock = new object();
        private Dictionary<string, TaskDateInfo> taskDates = new Dictionary<string, TaskDateInfo>();
        private string ariaRpcSecret = Guid.NewGuid().ToString("N");
        public string AriaRpcSecret { get { return ariaRpcSecret; } }

        public List<YtTaskInfo> GetYtTasksSnapshot()
        {
            lock (ytLock)
            {
                return new List<YtTaskInfo>(YtTasks);
            }
        }

        public Dictionary<string, QueueConfig> GetQueuesSnapshot()
        {
            lock (queueLock)
            {
                return new Dictionary<string, QueueConfig>(Queues);
            }
        }

        public void UpdateQueueConfig(string queueName, Action<QueueConfig> updateAction)
        {
            lock (queueLock)
            {
                QueueConfig cfg;
                if (!Queues.TryGetValue(queueName, out cfg))
                {
                    cfg = new QueueConfig();
                    Queues[queueName] = cfg;
                }
                if (updateAction != null) updateAction(cfg);
            }
        }
        public bool AutoCaptureEnabled { get; set; }
        public bool AutoUpdateEngines { get; set; }
        public bool AutoUpdateApp { get; set; }
        public bool NotifyOnUpdate { get; set; }
        public bool NotificationsEnabled { get; set; }
        public string LastUpdateCheck { get; set; }
        private string settingsFilePath;
        private readonly object pendingLock = new object();
        private readonly object autoInterceptLock = new object();
        private readonly Dictionary<string, DateTime> recentAutoIntercepts =
            new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, PendingDownloadInfo> PendingDownloads { get; private set; }
        private PendingRefreshInfo pendingRefresh = null;
        private readonly object refreshLock = new object();

        public void ArmRefresh(string gid, string oldUrl, string filename, string referer)
        {
            lock (refreshLock)
            {
                pendingRefresh = new PendingRefreshInfo
                {
                    Gid = gid,
                    OldUrl = oldUrl,
                    Filename = filename,
                    Referer = referer,
                    ArmedAt = DateTime.UtcNow
                };
            }
        }

        public PendingRefreshInfo GetPendingRefresh()
        {
            lock (refreshLock)
            {
                if (pendingRefresh == null) return null;
                if ((DateTime.UtcNow - pendingRefresh.ArmedAt).TotalMinutes > 15)
                {
                    pendingRefresh = null;
                    return null;
                }
                return pendingRefresh;
            }
        }

        public void ClearPendingRefresh()
        {
            lock (refreshLock)
            {
                pendingRefresh = null;
            }
        }

        // Refresh must not report success merely because JSON-RPC returned HTTP 200.
        private static object ReadRefreshRpcResult(string json, string id)
        {
            var reply = JsonHelper.ParseDict(json);
            if (reply == null || reply.ContainsKey("error") || !reply.ContainsKey("id") ||
                !object.Equals(reply["id"], id) || !reply.ContainsKey("result")) return null;
            return reply["result"];
        }

        private static bool RefreshRpcSucceeded(object result, string expected)
        {
            return object.Equals(result, expected);
        }

        private static bool RefreshUriAdded(object result)
        {
            var counts = result as ArrayList;
            return counts != null && counts.Count == 2 && object.Equals(counts[1], 1);
        }

        private object RefreshRpc(string method, params object[] args)
        {
            string id = Guid.NewGuid().ToString();
            var parameters = new List<object> { "token:" + ariaRpcSecret };
            parameters.AddRange(args);
            var req = (HttpWebRequest)WebRequest.Create("http://127.0.0.1:6800/jsonrpc");
            req.Method = "POST";
            req.ContentType = "application/json";
            req.Timeout = 2500;
            req.ReadWriteTimeout = 2500;
            req.AllowAutoRedirect = false;
            byte[] data = Encoding.UTF8.GetBytes(JsonHelper.Serialize(new { jsonrpc = "2.0", id = id, method = method, @params = parameters.ToArray() }));
            req.ContentLength = data.Length;
            using (var stream = req.GetRequestStream()) stream.Write(data, 0, data.Length);
            using (var response = req.GetResponse())
            using (var reader = new StreamReader(response.GetResponseStream()))
                return ReadRefreshRpcResult(reader.ReadToEnd(), id);
        }

        public bool ChangeAriaUri(string gid, string oldUrl, string newUrl, string cookies = null, string userAgent = null, string referer = null)
        {
            if (!IsSafeDirectHandoff(newUrl, cookies, userAgent, referer)) return false;
            try
            {
                if (!RefreshRpcSucceeded(RefreshRpc("aria2.forcePause", gid), gid)) return false;
                bool paused = false;
                for (int i = 0; i < 10; i++)
                {
                    var status = RefreshRpc("aria2.tellStatus", gid) as Dictionary<string, object>;
                    if (status == null || !status.ContainsKey("status")) return false;
                    if (object.Equals(status["status"], "paused")) { paused = true; break; }
                    if (!object.Equals(status["status"], "active") && !object.Equals(status["status"], "waiting")) return false;
                    Thread.Sleep(200);
                }
                if (!paused) return false;

                var delUris = !string.IsNullOrEmpty(oldUrl) ? new string[] { oldUrl } : new string[0];
                var addUris = new string[] { newUrl };
                if (!RefreshUriAdded(RefreshRpc("aria2.changeUri", gid, 1, delUris, addUris))) return false;

                var headers = new List<string>();
                if (!string.IsNullOrEmpty(cookies)) headers.Add("Cookie: " + cookies);
                if (!string.IsNullOrEmpty(userAgent)) headers.Add("User-Agent: " + userAgent);
                if (!string.IsNullOrEmpty(referer)) headers.Add("Referer: " + referer);
                if (headers.Count > 0)
                {
                    var options = new Dictionary<string, object> { { "header", headers.ToArray() } };
                    if (!RefreshRpcSucceeded(RefreshRpc("aria2.changeOption", gid, options), "OK")) return false;
                }

                return RefreshRpcSucceeded(RefreshRpc("aria2.unpause", gid), gid);
            }
            catch { }
            return false;
        }

        // FOLDERID_Downloads respects customized / redirected Windows Downloads paths.
        private static readonly Guid DownloadsId = new Guid("374DE290-123F-4565-9164-39C4925E467B");

        [DllImport("shell32.dll")]
        private static extern int SHGetKnownFolderPath(ref Guid folderId, uint flags, IntPtr token, out IntPtr path);

        private static string ResolveDownloadsFolder(string appDir)
        {
            string path = null;
            IntPtr ptr = IntPtr.Zero;
            try
            {
                Guid id = DownloadsId;
                if (SHGetKnownFolderPath(ref id, 0, IntPtr.Zero, out ptr) == 0)
                    path = Marshal.PtrToStringUni(ptr);
            }
            catch { }
            finally { if (ptr != IntPtr.Zero) Marshal.FreeCoTaskMem(ptr); }

            if (string.IsNullOrWhiteSpace(path))
            {
                string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                if (!string.IsNullOrWhiteSpace(profile))
                    path = Path.Combine(profile, "Downloads");
            }
            if (!string.IsNullOrWhiteSpace(path))
            {
                try
                {
                    Directory.CreateDirectory(path);
                    return Path.GetFullPath(path);
                }
                catch { }
            }

            // Do not break startup if the user's Downloads folder is unavailable.
            string fallback = Path.Combine(appDir, "downloads");
            Directory.CreateDirectory(fallback);
            return fallback;
        }

        public EngineManager()
        {
            PendingDownloads = new Dictionary<string, PendingDownloadInfo>();
            AppDir = AppDomain.CurrentDomain.BaseDirectory;
            VideoCookieFile.CleanupStale(AppDir);
            DownloadsFolder = ResolveDownloadsFolder(AppDir);
            AutoCaptureEnabled = true;
            AutoUpdateEngines = true;
            AutoUpdateApp = true;
            NotifyOnUpdate = true;
            NotificationsEnabled = true;
            LastUpdateCheck = "";
            settingsFilePath = Path.Combine(AppDir, "settings.json");
            LoadSettings();
            taskDatesFilePath = Path.Combine(AppDir, "task_dates.json");
            LoadTaskDates();

            YtTasks = new List<YtTaskInfo>();
            PendingDownloads = new Dictionary<string, PendingDownloadInfo>();
            Queues = new Dictionary<string, QueueConfig>();
            Queues["MainQueue"] = new QueueConfig { Enabled = false, StartTime = "02:00", StopTime = "07:00", MaxConcurrent = 3, Shutdown = false, Active = false };
            Queues["NightQueue"] = new QueueConfig { Enabled = false, StartTime = "02:00", StopTime = "07:00", MaxConcurrent = 1, Shutdown = false, Active = false };
        }

        public void LoadSettings()
        {
            try
            {
                if (File.Exists(settingsFilePath))
                {
                    string json = File.ReadAllText(settingsFilePath);
                    var dict = JsonHelper.ParseDict(json);
                    if (dict != null)
                    {
                        if (dict.ContainsKey("autoCapture")) AutoCaptureEnabled = Convert.ToBoolean(dict["autoCapture"]);
                        if (dict.ContainsKey("autoUpdateEngines")) AutoUpdateEngines = Convert.ToBoolean(dict["autoUpdateEngines"]);
                        if (dict.ContainsKey("autoUpdateApp")) AutoUpdateApp = Convert.ToBoolean(dict["autoUpdateApp"]);
                        if (dict.ContainsKey("notifyOnUpdate")) NotifyOnUpdate = Convert.ToBoolean(dict["notifyOnUpdate"]);
                        if (dict.ContainsKey("notificationsEnabled")) NotificationsEnabled = Convert.ToBoolean(dict["notificationsEnabled"]);
                        if (dict.ContainsKey("lastUpdateCheck") && dict["lastUpdateCheck"] != null) LastUpdateCheck = dict["lastUpdateCheck"].ToString();
                    }
                }
            }
            catch { }
        }

        public void SaveSettings()
        {
            try
            {
                var dict = new Dictionary<string, object>();
                dict["autoCapture"] = AutoCaptureEnabled;
                dict["autoUpdateEngines"] = AutoUpdateEngines;
                dict["autoUpdateApp"] = AutoUpdateApp;
                dict["notifyOnUpdate"] = NotifyOnUpdate;
                dict["notificationsEnabled"] = NotificationsEnabled;
                if (!string.IsNullOrEmpty(LastUpdateCheck)) dict["lastUpdateCheck"] = LastUpdateCheck;
                File.WriteAllText(settingsFilePath, JsonHelper.Serialize(dict));
            }
            catch { }
        }

        public void LoadTaskDates()
        {
            lock (dateLock)
            {
                try
                {
                    if (File.Exists(taskDatesFilePath))
                    {
                        string json = File.ReadAllText(taskDatesFilePath);
                        var rawDict = JsonHelper.ParseDict(json);
                        if (rawDict != null)
                        {
                            taskDates = new Dictionary<string, TaskDateInfo>();
                            foreach (var kvp in rawDict)
                            {
                                var sub = kvp.Value as Dictionary<string, object>;
                                if (sub != null)
                                {
                                    string added = sub.ContainsKey("added") && sub["added"] != null ? sub["added"].ToString() : "";
                                    string fin = sub.ContainsKey("finished") && sub["finished"] != null ? sub["finished"].ToString() : "";
                                    taskDates[kvp.Key] = new TaskDateInfo { DateAdded = added, DateFinished = fin };
                                }
                            }
                        }
                    }
                }
                catch { }
            }
        }

        public void SaveTaskDates()
        {
            lock (dateLock)
            {
                try
                {
                    var export = new Dictionary<string, object>();
                    foreach (var kvp in taskDates)
                    {
                        var sub = new Dictionary<string, string>();
                        sub["added"] = kvp.Value.DateAdded ?? "";
                        sub["finished"] = kvp.Value.DateFinished ?? "";
                        export[kvp.Key] = sub;
                    }
                    File.WriteAllText(taskDatesFilePath, JsonHelper.Serialize(export));
                }
                catch { }
            }
        }

        public void RecordTaskAdded(string gid, DateTime? dt = null)
        {
            if (string.IsNullOrEmpty(gid)) return;
            lock (dateLock)
            {
                if (!taskDates.ContainsKey(gid))
                {
                    string dateStr = (dt ?? DateTime.Now).ToString("yyyy-MM-dd HH:mm:ss");
                    taskDates[gid] = new TaskDateInfo { DateAdded = dateStr, DateFinished = "" };
                    SaveTaskDates();
                }
            }
        }

        public void RecordTaskFinished(string gid, DateTime? dt = null)
        {
            if (string.IsNullOrEmpty(gid)) return;
            lock (dateLock)
            {
                TaskDateInfo info;
                string dateStr = (dt ?? DateTime.Now).ToString("yyyy-MM-dd HH:mm:ss");
                if (taskDates.TryGetValue(gid, out info))
                {
                    if (string.IsNullOrEmpty(info.DateFinished))
                    {
                        info.DateFinished = dateStr;
                        SaveTaskDates();
                    }
                }
                else
                {
                    taskDates[gid] = new TaskDateInfo { DateAdded = dateStr, DateFinished = dateStr };
                    SaveTaskDates();
                }
            }
        }

        public TaskDateInfo GetTaskDates(string gid, string filePath = null, string status = null)
        {
            if (string.IsNullOrEmpty(gid)) return new TaskDateInfo { DateAdded = "", DateFinished = "" };
            lock (dateLock)
            {
                TaskDateInfo info;
                bool isComplete = status == "complete" || status == "completed";
                bool fileAvailable = !string.IsNullOrEmpty(filePath) && File.Exists(filePath);
                if (!taskDates.TryGetValue(gid, out info))
                {
                    // Older tasks have no reliable enqueue timestamp. Use actual
                    // file metadata where available, not the time of a UI poll.
                    info = new TaskDateInfo { DateAdded = "", DateFinished = "" };
                    taskDates[gid] = info;
                }

                bool changed = false;
                if (fileAvailable)
                {
                    try
                    {
                        FileInfo fi = new FileInfo(filePath);
                        if (string.IsNullOrEmpty(info.DateAdded))
                        {
                            info.DateAdded = fi.CreationTime.ToString("yyyy-MM-dd HH:mm:ss");
                            changed = true;
                        }
                        if (isComplete && string.IsNullOrEmpty(info.DateFinished))
                        {
                            info.DateFinished = fi.LastWriteTime.ToString("yyyy-MM-dd HH:mm:ss");
                            changed = true;
                        }
                    }
                    catch { }
                }
                // If there is no recorded completion and no verifiable file,
                // keep the cell empty instead of showing a fabricated date.
                if (changed) SaveTaskDates();
                return info;
            }
        }

        public void ForgetTaskDate(string gid)
        {
            if (string.IsNullOrEmpty(gid)) return;
            lock (dateLock)
            {
                if (taskDates.Remove(gid))
                {
                    SaveTaskDates();
                }
            }
        }

        private readonly object ariaLifecycleLock = new object();
        private bool ariaSetupRunning;
        private bool ariaStopRequested;

        private void LogAriaLifecycleError(string message)
        {
            try { File.AppendAllText(Path.Combine(AppDir, "aria_lifecycle.log"), DateTime.UtcNow.ToString("o") + " " + message + Environment.NewLine); }
            catch (Exception ex) { Debug.WriteLine(ex.GetType().Name); }
        }

        public void StartAria2()
        {
            lock (ariaLifecycleLock)
            {
                if (ariaStopRequested) return;
                try
                {
                    if (ariaProcess != null)
                    {
                        if (!ariaProcess.HasExited) return;
                        ariaProcess.Dispose();
                        ariaProcess = null;
                    }
                    string ariaExe = Path.Combine(AppDir, "bin", "aria2c.exe");
                    if (!File.Exists(ariaExe)) ariaExe = Path.Combine(AppDir, "aria2c.exe");
                    if (!File.Exists(ariaExe))
                    {
                        if (ariaSetupRunning) return;
                        string scriptPath = Path.Combine(AppDir, "scripts", "setup-binaries.ps1");
                        if (!File.Exists(scriptPath)) { LogAriaLifecycleError("Download engine not installed."); return; }
                        ariaSetupRunning = true;
                        ThreadPool.QueueUserWorkItem(delegate
                        {
                            bool ready = false;
                            try
                            {
                                var setupPsi = new ProcessStartInfo
                                {
                                    FileName = "powershell.exe",
                                    Arguments = "-ExecutionPolicy Bypass -NoProfile -WindowStyle Hidden -File \"" + scriptPath + "\"",
                                    CreateNoWindow = true,
                                    UseShellExecute = false,
                                    WindowStyle = ProcessWindowStyle.Hidden
                                };
                                using (var p = Process.Start(setupPsi))
                                {
                                    p.WaitForExit();
                                    ready = p.ExitCode == 0 && (File.Exists(Path.Combine(AppDir, "bin", "aria2c.exe")) || File.Exists(Path.Combine(AppDir, "aria2c.exe")));
                                }
                            }
                            catch (Exception ex) { LogAriaLifecycleError("Engine setup failed: " + ex.GetType().Name); }
                            lock (ariaLifecycleLock)
                            {
                                ariaSetupRunning = false;
                                if (ready && !ariaStopRequested) StartAria2();
                                else if (!ready) LogAriaLifecycleError("Engine setup did not produce a usable binary.");
                            }
                        });
                        return;
                    }

                    // Never terminate another application's processes to reclaim a port.
                    if (System.Net.NetworkInformation.IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Any(ep => ep.Port == 6800))
                    {
                        LogAriaLifecycleError("RPC port 6800 is occupied; no unrelated process was terminated.");
                        return;
                    }
                    string safeDir = DownloadsFolder.Replace("\\", "/");
                    ProcessStartInfo psi = new ProcessStartInfo
                    {
                        FileName = ariaExe,
                        Arguments = string.Format(
                            "--enable-rpc --rpc-listen-all=false --rpc-listen-port=6800 --rpc-secret=\"{1}\" --disable-ipv6=true " +
                            "--file-allocation=none --max-tries=8 --retry-wait=2 --connect-timeout=12 " +
                            "--max-connection-per-server=8 --split=8 --min-split-size=2M " +
                            "--max-concurrent-downloads=5 --continue=true --dir=\"{0}\" " +
                            "--enable-dht=true --enable-peer-exchange=true --bt-enable-lpd=true --bt-max-peers=55 --seed-time=0 --bt-save-metadata=true --bt-stop-timeout=300",
                            safeDir, ariaRpcSecret),
                        CreateNoWindow = true,
                        UseShellExecute = false,
                        WindowStyle = ProcessWindowStyle.Hidden
                    };
                    ariaProcess = Process.Start(psi);
                }
                catch (Exception ex) { LogAriaLifecycleError("Engine startup failed: " + ex.GetType().Name); }
            }
        }

        public void StopAria2()
        {
            lock (ariaLifecycleLock)
            {
                ariaStopRequested = true;
                // Only terminate the process launched by this EngineManager instance.
                if (ariaProcess != null)
                {
                    try
                    {
                        if (!ariaProcess.HasExited) { ariaProcess.Kill(); ariaProcess.WaitForExit(3000); }
                    }
                    catch (Exception ex) { LogAriaLifecycleError("Engine shutdown failed: " + ex.GetType().Name); }
                    finally { ariaProcess.Dispose(); ariaProcess = null; }
                }
            }

            lock (ytLock)
            {
                foreach (var t in YtTasks)
                {
                    t.VideoCookieJar = null;
                    KillProcessTree(t.Process);
                }
            }
        }


        // Browser events are asynchronous; a finished/active video must not trigger
        // another confirmation dialog a few seconds after it has been watched.
        private static string InterceptKey(string url)
        {
            if (string.IsNullOrWhiteSpace(url)) return "";
            string value = url.Trim();
            try
            {
                var uri = new Uri(value);
                string host = uri.Host.ToLowerInvariant();
                if (host == "youtube.com" || host == "www.youtube.com" ||
                    host == "m.youtube.com" || host == "youtu.be")
                {
                    Match match = Regex.Match(value,
                        @"(?:[?&]v=|youtu\.be/|/shorts/|/live/|/embed/)([A-Za-z0-9_-]{11})",
                        RegexOptions.IgnoreCase);
                    if (match.Success) return "youtube:" + match.Groups[1].Value;
                }
                return uri.GetLeftPart(UriPartial.Path) + uri.Query;
            }
            catch { return value; }
        }

        public bool AlreadyHasVideoTransfer(string url)
        {
            string key = InterceptKey(url);
            if (string.IsNullOrEmpty(key)) return false;
            lock (ytLock)
            {
                foreach (YtTaskInfo task in YtTasks ?? new List<YtTaskInfo>())
                {
                    if (InterceptKey(task.Url) != key || task.Status == "removed" ||
                        task.Status == "error") continue;
                    // Old completed downloads do not block a fresh user request forever.
                    if (task.Status == "completed")
                    {
                        DateTime finished = task.FinishedAtUtc != DateTime.MinValue ?
                            task.FinishedAtUtc : task.StartedAtUtc;
                        if ((DateTime.UtcNow - finished).TotalMinutes > 10) continue;
                    }
                    return true;
                }
            }
            return false;
        }

        public bool ReserveAutomaticIntercept(string url, string referer)
        {
            string key = InterceptKey(url);
            if (string.IsNullOrEmpty(key) || AlreadyHasVideoTransfer(url) ||
                (MediaUrlHelper.IsMediaPlatformUrl(referer) && AlreadyHasVideoTransfer(referer)))
                return false;
            lock (autoInterceptLock)
            {
                DateTime now = DateTime.UtcNow;
                foreach (string stale in recentAutoIntercepts.Where(x =>
                    (now - x.Value).TotalMinutes > 2).Select(x => x.Key).ToList())
                    recentAutoIntercepts.Remove(stale);
                if (recentAutoIntercepts.ContainsKey(key)) return false;
                recentAutoIntercepts[key] = now;
                return true;
            }
        }

        public PendingDownloadInfo AddPending(string url, string title = null, string filename = null,
            string category = null, string quality = "best", string cookies = null,
            string userAgent = null, string referer = null, Dictionary<string, object> headers = null,
            bool automatic = false)
        {
            string pid = "pen_" + Guid.NewGuid().ToString().Substring(0, 8);
            ProbeResult probe = null;
            // Video platform pages are handled by yt-dlp; a full HTTP page probe
            // here delays the confirmation dialog and may finish after download.
            try
            {
                if (!automatic && !MediaUrlHelper.IsMediaPlatformUrl(url))
                    probe = UrlProbeHelper.Probe(url, AppDir, cookies, userAgent, headers);
            }
            catch { }

            string probeFilename = (probe != null && !string.IsNullOrEmpty(probe.filename)) ? probe.filename : "";
            string probeCategory = (probe != null && !string.IsNullOrEmpty(probe.category)) ? probe.category : "General";
            string probeType = (probe != null && !string.IsNullOrEmpty(probe.type)) ? probe.type : "direct";
            long probeSize = probe != null ? probe.size : 0;
            string probeSizeFormatted = (probe != null && !string.IsNullOrEmpty(probe.sizeFormatted)) ? probe.sizeFormatted : "Unknown size";
            bool probeResumable = probe != null && probe.resumable;

            string resolvedFilename = (!string.IsNullOrEmpty(filename) && filename != "Browser Download") ? filename : probeFilename;
            if (string.IsNullOrEmpty(resolvedFilename) || resolvedFilename == "Browser Download")
            {
                resolvedFilename = !string.IsNullOrEmpty(probeFilename) ? probeFilename : (!string.IsNullOrEmpty(title) && title != "Browser Download" ? title : "download");
            }

            string resolvedCat = !string.IsNullOrEmpty(category) ? category :
                (quality == "audio" ? "Music" : probeCategory);
            if (string.IsNullOrEmpty(resolvedCat)) resolvedCat = "General";
            if (quality == "audio" && !string.IsNullOrWhiteSpace(resolvedFilename))
                resolvedFilename = Path.ChangeExtension(resolvedFilename, ".mp3");

            string thumb = "";
            if (url.Contains("youtube.com") || url.Contains("youtu.be"))
            {
                var match = Regex.Match(url, @"(?:v=|\/embed\/|\/17\/|youtu\.be\/|\/v\/|watch\?v=)([^#&?]{11})");
                if (match.Success)
                {
                    thumb = "https://i.ytimg.com/vi/" + match.Groups[1].Value + "/mqdefault.jpg";
                }
            }

            var item = new PendingDownloadInfo
            {
                pendingId = pid,
                automaticIntercept = automatic,
                url = url,
                title = !string.IsNullOrEmpty(title) ? title : resolvedFilename,
                filename = resolvedFilename,
                size = probeSize,
                sizeFormatted = probeSizeFormatted,
                type = probeType,
                category = resolvedCat,
                resumable = probeResumable,
                quality = !string.IsNullOrEmpty(quality) ? quality : "best",
                cookies = cookies,
                userAgent = userAgent,
                referer = referer,
                headers = headers,
                thumbnail = thumb,
                createdAt = DateTime.UtcNow.ToString("s")
            };

            lock (pendingLock)
            {
                if (PendingDownloads == null) PendingDownloads = new Dictionary<string, PendingDownloadInfo>();
                PendingDownloads[pid] = item;
            }
            return item;
        }

        public List<PendingDownloadInfo> GetPendingDownloads()
        {
            lock (pendingLock)
            {
                if (PendingDownloads == null) PendingDownloads = new Dictionary<string, PendingDownloadInfo>();
                return new List<PendingDownloadInfo>(PendingDownloads.Values);
            }
        }

        public bool RemovePending(string pendingId, out PendingDownloadInfo info)
        {
            lock (pendingLock)
            {
                if (PendingDownloads == null) PendingDownloads = new Dictionary<string, PendingDownloadInfo>();
                if (PendingDownloads.TryGetValue(pendingId, out info))
                {
                    PendingDownloads.Remove(pendingId);
                    return true;
                }
                info = null;
                return false;
            }
        }

        // Reject malformed direct HTTP handoffs before contacting the engine.
        private static bool IsSafeDirectHandoff(string url, string cookies, string userAgent, string referer)
        {
            Uri uri;
            if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url, UriKind.Absolute, out uri) ||
                (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) ||
                !string.IsNullOrEmpty(uri.UserInfo)) return false;
            foreach (string value in new string[] { url, cookies, userAgent, referer })
            {
                if (value == null) continue;
                foreach (char c in value)
                    if (c < 32 || c == 127) return false;
            }
            // Do not transmit browser session cookies over plaintext HTTP.
            return string.IsNullOrEmpty(cookies) || uri.Scheme == Uri.UriSchemeHttps;
        }

        public string AddAriaUri(string url, bool startNow, string cookies = null, string userAgent = null, string referer = null, string filename = null, string category = null, string customDir = null)
        {
            if (!IsSafeDirectHandoff(url, cookies, userAgent, referer)) return null;
            // aria2 starts asynchronously. A new task can arrive before its RPC port is ready.
            // Bounded retries are safe here because a connection failure occurs before
            // aria2 can acknowledge the transfer. Do not retry after an ambiguous response.
            for (int attempt = 0; attempt < 6; attempt++)
            {
            try
            {
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create("http://127.0.0.1:6800/jsonrpc");
                req.Method = "POST";
                req.ContentType = "application/json";
                req.Timeout = 2500;
                req.ReadWriteTimeout = 2500;
                var options = new Dictionary<string, object>();
                options["split"] = "8";
                options["max-connection-per-server"] = "8";
                options["min-split-size"] = "2M";
                // Facebook's short-lived CDN links are sensitive to high initial
                // parallelism. Start conservatively to avoid 0-byte stalls.
                if (url.IndexOf("fbcdn.net", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    url.IndexOf("facebook.com", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    options["split"] = "2";
                    options["max-connection-per-server"] = "2";
                    options["min-split-size"] = "4M";
                }
                options["pause"] = startNow ? "false" : "true";
                if (!string.IsNullOrEmpty(filename))
                {
                    filename = Path.GetFileName(filename);
                    foreach (char c in Path.GetInvalidFileNameChars()) filename = filename.Replace(c, '_');
                    if (!string.IsNullOrEmpty(filename))
                    {
                        options["out"] = filename;
                    }
                }
                if (!string.IsNullOrEmpty(customDir) && Directory.Exists(customDir))
                {
                    options["dir"] = Path.GetFullPath(customDir);
                }
                else if (!string.IsNullOrEmpty(category) && Directory.Exists(category))
                {
                    options["dir"] = Path.GetFullPath(category);
                }
                else if (!string.IsNullOrEmpty(category) && category != "General" && category != "Default")
                {
                    string catDir = Path.Combine(DownloadsFolder, category);
                    try { if (!Directory.Exists(catDir)) Directory.CreateDirectory(catDir); } catch { }
                    options["dir"] = catDir;
                }
                else
                {
                    options["dir"] = DownloadsFolder;
                }
                var headers = new List<string>();
                if (!string.IsNullOrEmpty(cookies)) headers.Add("Cookie: " + cookies);
                if (!string.IsNullOrEmpty(userAgent)) headers.Add("User-Agent: " + userAgent);
                if (!string.IsNullOrEmpty(referer)) headers.Add("Referer: " + referer);
                if (headers.Count > 0)
                {
                    options["header"] = headers.ToArray();
                }

                var payload = new { jsonrpc = "2.0", id = Guid.NewGuid().ToString(), method = "aria2.addUri", @params = new object[] { "token:" + ariaRpcSecret, new string[] { url }, options } };
                byte[] data = Encoding.UTF8.GetBytes(JsonHelper.Serialize(payload));
                req.ContentLength = data.Length;
                using (var stream = req.GetRequestStream()) stream.Write(data, 0, data.Length);
                using (var resp = req.GetResponse())
                using (var reader = new StreamReader(resp.GetResponseStream()))
                {
                    var dict = JsonHelper.ParseDict(reader.ReadToEnd());
                    if (dict != null && dict.ContainsKey("result") && dict["result"] != null)
                    {
                        string gid = dict["result"].ToString();
                        if (!string.IsNullOrEmpty(gid)) RecordTaskAdded(gid);
                        if (startNow && !string.IsNullOrEmpty(gid))
                            MonitorNewAriaDownload(gid);
                        return gid;
                    }
                    // An explicit RPC error is not a startup race; retrying it would hide a real problem.
                    break;
                }
            }
            catch (WebException ex)
            {
                // Do not retry timeouts: aria2 might have accepted the request before the
                // response was lost. Retrying could silently enqueue the same file twice.
                if (ex.Status != WebExceptionStatus.ConnectFailure &&
                    ex.Status != WebExceptionStatus.NameResolutionFailure)
                    break;
            }
            catch (Exception) { break; }
            if (attempt < 5) Thread.Sleep(350);
            }
            return null;
        }

        // Start-up watchdog: recover a genuine 0-byte stall without asking the user
        // to manually pause/resume. Never alter queued, paused or progressing tasks.
        private void MonitorNewAriaDownload(string gid)
        {
            ThreadPool.QueueUserWorkItem(_ =>
            {
                // Some servers take a moment to negotiate redirects or TLS.
                Thread.Sleep(6000);
                for (int attempt = 0; attempt < 2; attempt++)
                {
                    var state = GetTaskInfo(gid);
                    if (state == null || state.Engine != "aria2" || state.Status != "active" ||
                        state.CompletedLength > 0 || state.DownloadSpeed > 0) return;
                    Thread.Sleep(3000);
                    state = GetTaskInfo(gid);
                    if (state == null || state.Status != "active" ||
                        state.CompletedLength > 0 || state.DownloadSpeed > 0) return;

                    // A paused transfer renegotiates its connection on unpause.
                    // Use one connection on the second attempt for hostile CDNs.
                    SendAriaAction("aria2.forcePause", gid);
                    // Wait for aria2 to acknowledge the pause before renegotiation.
                    // Do not leave an in-flight pause command stranded.
                    for (int i = 0; i < 10; i++)
                    {
                        Thread.Sleep(400);
                        state = GetTaskInfo(gid);
                        if (state == null || state.Status == "complete" ||
                            state.Status == "error" || state.Status == "removed") return;
                        if (state.Status == "paused") break;
                    }
                    if (state == null || state.Status != "paused") return;
                    if (attempt == 1)
                        SetAriaTaskOptions(gid, new Dictionary<string, object> {
                            { "split", "1" }, { "max-connection-per-server", "1" }
                        });
                    SendAriaAction("aria2.unpause", gid);
                    Thread.Sleep(10000);
                }
            });
        }

        private void SetAriaTaskOptions(string gid, Dictionary<string, object> options)
        {
            try
            {
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create("http://127.0.0.1:6800/jsonrpc");
                req.Method = "POST";
                req.ContentType = "application/json";
                req.Timeout = 1500;
                var payload = new { jsonrpc = "2.0", id = "recover", method = "aria2.changeOption",
                    @params = new object[] { "token:" + ariaRpcSecret, gid, options } };
                byte[] data = Encoding.UTF8.GetBytes(JsonHelper.Serialize(payload));
                req.ContentLength = data.Length;
                using (var stream = req.GetRequestStream()) stream.Write(data, 0, data.Length);
                using (var response = req.GetResponse()) { }
            }
            catch { }
        }

        public List<Dictionary<string, object>> GetAriaTasks()
        {
            return QueryAriaTasks(false);
        }

        // Tray previews only need active transfers; avoid two extra RPC round trips.
        public List<Dictionary<string, object>> GetActiveAriaTasks()
        {
            return QueryAriaTasks(true);
        }

        private List<Dictionary<string, object>> QueryAriaTasks(bool activeOnly)
        {
            List<Dictionary<string, object>> tasks = new List<Dictionary<string, object>>();
            try
            {
                string[] methods = activeOnly ?
                    new string[] { "aria2.tellActive" } :
                    new string[] { "aria2.tellActive", "aria2.tellWaiting", "aria2.tellStopped" };
                foreach (var method in methods)
                {
                    HttpWebRequest req = (HttpWebRequest)WebRequest.Create("http://127.0.0.1:6800/jsonrpc");
                    req.Method = "POST";
                    req.ContentType = "application/json";
                    req.Timeout = 1200;
                    object[] prms = method == "aria2.tellActive" ? new object[] { "token:" + ariaRpcSecret } : new object[] { "token:" + ariaRpcSecret, 0, 100 };
                    var payload = new { jsonrpc = "2.0", id = "poll", method = method, @params = prms };
                    byte[] data = Encoding.UTF8.GetBytes(JsonHelper.Serialize(payload));
                    req.ContentLength = data.Length;
                    using (var stream = req.GetRequestStream()) stream.Write(data, 0, data.Length);
                    using (var resp = req.GetResponse())
                    using (var reader = new StreamReader(resp.GetResponseStream()))
                    {
                        var dict = JsonHelper.ParseDict(reader.ReadToEnd());
                        if (dict.ContainsKey("result"))
                        {
                            var list = dict["result"] as ArrayList;
                            if (list != null)
                            {
                                foreach (var item in list)
                                {
                                    if (item is Dictionary<string, object>) tasks.Add((Dictionary<string, object>)item);
                                }
                            }
                        }
                    }
                }
            }
            catch { }
            return tasks;
        }

        public UnifiedTaskInfo GetTaskInfo(string gid)
        {
            if (string.IsNullOrEmpty(gid)) return null;

            // 1. Check YT-DLP task
            if (gid.StartsWith("yt_"))
            {
                lock (ytLock)
                {
                    foreach (var yt in YtTasks)
                    {
                        if (yt.Gid == gid)
                        {
                            string resolvedPath = "";
                            if (!string.IsNullOrEmpty(yt.SaveDir) && !string.IsNullOrEmpty(yt.Name))
                            {
                                resolvedPath = Path.Combine(yt.SaveDir, yt.Name);
                            }
                            return new UnifiedTaskInfo
                            {
                                Gid = yt.Gid,
                                Name = yt.Name,
                                TotalLength = yt.TotalLength,
                                CompletedLength = yt.CompletedLength,
                                DownloadSpeed = yt.DownloadSpeed,
                                Progress = yt.Progress,
                                Eta = yt.Eta,
                                Status = yt.Status,
                                FilePath = resolvedPath,
                                Url = yt.Url,
                                Engine = "yt-dlp",
                                StatusMessage = yt.StatusMessage,
                                NumConnections = 0
                            };
                        }
                    }
                }
            }

            // 2. Query Aria2 tellStatus
            try
            {
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create("http://127.0.0.1:6800/jsonrpc");
                req.Method = "POST";
                req.ContentType = "application/json";
                req.Timeout = 1000;
                var payload = new
                {
                    jsonrpc = "2.0",
                    id = "status",
                    method = "aria2.tellStatus",
                    @params = new object[] { "token:" + ariaRpcSecret, gid, new string[] { "gid", "status", "totalLength", "completedLength", "downloadSpeed", "files", "connections", "errorCode" } }
                };
                byte[] data = Encoding.UTF8.GetBytes(JsonHelper.Serialize(payload));
                req.ContentLength = data.Length;
                using (var stream = req.GetRequestStream()) stream.Write(data, 0, data.Length);
                using (var resp = req.GetResponse())
                using (var reader = new StreamReader(resp.GetResponseStream()))
                {
                    var dict = JsonHelper.ParseDict(reader.ReadToEnd());
                    if (dict != null && dict.ContainsKey("result"))
                    {
                        var res = dict["result"] as Dictionary<string, object>;
                        if (res != null)
                        {
                            long totalLength = 0;
                            if (res.ContainsKey("totalLength") && res["totalLength"] != null) long.TryParse(res["totalLength"].ToString(), out totalLength);
                            long completedLength = 0;
                            if (res.ContainsKey("completedLength") && res["completedLength"] != null) long.TryParse(res["completedLength"].ToString(), out completedLength);
                            long downloadSpeed = 0;
                            if (res.ContainsKey("downloadSpeed") && res["downloadSpeed"] != null) long.TryParse(res["downloadSpeed"].ToString(), out downloadSpeed);

                            int progress = 0;
                            if (totalLength > 0)
                            {
                                progress = (int)((completedLength * 100) / totalLength);
                                if (progress > 100) progress = 100;
                            }

                            long eta = 0;
                            if (downloadSpeed > 0 && totalLength > completedLength)
                            {
                                eta = (totalLength - completedLength) / downloadSpeed;
                            }

                            string status = res.ContainsKey("status") && res["status"] != null ? res["status"].ToString() : "active";
                            string filePath = "";
                            string name = "";
                            if (res.ContainsKey("files"))
                            {
                                var files = res["files"] as ArrayList;
                                if (files != null && files.Count > 0)
                                {
                                    var f = files[0] as Dictionary<string, object>;
                                    if (f != null && f.ContainsKey("path"))
                                    {
                                        filePath = f["path"].ToString();
                                        name = Path.GetFileName(filePath);
                                    }
                                }
                            }

                            int conns = 0;
                            if (res.ContainsKey("connections") && res["connections"] != null)
                            {
                                int.TryParse(res["connections"].ToString(), out conns);
                            }

                            return new UnifiedTaskInfo
                            {
                                Gid = gid,
                                Name = name,
                                TotalLength = totalLength,
                                CompletedLength = completedLength,
                                DownloadSpeed = downloadSpeed,
                                Progress = progress,
                                Eta = eta,
                                Status = status,
                                FilePath = filePath,
                                Url = "",
                                Engine = "aria2",
                                StatusMessage = status == "error" ?
                                    "Transfer failed (aria2 error " +
                                    (res.ContainsKey("errorCode") ? Convert.ToString(res["errorCode"]) : "?") + ")." : "",
                                NumConnections = Math.Max(0, conns)
                            };
                        }
                    }
                }
            }
            catch { }
            return null;
        }

        private static void KillProcessTree(Process proc)
        {
            if (proc == null) return;
            try
            {
                int pid = proc.Id;
                KillProcessTreeById(pid);
            }
            catch { }
        }

        private static void KillProcessTreeById(int pid)
        {
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo
                {
                    FileName = "taskkill",
                    Arguments = "/F /T /PID " + pid,
                    CreateNoWindow = true,
                    UseShellExecute = false,
                    WindowStyle = ProcessWindowStyle.Hidden
                };
                using (var p = Process.Start(psi))
                {
                    if (p != null) p.WaitForExit(3000);
                }
            }
            catch
            {
                try
                {
                    var proc = Process.GetProcessById(pid);
                    if (!proc.HasExited) proc.Kill();
                }
                catch { }
            }
        }

        public void PauseTask(string gid)
        {
            if (!string.IsNullOrEmpty(gid) && gid.StartsWith("yt_"))
            {
                lock (ytLock)
                {
                    var yt = YtTasks.Find(t => t.Gid == gid);
                    if (yt != null)
                    {
                        Interlocked.Increment(ref yt.RunGeneration);
                        yt.Status = "paused";
                        yt.DownloadSpeed = 0;
                        yt.Eta = 0;
                        KillProcessTree(yt.Process);
                    }
                }
                return;
            }
            SendAriaAction("aria2.pause", gid);
            SendAriaAction("aria2.forcePause", gid);
        }
        public void ResumeTask(string gid)
        {
            if (!string.IsNullOrEmpty(gid) && gid.StartsWith("yt_"))
            {
                lock (ytLock)
                {
                    var yt = YtTasks.Find(t => t.Gid == gid);
                    if (yt != null && (yt.Status == "paused" || yt.Status == "error"))
                    {
                        Interlocked.Increment(ref yt.RunGeneration);
                        yt.Status = "downloading";
                        yt.StatusMessage = "Retrying video download...";
                        yt.FfmpegDir = ResolveFfmpegLocation();
                        if (VideoUpdateService != null)
                        {
                            string preferred = VideoUpdateService.GetPreferredYtDlpExecutable();
                            if (!string.IsNullOrEmpty(preferred)) yt.YtExe = preferred;
                        }
                        yt.LastOutputUtc = DateTime.UtcNow;
                        var taskRef = yt;
                        Thread t = new Thread(() =>
                        {
                            RunYtDlpProcess(taskRef, taskRef.YtExe, taskRef.FfmpegDir, taskRef.FormatArg, taskRef.ExtraHeaders, taskRef.SaveDir, taskRef.Url, taskRef.IsYouTube, true);
                        });
                        t.IsBackground = true;
                        t.Start();
                    }
                }
                return;
            }
            SendAriaAction("aria2.unpause", gid);
        }
        public void RemoveTask(string gid)
        {
            SendAriaAction("aria2.remove", gid);
            SendAriaAction("aria2.forceRemove", gid);
            SendAriaAction("aria2.removeDownloadResult", gid);
            lock (ytLock)
            {
                var yt = YtTasks.Find(t => t.Gid == gid);
                if (yt != null)
                {
                    Interlocked.Increment(ref yt.RunGeneration);
                    yt.Status = "removed";
                    yt.VideoCookieJar = null;
                    KillProcessTree(yt.Process);
                    YtTasks.Remove(yt);
                }
            }
        }
        public void PauseAll()
        {
            SendAriaActionWithoutParams("aria2.pauseAll");
            SendAriaActionWithoutParams("aria2.forcePauseAll");
            lock (ytLock)
            {
                foreach (var yt in YtTasks)
                {
                    if (yt.Status == "downloading" || yt.Status == "processing")
                    {
                        Interlocked.Increment(ref yt.RunGeneration);
                        yt.Status = "paused";
                        yt.DownloadSpeed = 0;
                        yt.Eta = 0;
                        KillProcessTree(yt.Process);
                    }
                }
            }
        }
        public void ResumeAll()
        {
            SendAriaActionWithoutParams("aria2.unpauseAll");
            lock (ytLock)
            {
                foreach (var yt in YtTasks)
                {
                    if (yt.Status == "paused" || yt.Status == "error")
                    {
                        Interlocked.Increment(ref yt.RunGeneration);
                        yt.Status = "downloading";
                        yt.StatusMessage = "Retrying video download...";
                        yt.FfmpegDir = ResolveFfmpegLocation();
                        if (VideoUpdateService != null)
                        {
                            string preferred = VideoUpdateService.GetPreferredYtDlpExecutable();
                            if (!string.IsNullOrEmpty(preferred)) yt.YtExe = preferred;
                        }
                        yt.LastOutputUtc = DateTime.UtcNow;
                        var taskRef = yt;
                        Thread t = new Thread(() =>
                        {
                            RunYtDlpProcess(taskRef, taskRef.YtExe, taskRef.FfmpegDir, taskRef.FormatArg, taskRef.ExtraHeaders, taskRef.SaveDir, taskRef.Url, taskRef.IsYouTube, true);
                        });
                        t.IsBackground = true;
                        t.Start();
                    }
                }
            }
        }

        public void SetSpeedLimit(string limit)
        {
            try
            {
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create("http://127.0.0.1:6800/jsonrpc");
                req.Method = "POST";
                req.ContentType = "application/json";
                var options = new Dictionary<string, string> { { "max-overall-download-limit", limit } };
                var payload = new { jsonrpc = "2.0", id = "speed_limit", method = "aria2.changeGlobalOption", @params = new object[] { "token:" + ariaRpcSecret, options } };
                byte[] data = Encoding.UTF8.GetBytes(JsonHelper.Serialize(payload));
                req.ContentLength = data.Length;
                using (var s = req.GetRequestStream()) s.Write(data, 0, data.Length);
                using (var resp = req.GetResponse()) { }
            }
            catch { }
        }

        public void SetMaxConcurrentDownloads(int max)
        {
            try
            {
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create("http://127.0.0.1:6800/jsonrpc");
                req.Method = "POST";
                req.ContentType = "application/json";
                var options = new Dictionary<string, string> { { "max-concurrent-downloads", max.ToString() } };
                var payload = new { jsonrpc = "2.0", id = "max_active", method = "aria2.changeGlobalOption", @params = new object[] { "token:" + ariaRpcSecret, options } };
                byte[] data = Encoding.UTF8.GetBytes(JsonHelper.Serialize(payload));
                req.ContentLength = data.Length;
                using (var s = req.GetRequestStream()) s.Write(data, 0, data.Length);
                using (var resp = req.GetResponse()) { }
            }
            catch { }
        }

        private void SendAriaAction(string method, string gid)
        {
            try
            {
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create("http://127.0.0.1:6800/jsonrpc");
                req.Method = "POST";
                req.ContentType = "application/json";
                var payload = new { jsonrpc = "2.0", id = "action", method = method, @params = new object[] { "token:" + ariaRpcSecret, gid } };
                byte[] data = Encoding.UTF8.GetBytes(JsonHelper.Serialize(payload));
                req.ContentLength = data.Length;
                using (var s = req.GetRequestStream()) s.Write(data, 0, data.Length);
                using (var resp = req.GetResponse()) { }
            }
            catch { }
        }

        private void SendAriaActionWithoutParams(string method)
        {
            try
            {
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create("http://127.0.0.1:6800/jsonrpc");
                req.Method = "POST";
                req.ContentType = "application/json";
                var payload = new { jsonrpc = "2.0", id = "action_all", method = method, @params = new object[] { "token:" + ariaRpcSecret } };
                byte[] data = Encoding.UTF8.GetBytes(JsonHelper.Serialize(payload));
                req.ContentLength = data.Length;
                using (var s = req.GetRequestStream()) s.Write(data, 0, data.Length);
                using (var resp = req.GetResponse()) { }
            }
            catch { }
        }

        public void RestorePending(PendingDownloadInfo pending)
        {
            if (pending == null || string.IsNullOrEmpty(pending.pendingId)) return;
            lock (pendingLock)
            {
                if (PendingDownloads == null) PendingDownloads = new Dictionary<string, PendingDownloadInfo>();
                PendingDownloads[pending.pendingId] = pending;
            }
        }

        public string StartConfirmedDownload(PendingDownloadInfo pending, string customName, string saveDir, string category, bool startNow)
        {
            if (pending == null) return null;

            string finalName = !string.IsNullOrEmpty(customName) ? customName : pending.filename;
            string finalDir = !string.IsNullOrEmpty(saveDir) ? saveDir : DownloadsFolder;
            try { if (!Directory.Exists(finalDir)) Directory.CreateDirectory(finalDir); } catch { }

            string finalCat = !string.IsNullOrEmpty(category) ? category : pending.category;
            string finalQuality = !string.IsNullOrEmpty(pending.quality) ? pending.quality : "best";
            if (finalQuality == "audio") finalName = Path.ChangeExtension(finalName, ".mp3");

            // Audio extraction needs yt-dlp even when the source is a direct media file.
            bool isVideo = finalQuality == "audio" || MediaUrlHelper.IsMediaPlatformUrl(pending.url) ||
                           (pending.type == "video" && !MediaUrlHelper.HasDirectFileExtension(pending.url));
            string assignedGid;
            if (isVideo)
            {
                assignedGid = StartYtDlp(pending.url, finalQuality, "MainQueue", pending.cookies, pending.userAgent, pending.referer, finalName, finalCat, startNow, finalDir);
            }
            else
            {
                assignedGid = AddAriaUri(pending.url, startNow, pending.cookies, pending.userAgent, pending.referer, finalName, finalCat, finalDir);
            }
            return assignedGid;
        }

        public string ResolveFfmpegLocation()
        {
            string local = Path.Combine(AppDir, "bin", "ffmpeg.exe");
            if (File.Exists(local)) return Path.GetDirectoryName(local);
            try
            {
                foreach (string folder in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
                {
                    if (string.IsNullOrWhiteSpace(folder)) continue;
                    string candidate = Path.Combine(folder.Trim().Trim('"'), "ffmpeg.exe");
                    if (File.Exists(candidate)) return Path.GetDirectoryName(candidate);
                }
            }
            catch { }
            return null;
        }

        public string StartYtDlp(string url, string quality, string queue, string cookies = null, string userAgent = null, string referer = null, string customName = null, string category = null, bool startNow = true, string customDir = null)
        {
            string gid = "yt_" + Guid.NewGuid().ToString().Substring(0, 8);
            string ytExe = Path.Combine(AppDir, "bin", "yt-dlp.exe");
            if (!File.Exists(ytExe)) ytExe = Path.Combine(AppDir, "yt-dlp.exe");
            string ffmpegDir = ResolveFfmpegLocation();
            if (VideoUpdateService != null)
            {
                string selected = VideoUpdateService.GetPreferredYtDlpExecutable();
                if (!string.IsNullOrEmpty(selected)) ytExe = selected;
            }
            // Report missing engine instead of presenting a phantom queued task.
            if (!File.Exists(ytExe)) return null;

            if (url.Contains("fbcdn.net") && !string.IsNullOrEmpty(referer))
            {
                string rLower = referer.ToLowerInvariant();
                if (rLower.Contains("/videos/") || rLower.Contains("/reel/") || rLower.Contains("/watch") || rLower.Contains("watch?v=") || rLower.Contains("story_fbid=") || rLower.Contains("/posts/"))
                {
                    if (!VideoCookieFile.SameHttpsHost(url, referer)) cookies = null;
                    url = referer;
                }
            }
            string checkFbFeed = (url ?? "").ToLowerInvariant().Trim();
            if (checkFbFeed == "https://www.facebook.com" || checkFbFeed == "https://www.facebook.com/" ||
                checkFbFeed.StartsWith("https://www.facebook.com/?") || checkFbFeed == "https://facebook.com" ||
                checkFbFeed == "https://facebook.com/" || checkFbFeed.StartsWith("https://facebook.com/?"))
            {
                return "";
            }

            string formatArg = "-S \"vcodec:h264,res,acodec:m4a\" -f \"hd/sd/b[vcodec^=avc1]/bv*[vcodec^=avc1]+ba[acodec^=mp4a]/b/bv*+ba/best\" --merge-output-format mp4";
            if (quality == "1080p") formatArg = "-S \"vcodec:h264,res:1080,acodec:m4a\" -f \"hd/b[height<=1080][vcodec^=avc1]/bv*[height<=1080][vcodec^=avc1]+ba/b[height<=1080]/bv*[height<=1080]+ba/best\" --merge-output-format mp4";
            else if (quality == "720p") formatArg = "-S \"vcodec:h264,res:720,acodec:m4a\" -f \"hd/b[height<=720][vcodec^=avc1]/bv*[height<=720][vcodec^=avc1]+ba/b[height<=720]/bv*[height<=720]+ba/best\" --merge-output-format mp4";
            else if (quality == "480p") formatArg = "-f \"bv*[height<=480]+ba/b[height<=480]/best[height<=480]\" --merge-output-format mp4";
            else if (quality == "audio") formatArg = "-x --audio-format mp3";

            string extraHeaders = "";
            bool isYouTube = url.Contains("youtube.com") || url.Contains("youtu.be");
            // Allow yt-dlp to use its supported default clients first. Forcing
            // four clients creates extra requests and delays stream selection.

            string videoCookieJar;
            try { videoCookieJar = VideoCookieFile.BuildJar(url, cookies); }
            catch (Exception ex)
            {
                Debug.WriteLine("Invalid video cookie scope: " + ex.GetType().Name);
                return null;
            }
            if (!string.IsNullOrEmpty(referer)) extraHeaders += " --referer \"" + referer.Replace("\"", "\\\"") + "\"";
            if (!string.IsNullOrEmpty(userAgent)) extraHeaders += " --user-agent \"" + userAgent.Replace("\"", "\\\"") + "\"";

            // Preserve Unicode titles, but never use replacement characters from a malformed
            // upstream/browser filename as the saved file's name.
            if (!string.IsNullOrEmpty(customName) && customName.IndexOf('\uFFFD') >= 0)
                customName = null;
            string initialName = !string.IsNullOrEmpty(customName) ? customName : ("Online Video: " + (url.Length > 45 ? url.Substring(0, 45) + "..." : url));

            string targetSaveDir = DownloadsFolder;
            if (!string.IsNullOrEmpty(customDir) && Directory.Exists(customDir))
            {
                targetSaveDir = customDir;
            }
            else if (!string.IsNullOrEmpty(category) && Directory.Exists(category))
            {
                targetSaveDir = category;
            }
            else if (!string.IsNullOrEmpty(category) && category != "General" && category != "Default")
            {
                targetSaveDir = Path.Combine(DownloadsFolder, category);
                try { if (!Directory.Exists(targetSaveDir)) Directory.CreateDirectory(targetSaveDir); } catch { }
            }

            YtTaskInfo taskInfo = new YtTaskInfo
            {
                Gid = gid,
                Url = url,
                Name = initialName,
                Quality = quality,
                Queue = queue,
                Progress = 0,
                Status = startNow ? "downloading" : "paused",
                StatusMessage = startNow ? "Connecting to video source..." : "Queued",
                LastOutputUtc = DateTime.UtcNow,
                LastProgressUtc = DateTime.UtcNow,
                StartedAtUtc = DateTime.UtcNow,
                YtExe = ytExe,
                FfmpegDir = ffmpegDir,
                FormatArg = formatArg,
                ExtraHeaders = extraHeaders,
                VideoCookieJar = videoCookieJar,
                SaveDir = targetSaveDir,
                IsYouTube = isYouTube
            };

            bool ffmpegRequired = quality == "audio" || quality == "1080p" || quality == "720p";
            if (ffmpegRequired && string.IsNullOrEmpty(ffmpegDir))
            {
                taskInfo.Status = "error";
                taskInfo.StatusMessage = "FFmpeg missing. Install the video merger to download HD or MP3.";
            }
            lock (ytLock)
            {
                YtTasks.Insert(0, taskInfo);
            }
            RecordTaskAdded(gid);

            if (startNow && taskInfo.Status != "error")
            {
                Thread t = new Thread(() =>
                {
                    RunYtDlpProcess(taskInfo, ytExe, ffmpegDir, formatArg, extraHeaders, targetSaveDir, url, isYouTube, true);
                });
                t.IsBackground = true;
                t.Start();
                MonitorNewYtDownload(taskInfo);
            }

            return gid;
        }

        // A slow extractor is not a hung download. The process-level watchdog
        // provides escalating guidance and a bounded terminal failure; never
        // kill and relaunch a valid extraction after an arbitrary 22 seconds.
        private void MonitorNewYtDownload(YtTaskInfo task)
        {
            ThreadPool.QueueUserWorkItem(_ =>
            {
                Thread.Sleep(30000);
                if (task.Status == "downloading" && task.CompletedLength == 0 &&
                    task.ProgressExact == 0 && task.DownloadSpeed == 0 &&
                    (DateTime.UtcNow - task.StartedAtUtc).TotalSeconds >= 30)
                    task.StatusMessage = "Still checking the source; no video data received yet...";
            });
        }

        private static readonly Regex Aria2ProgressRegex = new Regex(
            @"\[#[0-9a-fA-F]+\s+([0-9\.]+[a-zA-Z]+)/([0-9\.]+[a-zA-Z]+)(?:\s*\(\s*(\d+)%\s*\))?.*?DL:([0-9\.]+[a-zA-Z]+)(?:.*?ETA:([^\s\]]+))?",
            RegexOptions.Compiled);

        private static readonly Regex YtDlpProgressRegex = new Regex(
            @"\[download\]\s+([0-9\.]+)%\s+of\s+(?:~\s*)?([0-9\.]+[a-zA-Z]+)(?:\s+at\s+([0-9\.]+[a-zA-Z]+(?:/s)?))?(?:\s+ETA\s+([^\s\]]+))?",
            RegexOptions.Compiled);

        public static long ParseByteString(string s)
        {
            if (string.IsNullOrEmpty(s)) return 0;
            s = s.Trim();
            var match = Regex.Match(s, @"^([0-9\.]+)\s*([a-zA-Z]+)?$");
            if (!match.Success) return 0;
            double val;
            if (!double.TryParse(match.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out val)) return 0;
            string unit = match.Groups[2].Value.ToUpperInvariant();
            long mult = 1;
            if (unit.Contains("K")) mult = 1024L;
            else if (unit.Contains("M")) mult = 1024L * 1024L;
            else if (unit.Contains("G")) mult = 1024L * 1024L * 1024L;
            else if (unit.Contains("T")) mult = 1024L * 1024L * 1024L * 1024L;
            return (long)(val * mult);
        }

        public static long ParseEtaString(string s)
        {
            if (string.IsNullOrEmpty(s)) return 0;
            s = s.Trim();
            if (s.Contains(":"))
            {
                string[] parts = s.Split(':');
                long total = 0;
                for (int i = 0; i < parts.Length; i++)
                {
                    long p;
                    if (long.TryParse(parts[i], out p)) total = total * 60 + p;
                }
                return total;
            }
            var matches = Regex.Matches(s.ToLowerInvariant(), @"(\d+)\s*([hms])");
            long secTotal = 0;
            foreach (Match m in matches)
            {
                long val;
                if (long.TryParse(m.Groups[1].Value, out val))
                {
                    string u = m.Groups[2].Value;
                    if (u == "h") secTotal += val * 3600;
                    else if (u == "m") secTotal += val * 60;
                    else if (u == "s") secTotal += val;
                }
            }
            return secTotal;
        }

        private void ParseYtOutputLine(YtTaskInfo taskInfo, string line, ref long previousStreamBytes, ref long currentStreamTotal, ref long currentStreamCompleted)
        {
            if (taskInfo == null || taskInfo.Status == "paused" || taskInfo.Status == "removed") return;
            if (string.IsNullOrEmpty(line)) return;
            taskInfo.LastOutputUtc = DateTime.UtcNow;
            if (line.StartsWith("[youtube") || line.StartsWith("[facebook") ||
                line.StartsWith("[info]") || line.StartsWith("[generic]"))
                taskInfo.StatusMessage = "Preparing video stream...";
            else if (line.StartsWith("[download]"))
                taskInfo.StatusMessage = "Downloading video data...";

            if (line.Contains("Destination: "))
            {
                try
                {
                    int dIdx = line.IndexOf("Destination: ");
                    string dest = line.Substring(dIdx + 13).Trim(' ', '"');
                    if (!string.IsNullOrEmpty(dest))
                    {
                        string fname = Path.GetFileName(dest);
                        if (!fname.Contains(".f") && !fname.EndsWith(".part"))
                        {
                            taskInfo.Name = fname;
                        }
                        else if (string.IsNullOrEmpty(taskInfo.Name) || taskInfo.Name.StartsWith("Online Video:"))
                        {
                            taskInfo.Name = fname;
                        }
                    }
                }
                catch { }
                return;
            }

            if (line.Contains("[#"))
            {
                var m = Aria2ProgressRegex.Match(line);
                if (m.Success)
                {
                    long comp = ParseByteString(m.Groups[1].Value);
                    long tot = ParseByteString(m.Groups[2].Value);
                    long spd = ParseByteString(m.Groups[4].Value);
                    long eta = ParseEtaString(m.Groups[5].Value);

                    if (tot > 0 && currentStreamTotal > 0 && tot < currentStreamTotal && comp < currentStreamCompleted)
                    {
                        previousStreamBytes += currentStreamCompleted;
                    }
                    currentStreamTotal = tot;
                    currentStreamCompleted = comp;

                    long overallCompleted = previousStreamBytes + comp;
                    long overallTotal = previousStreamBytes + tot;

                    if (overallCompleted > taskInfo.CompletedLength)
                        taskInfo.LastProgressUtc = DateTime.UtcNow;
                    taskInfo.CompletedLength = overallCompleted;
                    taskInfo.TotalLength = overallTotal;
                    taskInfo.DownloadSpeed = spd;
                    taskInfo.Eta = eta;

                    int pct = 0;
                    if (!string.IsNullOrEmpty(m.Groups[3].Value))
                    {
                        int.TryParse(m.Groups[3].Value, out pct);
                        if (previousStreamBytes > 0 && overallTotal > 0)
                        {
                            pct = (int)((overallCompleted * 100) / overallTotal);
                        }
                    }
                    else if (overallTotal > 0)
                    {
                        pct = (int)((overallCompleted * 100) / overallTotal);
                    }
                    if (pct > taskInfo.Progress && pct < 100) taskInfo.Progress = pct;
                    if (overallTotal > 0) taskInfo.ProgressExact = Math.Max(taskInfo.ProgressExact, Math.Min(99.99, overallCompleted * 100.0 / overallTotal));
                    taskInfo.Status = "downloading";
                    return;
                }
            }

            if (line.Contains("[download]"))
            {
                var m = YtDlpProgressRegex.Match(line);
                if (m.Success)
                {
                    float pctVal;
                    if (float.TryParse(m.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out pctVal))
                    {
                        int pct = (int)pctVal;
                        if (pct > taskInfo.Progress && pct < 100) taskInfo.Progress = pct;
                        taskInfo.ProgressExact = Math.Max(taskInfo.ProgressExact, Math.Min(99.99, pctVal));
                    }
                    long tot = ParseByteString(m.Groups[2].Value);
                    if (tot > 0)
                    {
                        taskInfo.TotalLength = tot;
                        long received = (long)(tot * (taskInfo.ProgressExact / 100.0));
                        if (received > taskInfo.CompletedLength)
                            taskInfo.LastProgressUtc = DateTime.UtcNow;
                        taskInfo.CompletedLength = received;
                    }
                    if (m.Groups[3].Success)
                    {
                        taskInfo.DownloadSpeed = ParseByteString(m.Groups[3].Value.Replace("/s", ""));
                    }
                    if (m.Groups[4].Success)
                    {
                        taskInfo.Eta = ParseEtaString(m.Groups[4].Value);
                    }
                    taskInfo.Status = "downloading";
                    return;
                }
            }

            if (line.Contains("[Merger]") || line.Contains("[ExtractAudio]") || line.Contains("Fixing headers"))
            {
                taskInfo.Progress = 99;
                taskInfo.ProgressExact = 99;
                taskInfo.Status = "processing";
                taskInfo.StatusMessage = line.Contains("[ExtractAudio]") ?
                    "Extracting audio..." : "Merging audio and video...";
                taskInfo.LastProgressUtc = DateTime.UtcNow;
                taskInfo.DownloadSpeed = 0;
                taskInfo.Eta = 0;
            }
        }

        private static bool IsExtractorChallengeFailure(string log)
        {
            string e = log ?? "";
            return e.IndexOf("challenge solving failed", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   e.IndexOf("nsig extraction failed", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   e.IndexOf("Only images are available", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   e.IndexOf("a.addOnDisposeCallback", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static bool IsAccessFailure(string log)
        {
            string e = log ?? "";
            return e.IndexOf("Sign in to confirm", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   e.IndexOf("login required", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   e.IndexOf("HTTP Error 403", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   e.IndexOf("DRM", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   e.IndexOf("video is unavailable", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   e.IndexOf("HTTP Error 404", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static string SanitizeVideoDiagnostic(string input)
        {
            if (string.IsNullOrEmpty(input)) return "";
            string s = Regex.Replace(input,
                @"(?i)([?&](?:token|sig|signature|key|auth|expire|expires|session|cookie)=)[^\s&]+",
                "$1[REDACTED]");
            s = Regex.Replace(s, @"(?i)(--cookies\s+)[^\s]+", "$1[REDACTED]");
            s = Regex.Replace(s, @"(?i)(authorization|cookie)\s*:\s*[^\r\n]+", "$1: [REDACTED]");
            return s;
        }

        private static string GetDownloadFailureMessage(string errorLog, int exitCode)
        {
            string message = errorLog ?? "";
            if (message.IndexOf("Sign in", StringComparison.OrdinalIgnoreCase) >= 0 ||
                message.IndexOf("login required", StringComparison.OrdinalIgnoreCase) >= 0)
                return "Source requires sign-in. Check access in browser.";
            if (message.IndexOf("HTTP Error 403", StringComparison.OrdinalIgnoreCase) >= 0)
                return "Source denied access (HTTP 403). Refresh link.";
            if (message.IndexOf("HTTP Error 404", StringComparison.OrdinalIgnoreCase) >= 0)
                return "Video not found (HTTP 404).";
            if (message.IndexOf("Requested format is not available", StringComparison.OrdinalIgnoreCase) >= 0)
                return "Selected quality is unavailable. Choose another quality and retry.";
            if (IsExtractorChallengeFailure(message))
                return "Video source changed its extractor challenge. Update the engine and retry.";
            if (message.IndexOf("ffmpeg", StringComparison.OrdinalIgnoreCase) >= 0)
                return "FFmpeg video merger is missing or failed. Repair video tools.";
            if (message.IndexOf("timed out", StringComparison.OrdinalIgnoreCase) >= 0)
                return "Source connection timed out. Retry.";
            return "Video extractor failed (code " + exitCode + "). Check log.";
        }

        private void RunYtDlpProcess(YtTaskInfo taskInfo, string ytExe, string ffmpegDir, string formatArg, string extraHeaders, string saveDir, string url, bool isYouTube, bool allowRetry)
        {
            int generation = Interlocked.Increment(ref taskInfo.RunGeneration);
            StringBuilder errLog = new StringBuilder();
            string runCookieJar = taskInfo.VideoCookieJar;
            VideoCookieFile cookieLease = null;
            try
            {
                cookieLease = VideoCookieFile.Create(runCookieJar);
                string runHeaders = extraHeaders + (cookieLease == null ? "" : " --cookies \"" + cookieLease.FilePath + "\"");
                string outputTemplate = "%(title).60s [%(id)s].%(ext)s";
                if (!string.IsNullOrEmpty(taskInfo.Name) && !taskInfo.Name.StartsWith("Online Video:"))
                {
                    string cleanName = taskInfo.Name;
                    string ext = Path.GetExtension(cleanName);
                    if (!string.IsNullOrEmpty(ext)) cleanName = Path.GetFileNameWithoutExtension(cleanName);
                    foreach (char c in Path.GetInvalidFileNameChars()) cleanName = cleanName.Replace(c, '_');
                    string lowerClean = cleanName.ToLowerInvariant();
                    if (lowerClean != "main" && lowerClean != "download" && !lowerClean.Contains("unknown_video") && lowerClean != "facebook" && lowerClean != "video")
                    {
                        outputTemplate = cleanName + ".%(ext)s";
                    }
                }

                string safeUrl = url.Replace("\"", "\\\"");
                string safeSaveDir = saveDir.Replace("\"", "\\\"");
                string safeOutputTemplate = outputTemplate.Replace("\"", "\\\"");
                string ffmpegArgument = !string.IsNullOrEmpty(ffmpegDir) &&
                    File.Exists(Path.Combine(ffmpegDir, "ffmpeg.exe"))
                    ? "--ffmpeg-location \"" + ffmpegDir.Replace("\"", "\\\"") + "\" " : "";
                taskInfo.LastProgressUtc = DateTime.UtcNow;
                taskInfo.StatusMessage = "Checking video source...";
                ProcessStartInfo psi = new ProcessStartInfo
                {
                    FileName = ytExe,
                    // yt-dlp's native HTTP downloader is more reliable for Facebook's signed media links.
                    // Nested aria2 handoff could stall at zero until manually restarted.
                    Arguments = string.Format("--encoding utf-8 --continue --newline --retries 3 --fragment-retries 3 --socket-timeout 12 --concurrent-fragments 4 {0}{1}{2} -o \"{3}\" --windows-filenames --downloader dash:native --downloader m3u8:native --downloader http:native --downloader https:native -P \"{4}\" -- \"{5}\"",
                        ffmpegArgument, formatArg, runHeaders, safeOutputTemplate, safeSaveDir, safeUrl),
                    CreateNoWindow = true,
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    StandardOutputEncoding = Encoding.UTF8,
                    StandardErrorEncoding = Encoding.UTF8,
                    WindowStyle = ProcessWindowStyle.Hidden
                };

                using (Process p = Process.Start(psi))
                {
                    if (generation != Interlocked.CompareExchange(ref taskInfo.RunGeneration, 0, 0))
                    {
                        KillProcessTree(p);
                        return;
                    }
                    taskInfo.Process = p;
                    // Keep a bounded progress watchdog scoped to the active generation.
                    Thread watchdog = new Thread(() =>
                    {
                        while (generation == Interlocked.CompareExchange(ref taskInfo.RunGeneration, 0, 0))
                        {
                            Thread.Sleep(10000);
                            try { if (p.HasExited) return; } catch { return; }
                            if (taskInfo.Status == "paused" || taskInfo.Status == "removed") return;
                            double elapsed = (DateTime.UtcNow - taskInfo.LastProgressUtc).TotalSeconds;
                            int deadline = taskInfo.Status == "processing" ? 300 : 150;
                            if (elapsed >= deadline &&
                                (taskInfo.DownloadSpeed <= 0 &&
                                (taskInfo.CompletedLength == 0 || taskInfo.TotalLength > 0)) &&
                                (DateTime.UtcNow - taskInfo.LastOutputUtc).TotalSeconds >= 20)
                            {
                                taskInfo.WatchdogTimedOutGeneration = generation;
                                taskInfo.StatusMessage = "No data or output for too long. Retry or check source access.";
                                KillProcessTree(p);
                                return;
                            }
                            if (elapsed >= 30 && taskInfo.CompletedLength == 0 &&
                                taskInfo.Status == "downloading")
                                taskInfo.StatusMessage = "Still preparing stream; waiting for source response...";
                        }
                    });
                    watchdog.IsBackground = true;
                    watchdog.Start();

                    p.ErrorDataReceived += (sender, e) =>
                    {
                        if (string.IsNullOrEmpty(e.Data) ||
                            generation != Interlocked.CompareExchange(ref taskInfo.RunGeneration, 0, 0)) return;
                        lock (errLog)
                        {
                            if (errLog.Length > 65536) errLog.Remove(0, errLog.Length - 32768);
                            errLog.AppendLine(e.Data);
                        }
                        taskInfo.LastOutputUtc = DateTime.UtcNow;
                        string notice = e.Data;
                        if (notice.IndexOf("challenge", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            notice.IndexOf("[jsc", StringComparison.OrdinalIgnoreCase) >= 0)
                            taskInfo.StatusMessage = "Solving video source challenge...";
                        else if (notice.IndexOf("Retrying", StringComparison.OrdinalIgnoreCase) >= 0)
                            taskInfo.StatusMessage = "Retrying connection to video source...";
                        else if (notice.IndexOf("[Merger]", StringComparison.OrdinalIgnoreCase) >= 0)
                            taskInfo.StatusMessage = "Merging audio and video...";
                        else if (notice.IndexOf("ERROR:", StringComparison.OrdinalIgnoreCase) >= 0)
                            taskInfo.StatusMessage = GetDownloadFailureMessage(notice, -1);
                    };
                    p.BeginErrorReadLine();

                    char[] buffer = new char[512];
                    StringBuilder sb = new StringBuilder();
                    int read;
                    long previousStreamBytes = 0;
                    long currentStreamTotal = 0;
                    long currentStreamCompleted = 0;

                    while ((read = p.StandardOutput.Read(buffer, 0, buffer.Length)) > 0)
                    {
                        for (int i = 0; i < read; i++)
                        {
                            char ch = buffer[i];
                            if (ch == '\r' || ch == '\n')
                            {
                                if (sb.Length > 0)
                                {
                                    string line = sb.ToString();
                                    sb.Length = 0;
                                    if (generation == Interlocked.CompareExchange(ref taskInfo.RunGeneration, 0, 0))
                                        ParseYtOutputLine(taskInfo, line, ref previousStreamBytes, ref currentStreamTotal, ref currentStreamCompleted);
                                }
                            }
                            else
                            {
                                sb.Append(ch);
                            }
                        }
                    }
                    if (sb.Length > 0)
                    {
                        if (generation == Interlocked.CompareExchange(ref taskInfo.RunGeneration, 0, 0))
                            ParseYtOutputLine(taskInfo, sb.ToString(), ref previousStreamBytes, ref currentStreamTotal, ref currentStreamCompleted);
                    }

                    p.WaitForExit();
                    // The extractor has finished; remove its cookie file before any retry.
                    if (cookieLease != null) { cookieLease.Dispose(); cookieLease = null; }
                    // A newer resume/retry owns this task; old exits must not mark it failed.
                    if (generation != Interlocked.CompareExchange(ref taskInfo.RunGeneration, 0, 0))
                        return;

                    string allErrors;
                    lock (errLog) allErrors = errLog.ToString();
                    if (!string.IsNullOrEmpty(allErrors))
                    {
                        try { File.WriteAllText(Path.Combine(AppDir, "ytdlp_last_error.log"), string.IsNullOrEmpty(runCookieJar) ? SanitizeVideoDiagnostic(allErrors) : "Authenticated video diagnostic omitted to protect session data."); } catch { }
                    }

                    if (taskInfo.Status == "paused" || taskInfo.Status == "removed")
                    {
                        taskInfo.DownloadSpeed = 0;
                        taskInfo.Eta = 0;
                        return;
                    }

                    if (p.ExitCode != 0 &&
                        taskInfo.WatchdogTimedOutGeneration == generation)
                    {
                        taskInfo.Status = "error";
                        taskInfo.DownloadSpeed = 0;
                        taskInfo.Eta = 0;
                        taskInfo.StatusMessage = "Source stopped responding. Retry or check the connection.";
                        return;
                    }

                    if (p.ExitCode != 0 && allowRetry && isYouTube && !IsAccessFailure(allErrors))
                    {
                        bool challenge = IsExtractorChallengeFailure(allErrors);
                        bool missingFormat = allErrors.IndexOf("Requested format is not available",
                            StringComparison.OrdinalIgnoreCase) >= 0;
                        bool autoQuality = string.IsNullOrEmpty(taskInfo.Quality) ||
                            taskInfo.Quality == "best" || taskInfo.Quality == "auto";
                        if (challenge && VideoUpdateService != null && AutoUpdateEngines)
                        {
                            taskInfo.StatusMessage = "Updating video extractor...";
                            var refresh = VideoUpdateService.UpdateYtDlp(true);
                            if (refresh != null && refresh.ok && refresh.updated &&
                                generation == Interlocked.CompareExchange(ref taskInfo.RunGeneration, 0, 0))
                            {
                                string updatedExe = VideoUpdateService.GetPreferredYtDlpExecutable();
                                if (!string.IsNullOrEmpty(updatedExe) && File.Exists(updatedExe))
                                {
                                    taskInfo.YtExe = updatedExe;
                                    taskInfo.StatusMessage = "Retrying with verified updated extractor...";
                                    RunYtDlpProcess(taskInfo, updatedExe, ffmpegDir,
                                        formatArg, extraHeaders, saveDir, url, isYouTube, false);
                                    return;
                                }
                            }
                        }
                        // Explicit quality must never silently change.
                        if (generation != Interlocked.CompareExchange(ref taskInfo.RunGeneration, 0, 0))
                            return;
                        if ((challenge || missingFormat) && autoQuality)
                        {
                            taskInfo.StatusMessage = "Retrying automatic quality with compatible client...";
                            string retryHeaders = extraHeaders +
                                " --extractor-args \"youtube:player_client=android,web\"";
                            RunYtDlpProcess(taskInfo, ytExe, ffmpegDir,
                                "-f \"best\"", retryHeaders, saveDir, url, isYouTube, false);
                            return;
                        }
                    }

                    taskInfo.DownloadSpeed = 0;
                    taskInfo.Eta = 0;
                    if (p.ExitCode == 0)
                    {
                        taskInfo.VideoCookieJar = null;
                        taskInfo.StatusMessage = "Completed";
                        taskInfo.FinishedAtUtc = DateTime.UtcNow;
                        taskInfo.Progress = 100;
                        taskInfo.ProgressExact = 100;
                        taskInfo.Status = "completed";
                        RecordTaskFinished(taskInfo.Gid);
                    }
                    else
                    {
                        taskInfo.Status = "error";
                        taskInfo.StatusMessage = GetDownloadFailureMessage(allErrors, p.ExitCode);
                    }
                    // The verified newer extractor may be waiting on other running tasks.
                    if (VideoUpdateService != null)
                        ThreadPool.QueueUserWorkItem(_ => VideoUpdateService.PromotePreparedWhenIdle());
                    if (p.ExitCode == 0)
                    {
                        if (taskInfo.TotalLength > 0 && taskInfo.CompletedLength < taskInfo.TotalLength)
                        {
                            taskInfo.CompletedLength = taskInfo.TotalLength;
                        }
                        try
                        {
                            if (!string.IsNullOrEmpty(taskInfo.Name))
                            {
                                string candidate = Path.Combine(saveDir, taskInfo.Name);
                                if (File.Exists(candidate))
                                {
                                    long diskLen = new FileInfo(candidate).Length;
                                    taskInfo.TotalLength = diskLen;
                                    taskInfo.CompletedLength = diskLen;
                                }
                            }
                        }
                        catch { }
                    }
                }
            }
            catch (Exception ex)
            {
                try { File.WriteAllText(Path.Combine(AppDir, "ytdlp_last_error.log"), string.IsNullOrEmpty(runCookieJar) ? SanitizeVideoDiagnostic(ex.ToString() + "\n" + errLog.ToString()) : "Authenticated video diagnostic omitted to protect session data."); } catch { }
                if (generation == Interlocked.CompareExchange(ref taskInfo.RunGeneration, 0, 0))
                {
                    taskInfo.Status = "error";
                    taskInfo.StatusMessage = "Video downloader could not start. Check log.";
                }
            }
            finally
            {
                if (cookieLease != null) cookieLease.Dispose();
            }
        }
    }

    public class UpdateManager
    {
        public const string CurrentAppVersion = "0.1.32";
        public const string GitHubRepoOwner = "ZaxMil";
        public const string GitHubRepoName = "fast-downloader";

        private EngineManager engine;
        private Action<string> onNotification;
        private Thread backgroundThread;
        private bool isRunning;
        private System.Action stopBridgeForUpdate;
        private DateTime lastAutoUpdateAttemptUtc = DateTime.MinValue;
        private string lastAutoUpdateNoticeVersion = "";

        public bool AppUpdateAvailable { get; private set; }
        public string LatestAppVersion { get; private set; }
        public string AppReleaseUrl { get; private set; }
        public string AppReleaseNotes { get; private set; }
        public string AppDownloadUrl { get; private set; }

        public string CachedYtDlpVersion { get; private set; }
        public string CachedAria2Version { get; private set; }
        public bool IsYtDlpUpdating { get; private set; }
        private string latestYtDlpUpstream = "";
        private readonly object ytDlpUpdateLock = new object();
        private readonly object ffmpegRepairLock = new object();
        private volatile string verifiedYtDlpStagedPath = null;
        private string verifiedYtDlpStagedVersion = null;
        private DateTime lastYtDlpCheck = DateTime.MinValue;
        private int updateRequestQueued = 0;
        private readonly object installStatusLock = new object();
        private string InstallStatusFile
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FastDownloader", "last-update.json"); }
        }

        private void WriteInstallStatus(string state, string message, string targetVersion = "", int percent = -1)
        {
            lock (installStatusLock)
            {
                try
                {
                    string path = InstallStatusFile;
                    Directory.CreateDirectory(Path.GetDirectoryName(path));
                    var data = new Dictionary<string, object> {
                        { "status", state }, { "message", message },
                        { "expectedVersion", targetVersion }, { "progress", percent },
                        { "timestamp", DateTime.UtcNow.ToString("o") }
                    };
                    string temp = path + ".writing";
                    File.WriteAllText(temp, JsonHelper.Serialize(data), new UTF8Encoding(false));
                    File.Copy(temp, path, true);
                    File.Delete(temp);
                }
                catch { /* The helper also maintains status; never fail an install solely on telemetry. */ }
            }
        }

        public bool IsAppUpdateInProgress
        {
            get
            {
                return Interlocked.CompareExchange(ref updateInProgress, 0, 0) != 0 ||
                    Interlocked.CompareExchange(ref updateRequestQueued, 0, 0) != 0;
            }
        }

        public void ReportRestartStatus(string state, string message)
        {
            WriteInstallStatus(state, message, CurrentAppVersion);
        }

        private Dictionary<string, object> ReadInstallStatus()
        {
            try {
                if (File.Exists(InstallStatusFile)) return JsonHelper.ParseDict(File.ReadAllText(InstallStatusFile));
            } catch { }
            return new Dictionary<string, object> { { "status", "idle" }, { "message", "" } };
        }

        // The HTTP request acknowledges immediately. Downloading and hash verification
        // happen on a worker, not on the bridge thread or in a blocked browser tab.
        public bool QueueAppUpdate(out string message)
        {
            if (Interlocked.CompareExchange(ref updateRequestQueued, 1, 0) != 0)
            {
                message = "An update is already being prepared.";
                return false;
            }
            WriteInstallStatus("checking", "Checking official release and preparing download", LatestAppVersion);
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    string detail;
                    if (!ApplyAppUpdate(out detail))
                        WriteInstallStatus("failed", detail, LatestAppVersion);
                }
                catch (Exception ex) { WriteInstallStatus("failed", ex.Message, LatestAppVersion); }
                finally { Interlocked.Exchange(ref updateRequestQueued, 0); }
            });
            message = "Update started. Follow the progress in the Updates window.";
            return true;
        }

        public void CheckYtDlpUpstream(bool force = false)
        {
            if (!force && (DateTime.UtcNow - lastYtDlpCheck).TotalMinutes < 30) return;
            lastYtDlpCheck = DateTime.UtcNow;
            try
            {
                using (WebClient wc = new BoundedOfficialWebClient())
                {
                    wc.Headers["User-Agent"] = "FastDownloader-App/" + CurrentAppVersion;
                    wc.Headers["Accept"] = "application/vnd.github+json";
                    var info = JsonHelper.ParseDict(wc.DownloadString("https://api.github.com/repos/yt-dlp/yt-dlp/releases/latest"));
                    string tag = info != null && info.ContainsKey("tag_name") ? Convert.ToString(info["tag_name"]) : "";
                    if (ParseVersionSafe(tag) > new Version(0, 0, 0)) latestYtDlpUpstream = tag.TrimStart('v', 'V');
                }
            }
            catch { /* Display 'Check updates' instead of claiming current when the network is down. */ }
        }

        private void DownloadAssetWithResume(string url, string path, string targetVersion, int completedFiles, int totalFiles)
        {
            string part = path + ".part";
            Exception lastError = null;
            for (int attempt = 0; attempt < 4; attempt++)
            {
                try
                {
                    long offset = File.Exists(part) ? new FileInfo(part).Length : 0;
                    HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
                    req.UserAgent = "FastDownloader-App/" + CurrentAppVersion;
                    req.AllowAutoRedirect = true;
                    req.Timeout = 20000;
                    req.ReadWriteTimeout = 20000;
                    if (offset > 0) req.AddRange(offset);
                    using (HttpWebResponse response = (HttpWebResponse)req.GetResponse())
                    {
                        bool partial = response.StatusCode == HttpStatusCode.PartialContent;
                        if (partial && offset == 0) throw new IOException("Unexpected partial response without a range request.");
                        bool append = offset > 0 && partial;
                        long expected = response.ContentLength >= 0 ? response.ContentLength + (append ? offset : 0) : -1;
                        long written = append ? offset : 0;
                        DateTime lastReport = DateTime.MinValue;
                        using (FileStream output = new FileStream(part, append ? FileMode.Append : FileMode.Create, FileAccess.Write, FileShare.None))
                        using (Stream input = response.GetResponseStream())
                        {
                            byte[] buffer = new byte[65536];
                            int count;
                            while ((count = input.Read(buffer, 0, buffer.Length)) > 0)
                            {
                                output.Write(buffer, 0, count);
                                written += count;
                                if ((DateTime.UtcNow - lastReport).TotalMilliseconds >= 400)
                                {
                                    int withinFile = expected > 0 ? (int)Math.Min(100, 100L * written / expected) : 0;
                                    int overall = (100 * completedFiles + withinFile) / totalFiles;
                                    WriteInstallStatus("downloading", "Downloading " + Path.GetFileName(path) + " (" + withinFile + "%)", targetVersion, overall);
                                    lastReport = DateTime.UtcNow;
                                }
                            }
                        }
                        if (expected > 0 && written != expected) throw new IOException("Download ended early (" + written + "/" + expected + " bytes)");
                        if (written < 500) throw new IOException("Invalid or empty official release asset.");
                    }
                    if (File.Exists(path)) File.Delete(path);
                    File.Move(part, path);
                    return;
                }
                catch (Exception ex)
                {
                    lastError = ex;
                    // 416 means a partial file cannot be resumed. Start again safely.
                    WebException webError = ex as WebException;
                    HttpWebResponse badResponse = webError != null ? webError.Response as HttpWebResponse : null;
                    if (badResponse != null && badResponse.StatusCode == HttpStatusCode.RequestedRangeNotSatisfiable)
                    { try { if (File.Exists(part)) File.Delete(part); } catch { } }
                    WriteInstallStatus("downloading", "Retrying " + Path.GetFileName(path) + " (attempt " + (attempt + 1) + "/4)", targetVersion);
                    if (attempt < 3) Thread.Sleep(900 * (attempt + 1));
                }
            }
            throw new IOException("Unable to download " + Path.GetFileName(path) + " after 4 attempts", lastError);
        }


        public UpdateManager(EngineManager engine, Action<string> onNotification)
        {
            this.engine = engine;
            this.onNotification = onNotification;
            this.LatestAppVersion = CurrentAppVersion;
            // Do not spawn yt-dlp's self-extracting Python binary (or aria2c)
            // on the UI thread just to display the Updates panel. Engine
            // versions are queried only when the user checks updates, or in
            // the deferred, daily engine update check when explicitly enabled.
            this.CachedYtDlpVersion = "Not checked";
            this.CachedAria2Version = "Not checked";

            try
            {
                ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072; // TLS 1.2
            }
            catch { }
        }

        public void SetBridgeStopAction(System.Action stopAction)
        {
            stopBridgeForUpdate = stopAction;
        }

        public void StartBackgroundScheduler()
        {
            isRunning = true;
            backgroundThread = new Thread(BackgroundLoop)
            {
                IsBackground = true,
                Name = "FastDownloader-AutoUpdater"
            };
            backgroundThread.Start();
        }

        public void Stop()
        {
            isRunning = false;
        }

        private bool HasActiveDownloads(out string reason)
        {
            reason = "";
            var runningFileTasks = engine.GetActiveAriaTasks();
            if (runningFileTasks != null && runningFileTasks.Count > 0)
            {
                reason = "Active file downloads detected.";
                return true;
            }
            foreach (var video in engine.GetYtTasksSnapshot())
            {
                if (video.Status == "downloading" || video.Status == "processing")
                {
                    reason = "Active video download detected.";
                    return true;
                }
            }
            return false;
        }

        private void BackgroundLoop()
        {
            // Keep startup light, then check often enough to notice a release
            // published shortly after the previous check.
            // UI starts immediately; engine health is checked on this background thread.
            Thread.Sleep(3000);
            if (isRunning)
                CachedYtDlpVersion = GetYtDlpVersion();

            while (isRunning)
            {
                try
                {
                    if (!isRunning) break;
                    DateTime lastCheckUtc = DateTime.MinValue;
                    bool hasLastCheck = DateTime.TryParse(engine.LastUpdateCheck,
                        CultureInfo.InvariantCulture,
                        DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                        out lastCheckUtc);
                    bool checkDue = !hasLastCheck || lastCheckUtc > DateTime.UtcNow ||
                        DateTime.UtcNow - lastCheckUtc >= TimeSpan.FromMinutes(30);

                    if (checkDue)
                    {
                        if (engine.AutoUpdateEngines)
                        {
                            var res = UpdateYtDlp(false);
                            if (res != null && res.updated)
                            {
                                CachedYtDlpVersion = res.latestVersion;
                                if (engine.NotifyOnUpdate && onNotification != null)
                                    onNotification("yt-dlp auto-updated to " + res.latestVersion);
                            }
                        }

                        if (engine.AutoUpdateApp)
                        {
                            var appRes = CheckAppUpdate();
                            if (appRes != null && appRes.hasUpdate)
                            {
                                AppUpdateAvailable = true;
                                LatestAppVersion = appRes.latestVersion;
                                AppReleaseUrl = appRes.releaseUrl;
                                AppReleaseNotes = appRes.releaseNotes;
                                AppDownloadUrl = appRes.downloadUrl;

                                if (engine.NotifyOnUpdate && onNotification != null &&
                                    lastAutoUpdateNoticeVersion != appRes.latestVersion)
                                {
                                    lastAutoUpdateNoticeVersion = appRes.latestVersion;
                                    onNotification("FastDownloader " + appRes.latestVersion +
                                        " found. It will install automatically when downloads are idle.");
                                }
                            }
                        }

                        if (engine.AutoUpdateEngines || engine.AutoUpdateApp)
                        {
                            engine.LastUpdateCheck = DateTime.UtcNow.ToString("s") + "Z";
                            engine.SaveSettings();
                        }
                    }

                    // Auto-install only when enabled and no transfers are active.
                    // Pending updates are retried after activity ends, with a backoff
                    // after failures so an unsafe shutdown is never forced repeatedly.
                    if (engine.AutoUpdateApp && AppUpdateAvailable &&
                        DateTime.UtcNow - lastAutoUpdateAttemptUtc >= TimeSpan.FromMinutes(30))
                    {
                        string activeReason;
                        if (HasActiveDownloads(out activeReason))
                        {
                            if (engine.NotifyOnUpdate && onNotification != null &&
                                lastAutoUpdateNoticeVersion != LatestAppVersion)
                            {
                                lastAutoUpdateNoticeVersion = LatestAppVersion;
                                onNotification("FastDownloader " + LatestAppVersion +
                                    " is ready. Installation is waiting for active downloads to finish.");
                            }
                        }
                        else
                        {
                            lastAutoUpdateAttemptUtc = DateTime.UtcNow;
                            string autoUpdateMessage;
                            if (QueueAppUpdate(out autoUpdateMessage) &&
                                engine.NotifyOnUpdate && onNotification != null)
                                onNotification("Installing FastDownloader " + LatestAppVersion + " automatically.");
                        }
                    }
                }
                catch (Exception ex)
                {
                    try { WriteInstallStatus("check-failed", "Automatic update check failed: " + ex.Message); } catch { }
                }

                int waitMinutes = engine.AutoUpdateApp && AppUpdateAvailable ? 5 : 30;
                for (int m = 0; m < waitMinutes && isRunning; m++)
                    Thread.Sleep(60000);
            }
        }

        public string GetYtDlpVersion()
        {
            try
            {
                string ytExe = Path.Combine(engine.AppDir, "bin", "yt-dlp.exe");
                if (!File.Exists(ytExe)) ytExe = Path.Combine(engine.AppDir, "yt-dlp.exe");
                if (!File.Exists(ytExe)) return "Not Installed";

                ProcessStartInfo psi = new ProcessStartInfo
                {
                    FileName = ytExe,
                    Arguments = "--version",
                    CreateNoWindow = true,
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                };
                using (Process p = Process.Start(psi))
                {
                    if (!p.WaitForExit(6000))
                    {
                        try { p.Kill(); } catch { }
                        return "Unknown";
                    }
                    string output = p.StandardOutput.ReadToEnd().Trim();
                    if (p.ExitCode == 0 && !string.IsNullOrEmpty(output)) return output;
                }
            }
            catch { }
            return "Unknown";
        }

        public void RefreshInstalledEngineVersions()
        {
            CachedYtDlpVersion = GetYtDlpVersion();
            CachedAria2Version = GetAria2Version();
        }

        public string GetAria2Version()
        {
            try
            {
                string ariaExe = Path.Combine(engine.AppDir, "bin", "aria2c.exe");
                if (!File.Exists(ariaExe)) ariaExe = Path.Combine(engine.AppDir, "aria2c.exe");
                if (!File.Exists(ariaExe)) return "Not Installed";

                ProcessStartInfo psi = new ProcessStartInfo
                {
                    FileName = ariaExe,
                    Arguments = "-v",
                    CreateNoWindow = true,
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                };
                using (Process p = Process.Start(psi))
                {
                    string output = p.StandardOutput.ReadToEnd();
                    p.WaitForExit(4000);
                    Match m = Regex.Match(output, @"aria2 version\s+([0-9\.]+)");
                    if (m.Success) return m.Groups[1].Value;
                }
            }
            catch { }
            return "Unknown";
        }

        public class UpdateCheckResult
        {
            public bool hasUpdate;
            public string currentVersion;
            public string latestVersion;
            public string downloadUrl;
            public string releaseNotes;
            public string releaseUrl;
            public string message;
        }

        public class EngineUpdateResult
        {
            public bool ok;
            public bool updated;
            public string engine;
            public string currentVersion;
            public string latestVersion;
            public string message;
            public List<string> logs = new List<string>();
        }

        public UpdateCheckResult CheckAppUpdate()
        {
            var result = new UpdateCheckResult
            {
                hasUpdate = false,
                currentVersion = CurrentAppVersion,
                latestVersion = CurrentAppVersion,
                releaseUrl = "https://github.com/" + GitHubRepoOwner + "/" + GitHubRepoName + "/releases"
            };

            try
            {
                string apiUrl = "https://api.github.com/repos/" + GitHubRepoOwner + "/" + GitHubRepoName + "/releases?per_page=30";
                using (WebClient wc = new WebClient())
                {
                    wc.Headers["User-Agent"] = "FastDownloader-App/" + CurrentAppVersion;
                    wc.Headers["Accept"] = "application/vnd.github.v3+json";
                    string json = wc.DownloadString(apiUrl);
                    Dictionary<string, object> dict = null;
                    try
                    {
                        object parsed = JsonHelper.DeserializeObject(json);
                        dict = SelectWindowsRelease(parsed);
                    }
                    catch { }

                    if (dict != null && dict.ContainsKey("tag_name"))
                    {
                        string tag = dict["tag_name"].ToString().Trim();
                        result.latestVersion = tag.TrimStart('v', 'V');
                        if (dict.ContainsKey("body") && dict["body"] != null) result.releaseNotes = dict["body"].ToString();
                        if (dict.ContainsKey("html_url") && dict["html_url"] != null) result.releaseUrl = dict["html_url"].ToString();

                        if (dict.ContainsKey("assets"))
                        {
                            var assets = dict["assets"] as System.Collections.IEnumerable;
                            if (assets != null)
                            {
                                foreach (var aObj in assets)
                                {
                                    var asset = aObj as Dictionary<string, object>;
                                    if (asset != null && asset.ContainsKey("name") && asset.ContainsKey("browser_download_url"))
                                    {
                                        string aName = asset["name"].ToString();
                                        if (string.Equals(aName, "FastDownloader.exe", StringComparison.OrdinalIgnoreCase))
                                        {
                                            result.downloadUrl = asset["browser_download_url"].ToString();
                                            break;
                                        }
                                        else if (aName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && string.IsNullOrEmpty(result.downloadUrl))
                                        {
                                            result.downloadUrl = asset["browser_download_url"].ToString();
                                        }
                                    }
                                }
                            }
                        }

                        Version cur = ParseVersionSafe(CurrentAppVersion);
                        Version lat = ParseVersionSafe(result.latestVersion);
                        if (lat > cur)
                        {
                            result.hasUpdate = true;
                            result.message = "New version " + result.latestVersion + " available!";
                            AppUpdateAvailable = true;
                            LatestAppVersion = result.latestVersion;
                            AppReleaseUrl = result.releaseUrl;
                            AppReleaseNotes = result.releaseNotes;
                            AppDownloadUrl = result.downloadUrl;
                        }
                        else
                        {
                            result.message = "FastDownloader Pro is up to date (" + CurrentAppVersion + ").";
                            AppUpdateAvailable = false;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                result.message = "Failed to query app releases: " + ex.Message;
            }

            return result;
        }

        private static Dictionary<string, object> SelectWindowsRelease(object parsed)
        {
            var entries = parsed as System.Collections.IEnumerable;
            if (entries == null) return null;
            Dictionary<string, object> best = null;
            Version bestVersion = new Version(0, 0, 0);
            foreach (object item in entries)
            {
                var release = item as Dictionary<string, object>;
                if (release == null || !release.ContainsKey("tag_name") ||
                    !release.ContainsKey("assets") ||
                    (release.ContainsKey("draft") && Convert.ToBoolean(release["draft"])) ||
                    (release.ContainsKey("prerelease") && Convert.ToBoolean(release["prerelease"]))) continue;
                string tag = Convert.ToString(release["tag_name"]);
                if (!Regex.IsMatch(tag, @"^v[0-9]+\.[0-9]+\.[0-9]+$")) continue;
                Version version;
                if (!Version.TryParse(tag.Substring(1), out version) || version <= bestVersion) continue;
                var assets = release["assets"] as System.Collections.IEnumerable;
                if (assets == null) continue;
                var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (object asset in assets)
                {
                    var info = asset as Dictionary<string, object>;
                    if (info != null && info.ContainsKey("name")) names.Add(Convert.ToString(info["name"]));
                }
                if (!names.Contains("FastDownloader.exe") || !names.Contains("fast-downloader-extension.zip") || !names.Contains("fast-downloader-ui.zip")) continue;
                best = release;
                bestVersion = version;
            }
            return best;
        }

        private static Version ParseVersionSafe(string ver)
        {
            try
            {
                if (string.IsNullOrEmpty(ver)) return new Version(0, 0, 0);
                ver = ver.Trim().TrimStart('v', 'V');
                int dash = ver.IndexOf('-');
                if (dash >= 0) ver = ver.Substring(0, dash);
                string[] parts = ver.Split('.');
                int maj = parts.Length > 0 ? int.Parse(parts[0]) : 0;
                int min = parts.Length > 1 ? int.Parse(parts[1]) : 0;
                int bld = parts.Length > 2 ? int.Parse(parts[2]) : 0;
                return new Version(maj, min, bld);
            }
            catch { return new Version(0, 0, 0); }
        }

        // All update requests (UI, background, failed extractor) share one
        // serialized, checksum-verified pipeline. Never run yt-dlp -U on the
        // active binary and never delete its executable during a transfer.
        public string GetPreferredYtDlpExecutable()
        {
            // Reading the last verified executable must never block while an
            // update is downloading (e.g. on a slow/mobile connection).
            string candidate = verifiedYtDlpStagedPath;
            if (!string.IsNullOrEmpty(candidate) && File.Exists(candidate))
                return candidate;
            string installed = Path.Combine(engine.AppDir, "bin", "yt-dlp.exe");
            if (!File.Exists(installed)) installed = Path.Combine(engine.AppDir, "yt-dlp.exe");
            return File.Exists(installed) ? installed : null;
        }

        private bool HasLiveYtDlpProcess()
        {
            foreach (YtTaskInfo task in engine.GetYtTasksSnapshot())
            {
                try
                {
                    if (task.Process != null && !task.Process.HasExited)
                        return true;
                }
                catch { }
            }
            return false;
        }

        private bool PromotePreparedWhenIdleCore()
        {
            if (string.IsNullOrEmpty(verifiedYtDlpStagedPath) ||
                !File.Exists(verifiedYtDlpStagedPath) || HasLiveYtDlpProcess()) return false;
            string binDir = Path.Combine(engine.AppDir, "bin");
            Directory.CreateDirectory(binDir);
            string target = Path.Combine(binDir, "yt-dlp.exe");
            string backup = Path.Combine(binDir, "yt-dlp.previous.exe");
            bool promoted = false;
            try
            {
                if (File.Exists(target))
                    File.Replace(verifiedYtDlpStagedPath, target, backup, true);
                else
                    File.Move(verifiedYtDlpStagedPath, target);
                promoted = true;
                // Verify the promoted executable; if invalid, restore the old one.
                string installedVersion = ReadYtDlpVersionAtPath(target);
                if (string.IsNullOrEmpty(installedVersion) ||
                    ParseVersionSafe(installedVersion) < ParseVersionSafe(verifiedYtDlpStagedVersion))
                    throw new IOException("Promoted extractor failed version verification.");
                CachedYtDlpVersion = installedVersion;
                verifiedYtDlpStagedPath = null;
                verifiedYtDlpStagedVersion = null;
                return true;
            }
            catch
            {
                // Only rollback if THIS attempt had already moved the new binary.
                // An old backup must never replace a healthy target on a lock error.
                if (promoted)
                {
                    if (File.Exists(backup))
                    {
                        try
                        {
                            if (File.Exists(target)) File.Replace(backup, target, null);
                            else File.Move(backup, target);
                        }
                        catch { /* Preserve backup for manual recovery. */ }
                    }
                    verifiedYtDlpStagedPath = null;
                    verifiedYtDlpStagedVersion = null;
                }
                return false;
            }
        }

        // Called only after the user accepts the ~196 MB repair download.
        // No network usage for FFmpeg repair during normal startup/downloads.
        public EngineUpdateResult RepairFfmpeg(Action<string> notify)
        {
            lock (ffmpegRepairLock)
            {
                var result = new EngineUpdateResult { engine = "ffmpeg", ok = false };
                string tempZip = null;
                string stagedExe = null;
                try
                {
                    if (!string.IsNullOrEmpty(engine.ResolveFfmpegLocation()))
                    {
                        result.ok = true; result.message = "FFmpeg already installed.";
                        return result;
                    }
                    string targetDir = Path.Combine(engine.AppDir, "bin");
                    Directory.CreateDirectory(targetDir);
                    string dest = Path.Combine(targetDir, "ffmpeg.exe");
                    tempZip = Path.Combine(targetDir, "ffmpeg.repair.zip");
                    stagedExe = Path.Combine(targetDir, "ffmpeg.repair.exe");
                    using (var wc = new BoundedOfficialWebClient())
                    {
                        wc.Headers["User-Agent"] = "FastDownloader-App/" + CurrentAppVersion;
                        wc.Headers["Accept"] = "application/vnd.github+json";
                        var release = JsonHelper.ParseDict(wc.DownloadString(
                            "https://api.github.com/repos/yt-dlp/FFmpeg-Builds/releases/tags/latest"));
                        string digest = null, url = null;
                        object raw;
                        if (release == null || !release.TryGetValue("assets", out raw))
                            throw new IOException("Official FFmpeg release manifest missing.");
                        var assets = raw as System.Collections.IEnumerable;
                        if (assets == null) throw new IOException("FFmpeg release list invalid.");
                        foreach (object entry in assets)
                        {
                            var item = entry as Dictionary<string, object>;
                            if (item == null || !item.ContainsKey("name") ||
                                !string.Equals(Convert.ToString(item["name"]),
                                "ffmpeg-master-latest-win64-gpl.zip", StringComparison.Ordinal)) continue;
                            url = Convert.ToString(item["browser_download_url"]);
                            string rawDigest = item.ContainsKey("digest") ?
                                Convert.ToString(item["digest"]) : "";
                            if (Regex.IsMatch(rawDigest ?? "", @"^sha256:[a-fA-F0-9]{64}$"))
                                digest = rawDigest.Substring(7).ToLowerInvariant();
                            break;
                        }
                        if (string.IsNullOrEmpty(url) || string.IsNullOrEmpty(digest) ||
                            !url.StartsWith("https://github.com/yt-dlp/FFmpeg-Builds/releases/download/",
                                StringComparison.Ordinal))
                            throw new IOException("Cannot authenticate official FFmpeg archive.");
                        if (notify != null) notify("Downloading official FFmpeg (about 196 MB)...");
                        wc.DownloadFile(url, tempZip);
                        if (new FileInfo(tempZip).Length < 100000 ||
                            !string.Equals(Sha256File(tempZip), digest, StringComparison.OrdinalIgnoreCase))
                            throw new IOException("FFmpeg archive failed SHA-256 verification.");
                    }
                    if (notify != null) notify("Extracting verified FFmpeg...");
                    using (var archive = ZipFile.OpenRead(tempZip))
                    {
                        ZipArchiveEntry executable = null;
                        foreach (var entry in archive.Entries)
                            if (string.Equals(entry.Name, "ffmpeg.exe",
                                StringComparison.OrdinalIgnoreCase)) { executable = entry; break; }
                        if (executable == null || executable.Length < 100000)
                            throw new IOException("FFmpeg executable missing in verified archive.");
                        if (File.Exists(stagedExe)) File.Delete(stagedExe);
                        using (var input = executable.Open())
                        using (var output = new FileStream(stagedExe, FileMode.CreateNew,
                            FileAccess.Write, FileShare.None))
                            input.CopyTo(output);
                    }
                    // Static FFmpeg build must execute successfully before promotion.
                    using (var proc = Process.Start(new ProcessStartInfo {
                        FileName = stagedExe, Arguments = "-version",
                        UseShellExecute = false, CreateNoWindow = true,
                        RedirectStandardOutput = true
                    }))
                    {
                        if (proc == null) throw new IOException("FFmpeg could not start.");
                        if (!proc.WaitForExit(20000))
                        {
                            try { proc.Kill(); } catch { }
                            throw new IOException("FFmpeg verification timed out.");
                        }
                        string header = proc.StandardOutput.ReadLine();
                        if (proc.ExitCode != 0 || !((header ?? "").StartsWith("ffmpeg version")))
                            throw new IOException("FFmpeg verification failed.");
                    }
                    if (File.Exists(dest))
                        File.Replace(stagedExe, dest, dest + ".previous", true);
                    else
                        File.Move(stagedExe, dest);
                    result.ok = true; result.updated = true;
                    result.message = "FFmpeg installed and verified. You can retry HD downloads.";
                    if (notify != null) notify(result.message);
                }
                catch (Exception ex)
                {
                    result.message = "FFmpeg repair failed: " + ex.Message;
                    if (notify != null) notify(result.message);
                }
                finally
                {
                    // Only repair-owned temporary files, never user downloads.
                    try { if (!string.IsNullOrEmpty(tempZip) && File.Exists(tempZip)) File.Delete(tempZip); } catch { }
                    try { if (!string.IsNullOrEmpty(stagedExe) && File.Exists(stagedExe)) File.Delete(stagedExe); } catch { }
                }
                return result;
            }
        }

        public void PromotePreparedWhenIdle()
        {
            lock (ytDlpUpdateLock) PromotePreparedWhenIdleCore();
        }

        private static string ReadYtDlpVersionAtPath(string executable)
        {
            if (string.IsNullOrEmpty(executable) || !File.Exists(executable)) return null;
            try
            {
                var psi = new ProcessStartInfo {
                    FileName = executable, Arguments = "--version",
                    UseShellExecute = false, CreateNoWindow = true,
                    RedirectStandardOutput = true, RedirectStandardError = false
                };
                using (Process p = Process.Start(psi))
                {
                    if (p == null) return null;
                    // Wait with a deadline BEFORE reading, so a frozen child cannot
                    // block forever on a missing stdout newline.
                    if (!p.WaitForExit(15000))
                    {
                        try { p.Kill(); } catch { }
                        return null;
                    }
                    string output = p.StandardOutput.ReadLine();
                    if (p.ExitCode != 0 || !Regex.IsMatch(output ?? "", @"^\d{4}\.\d{1,2}\.\d{1,2}"))
                        return null;
                    return output.Trim();
                }
            }
            catch { return null; }
        }

        private sealed class BoundedOfficialWebClient : WebClient
        {
            protected override WebRequest GetWebRequest(Uri address)
            {
                if (address.Scheme != Uri.UriSchemeHttps)
                    throw new InvalidOperationException("Official update must use HTTPS.");
                WebRequest req = base.GetWebRequest(address);
                req.Timeout = 30000;
                HttpWebRequest http = req as HttpWebRequest;
                if (http != null) http.ReadWriteTimeout = 30000;
                return req;
            }
        }

        private static string GetOfficialReleaseDigest(Dictionary<string, object> release)
        {
            object assetsObj;
            if (release == null || !release.TryGetValue("assets", out assetsObj)) return null;
            System.Collections.IEnumerable assets = assetsObj as System.Collections.IEnumerable;
            if (assets == null) return null;
            foreach (object entry in assets)
            {
                var item = entry as Dictionary<string, object>;
                if (item == null || !item.ContainsKey("name") ||
                    !string.Equals(Convert.ToString(item["name"]), "yt-dlp.exe",
                        StringComparison.Ordinal)) continue;
                string digest = item.ContainsKey("digest") ? Convert.ToString(item["digest"]) : "";
                if (Regex.IsMatch(digest ?? "", @"^sha256:[a-fA-F0-9]{64}$"))
                    return digest.Substring("sha256:".Length).ToLowerInvariant();
            }
            return null;
        }

        private static string Sha256File(string path)
        {
            using (var sha = SHA256.Create())
            using (var stream = File.OpenRead(path))
                return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
        }

        public EngineUpdateResult UpdateYtDlp(bool force)
        {
            lock (ytDlpUpdateLock)
            {
                var result = new EngineUpdateResult {
                    engine = "yt-dlp", ok = false,
                    currentVersion = CachedYtDlpVersion == "Not checked" ?
                        GetYtDlpVersion() : CachedYtDlpVersion
                };
                try
                {
                    if (PromotePreparedWhenIdleCore())
                        result.currentVersion = CachedYtDlpVersion;
                    CheckYtDlpUpstream(force);
                    if (string.IsNullOrEmpty(latestYtDlpUpstream))
                    {
                        result.message = "Could not verify official extractor release. Existing engine kept.";
                        return result;
                    }
                    result.latestVersion = latestYtDlpUpstream;
                    string preferred = !string.IsNullOrEmpty(verifiedYtDlpStagedVersion) ?
                        verifiedYtDlpStagedVersion : result.currentVersion;
                    if (ParseVersionSafe(latestYtDlpUpstream) <= ParseVersionSafe(preferred))
                    {
                        result.ok = true;
                        result.updated = false;
                        result.message = "Video extractor up to date (" + preferred + ").";
                        return result;
                    }
                    return UpdateYtDlpInternal();
                }
                catch (Exception ex)
                {
                    result.message = "Extractor update failed; existing engine preserved: " + ex.Message;
                    return result;
                }
            }
        }

        private EngineUpdateResult UpdateYtDlpInternal()
        {
            IsYtDlpUpdating = true;
            var res = new EngineUpdateResult {
                engine = "yt-dlp", currentVersion = CachedYtDlpVersion,
                latestVersion = latestYtDlpUpstream
            };
            string stage = null;
            try
            {
                var wc = new BoundedOfficialWebClient();
                using (wc)
                {
                    wc.Headers["User-Agent"] = "FastDownloader-App/" + CurrentAppVersion;
                    wc.Headers["Accept"] = "application/vnd.github+json";
                    var release = JsonHelper.ParseDict(
                        wc.DownloadString("https://api.github.com/repos/yt-dlp/yt-dlp/releases/latest"));
                    string tag = release != null && release.ContainsKey("tag_name") ?
                        Convert.ToString(release["tag_name"]) : "";
                    if (!Regex.IsMatch(tag ?? "", @"^\d{4}\.\d{1,2}\.\d{1,2}$"))
                        throw new IOException("Unexpected upstream version tag.");
                    string digest = GetOfficialReleaseDigest(release);
                    if (string.IsNullOrEmpty(digest))
                        throw new IOException("Official yt-dlp.exe SHA-256 digest was unavailable.");
                    res.latestVersion = tag;
                    if (ParseVersionSafe(tag) <= ParseVersionSafe(res.currentVersion))
                    {
                        res.ok = true; res.updated = false;
                        res.message = "Extractor already up to date.";
                        return res;
                    }
                    string binDir = Path.Combine(engine.AppDir, "bin");
                    Directory.CreateDirectory(binDir);
                    stage = Path.Combine(binDir, "yt-dlp.staged-" + tag + ".exe");
                    string url = "https://github.com/yt-dlp/yt-dlp/releases/download/" + tag + "/yt-dlp.exe";
                    bool cached = File.Exists(stage) && new FileInfo(stage).Length > 100000 &&
                        string.Equals(Sha256File(stage), digest, StringComparison.OrdinalIgnoreCase);
                    if (!cached)
                    {
                        string downloading = stage + ".partial";
                        try
                        {
                            if (File.Exists(downloading)) File.Delete(downloading);
                            res.logs.Add("Downloading official yt-dlp to verified staging area.");
                            wc.DownloadFile(url, downloading);
                            if (new FileInfo(downloading).Length < 100000 ||
                                new FileInfo(downloading).Length > 100000000 ||
                                !string.Equals(Sha256File(downloading), digest, StringComparison.OrdinalIgnoreCase))
                                throw new IOException("Official yt-dlp SHA-256 verification failed.");
                            if (File.Exists(stage)) File.Delete(stage);
                            File.Move(downloading, stage);
                        }
                        finally { try { if (File.Exists(downloading)) File.Delete(downloading); } catch { } }
                    }
                    else res.logs.Add("Reused a previously verified staged engine; no repeat download.");
                    string stagedVersion = ReadYtDlpVersionAtPath(stage);
                    if (!string.Equals(stagedVersion, tag, StringComparison.Ordinal))
                        throw new IOException("Staged extractor version verification failed.");
                    verifiedYtDlpStagedPath = stage;
                    verifiedYtDlpStagedVersion = stagedVersion;
                    stage = null; // Owned by the verified-stage state now.
                    bool installed = PromotePreparedWhenIdleCore();
                    res.ok = true; res.updated = true;
                    res.message = installed ? "Verified extractor installed (" + stagedVersion + ")." :
                        "Verified extractor ready for transfers; installation will complete when idle.";
                    res.logs.Add(res.message);
                    CachedYtDlpVersion = stagedVersion;
                    latestYtDlpUpstream = stagedVersion;
                }
            }
            catch (Exception ex)
            {
                res.ok = false;
                res.message = "Safe extractor update failed. Original version kept: " + ex.Message;
                res.logs.Add(res.message);
            }
            finally
            {
                if (!string.IsNullOrEmpty(stage))
                    try { if (File.Exists(stage)) File.Delete(stage); } catch { }
                IsYtDlpUpdating = false;
            }
            return res;
        }

        public EngineUpdateResult CheckAria2()
        {
            var res = new EngineUpdateResult
            {
                engine = "aria2",
                currentVersion = GetAria2Version(),
                latestVersion = "1.37.0",
                ok = true,
                updated = false,
                message = "Installed aria2 version: " + GetAria2Version() + ". Use the official engine tools for upgrades."
            };
            res.logs.Add("[" + DateTime.Now.ToString("HH:mm:ss") + "] aria2c version: " + res.currentVersion);
            res.logs.Add("[" + DateTime.Now.ToString("HH:mm:ss") + "] Checked local aria2 version.");
            return res;
        }

        private int updateInProgress = 0;

        private static Dictionary<string, string> GetReleaseAssetHashes(string tag)
        {
            string releaseApi = "https://api.github.com/repos/" + GitHubRepoOwner + "/" + GitHubRepoName + "/releases/tags/" + tag;
            Dictionary<string, object> release;
            using (WebClient wc = new WebClient())
            {
                wc.Headers["User-Agent"] = "FastDownloader-App/" + CurrentAppVersion;
                wc.Headers["Accept"] = "application/vnd.github+json";
                release = JsonHelper.ParseDict(wc.DownloadString(releaseApi));
            }
            if (release == null || !release.ContainsKey("assets"))
                throw new InvalidOperationException("Release assets could not be verified.");

            var expected = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            System.Collections.IEnumerable entries = release["assets"] as System.Collections.IEnumerable;
            if (entries == null) throw new InvalidOperationException("Release manifest is invalid.");
            foreach (object item in entries)
            {
                Dictionary<string, object> asset = item as Dictionary<string, object>;
                if (asset == null || !asset.ContainsKey("name") || !asset.ContainsKey("digest")) continue;
                string name = Convert.ToString(asset["name"]);
                string digest = Convert.ToString(asset["digest"]);
                if (!string.IsNullOrEmpty(digest) && digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase))
                    expected[name] = digest.Substring(7).Trim();
            }

            return expected;
        }

        private static Dictionary<string, string> ReadInstalledAssetHashes()
        {
            var hashes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FastDownloader", "installed-assets.json");
                if (!File.Exists(path)) return hashes;
                Dictionary<string, object> state = JsonHelper.ParseDict(File.ReadAllText(path));
                if (state == null || !state.ContainsKey("files")) return hashes;
                Dictionary<string, object> files = state["files"] as Dictionary<string, object>;
                if (files == null) return hashes;
                foreach (var item in files)
                {
                    string digest = Convert.ToString(item.Value);
                    if (!string.IsNullOrWhiteSpace(digest)) hashes[item.Key] = digest;
                }
            }
            catch { }
            return hashes;
        }

        private static Dictionary<string, string> ReadInstalledTreeHashes()
        {
            var hashes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FastDownloader", "installed-assets.json");
                if (!File.Exists(path)) return hashes;
                Dictionary<string, object> state = JsonHelper.ParseDict(File.ReadAllText(path));
                if (state == null || !state.ContainsKey("installedTrees")) return hashes;
                Dictionary<string, object> trees = state["installedTrees"] as Dictionary<string, object>;
                if (trees == null) return hashes;
                foreach (var item in trees)
                {
                    string digest = Convert.ToString(item.Value);
                    if (!string.IsNullOrWhiteSpace(digest)) hashes[item.Key] = digest;
                }
            }
            catch { }
            return hashes;
        }

        private static string ComputeDirectoryHash(string directory)
        {
            if (!Directory.Exists(directory)) return "";
            try
            {
                var files = Directory.GetFiles(directory, "*", SearchOption.AllDirectories);
                Array.Sort(files, StringComparer.OrdinalIgnoreCase);
                var material = new StringBuilder();
                foreach (string file in files)
                {
                    string relative = file.Substring(directory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Length)
                        .TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Replace('\\', '/');
                    string digest;
                    using (SHA256 sha = SHA256.Create())
                    using (FileStream stream = File.OpenRead(file))
                        digest = BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "");
                    material.Append(relative).Append('\0').Append(digest).Append('\n');
                }
                using (SHA256 sha = SHA256.Create())
                    return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(material.ToString()))).Replace("-", "");
            }
            catch { return ""; }
        }

        private static void VerifyReleaseHashes(Dictionary<string, string> expected, Dictionary<string, string> files)
        {
            if (expected == null) throw new InvalidOperationException("Release asset fingerprints are missing.");

            foreach (var file in files)
            {
                if (!expected.ContainsKey(file.Key))
                    throw new InvalidOperationException("SHA-256 checksum is missing for " + file.Key);
                string actual;
                using (System.Security.Cryptography.SHA256 sha = System.Security.Cryptography.SHA256.Create())
                using (FileStream stream = File.OpenRead(file.Value))
                    actual = BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "");
                if (!actual.Equals(expected[file.Key], StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("SHA-256 checksum mismatch: " + file.Key);
            }
        }

        private bool ApplyAppUpdate(out string msg)
        {
            msg = "";
            if (Interlocked.CompareExchange(ref updateInProgress, 1, 0) != 0)
            {
                msg = "An update is already in progress.";
                return false;
            }

            bool updaterStarted = false;
            try
            {
                UpdateCheckResult check = CheckAppUpdate();
                if (check == null || !check.hasUpdate)
                {
                    msg = "No newer official update is available.";
                    return false;
                }
                string version = check.latestVersion;
                WriteInstallStatus("downloading", "Downloading official release assets", version, 0);
                Version parsedVersion = ParseVersionSafe(version);
                if (parsedVersion <= ParseVersionSafe(CurrentAppVersion))
                    throw new InvalidOperationException("Update version must be newer than the installed version.");

                string tag = "v" + parsedVersion.ToString(3);
                string releaseBase = "https://github.com/" + GitHubRepoOwner + "/" + GitHubRepoName + "/releases/download/" + tag + "/";
                string tempDir = Path.Combine(Path.GetTempPath(), "FastDownloader_Update_" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(tempDir);
                Dictionary<string, string> releaseHashes = GetReleaseAssetHashes(tag);
                Dictionary<string, string> installedHashes = ReadInstalledAssetHashes();
                Dictionary<string, string> installedTrees = ReadInstalledTreeHashes();
                string appDirectory = Path.GetDirectoryName(Process.GetCurrentProcess().MainModule.FileName);
                string currentExtensionTree = ComputeDirectoryHash(Path.Combine(appDirectory, "extension"));
                string currentUiTree = ComputeDirectoryHash(Path.Combine(appDirectory, "ui"));

                var packages = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    { "FastDownloader.exe", Path.Combine(tempDir, "FastDownloader.exe") }
                };
                bool downloadExtension = !installedHashes.ContainsKey("fast-downloader-extension.zip") ||
                    !releaseHashes.ContainsKey("fast-downloader-extension.zip") ||
                    !installedTrees.ContainsKey("extension") || !string.Equals(installedTrees["extension"], currentExtensionTree, StringComparison.OrdinalIgnoreCase) ||
                    !string.Equals(installedHashes["fast-downloader-extension.zip"], releaseHashes["fast-downloader-extension.zip"], StringComparison.OrdinalIgnoreCase);
                bool downloadUi = !installedHashes.ContainsKey("fast-downloader-ui.zip") ||
                    !releaseHashes.ContainsKey("fast-downloader-ui.zip") ||
                    !installedTrees.ContainsKey("ui") || !string.Equals(installedTrees["ui"], currentUiTree, StringComparison.OrdinalIgnoreCase) ||
                    !string.Equals(installedHashes["fast-downloader-ui.zip"], releaseHashes["fast-downloader-ui.zip"], StringComparison.OrdinalIgnoreCase);
                if (downloadExtension) packages.Add("fast-downloader-extension.zip", Path.Combine(tempDir, "extension.zip"));
                if (downloadUi) packages.Add("fast-downloader-ui.zip", Path.Combine(tempDir, "ui.zip"));
                int index = 0;
                foreach (var package in packages)
                {
                    DownloadAssetWithResume(releaseBase + package.Key, package.Value, version, index, packages.Count);
                    index++;
                }
                WriteInstallStatus("verifying", "Verifying SHA-256 checksums for changed update files", version, 100);
                VerifyReleaseHashes(releaseHashes, packages);

                // Never terminate an active file/video transfer for an app update.
                // Paused and completed tasks can safely survive the restart.
                var runningFileTasks = engine.GetActiveAriaTasks();
                if (runningFileTasks != null && runningFileTasks.Count > 0)
                    throw new InvalidOperationException("Active file downloads detected. Pause or finish them before updating the app.");
                foreach (var video in engine.GetYtTasksSnapshot())
                {
                    if (video.Status == "downloading" || video.Status == "processing")
                        throw new InvalidOperationException("Active video download detected. Pause or finish it before updating the app.");
                }

                WriteInstallStatus("verified", "All assets verified. Preparing safe restart", version, 100);

                string scriptPath = Path.Combine(tempDir, "apply-update.ps1");
                string assetStateFile = Path.Combine(tempDir, "installed-assets.json");
                var assetState = new Dictionary<string, object> {
                    { "version", version },
                    { "files", releaseHashes }
                };
                File.WriteAllText(assetStateFile, JsonHelper.Serialize(assetState), new UTF8Encoding(false));
                using (Stream resource = Assembly.GetExecutingAssembly().GetManifestResourceStream("FastDownloader.updater.ps1"))
                {
                    if (resource == null) throw new InvalidOperationException("Embedded update helper is missing.");
                    using (StreamReader reader = new StreamReader(resource, Encoding.UTF8))
                        File.WriteAllText(scriptPath, reader.ReadToEnd(), new UTF8Encoding(false));
                }

                string currentExe = Process.GetCurrentProcess().MainModule.FileName;
                string statusFile = InstallStatusFile;
                ProcessStartInfo psi = new ProcessStartInfo
                {
                    FileName = "powershell.exe",
                    Arguments = "-NoProfile -NonInteractive -ExecutionPolicy Bypass -WindowStyle Hidden -File \"" + scriptPath +
                        "\" -TargetPid " + Process.GetCurrentProcess().Id +
                        " -TargetExe \"" + currentExe +
                        "\" -NewExe \"" + packages["FastDownloader.exe"] +
                        "\" -ExtensionZip \"" + (downloadExtension ? packages["fast-downloader-extension.zip"] : "") +
                        "\" -UiZip \"" + (downloadUi ? packages["fast-downloader-ui.zip"] : "") +
                        "\" -ExpectedVersion \"" + version +
                        "\" -StatusFile \"" + statusFile +
                        "\" -AssetStateFile \"" + assetStateFile + "\"",
                    WorkingDirectory = tempDir,
                    CreateNoWindow = true,
                    UseShellExecute = false,
                    WindowStyle = ProcessWindowStyle.Hidden
                };

                if (stopBridgeForUpdate == null)
                    throw new InvalidOperationException("Local API bridge shutdown was not registered.");
                Process helper = Process.Start(psi);
                if (helper == null) throw new InvalidOperationException("Could not launch update helper.");
                updaterStarted = true;
                stopBridgeForUpdate();

                // Send HTTP acknowledgement before exiting. Release the singleton mutex
                // naturally on process exit; it is owned by the application thread.
                ThreadPool.QueueUserWorkItem(_ =>
                {
                    Thread.Sleep(1100);
                    try { if (engine != null) engine.StopAria2(); } catch { }
                    Environment.Exit(0);
                });

                msg = "Update " + version + " downloaded and SHA-256 verified; restart requested.";
                return true;
            }
            catch (Exception ex)
            {
                msg = "Update could not start: " + ex.Message;
                return false;
            }
            finally
            {
                if (!updaterStarted) Interlocked.Exchange(ref updateInProgress, 0);
            }
        }

        public Dictionary<string, object> GetStatusDict()
        {
            var dict = new Dictionary<string, object>();
            
            var appInfo = new Dictionary<string, object>();
            appInfo["currentVersion"] = CurrentAppVersion;
            // The updater checks both version and process identity to reject
            // replies from stale dashboard backends or unrelated port owners.
            appInfo["processId"] = Process.GetCurrentProcess().Id;
            appInfo["latestVersion"] = LatestAppVersion ?? CurrentAppVersion;
            appInfo["updateAvailable"] = AppUpdateAvailable;
            appInfo["releaseUrl"] = AppReleaseUrl ?? ("https://github.com/" + GitHubRepoOwner + "/" + GitHubRepoName + "/releases");
            appInfo["releaseNotes"] = AppReleaseNotes ?? "";
            appInfo["downloadUrl"] = AppDownloadUrl ?? "";
            dict["app"] = appInfo;
            dict["installation"] = ReadInstallStatus();

            var ytdlpInfo = new Dictionary<string, object>();
            ytdlpInfo["currentVersion"] = CachedYtDlpVersion ?? GetYtDlpVersion();
            ytdlpInfo["latestVersion"] = latestYtDlpUpstream;
            ytdlpInfo["updateAvailable"] = !string.IsNullOrEmpty(latestYtDlpUpstream) &&
                (ytdlpInfo["currentVersion"].ToString() == "Not Installed" ||
                 (ParseVersionSafe(ytdlpInfo["currentVersion"].ToString()) > new Version(0, 0, 0) &&
                  ParseVersionSafe(latestYtDlpUpstream) > ParseVersionSafe(ytdlpInfo["currentVersion"].ToString())));
            ytdlpInfo["status"] = IsYtDlpUpdating ? "updating" : "ready";
            ytdlpInfo["isUpdating"] = IsYtDlpUpdating;
            dict["ytdlp"] = ytdlpInfo;

            var ariaInfo = new Dictionary<string, object>();
            ariaInfo["currentVersion"] = CachedAria2Version ?? GetAria2Version();
            ariaInfo["latestVersion"] = "";
            ariaInfo["status"] = "ready";
            dict["aria2"] = ariaInfo;

            var settingsInfo = new Dictionary<string, object>();
            settingsInfo["autoUpdateEngines"] = engine.AutoUpdateEngines;
            settingsInfo["autoUpdateApp"] = engine.AutoUpdateApp;
            settingsInfo["notifyOnUpdate"] = engine.NotifyOnUpdate;
            settingsInfo["lastCheck"] = engine.LastUpdateCheck ?? "";
            dict["settings"] = settingsInfo;

            return dict;
        }
    }

    // Disk metrics must come from the volume containing the actual downloads folder.
    // Never guess the user's available disk space or use the system drive by default.
    public static class DownloadDiskSpace
    {
        public static Dictionary<string, object> GetStatus(string downloadsFolder)
        {
            var result = new Dictionary<string, object>();
            try
            {
                if (string.IsNullOrWhiteSpace(downloadsFolder))
                    throw new IOException("Downloads directory is not configured.");

                string folder = Path.GetFullPath(downloadsFolder);
                string root = Path.GetPathRoot(folder);
                if (string.IsNullOrEmpty(root))
                    throw new IOException("Unable to resolve downloads drive.");

                DriveInfo drive = new DriveInfo(root);
                if (!drive.IsReady)
                    throw new IOException("Downloads drive is not ready.");

                long total = drive.TotalSize;
                long available = drive.AvailableFreeSpace;
                if (total <= 0 || available < 0)
                    throw new IOException("Disk capacity information is unavailable.");

                // AvailableFreeSpace is what the current user can actually write.
                long cappedAvailable = Math.Min(available, total);
                long used = total - cappedAvailable;
                double usedPercent = Math.Max(0.0, Math.Min(100.0, 100.0 * used / total));
                result["ok"] = true;
                result["downloadsPath"] = folder;
                result["drive"] = drive.Name;
                result["totalBytes"] = total;
                result["freeBytes"] = cappedAvailable;
                result["usedBytes"] = used;
                result["usedPercent"] = Math.Round(usedPercent, 1);
            }
            catch (Exception)
            {
                // Do not show misleading hard-coded values when the drive is inaccessible.
                result["ok"] = false;
                result["error"] = "Disk information unavailable";
            }
            return result;
        }
    }

    // A user-scoped local pipe avoids sending browser credentials to arbitrary
    // listeners on the TCP dashboard port. Other users are denied by its ACL.
    internal static class NativeHandoffPipe
    {
        internal const int MaxMessageBytes = 8 * 1024 * 1024;
        internal static string Name
        {
            get { using (var identity = System.Security.Principal.WindowsIdentity.GetCurrent()) return "FluxGet.Handoff.v1." + identity.User.Value; }
        }

        internal static System.IO.Pipes.NamedPipeServerStream CreateServer()
        {
            var security = new System.IO.Pipes.PipeSecurity();
            security.SetAccessRuleProtection(true, false);
            using (var identity = System.Security.Principal.WindowsIdentity.GetCurrent())
            {
                security.AddAccessRule(new System.IO.Pipes.PipeAccessRule(
                    new System.Security.Principal.SecurityIdentifier(System.Security.Principal.WellKnownSidType.NetworkSid, null),
                    System.IO.Pipes.PipeAccessRights.FullControl, System.Security.AccessControl.AccessControlType.Deny));
                security.AddAccessRule(new System.IO.Pipes.PipeAccessRule(identity.User,
                    System.IO.Pipes.PipeAccessRights.FullControl, System.Security.AccessControl.AccessControlType.Allow));
            }
            return new System.IO.Pipes.NamedPipeServerStream(Name, System.IO.Pipes.PipeDirection.InOut, 1,
                System.IO.Pipes.PipeTransmissionMode.Byte, System.IO.Pipes.PipeOptions.Asynchronous, 4096, 4096, security);
        }

        private static void ReadExact(Stream stream, byte[] bytes, Stopwatch timer, int timeout)
        {
            int offset = 0;
            while (offset < bytes.Length)
            {
                int remaining = timeout - (int)timer.ElapsedMilliseconds;
                if (remaining <= 0) throw new TimeoutException("Native handoff read timed out.");
                var op = stream.BeginRead(bytes, offset, bytes.Length - offset, null, null);
                using (var wait = op.AsyncWaitHandle)
                {
                    if (!wait.WaitOne(remaining)) { stream.Dispose(); throw new TimeoutException("Native handoff read timed out."); }
                    int count = stream.EndRead(op);
                    if (count <= 0) throw new IOException("Incomplete native handoff message.");
                    offset += count;
                }
            }
        }

        internal static string ReadMessage(Stream stream, int timeout)
        {
            var timer = Stopwatch.StartNew();
            byte[] header = new byte[4];
            ReadExact(stream, header, timer, timeout);
            int length = BitConverter.ToInt32(header, 0);
            if (length <= 0 || length > MaxMessageBytes) throw new IOException("Invalid native handoff message length.");
            byte[] body = new byte[length];
            ReadExact(stream, body, timer, timeout);
            return new UTF8Encoding(false, true).GetString(body);
        }

        internal static void WriteMessage(Stream stream, string message, int timeout)
        {
            byte[] bytes = new UTF8Encoding(false, true).GetBytes(message);
            if (bytes.Length <= 0 || bytes.Length > MaxMessageBytes) throw new IOException("Invalid native handoff message length.");
            byte[] frame = new byte[bytes.Length + 4];
            Buffer.BlockCopy(BitConverter.GetBytes(bytes.Length), 0, frame, 0, 4);
            Buffer.BlockCopy(bytes, 0, frame, 4, bytes.Length);
            var op = stream.BeginWrite(frame, 0, frame.Length, null, null);
            using (var wait = op.AsyncWaitHandle)
            {
                if (!wait.WaitOne(timeout)) { stream.Dispose(); throw new TimeoutException("Native handoff write timed out."); }
                stream.EndWrite(op);
            }
        }

        internal static string Send(string message)
        {
            using (var client = new System.IO.Pipes.NamedPipeClientStream(".", Name,
                System.IO.Pipes.PipeDirection.InOut, System.IO.Pipes.PipeOptions.Asynchronous,
                System.Security.Principal.TokenImpersonationLevel.Identification))
            {
                client.Connect(6000);
                WriteMessage(client, message, 10000);
                return ReadMessage(client, 25000);
            }
        }
    }

    public class HttpBridgeServer
    {
        private TcpListener listener;
        private Thread serverThread;
        private volatile bool isRunning;
        private readonly object handoffLock = new object();
        private System.IO.Pipes.NamedPipeServerStream handoffPipe;
        private Thread handoffThread;
        private EngineManager engine;
        private Action<string> onNotification;
        private UpdateManager updateManager;
        private DateTime lastExtensionPing = DateTime.MinValue;
        private string lastExtensionVersion = "";
        private volatile bool forceExtensionReload = true;
        [ThreadStatic] private static string currentAllowedOrigin;

        public HttpBridgeServer(EngineManager engine, Action<string> onNotification, UpdateManager updateManager = null)
        {
            this.engine = engine;
            this.onNotification = onNotification;
            this.updateManager = updateManager;
        }

        public void Start()
        {
            try
            {
                listener = new TcpListener(IPAddress.Loopback, 6801);
                listener.Server.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                listener.Start();
                isRunning = true;
                serverThread = new Thread(ListenLoop);
                serverThread.IsBackground = true;
                serverThread.Start();
                handoffThread = new Thread(HandoffLoop) { IsBackground = true };
                handoffThread.Start();
            }
            catch (Exception ex)
            {
                try { File.WriteAllText(Path.Combine(engine.AppDir, "bridge_error.log"), ex.ToString()); } catch { }
            }
        }

        public void Stop()
        {
            isRunning = false;
            try { listener.Stop(); } catch { }
            lock (handoffLock) { if (handoffPipe != null) { handoffPipe.Dispose(); handoffPipe = null; } }
        }

        private void HandoffLoop()
        {
            while (isRunning)
            {
                try
                {
                    using (var pipe = NativeHandoffPipe.CreateServer())
                    {
                        lock (handoffLock)
                        {
                            if (!isRunning) return;
                            handoffPipe = pipe;
                        }
                        pipe.WaitForConnection();
                        string request = NativeHandoffPipe.ReadMessage(pipe, 10000);
                        string response;
                        try { response = HandleNativeIntercept(request); }
                        catch { response = "{\"ok\":false,\"error\":\"Native download handoff failed\"}"; }
                        NativeHandoffPipe.WriteMessage(pipe, response, 10000);
                    }
                }
                catch (Exception ex)
                {
                    if (isRunning) { Debug.WriteLine("Native handoff failed: " + ex.GetType().Name); Thread.Sleep(200); }
                }
                finally { lock (handoffLock) { handoffPipe = null; } }
            }
        }

        private void ListenLoop()
        {
            while (isRunning)
            {
                try
                {
                    TcpClient client = listener.AcceptTcpClient();
                    ThreadPool.QueueUserWorkItem(ProcessClient, client);
                }
                catch
                {
                    if (!isRunning) break;
                }
            }
        }

        private const int MaxBridgeHeaderBytes = 32768;
        private const int MaxBridgeBodyBytes = 8 * 1024 * 1024;

        private static string ReadBridgeLine(Stream input, ref int remaining)
        {
            var line = new StringBuilder();
            while (remaining > 0)
            {
                int value = input.ReadByte();
                if (value < 0) throw new IOException("Incomplete HTTP header.");
                remaining--;
                if (value == 13)
                {
                    if (remaining <= 0 || input.ReadByte() != 10) throw new IOException("Invalid HTTP line ending.");
                    remaining--;
                    return line.ToString();
                }
                if (value < 32 && value != 9 || value > 126) throw new IOException("Invalid HTTP header character.");
                line.Append((char)value);
            }
            throw new IOException("HTTP headers too large.");
        }

        private static string ReadBridgeBody(Stream input, int length)
        {
            if (length < 0 || length > MaxBridgeBodyBytes) throw new IOException("Invalid HTTP body size.");
            byte[] bytes = new byte[length];
            int read = 0;
            while (read < length)
            {
                int n = input.Read(bytes, read, length - read);
                if (n <= 0) throw new IOException("Incomplete HTTP body.");
                read += n;
            }
            return new UTF8Encoding(false, true).GetString(bytes);
        }

        private void ProcessClient(object obj)
        {
            TcpClient client = (TcpClient)obj;
            try
            {
                client.ReceiveTimeout = 10000;
                client.SendTimeout = 10000;
                using (NetworkStream stream = client.GetStream())
                using (BufferedStream input = new BufferedStream(stream, 8192))
                using (StreamWriter writer = new StreamWriter(stream, new UTF8Encoding(false)) { AutoFlush = true })
                {
                    int headerBudget = MaxBridgeHeaderBytes;
                    string firstLine = ReadBridgeLine(input, ref headerBudget);
                    if (string.IsNullOrEmpty(firstLine)) return;

                    string[] parts = firstLine.Split(' ');
                    string method = parts[0];
                    string rawUrl = parts.Length > 1 ? parts[1] : "/";
                    int qIdx = rawUrl.IndexOf('?');
                    string urlPath = qIdx >= 0 ? rawUrl.Substring(0, qIdx) : rawUrl;

                    int contentLength = 0;
                    string requestOrigin = "";
                    string requestHost = "";
                    string secFetchSite = "";
                    string headerLine;
                    bool hasContentLength = false;
                    bool hasTransferEncoding = false;
                    bool hasHost = false;
                    bool hasOrigin = false;
                    bool hasFetchSite = false;
                    while (!string.IsNullOrEmpty(headerLine = ReadBridgeLine(input, ref headerBudget)))
                    {
                        if (headerLine.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase))
                        {
                            if (hasContentLength || !int.TryParse(headerLine.Substring(15).Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out contentLength) || contentLength < 0)
                            {
                                SendHeaders(writer, 400, "Bad Request", "text/plain", 0);
                                return;
                            }
                            hasContentLength = true;
                        }
                        else if (headerLine.StartsWith("Transfer-Encoding:", StringComparison.OrdinalIgnoreCase))
                        {
                            hasTransferEncoding = true;
                        }
                        else if (headerLine.StartsWith("Origin:", StringComparison.OrdinalIgnoreCase))
                        {
                            if (hasOrigin) { SendHeaders(writer, 400, "Bad Request", "text/plain", 0); return; }
                            hasOrigin = true;
                            requestOrigin = headerLine.Substring(7).Trim();
                        }
                        else if (headerLine.StartsWith("Host:", StringComparison.OrdinalIgnoreCase))
                        {
                            if (hasHost) { SendHeaders(writer, 400, "Bad Request", "text/plain", 0); return; }
                            hasHost = true;
                            requestHost = headerLine.Substring(5).Trim();
                        }
                        else if (headerLine.StartsWith("Sec-Fetch-Site:", StringComparison.OrdinalIgnoreCase))
                        {
                            if (hasFetchSite) { SendHeaders(writer, 400, "Bad Request", "text/plain", 0); return; }
                            hasFetchSite = true;
                            secFetchSite = headerLine.Substring(15).Trim();
                        }
                    }

                    if (hasTransferEncoding)
                    {
                        SendHeaders(writer, 400, "Bad Request", "text/plain", 0);
                        return;
                    }
                    if (contentLength > MaxBridgeBodyBytes)
                    {
                        SendHeaders(writer, 413, "Payload Too Large", "text/plain", 0);
                        return;
                    }

                    // DNS rebinding protection: Host header must be loopback
                    bool isHostValid =
                                       requestHost.Equals("127.0.0.1:6801", StringComparison.OrdinalIgnoreCase) ||
                                       requestHost.Equals("localhost:6801", StringComparison.OrdinalIgnoreCase) ||
                                       requestHost.Equals("127.0.0.1", StringComparison.OrdinalIgnoreCase) ||
                                       requestHost.Equals("localhost", StringComparison.OrdinalIgnoreCase);

                    if (!isHostValid)
                    {
                        byte[] errBytes = Encoding.UTF8.GetBytes("{\"error\":\"Invalid Host header\"}");
                        SendHeaders(writer, 400, "Bad Request", "application/json", errBytes.Length, null);
                        writer.Write("{\"error\":\"Invalid Host header\"}");
                        writer.Flush();
                        return;
                    }

                    bool isTrustedOrigin = IsTrustedOrigin(requestOrigin);
                    string allowedOrigin = (isTrustedOrigin && !string.IsNullOrEmpty(requestOrigin)) ? requestOrigin : null;
                    currentAllowedOrigin = allowedOrigin;

                    // Defense-in-depth: reject any cross-site request unless from a trusted origin (e.g. extension)
                    if (secFetchSite.Equals("cross-site", StringComparison.OrdinalIgnoreCase) && (string.IsNullOrEmpty(requestOrigin) || !isTrustedOrigin))
                    {
                        byte[] errBytes = Encoding.UTF8.GetBytes("{\"error\":\"Cross-site requests forbidden\"}");
                        SendHeaders(writer, 403, "Forbidden", "application/json", errBytes.Length, null);
                        writer.Write("{\"error\":\"Cross-site requests forbidden\"}");
                        writer.Flush();
                        return;
                    }

                    // Handle CORS Preflight
                    if (method == "OPTIONS")
                    {
                        if (!string.IsNullOrEmpty(requestOrigin) && !isTrustedOrigin)
                        {
                            SendHeaders(writer, 403, "Forbidden", "text/plain", 0, null);
                            return;
                        }
                        SendHeaders(writer, 200, "OK", "text/plain", 0, currentAllowedOrigin);
                        return;
                    }

                    // Strict Origin check: reject all cross-origin requests from external web origins
                    if (!string.IsNullOrEmpty(requestOrigin) && !isTrustedOrigin)
                    {
                        byte[] errBytes = Encoding.UTF8.GetBytes("{\"error\":\"Origin forbidden\"}");
                        SendHeaders(writer, 403, "Forbidden", "application/json", errBytes.Length, null);
                        writer.Write("{\"error\":\"Origin forbidden\"}");
                        writer.Flush();
                        return;
                    }

                    // Content-Length counts UTF-8 bytes, not UTF-16 characters.
                    string requestBody;
                    try { requestBody = ReadBridgeBody(input, contentLength); }
                    catch (DecoderFallbackException) { SendHeaders(writer, 400, "Bad Request", "text/plain", 0); return; }
                    catch (IOException) { SendHeaders(writer, 400, "Bad Request", "text/plain", 0); return; }

                    // Dashboard theme is stored in browser localStorage but native
                    // WinForms dialogs are separate processes. Mirror it to a small
                    // per-user preference so native surfaces always match the UI.
                    if (urlPath == "/api/preferences/theme" && method == "POST")
                    {
                        bool ok = false;
                        string theme = "dark";
                        try
                        {
                            var request = JsonHelper.ParseDict(requestBody);
                            string value = request != null && request.ContainsKey("theme") ?
                                Convert.ToString(request["theme"]) : "";
                            if (value == "dark" || value == "light" || value == "zaxcore")
                            {
                                theme = NativeDialogTheme.Normalize(value);
                                NativeDialogTheme.Save(theme);
                                ok = true;
                            }
                        }
                        catch { }
                        string json = JsonHelper.Serialize(new { ok = ok, theme = theme });
                        byte[] bytes = Encoding.UTF8.GetBytes(json);
                        SendHeaders(writer, ok ? 200 : 400, ok ? "OK" : "Bad Request",
                            "application/json; charset=utf-8", bytes.Length);
                        writer.Write(json);
                        writer.Flush();
                        return;
                    }

                    if (urlPath == "/favicon.ico")
                    {
                        string favPath = Path.Combine(engine.AppDir, "ui", "favicon.ico");
                        if (!File.Exists(favPath)) favPath = Path.Combine(engine.AppDir, "app.ico");
                        if (File.Exists(favPath))
                        {
                            byte[] icoBytes = File.ReadAllBytes(favPath);
                            SendHeaders(writer, 200, "OK", "image/x-icon", icoBytes.Length);
                            writer.BaseStream.Write(icoBytes, 0, icoBytes.Length);
                            writer.BaseStream.Flush();
                            return;
                        }
                        SendHeaders(writer, 204, "No Content", "image/x-icon", 0);
                        return;
                    }

                    // 1. SERVE UI & STATIC ASSETS
                    if (urlPath == "/" || urlPath == "/index.html")
                    {
                        string uiPath = Path.Combine(engine.AppDir, "ui", "index.html");
                        if (File.Exists(uiPath))
                        {
                            byte[] htmlBytes = File.ReadAllBytes(uiPath);
                            SendHeaders(writer, 200, "OK", "text/html; charset=utf-8", htmlBytes.Length);
                            writer.BaseStream.Write(htmlBytes, 0, htmlBytes.Length);
                            writer.BaseStream.Flush();
                            return;
                        }
                    }

                    if (urlPath == "/manifest.json")
                    {
                        string mPath = Path.Combine(engine.AppDir, "ui", "manifest.json");
                        if (File.Exists(mPath))
                        {
                            byte[] mBytes = File.ReadAllBytes(mPath);
                            SendHeaders(writer, 200, "OK", "application/manifest+json; charset=utf-8", mBytes.Length);
                            writer.BaseStream.Write(mBytes, 0, mBytes.Length);
                            writer.BaseStream.Flush();
                            return;
                        }
                    }

                    if (urlPath.StartsWith("/ui/"))
                    {
                        string subFile = urlPath.Substring(4).TrimStart('/', '\\');
                        string uiBase = Path.GetFullPath(Path.Combine(engine.AppDir, "ui"));
                        string filePath = Path.GetFullPath(Path.Combine(uiBase, subFile));
                        if (!filePath.StartsWith(uiBase, StringComparison.OrdinalIgnoreCase))
                        {
                            SendHeaders(writer, 403, "Forbidden", "text/plain", 0);
                            return;
                        }
                        if (File.Exists(filePath))
                        {
                            string mime = "application/octet-stream";
                            string ext = Path.GetExtension(filePath).ToLowerInvariant();
                            if (ext == ".html" || ext == ".htm") mime = "text/html; charset=utf-8";
                            else if (ext == ".png") mime = "image/png";
                            else if (ext == ".jpg" || ext == ".jpeg") mime = "image/jpeg";
                            else if (ext == ".ico") mime = "image/x-icon";
                            else if (ext == ".css") mime = "text/css; charset=utf-8";
                            else if (ext == ".js") mime = "application/javascript; charset=utf-8";
                            else if (ext == ".svg") mime = "image/svg+xml";

                            byte[] fileBytes = File.ReadAllBytes(filePath);
                            SendHeaders(writer, 200, "OK", mime, fileBytes.Length);
                            writer.BaseStream.Write(fileBytes, 0, fileBytes.Length);
                            writer.BaseStream.Flush();
                            return;
                        }
                    }

                    // Real-time storage data for the drive that holds the downloads folder.
                    if (urlPath == "/api/storage" && method == "GET")
                    {
                        var storage = DownloadDiskSpace.GetStatus(engine.DownloadsFolder);
                        string storageJson = JsonHelper.Serialize(storage);
                        byte[] storageBytes = Encoding.UTF8.GetBytes(storageJson);
                        SendHeaders(writer, 200, "OK", "application/json; charset=utf-8", storageBytes.Length);
                        writer.Write(storageJson);
                        writer.Flush();
                        return;
                    }

                    // 2. STATUS API
                    if (urlPath == "/api/status")
                    {
                        bool extConnected = (DateTime.UtcNow - lastExtensionPing).TotalSeconds < 35;
                        bool extOutdated = extConnected && !string.IsNullOrEmpty(lastExtensionVersion) && lastExtensionVersion != UpdateManager.CurrentAppVersion;
                        var statusObj = new
                        {
                            status = "running",
                            engine = "aria2+yt-dlp",
                            downloads = engine.DownloadsFolder,
                            extensionConnected = extConnected,
                            extensionVersion = lastExtensionVersion,
                            extensionOutdated = extOutdated,
                            autoCapture = engine.AutoCaptureEnabled,
                            appUpdateAvailable = updateManager != null && updateManager.AppUpdateAvailable,
                            latestAppVersion = updateManager != null ? updateManager.LatestAppVersion : UpdateManager.CurrentAppVersion,
                            ytdlpVersion = updateManager != null ? updateManager.CachedYtDlpVersion : ""
                        };
                        string json = JsonHelper.Serialize(statusObj);
                        byte[] bytes = Encoding.UTF8.GetBytes(json);
                        SendHeaders(writer, 200, "OK", "application/json", bytes.Length);
                        writer.Write(json);
                        writer.Flush();
                        return;
                    }

                    // 3. GET TASKS API (UNIFIED)
                    if (urlPath == "/api/tasks")
                    {
                        var ariaTasks = engine.GetAriaTasks();
                        var unifiedList = new List<Dictionary<string, object>>();

                        foreach (var t in ariaTasks)
                        {
                            if (!t.ContainsKey("gid")) continue;
                            string gid = t["gid"].ToString();
                            string status = t.ContainsKey("status") ? t["status"].ToString() : "unknown";

                            long totalLength = 0;
                            if (t.ContainsKey("totalLength") && t["totalLength"] != null) long.TryParse(t["totalLength"].ToString(), out totalLength);

                            long completedLength = 0;
                            if (t.ContainsKey("completedLength") && t["completedLength"] != null) long.TryParse(t["completedLength"].ToString(), out completedLength);

                            long downloadSpeed = 0;
                            if (t.ContainsKey("downloadSpeed") && t["downloadSpeed"] != null) long.TryParse(t["downloadSpeed"].ToString(), out downloadSpeed);

                            long progress = totalLength > 0 ? (completedLength * 100) / totalLength : 0;
                            long eta = (downloadSpeed > 0 && totalLength > completedLength) ? (totalLength - completedLength) / downloadSpeed : 0;

                            string filename = "";
                            string resolvedPath = "";
                            string resolvedUrl = "";
                            if (t.ContainsKey("bittorrent"))
                            {
                                var bt = t["bittorrent"] as Dictionary<string, object>;
                                if (bt != null && bt.ContainsKey("info"))
                                {
                                    var info = bt["info"] as Dictionary<string, object>;
                                    if (info != null && info.ContainsKey("name")) filename = info["name"].ToString();
                                }
                            }
                            if (t.ContainsKey("files"))
                            {
                                var files = t["files"] as ArrayList;
                                if (files != null && files.Count > 0)
                                {
                                    var firstFile = files[0] as Dictionary<string, object>;
                                    if (firstFile != null)
                                    {
                                        if (firstFile.ContainsKey("path") && firstFile["path"] != null)
                                        {
                                            string p = firstFile["path"].ToString();
                                            if (!string.IsNullOrEmpty(p))
                                            {
                                                if (status == "complete" && File.Exists(p))
                                                {
                                                    p = MagicBytesDetector.FixExtension(p);
                                                }
                                                resolvedPath = p;
                                                filename = Path.GetFileName(p);
                                            }
                                        }
                                        if (firstFile.ContainsKey("uris"))
                                        {
                                            var uris = firstFile["uris"] as ArrayList;
                                            if (uris != null && uris.Count > 0)
                                            {
                                                var uObj = uris[0] as Dictionary<string, object>;
                                                if (uObj != null && uObj.ContainsKey("uri"))
                                                {
                                                    resolvedUrl = uObj["uri"].ToString();
                                                    if (string.IsNullOrEmpty(filename))
                                                    {
                                                        try
                                                        {
                                                            Uri u = new Uri(resolvedUrl);
                                                            filename = Path.GetFileName(u.LocalPath);
                                                            if (string.IsNullOrEmpty(filename)) filename = u.Host;
                                                        }
                                                        catch { filename = resolvedUrl; }
                                                    }
                                                }
                                            }
                                        }
                                    }
                                }
                            }
                            if (string.IsNullOrEmpty(filename)) filename = "Direct Download (" + gid + ")";
                            if (string.IsNullOrEmpty(resolvedPath)) resolvedPath = Path.Combine(engine.DownloadsFolder, filename);

                            var item = new Dictionary<string, object>();
                            item["gid"] = gid;
                            item["name"] = filename;
                            item["totalLength"] = totalLength;
                            item["completedLength"] = completedLength;
                            item["downloadSpeed"] = downloadSpeed;
                            // Connection count must come from aria2, not a fixed marketing number.
                            int liveConnections = 0;
                            if (t.ContainsKey("connections") && t["connections"] != null)
                                int.TryParse(t["connections"].ToString(), out liveConnections);
                            item["connections"] = liveConnections;
                            item["progress"] = progress;
                            item["progressExact"] = totalLength > 0 ? Math.Min(100.0, completedLength * 100.0 / totalLength) : -1.0;
                            item["eta"] = eta;
                            item["status"] = status;
                            bool isTorrent = t.ContainsKey("bittorrent");
                            item["engine"] = isTorrent ? "torrent" : "aria2";
                            item["isTorrent"] = isTorrent;
                            item["filePath"] = !string.IsNullOrEmpty(resolvedPath) ? resolvedPath.Replace('/', '\\') : "";
                            item["url"] = resolvedUrl;
                            // These dates are already persisted by EngineManager, but were never
                            // included in the response consumed by the Date Added/Finished columns.
                            TaskDateInfo dates = engine.GetTaskDates(gid, resolvedPath, status);
                            item["dateAdded"] = dates.DateAdded;
                            item["dateFinished"] = dates.DateFinished;
                            unifiedList.Add(item);
                        }

                        // Add YT-DLP Tasks using thread-safe snapshot
                        var ytSnapshot = engine.GetYtTasksSnapshot();
                        foreach (var yt in ytSnapshot)
                        {
                                var item = new Dictionary<string, object>();
                                item["gid"] = yt.Gid;
                                item["name"] = yt.Name;
                                item["totalLength"] = yt.TotalLength;
                                item["completedLength"] = yt.CompletedLength;
                                item["downloadSpeed"] = yt.DownloadSpeed;
                                item["progress"] = yt.Progress;
                                item["progressExact"] = yt.ProgressExact;
                                item["eta"] = yt.Eta;
                                item["status"] = yt.Status;
                                item["engine"] = "yt-dlp";
                                item["url"] = yt.Url;
                                string ytSaveDir = !string.IsNullOrEmpty(yt.SaveDir) ? yt.SaveDir : engine.DownloadsFolder;
                                string ytFilePath = Path.Combine(ytSaveDir, yt.Name);
                                item["filePath"] = ytFilePath.Replace('/', '\\');
                                TaskDateInfo ytDates = engine.GetTaskDates(yt.Gid, ytFilePath, yt.Status);
                                item["dateAdded"] = ytDates.DateAdded;
                                item["dateFinished"] = ytDates.DateFinished;
                            unifiedList.Insert(0, item);
                        }

                        var result = new Dictionary<string, object>
                        {
                            { "tasks", unifiedList },
                            { "pending", GetPublicPendingDownloads() }
                        };
                        string json = JsonHelper.Serialize(result);
                        byte[] bytes = Encoding.UTF8.GetBytes(json);
                        SendHeaders(writer, 200, "OK", "application/json", bytes.Length);
                        writer.Write(json);
                        writer.Flush();
                        return;
                    }

                    // 4. ADD DOWNLOAD API
                    if (urlPath == "/api/download" && method == "POST")
                    {
                        var data = JsonHelper.ParseDict(requestBody);
                        if (data != null)
                        {
                            string dlUrl = SafeGetString(data, "url").Trim();
                            string quality = SafeGetString(data, "quality", "best");
                            string queue = SafeGetString(data, "queue", "MainQueue");
                            string cookies = SafeGetString(data, "cookies");
                            string userAgent = SafeGetString(data, "userAgent");
                            string referer = SafeGetString(data, "referer");
                            string filename = SafeGetString(data, "filename");
                            if (string.IsNullOrEmpty(filename)) filename = SafeGetString(data, "title");
                            string category = SafeGetString(data, "category");
                            if (string.IsNullOrEmpty(category)) category = SafeGetString(data, "subfolder");
                            string type = SafeGetString(data, "type").ToLowerInvariant();
                            bool startNow = true;
                            if (data.ContainsKey("startNow") && data["startNow"] != null)
                            {
                                bool.TryParse(data["startNow"].ToString(), out startNow);
                            }
                            bool direct = false;
                            if (data.ContainsKey("direct") && data["direct"] != null)
                            {
                                bool.TryParse(data["direct"].ToString(), out direct);
                            }

                            if (!string.IsNullOrEmpty(dlUrl))
                            {
                                if (direct)
                                {
                                    bool isVideo = MediaUrlHelper.IsMediaPlatformUrl(dlUrl) || (type == "video" && !MediaUrlHelper.HasDirectFileExtension(dlUrl));
                                    string assignedGid;
                                    if (isVideo)
                                    {
                                        assignedGid = engine.StartYtDlp(dlUrl, quality, queue, cookies, userAgent, referer, filename, category, startNow);
                                    }
                                    else
                                    {
                                        assignedGid = engine.AddAriaUri(dlUrl, startNow, cookies, userAgent, referer, filename, category);
                                    }

                                    if (string.IsNullOrEmpty(assignedGid))
                                    {
                                        string failure = "{\"ok\":false,\"error\":\"Download engine did not accept the task. Please check engine setup and retry.\"}";
                                        byte[] failBytes = Encoding.UTF8.GetBytes(failure);
                                        SendHeaders(writer, 503, "Service Unavailable", "application/json", failBytes.Length, allowedOrigin);
                                        writer.Write(failure);
                                        writer.Flush();
                                        return;
                                    }
                                    if (onNotification != null) onNotification("Download added: " + dlUrl);

                                    string ok = "{\"ok\":true,\"gid\":\"" + assignedGid + "\"}";
                                    byte[] okBytes = Encoding.UTF8.GetBytes(ok);
                                    SendHeaders(writer, 200, "OK", "application/json", okBytes.Length, allowedOrigin);
                                    writer.Write(ok);
                                    writer.Flush();
                                    return;
                                }
                                else
                                {
                                    // Non-direct call: Intercept and prompt confirmation dialog! Never start silently!
                                    var pending = engine.AddPending(dlUrl, filename, filename, category, quality, cookies, userAgent, referer);
                                    if (DownloaderAppContext.Instance != null)
                                    {
                                        DownloaderAppContext.Instance.PromptDownload(pending);
                                    }
                                    string ok = "{\"ok\":true,\"intercepted\":true,\"pendingId\":\"" + pending.pendingId + "\"}";
                                    byte[] okBytes = Encoding.UTF8.GetBytes(ok);
                                    SendHeaders(writer, 200, "OK", "application/json", okBytes.Length, allowedOrigin);
                                    writer.Write(ok);
                                    writer.Flush();
                                    return;
                                }
                            }
                        }
                        SendHeaders(writer, 400, "Bad Request", "application/json", 24, allowedOrigin);
                        writer.Write("{\"error\":\"Invalid data\"}");
                        writer.Flush();
                        return;
                    }

                    // REFRESH DOWNLOAD ADDRESS API
                    if (urlPath == "/api/task/refresh" && method == "POST")
                    {
                        var data = JsonHelper.ParseDict(requestBody);
                        string gid = SafeGetString(data, "gid");
                        if (!string.IsNullOrEmpty(gid))
                        {
                            var tasks = engine.GetAriaTasks();
                            Dictionary<string, object> target = null;
                            if (tasks != null)
                            {
                                foreach (var t in tasks)
                                {
                                    if (t.ContainsKey("gid") && t["gid"] != null && t["gid"].ToString() == gid)
                                    {
                                        target = t;
                                        break;
                                    }
                                }
                            }

                            string oldUrl = "";
                            string filename = "";
                            string referer = "";

                            if (target != null)
                            {
                                if (target.ContainsKey("files"))
                                {
                                    var files = target["files"] as ArrayList;
                                    if (files != null && files.Count > 0)
                                    {
                                        var f = files[0] as Dictionary<string, object>;
                                        if (f != null)
                                        {
                                            if (f.ContainsKey("uris"))
                                            {
                                                var uris = f["uris"] as ArrayList;
                                                if (uris != null && uris.Count > 0)
                                                {
                                                    var u = uris[0] as Dictionary<string, object>;
                                                    if (u != null && u.ContainsKey("uri")) oldUrl = u["uri"].ToString();
                                                }
                                            }
                                            if (f.ContainsKey("path") && f["path"] != null)
                                            {
                                                filename = Path.GetFileName(f["path"].ToString());
                                            }
                                        }
                                    }
                                }
                            }

                            engine.PauseTask(gid);
                            engine.ArmRefresh(gid, oldUrl, filename, referer);

                            string pageToOpen = !string.IsNullOrEmpty(referer) ? referer : oldUrl;
                            if (!string.IsNullOrEmpty(pageToOpen) && (pageToOpen.StartsWith("http://") || pageToOpen.StartsWith("https://")))
                            {
                                try
                                {
                                    Process.Start(new ProcessStartInfo(pageToOpen) { UseShellExecute = true });
                                }
                                catch { }
                            }

                            var res = new Dictionary<string, object>
                            {
                                { "ok", true },
                                { "gid", gid },
                                { "filename", filename },
                                { "armed", true },
                                { "message", "Refresh armed. Please generate and click the new download link in your browser!" }
                            };
                            string json = JsonHelper.Serialize(res);
                            byte[] bytes = Encoding.UTF8.GetBytes(json);
                            SendHeaders(writer, 200, "OK", "application/json", bytes.Length, allowedOrigin);
                            writer.Write(json);
                            writer.Flush();
                            return;
                        }
                    }

                    // EXPORT IDM .EF2 LIST API
                    if (urlPath == "/api/tasks/export/ef2" && method == "GET")
                    {
                        var tasks = engine.GetAriaTasks();
                        var ytTasks = engine.GetYtTasksSnapshot();
                        var ef2Items = new List<Ef2Item>();

                        if (tasks != null)
                        {
                            foreach (var t in tasks)
                            {
                                string url = "";
                                string fname = "";
                                if (t.ContainsKey("files"))
                                {
                                    var files = t["files"] as ArrayList;
                                    if (files != null && files.Count > 0)
                                    {
                                        var f = files[0] as Dictionary<string, object>;
                                        if (f != null)
                                        {
                                            if (f.ContainsKey("path") && f["path"] != null) fname = Path.GetFileName(f["path"].ToString());
                                            if (f.ContainsKey("uris"))
                                            {
                                                var uris = f["uris"] as ArrayList;
                                                if (uris != null && uris.Count > 0)
                                                {
                                                    var u = uris[0] as Dictionary<string, object>;
                                                    if (u != null && u.ContainsKey("uri")) url = u["uri"].ToString();
                                                }
                                            }
                                        }
                                    }
                                }
                                if (!string.IsNullOrEmpty(url))
                                {
                                    ef2Items.Add(new Ef2Item { Url = url, FileName = fname });
                                }
                            }
                        }

                        foreach (var yt in ytTasks)
                        {
                            if (!string.IsNullOrEmpty(yt.Url))
                            {
                                ef2Items.Add(new Ef2Item { Url = yt.Url, FileName = yt.Name });
                            }
                        }

                        string ef2Text = Ef2Helper.Write(ef2Items);
                        byte[] bytes = Encoding.UTF8.GetBytes(ef2Text);
                        writer.WriteLine("HTTP/1.1 200 OK");
                        if (!string.IsNullOrEmpty(currentAllowedOrigin))
                        {
                            writer.WriteLine("Access-Control-Allow-Origin: " + currentAllowedOrigin);
                        }
                        writer.WriteLine("Content-Type: text/plain; charset=utf-8");
                        writer.WriteLine("Content-Disposition: attachment; filename=\"FastDownloader_Export.ef2\"");
                        writer.WriteLine("Content-Length: " + bytes.Length);
                        writer.WriteLine("Connection: close");
                        writer.WriteLine();
                        writer.Flush();
                        stream.Write(bytes, 0, bytes.Length);
                        stream.Flush();
                        return;
                    }

                    // 4b. SITE PAGE GRABBER / SNIFFER API (POST)
                    if (urlPath == "/api/grabber/sniff" && method == "POST")
                    {
                        var data = JsonHelper.ParseDict(requestBody);
                        string pageUrl = data != null && data.ContainsKey("url") ? data["url"].ToString().Trim() : "";
                        var sniffResult = SiteGrabberHelper.SniffUrl(pageUrl);
                        string json = JsonHelper.Serialize(sniffResult);
                        byte[] bytes = Encoding.UTF8.GetBytes(json);
                        SendHeaders(writer, 200, "OK", "application/json; charset=utf-8", bytes.Length, allowedOrigin);
                        writer.Write(json);
                        writer.Flush();
                        return;
                    }

                    // IMPORT IDM .EF2 LIST API
                    if (urlPath == "/api/tasks/import/ef2" && method == "POST")
                    {
                        string ef2Content = "";
                        if (requestBody.TrimStart().StartsWith("{"))
                        {
                            var dict = JsonHelper.ParseDict(requestBody);
                            ef2Content = SafeGetString(dict, "content");
                        }
                        else
                        {
                            ef2Content = requestBody;
                        }

                        var items = Ef2Helper.Parse(ef2Content);
                        int imported = 0;
                        foreach (var item in items)
                        {
                            if (!string.IsNullOrEmpty(item.Url))
                            {
                                try
                                {
                                    engine.AddAriaUri(item.Url, false, item.Cookies, item.UserAgent, item.Referer, item.FileName, null);
                                    imported++;
                                }
                                catch { }
                            }
                        }

                        var res = new Dictionary<string, object>
                        {
                            { "ok", true },
                            { "importedCount", imported }
                        };
                        string json = JsonHelper.Serialize(res);
                        byte[] bytes = Encoding.UTF8.GetBytes(json);
                        SendHeaders(writer, 200, "OK", "application/json", bytes.Length, allowedOrigin);
                        writer.Write(json);
                        writer.Flush();
                        return;
                    }

                    // 5. TASK ACTION API
                    if (urlPath == "/api/action" && method == "POST")
                    {
                        var data = JsonHelper.ParseDict(requestBody);
                        if (data != null)
                        {
                            string gid = SafeGetString(data, "gid");
                            string action = SafeGetString(data, "action");

                            if (action == "pause" && !string.IsNullOrEmpty(gid)) engine.PauseTask(gid);
                            if (action == "resume" && !string.IsNullOrEmpty(gid)) engine.ResumeTask(gid);
                            if (action == "remove" && !string.IsNullOrEmpty(gid)) engine.RemoveTask(gid);
                            if (action == "pauseAll") engine.PauseAll();
                            if (action == "resumeAll") engine.ResumeAll();

                            string ok = "{\"ok\":true}";
                            byte[] okBytes = Encoding.UTF8.GetBytes(ok);
                            SendHeaders(writer, 200, "OK", "application/json", okBytes.Length, allowedOrigin);
                            writer.Write(ok);
                            writer.Flush();
                            return;
                        }
                        SendHeaders(writer, 400, "Bad Request", "application/json", 24, allowedOrigin);
                        writer.Write("{\"error\":\"Invalid data\"}");
                        writer.Flush();
                        return;
                    }

                    // 6. SPEED LIMIT API
                    if (urlPath == "/api/speedlimit" && method == "POST")
                    {
                        var data = JsonHelper.ParseDict(requestBody);
                        string limit = data.ContainsKey("limit") ? data["limit"].ToString() : "0";
                        engine.SetSpeedLimit(limit);

                        string ok = "{\"ok\":true}";
                        byte[] okBytes = Encoding.UTF8.GetBytes(ok);
                        SendHeaders(writer, 200, "OK", "application/json", okBytes.Length);
                        writer.Write(ok);
                        writer.Flush();
                        return;
                    }

                    // 7. QUEUE CONFIG API
                    if (urlPath == "/api/queue/config" && method == "POST")
                    {
                        var data = JsonHelper.ParseDict(requestBody);
                        string q = data.ContainsKey("queue") ? data["queue"].ToString() : "MainQueue";
                        if (data.ContainsKey("config"))
                        {
                            var cfgDict = data["config"] as Dictionary<string, object>;
                            if (cfgDict != null)
                            {
                                engine.UpdateQueueConfig(q, cfg =>
                                {
                                    if (cfgDict.ContainsKey("enabled")) cfg.Enabled = Convert.ToBoolean(cfgDict["enabled"]);
                                    if (cfgDict.ContainsKey("startTime")) cfg.StartTime = cfgDict["startTime"].ToString();
                                    if (cfgDict.ContainsKey("stopTime")) cfg.StopTime = cfgDict["stopTime"].ToString();
                                    if (cfgDict.ContainsKey("maxConcurrent"))
                                    {
                                        cfg.MaxConcurrent = Convert.ToInt32(cfgDict["maxConcurrent"]);
                                        engine.SetMaxConcurrentDownloads(cfg.MaxConcurrent);
                                    }
                                    if (cfgDict.ContainsKey("shutdown")) cfg.Shutdown = Convert.ToBoolean(cfgDict["shutdown"]);
                                });
                            }
                        }

                        string ok = "{\"ok\":true}";
                        byte[] okBytes = Encoding.UTF8.GetBytes(ok);
                        SendHeaders(writer, 200, "OK", "application/json", okBytes.Length);
                        writer.Write(ok);
                        writer.Flush();
                        return;
                    }

                    // 7.1 ABORT SHUTDOWN API
                    if (urlPath == "/api/shutdown/abort" && method == "POST")
                    {
                        try { Process.Start("shutdown.exe", "/a"); } catch { }
                        lock (engine.Queues)
                        {
                            foreach (var q in engine.Queues.Values)
                            {
                                q.Shutdown = false;
                                q.Active = false;
                            }
                        }
                        string ok = "{\"ok\":true,\"message\":\"Shutdown aborted\"}";
                        byte[] okBytes = Encoding.UTF8.GetBytes(ok);
                        SendHeaders(writer, 200, "OK", "application/json", okBytes.Length);
                        writer.Write(ok);
                        writer.Flush();
                        return;
                    }

                    // 8. OPEN FOLDER API (Supports highlighting file with /select, normalized backslashes)
                    if (urlPath.StartsWith("/api/openfolder") && method == "POST")
                    {
                        var data = JsonHelper.ParseDict(requestBody);
                        string rawPath = data != null && data.ContainsKey("path") ? data["path"].ToString() : "";
                        string filePath = !string.IsNullOrEmpty(rawPath) ? rawPath.Trim('"', ' ').Replace('/', '\\') : "";
                        if (string.IsNullOrEmpty(filePath) && (rawUrl.Contains("target=extension") || rawPath == "extension"))
                        {
                            filePath = Path.Combine(engine.AppDir, "extension");
                        }

                        if (!string.IsNullOrEmpty(filePath))
                        {
                            try
                            {
                                string fullPath = Path.GetFullPath(filePath);
                                if (File.Exists(fullPath))
                                {
                                    Process.Start("explorer.exe", "/select,\"" + fullPath + "\"");
                                }
                                else if (Directory.Exists(fullPath))
                                {
                                    Process.Start("explorer.exe", "\"" + fullPath + "\"");
                                }
                                else
                                {
                                    string dir = Path.GetDirectoryName(fullPath);
                                    if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
                                    {
                                        string baseName = Path.GetFileNameWithoutExtension(fullPath);
                                        string[] matches = Directory.GetFiles(dir, baseName + ".*");
                                        if (matches != null && matches.Length > 0 && File.Exists(matches[0]))
                                        {
                                            Process.Start("explorer.exe", "/select,\"" + matches[0] + "\"");
                                        }
                                        else
                                        {
                                            Process.Start("explorer.exe", "\"" + dir + "\"");
                                        }
                                    }
                                    else
                                    {
                                        Process.Start("explorer.exe", "\"" + engine.DownloadsFolder + "\"");
                                    }
                                }
                            }
                            catch
                            {
                                Process.Start("explorer.exe", "\"" + engine.DownloadsFolder + "\"");
                            }
                        }
                        else
                        {
                            string targetFolder = engine.DownloadsFolder;
                            if (urlPath.Contains("target=extension"))
                            {
                                targetFolder = Path.Combine(engine.AppDir, "extension");
                            }
                            Process.Start("explorer.exe", "\"" + targetFolder + "\"");
                        }

                        string ok = "{\"ok\":true}";
                        byte[] okBytes = Encoding.UTF8.GetBytes(ok);
                        SendHeaders(writer, 200, "OK", "application/json", okBytes.Length);
                        writer.Write(ok);
                        writer.Flush();
                        return;
                    }

                    // 8.5 OPEN FILE API (Direct shell execution of finished download with security checks)
                    if (urlPath == "/api/openfile" && method == "POST")
                    {
                        var data = JsonHelper.ParseDict(requestBody);
                        string filePath = data != null && data.ContainsKey("path") ? data["path"].ToString() : "";
                        bool launched = false;
                        if (!string.IsNullOrEmpty(filePath) && File.Exists(filePath))
                        {
                            try
                            {
                                string fullPath = Path.GetFullPath(filePath);
                                string fullDownloads = Path.GetFullPath(engine.DownloadsFolder);
                                if (fullPath.StartsWith(fullDownloads, StringComparison.OrdinalIgnoreCase))
                                {
                                    string ext = Path.GetExtension(fullPath).ToLowerInvariant();
                                    bool isExecutable = ext == ".exe" || ext == ".msi" || ext == ".bat" || ext == ".cmd" ||
                                                        ext == ".vbs" || ext == ".ps1" || ext == ".reg" || ext == ".hta" ||
                                                        ext == ".scr" || ext == ".com" || ext == ".cpl" || ext == ".jar" ||
                                                        ext == ".iso" || ext == ".pif" || ext == ".dll";
                                    if (isExecutable)
                                    {
                                        // For executable/dangerous files, open Windows Explorer with file selected to require user confirmation
                                        Process.Start("explorer.exe", "/select,\"" + fullPath + "\"");
                                        launched = true;
                                    }
                                    else
                                    {
                                        Process.Start(new ProcessStartInfo
                                        {
                                            FileName = fullPath,
                                            UseShellExecute = true
                                        });
                                        launched = true;
                                    }
                                }
                            }
                            catch { }
                        }

                        string ok = "{\"ok\":" + (launched ? "true" : "false") + "}";
                        byte[] okBytes = Encoding.UTF8.GetBytes(ok);
                        SendHeaders(writer, 200, "OK", "application/json", okBytes.Length, allowedOrigin);
                        writer.Write(ok);
                        writer.Flush();
                        return;
                    }

                    // 9. EXTENSION HEARTBEAT PING API
                    if (urlPath == "/api/extension/ping")
                    {
                        lastExtensionPing = DateTime.UtcNow;
                        string extVer = "";
                        try
                        {
                            var pingData = JsonHelper.ParseDict(requestBody);
                            if (pingData != null && pingData.ContainsKey("version"))
                            {
                                extVer = pingData["version"].ToString();
                                lastExtensionVersion = extVer;
                            }
                        }
                        catch { }

                        var pingResp = new
                        {
                            ok = true,
                            connected = true,
                            autoCapture = engine.AutoCaptureEnabled,
                            // Echo back the caller's version so older extensions on other PCs never enter infinite reload loops
                            appVersion = !string.IsNullOrEmpty(extVer) ? extVer : "0.1.0",
                            reloadExtension = false
                        };
                        string ok = JsonHelper.Serialize(pingResp);
                        byte[] okBytes = Encoding.UTF8.GetBytes(ok);
                        SendHeaders(writer, 200, "OK", "application/json", okBytes.Length, allowedOrigin);
                        writer.Write(ok);
                        writer.Flush();
                        return;
                    }

                    // 9b. FORCE RELOAD EXTENSION API
                    if (urlPath == "/api/extension/reload" && method == "POST")
                    {
                        forceExtensionReload = true;
                        var reloadResp = new { ok = true, message = "Extension reload queued for next heartbeat" };
                        string ok = JsonHelper.Serialize(reloadResp);
                        byte[] okBytes = Encoding.UTF8.GetBytes(ok);
                        SendHeaders(writer, 200, "OK", "application/json", okBytes.Length);
                        writer.Write(ok);
                        writer.Flush();
                        return;
                    }

                    // 10. DETECT BROWSERS API
                    if (urlPath == "/api/browsers" && method == "GET")
                    {
                        var list = BrowserInstaller.DetectBrowsers();
                        var browserData = new
                        {
                            browsers = list,
                            extensionId = BrowserInstaller.ExtensionId,
                            extensionPath = Path.Combine(engine.AppDir, "extension"),
                            connected = (DateTime.UtcNow - lastExtensionPing).TotalSeconds < 35
                        };
                        string json = JsonHelper.Serialize(browserData);
                        byte[] bytes = Encoding.UTF8.GetBytes(json);
                        SendHeaders(writer, 200, "OK", "application/json", bytes.Length);
                        writer.Write(json);
                        writer.Flush();
                        return;
                    }

                    // 11. 1-CLICK INSTALL EXTENSION TO BROWSER API
                    if (urlPath == "/api/extension/install" && method == "POST")
                    {
                        var data = JsonHelper.ParseDict(requestBody);
                        string bId = data.ContainsKey("browserId") ? data["browserId"].ToString() : "edge";
                        string bName;
                        string err;
                        bool success = BrowserInstaller.InstallToBrowser(bId, engine.AppDir, out bName, out err);
                        var installData = new
                        {
                            ok = success,
                            browser = bName,
                            error = err
                        };
                        string json = JsonHelper.Serialize(installData);
                        byte[] bytes = Encoding.UTF8.GetBytes(json);
                        SendHeaders(writer, 200, "OK", "application/json", bytes.Length);
                        writer.Write(json);
                        writer.Flush();
                        return;
                    }

                    // 12. SETTINGS API (GET / POST)
                    if (urlPath == "/api/settings")
                    {
                        if (method == "POST")
                        {
                            try
                            {
                                var data = JsonHelper.ParseDict(requestBody);
                                if (data != null)
                                {
                                    if (data.ContainsKey("notificationsEnabled"))
                                        engine.NotificationsEnabled = Convert.ToBoolean(data["notificationsEnabled"]);
                                    if (data.ContainsKey("autoCapture"))
                                    {
                                        engine.AutoCaptureEnabled = Convert.ToBoolean(data["autoCapture"]);
                                        if (onNotification != null)
                                            onNotification(engine.AutoCaptureEnabled ? "🎯 Auto-Grab activated" : "⏸️ Auto-Grab paused");
                                    }
                                    engine.SaveSettings();
                                }
                            }
                            catch { }
                        }

                        var resp = new
                        {
                            autoCapture = engine.AutoCaptureEnabled,
                            notificationsEnabled = engine.NotificationsEnabled
                        };
                        string json = JsonHelper.Serialize(resp);
                        byte[] bytes = Encoding.UTF8.GetBytes(json);
                        SendHeaders(writer, 200, "OK", "application/json", bytes.Length);
                        writer.Write(json);
                        writer.Flush();
                        return;
                    }

                    // 13. PROBE URL API
                    if (urlPath == "/api/probe" && method == "POST")
                    {
                        var data = JsonHelper.ParseDict(requestBody);
                        string pUrl = data != null && data.ContainsKey("url") ? data["url"].ToString().Trim() : "";
                        string cookies = data != null && data.ContainsKey("cookies") ? data["cookies"].ToString() : "";
                        string userAgent = data != null && data.ContainsKey("userAgent") ? data["userAgent"].ToString() : "";
                        Dictionary<string, object> headers = null;
                        if (data != null && data.ContainsKey("headers") && data["headers"] is Dictionary<string, object>)
                        {
                            headers = (Dictionary<string, object>)data["headers"];
                        }

                        var probeRes = UrlProbeHelper.Probe(pUrl, engine.AppDir, cookies, userAgent, headers);
                        string json = JsonHelper.Serialize(probeRes);
                        byte[] bytes = Encoding.UTF8.GetBytes(json);
                        SendHeaders(writer, 200, "OK", "application/json; charset=utf-8", bytes.Length);
                        writer.Write(json);
                        writer.Flush();
                        return;
                    }

                    // 14. OPEN APP WINDOW API
                    if (urlPath == "/api/openapp" && method == "POST")
                    {
                        ThreadPool.QueueUserWorkItem(delegate
                        {
                            try
                            {
                                DownloaderAppContext.LaunchDashboard(engine.AppDir);
                            }
                            catch { }
                        });

                        string ok = "{\"ok\":true}";
                        byte[] okBytes = Encoding.UTF8.GetBytes(ok);
                        SendHeaders(writer, 200, "OK", "application/json", okBytes.Length);
                        writer.Write(ok);
                        writer.Flush();
                        return;
                    }

                    // 15. INTERCEPT DOWNLOAD API (Pre-flight Confirmation)
                    if (urlPath == "/api/intercept")
                    {
                        // Native handoff is available only over the current-user pipe.
                        SendHeaders(writer, 403, "Forbidden", "text/plain", 0);
                        return;
                    }

                    // 16. GET PENDING INTERCEPTIONS API
                    if (urlPath == "/api/intercept/pending" && method == "GET")
                    {
                        var list = GetPublicPendingDownloads();
                        var respObj = new { ok = true, pending = list };
                        string json = JsonHelper.Serialize(respObj);
                        byte[] bytes = Encoding.UTF8.GetBytes(json);
                        SendHeaders(writer, 200, "OK", "application/json; charset=utf-8", bytes.Length);
                        writer.Write(json);
                        writer.Flush();
                        return;
                    }

                    // 17. CONFIRM PENDING DOWNLOAD API
                    if (urlPath == "/api/intercept/confirm" && method == "POST")
                    {
                        var data = JsonHelper.ParseDict(requestBody);
                        string pendingId = data != null && data.ContainsKey("pendingId") ? data["pendingId"].ToString() : "";
                        string action = data != null && data.ContainsKey("action") ? data["action"].ToString() : "start";
                        string customName = data != null && data.ContainsKey("filename") ? data["filename"].ToString() : "";
                        string category = data != null && data.ContainsKey("category") ? data["category"].ToString() : "";
                        string queue = data != null && data.ContainsKey("queue") ? data["queue"].ToString() : "MainQueue";
                        string quality = data != null && data.ContainsKey("quality") ? data["quality"].ToString() : "best";

                        PendingDownloadInfo pending;
                        if (engine.RemovePending(pendingId, out pending))
                        {
                            string finalName = !string.IsNullOrEmpty(customName) ? customName : pending.filename;
                            string finalCat = !string.IsNullOrEmpty(category) ? category : pending.category;
                            string finalQuality = !string.IsNullOrEmpty(quality) ? quality : pending.quality;
                            bool startNow = (action == "start");

                            bool isVideo = MediaUrlHelper.IsMediaPlatformUrl(pending.url) || (pending.type == "video" && !MediaUrlHelper.HasDirectFileExtension(pending.url));
                            string assignedGid;
                            if (isVideo)
                            {
                                assignedGid = engine.StartYtDlp(pending.url, finalQuality, queue, pending.cookies, pending.userAgent, pending.referer, finalName, finalCat, startNow);
                            }
                            else
                            {
                                assignedGid = engine.AddAriaUri(pending.url, startNow, pending.cookies, pending.userAgent, pending.referer, finalName, finalCat);
                            }

                            if (string.IsNullOrEmpty(assignedGid))
                            {
                                engine.RestorePending(pending);
                                var failure = new { ok = false, error = "Download engine did not accept the task. Please retry.", pendingId = pendingId };
                                string failJson = JsonHelper.Serialize(failure);
                                byte[] failBytes = Encoding.UTF8.GetBytes(failJson);
                                SendHeaders(writer, 503, "Service Unavailable", "application/json; charset=utf-8", failBytes.Length);
                                writer.Write(failJson);
                                writer.Flush();
                                return;
                            }
                            if (onNotification != null) onNotification(startNow ? "Download started: " + finalName : "Saved to queue: " + finalName);

                            var respObj = new { ok = true, gid = assignedGid, action = action };
                            string json = JsonHelper.Serialize(respObj);
                            byte[] bytes = Encoding.UTF8.GetBytes(json);
                            SendHeaders(writer, 200, "OK", "application/json; charset=utf-8", bytes.Length);
                            writer.Write(json);
                            writer.Flush();
                            return;
                        }

                        SendHeaders(writer, 404, "Not Found", "application/json", 0);
                        return;
                    }

                    // 18. CANCEL PENDING DOWNLOAD API
                    if (urlPath == "/api/intercept/cancel" && method == "POST")
                    {
                        var data = JsonHelper.ParseDict(requestBody);
                        string pendingId = data != null && data.ContainsKey("pendingId") ? data["pendingId"].ToString() : "";
                        PendingDownloadInfo pending;
                        bool removed = engine.RemovePending(pendingId, out pending);
                        var respObj = new { ok = removed };
                        string json = JsonHelper.Serialize(respObj);
                        byte[] bytes = Encoding.UTF8.GetBytes(json);
                        SendHeaders(writer, 200, "OK", "application/json; charset=utf-8", bytes.Length);
                        writer.Write(json);
                        writer.Flush();
                        return;
                    }

                    // 19. UPDATE STATUS API (GET)
                    if (urlPath == "/api/update/status" && method == "GET")
                    {
                        var statusDict = updateManager != null ? updateManager.GetStatusDict() : new Dictionary<string, object>();
                        string json = JsonHelper.Serialize(statusDict);
                        byte[] bytes = Encoding.UTF8.GetBytes(json);
                        SendHeaders(writer, 200, "OK", "application/json; charset=utf-8", bytes.Length);
                        writer.Write(json);
                        writer.Flush();
                        return;
                    }

                    // 20. UPDATE CHECK API (POST)
                    if (urlPath == "/api/update/check" && method == "POST")
                    {
                        if (updateManager != null)
                        {
                            // Explicit manual check may probe installed engine versions.
                            // Background status requests must never spawn the binaries.
                            updateManager.RefreshInstalledEngineVersions();
                            updateManager.CheckAppUpdate();
                            updateManager.CheckYtDlpUpstream(true);
                        }
                        var statusDict = updateManager != null ? updateManager.GetStatusDict() : new Dictionary<string, object>();
                        string json = JsonHelper.Serialize(statusDict);
                        byte[] bytes = Encoding.UTF8.GetBytes(json);
                        SendHeaders(writer, 200, "OK", "application/json; charset=utf-8", bytes.Length);
                        writer.Write(json);
                        writer.Flush();
                        return;
                    }

                    // 21. UPDATE ENGINE API (POST)
                    if (urlPath == "/api/update/engine" && method == "POST")
                    {
                        var data = JsonHelper.ParseDict(requestBody);
                        string eng = data != null && data.ContainsKey("engine") ? data["engine"].ToString() : "ytdlp";
                        object resultObj = null;

                        if (updateManager != null)
                        {
                            if (eng == "aria2")
                            {
                                resultObj = updateManager.CheckAria2();
                            }
                            else if (eng == "all")
                            {
                                var ytRes = updateManager.UpdateYtDlp(false);
                                var arRes = updateManager.CheckAria2();
                                var combinedLogs = new List<string>(ytRes.logs);
                                combinedLogs.AddRange(arRes.logs);
                                resultObj = new
                                {
                                    ok = ytRes.ok,
                                    updated = ytRes.updated,
                                    engine = "all",
                                    message = ytRes.message + " • " + arRes.message,
                                    logs = combinedLogs
                                };
                            }
                            else
                            {
                                resultObj = updateManager.UpdateYtDlp(false);
                            }
                        }

                        string json = JsonHelper.Serialize(resultObj ?? new { ok = false, message = "UpdateManager not available" });
                        byte[] bytes = Encoding.UTF8.GetBytes(json);
                        SendHeaders(writer, 200, "OK", "application/json; charset=utf-8", bytes.Length);
                        writer.Write(json);
                        writer.Flush();
                        return;
                    }

                    // 22. APPLY APP UPDATE API (POST)
                    if (urlPath == "/api/update/app" && method == "POST")
                    {
                        string msg = "";
                        bool ok = updateManager != null && updateManager.QueueAppUpdate(out msg);
                        var respObj = new { ok = ok, message = msg, targetVersion = updateManager != null ? updateManager.LatestAppVersion : "" };
                        string json = JsonHelper.Serialize(respObj);
                        byte[] bytes = Encoding.UTF8.GetBytes(json);
                        SendHeaders(writer, 200, "OK", "application/json; charset=utf-8", bytes.Length);
                        writer.Write(json);
                        writer.Flush();
                        return;
                    }

                    // 23. UPDATE SETTINGS API (POST)
                    if (urlPath == "/api/update/settings" && method == "POST")
                    {
                        try
                        {
                            var data = JsonHelper.ParseDict(requestBody);
                            if (data != null)
                            {
                                if (data.ContainsKey("autoUpdateEngines")) engine.AutoUpdateEngines = Convert.ToBoolean(data["autoUpdateEngines"]);
                                if (data.ContainsKey("autoUpdateApp")) engine.AutoUpdateApp = Convert.ToBoolean(data["autoUpdateApp"]);
                                if (data.ContainsKey("notifyOnUpdate")) engine.NotifyOnUpdate = Convert.ToBoolean(data["notifyOnUpdate"]);
                                engine.SaveSettings();
                            }
                        }
                        catch { }

                        var statusDict = updateManager != null ? updateManager.GetStatusDict() : new Dictionary<string, object>();
                        string json = JsonHelper.Serialize(statusDict);
                        byte[] bytes = Encoding.UTF8.GetBytes(json);
                        SendHeaders(writer, 200, "OK", "application/json; charset=utf-8", bytes.Length);
                        writer.Write(json);
                        writer.Flush();
                        return;
                    }

                    // 24. RESTART APPLICATION API (POST)
                    if (urlPath == "/api/restart" && method == "POST")
                    {
                        if (updateManager != null && updateManager.IsAppUpdateInProgress)
                        {
                            string busy = "{\"ok\":false,\"message\":\"An app update is already running. Wait for it to finish before restarting.\"}";
                            byte[] busyBytes = Encoding.UTF8.GetBytes(busy);
                            SendHeaders(writer, 409, "Conflict", "application/json; charset=utf-8", busyBytes.Length);
                            writer.Write(busy);
                            writer.Flush();
                            return;
                        }

                        string blockedReason = "";
                        if (engine != null)
                        {
                            try
                            {
                                var activeFiles = engine.GetActiveAriaTasks();
                                if (activeFiles != null && activeFiles.Count > 0)
                                    blockedReason = "Finish or pause active file downloads before restarting.";
                                if (string.IsNullOrEmpty(blockedReason))
                                {
                                    foreach (var task in engine.GetYtTasksSnapshot())
                                    {
                                        if (task.Status == "downloading" || task.Status == "processing")
                                        {
                                            blockedReason = "Finish or pause active video downloads before restarting.";
                                            break;
                                        }
                                    }
                                }
                            }
                            catch (Exception ex) { blockedReason = "Could not verify active downloads: " + ex.Message; }
                        }
                        if (!string.IsNullOrEmpty(blockedReason))
                        {
                            string blocked = JsonHelper.Serialize(new { ok = false, message = blockedReason });
                            byte[] blockedBytes = Encoding.UTF8.GetBytes(blocked);
                            SendHeaders(writer, 409, "Conflict", "application/json; charset=utf-8", blockedBytes.Length);
                            writer.Write(blocked);
                            writer.Flush();
                            return;
                        }

                        var okResp = new { ok = true, message = "Restarting and verifying the app process..." };
                        string json = JsonHelper.Serialize(okResp);
                        byte[] bytes = Encoding.UTF8.GetBytes(json);
                        SendHeaders(writer, 200, "OK", "application/json; charset=utf-8", bytes.Length);
                        writer.Write(json);
                        writer.Flush();

                        ThreadPool.QueueUserWorkItem(_ =>
                        {
                            try
                            {
                                string currentExe = Process.GetCurrentProcess().MainModule.FileName;
                                string appDir = engine != null ? engine.AppDir : Path.GetDirectoryName(currentExe);
                                string localData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                                string statusDir = Path.Combine(localData, "FastDownloader");
                                Directory.CreateDirectory(statusDir);
                                string statusFile = Path.Combine(statusDir, "last-update.json");
                                string scriptPath = Path.Combine(Path.GetTempPath(), "FastDownloader_Restart_" + Guid.NewGuid().ToString("N") + ".ps1");

                                using (Stream resource = Assembly.GetExecutingAssembly().GetManifestResourceStream("FastDownloader.updater.ps1"))
                                {
                                    if (resource == null) throw new InvalidOperationException("Embedded restart helper is missing.");
                                    using (StreamReader restartResourceReader = new StreamReader(resource, Encoding.UTF8))
                                        File.WriteAllText(scriptPath, restartResourceReader.ReadToEnd(), new UTF8Encoding(false));
                                }

                                if (updateManager != null)
                                    updateManager.ReportRestartStatus("restarting", "Waiting for the app to close before restarting.");

                                int currentPid = Process.GetCurrentProcess().Id;
                                ProcessStartInfo psi = new ProcessStartInfo
                                {
                                    FileName = "powershell.exe",
                                    Arguments = "-NoProfile -NonInteractive -ExecutionPolicy Bypass -WindowStyle Hidden -File \"" + scriptPath +
                                        "\" -RestartOnly -TargetPid " + currentPid +
                                        " -TargetExe \"" + currentExe +
                                        "\" -NewExe \"" + currentExe +
                                        "\" -ExtensionZip \"" + scriptPath +
                                        "\" -UiZip \"" + scriptPath +
                                        "\" -ExpectedVersion \"" + UpdateManager.CurrentAppVersion +
                                        "\" -StatusFile \"" + statusFile + "\"",
                                    WorkingDirectory = appDir,
                                    CreateNoWindow = true,
                                    UseShellExecute = false,
                                    WindowStyle = ProcessWindowStyle.Hidden
                                };
                                Process helper = Process.Start(psi);
                                if (helper == null) throw new InvalidOperationException("Could not start the restart verifier.");

                                if (engine != null) engine.StopAria2();
                                Thread.Sleep(350);
                                Environment.Exit(0);
                            }
                            catch (Exception ex)
                            {
                                try
                                {
                                    string logDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FastDownloader");
                                    Directory.CreateDirectory(logDir);
                                    File.AppendAllText(Path.Combine(logDir, "restart.log"),
                                        DateTime.UtcNow.ToString("o") + " Restart launch failed: " + ex + "\\r\\n");
                                }
                                catch { }
                                try { if (updateManager != null) updateManager.ReportRestartStatus("failed", "Restart failed: " + ex.Message); } catch { }
                            }
                        });
                        return;
                    }

                    // 25. OPEN EXTERNAL URL IN SYSTEM DEFAULT BROWSER (POST)
                    if (urlPath == "/api/openurl" && method == "POST")
                    {
                        var data = JsonHelper.ParseDict(requestBody);
                        string targetUrl = data != null && data.ContainsKey("url") ? data["url"].ToString() : "";
                        if (!string.IsNullOrEmpty(targetUrl) && (targetUrl.StartsWith("http://") || targetUrl.StartsWith("https://")))
                        {
                            try
                            {
                                Process.Start(new ProcessStartInfo(targetUrl) { UseShellExecute = true });
                            }
                            catch { }
                        }
                        var okResp = new { ok = true };
                        string json = JsonHelper.Serialize(okResp);
                        byte[] bytes = Encoding.UTF8.GetBytes(json);
                        SendHeaders(writer, 200, "OK", "application/json; charset=utf-8", bytes.Length);
                        writer.Write(json);
                        writer.Flush();
                        return;
                    }

                    SendHeaders(writer, 404, "Not Found", "text/plain", 0);
                }
            }
            catch (Exception ex)
            {
                try { File.AppendAllText(Path.Combine(engine.AppDir, "http_error.log"), DateTime.Now.ToString("s") + " [HTTP Error] " + ex.ToString() + "\r\n"); } catch { }
            }
            finally
            {
                currentAllowedOrigin = null;
                try { client.Close(); } catch { }
            }
        }

        private object GetPublicPendingDownloads()
        {
            // The dashboard needs display metadata, not the browser's cookies or headers.
            return engine.GetPendingDownloads().Select(p => new
            {
                p.pendingId, p.automaticIntercept, p.url, p.title, p.filename,
                p.size, p.sizeFormatted, p.type, p.category, p.resumable,
                p.quality, p.thumbnail, p.createdAt
            }).ToArray();
        }

        private string HandleNativeIntercept(string requestBody)
        {
            var data = JsonHelper.ParseDict(requestBody);
            string checkUrl = data != null && data.ContainsKey("url") ? data["url"].ToString().Trim() : "";
            var pendingRef = engine.GetPendingRefresh();
            if (pendingRef != null && !string.IsNullOrEmpty(checkUrl))
            {
                string iCookies = data != null && data.ContainsKey("cookies") ? data["cookies"].ToString() : "";
                string iUserAgent = data != null && data.ContainsKey("userAgent") ? data["userAgent"].ToString() : "";
                string iReferer = data != null && data.ContainsKey("referer") ? data["referer"].ToString() : "";
                bool refSuccess = engine.ChangeAriaUri(pendingRef.Gid, pendingRef.OldUrl, checkUrl, iCookies, iUserAgent, iReferer);
                engine.ClearPendingRefresh();
                if (refSuccess)
                {
                    if (onNotification != null) onNotification("Download address refreshed: " + pendingRef.Filename);
                    var refResult = new { ok = true, refreshed = true, gid = pendingRef.Gid, filename = pendingRef.Filename, message = "Download address successfully refreshed and resumed!" };
                    return JsonHelper.Serialize(refResult);
                }
                return JsonHelper.Serialize(new { ok = false, message = "Download address refresh failed. Retry from the original task." });
            }
            string url = data != null && data.ContainsKey("url") ? data["url"].ToString().Trim() : "";
            string title = data != null && data.ContainsKey("title") ? data["title"].ToString() : "";
            string filename = data != null && data.ContainsKey("filename") ? data["filename"].ToString() : "";
            string category = data != null && data.ContainsKey("category") ? data["category"].ToString() : (data != null && data.ContainsKey("subfolder") ? data["subfolder"].ToString() : "");
            string quality = data != null && data.ContainsKey("quality") ? data["quality"].ToString() : "best";
            string cookies = data != null && data.ContainsKey("cookies") ? data["cookies"].ToString() : "";
            string userAgent = data != null && data.ContainsKey("userAgent") ? data["userAgent"].ToString() : "";
            string referer = data != null && data.ContainsKey("referer") ? data["referer"].ToString() : "";
            Dictionary<string, object> headers = null;
            if (data != null && data.ContainsKey("headers") && data["headers"] is Dictionary<string, object>)
            {
                headers = (Dictionary<string, object>)data["headers"];
            }

            // Only automatic browser interceptions are deduplicated.
            // Explicit user-initiated requests may always download again.
            // Older extension versions did not send autoIntercept.
            // Only explicit/manual invocations are exempt from deduplication.
            bool userInitiated = data != null && (
                (data.ContainsKey("userInitiated") &&
                 Convert.ToString(data["userInitiated"]).Equals("true", StringComparison.OrdinalIgnoreCase)) ||
                (data.ContainsKey("type") && !data.ContainsKey("autoIntercept")));
            bool automatic = !userInitiated;
            if (automatic && !engine.ReserveAutomaticIntercept(url, referer))
            {
                var ignored = new { ok = true, suppressed = true, reason = "already_active_or_recent" };
                return JsonHelper.Serialize(ignored);
            }

            var pending = engine.AddPending(url, title, filename, category, quality, cookies, userAgent, referer, headers, automatic);

            // Prompt Native IDM-Style Download Confirmation Dialog
            if (DownloaderAppContext.Instance != null)
            {
                DownloaderAppContext.Instance.PromptDownload(pending);
            }
            else
            {
                ThreadPool.QueueUserWorkItem(delegate
                {
                    try
                    {
                        DownloaderAppContext.LaunchDashboard(engine.AppDir);
                    }
                    catch { }
                });
            }

            if (onNotification != null)
            {
                onNotification("Download intercepted: " + pending.filename);
            }

            var respObj = new { ok = true, pendingId = pending.pendingId, pending = new { pendingId = pending.pendingId, filename = pending.filename } };
            return JsonHelper.Serialize(respObj);
        }

        private static string SafeGetString(Dictionary<string, object> dict, string key, string fallback = "")
        {
            if (dict == null || !dict.ContainsKey(key) || dict[key] == null) return fallback;
            return dict[key].ToString();
        }

        private static bool IsTrustedOrigin(string origin)
        {
            // Missing Origin remains supported for native clients and existing updater.
            // This is browser-origin filtering, not authentication of local processes.
            if (string.IsNullOrEmpty(origin)) return true;
            origin = origin.Trim();
            return origin.Equals("chrome-extension://" + BrowserInstaller.ExtensionId, StringComparison.OrdinalIgnoreCase)
                || origin.Equals("http://127.0.0.1:6801", StringComparison.OrdinalIgnoreCase)
                || origin.Equals("http://localhost:6801", StringComparison.OrdinalIgnoreCase);
        }

        private void SendHeaders(StreamWriter writer, int code, string status, string contentType, int length, string allowedOrigin = null)
        {
            string originToSend = allowedOrigin != null ? allowedOrigin : currentAllowedOrigin;
            writer.Write(string.Format("HTTP/1.1 {0} {1}\r\n", code, status));
            if (!string.IsNullOrEmpty(originToSend))
            {
                writer.Write("Access-Control-Allow-Origin: " + originToSend + "\r\n");
                writer.Write("Access-Control-Allow-Methods: GET, POST, OPTIONS\r\n");
                writer.Write("Access-Control-Allow-Headers: Content-Type\r\n");
            }
            writer.Write("Content-Type: " + contentType + "\r\n");
            writer.Write("Content-Length: " + length + "\r\n");
            writer.Write("Cache-Control: no-cache, no-store, must-revalidate\r\n");
            writer.Write("Pragma: no-cache\r\n");
            writer.Write("Expires: 0\r\n");
            writer.Write("Connection: close\r\n");
            writer.Write("\r\n");
            writer.Flush();
        }
    }

    public class ClipboardListener : NativeWindow, IDisposable
    {
        private Action onClipboard;

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool AddClipboardFormatListener(IntPtr hwnd);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool RemoveClipboardFormatListener(IntPtr hwnd);

        private const int WM_CLIPBOARDUPDATE = 0x031D;

        public ClipboardListener(Action onClipboard)
        {
            this.onClipboard = onClipboard;
            CreateParams cp = new CreateParams();
            cp.Parent = new IntPtr(-3); // HWND_MESSAGE
            this.CreateHandle(cp);
            AddClipboardFormatListener(this.Handle);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_CLIPBOARDUPDATE)
            {
                if (onClipboard != null) onClipboard();
            }
            base.WndProc(ref m);
        }

        public void Dispose()
        {
            try
            {
                RemoveClipboardFormatListener(this.Handle);
                this.DestroyHandle();
            }
            catch { }
        }
    }

    public static class WindowManager
    {
        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool SetForegroundWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        public static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool IsIconic(IntPtr hWnd);

        [DllImport("user32.dll")]
        public static extern void SwitchToThisWindow(IntPtr hWnd, bool fAltTab);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool BringWindowToTop(IntPtr hWnd);

        [DllImport("user32.dll")]
        public static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

        public static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);
        public static readonly IntPtr HWND_NOTOPMOST = new IntPtr(-2);
        public const uint SWP_NOMOVE = 0x0002;
        public const uint SWP_NOSIZE = 0x0001;
        public const uint SWP_SHOWWINDOW = 0x0040;

        [DllImport("user32.dll")]
        public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        public const int SW_RESTORE = 9;
        public const int SW_SHOW = 5;

        public delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

        [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        public static extern int GetWindowText(IntPtr hWnd, StringBuilder lpString, int nMaxCount);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool IsWindowVisible(IntPtr hWnd);

        public static int DashboardPid = 0;

        // A title match alone is not sufficient: an editor (e.g. Antigravity)
        // showing the FastDownloader project can have the same window title.
        private static bool IsDashboardBrowserProcess(Process p)
        {
            if (p == null || p.HasExited) return false;
            string name = p.ProcessName.ToLowerInvariant();
            return name == "msedge" || name == "chrome" || name == "brave";
        }

        private static bool IsDashboardTitle(string title)
        {
            return string.Equals(title, "FastDownloader Pro", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(title, "FastDownloader", StringComparison.OrdinalIgnoreCase);
        }

        public static bool FocusExistingWindow()
        {
            IntPtr found = IntPtr.Zero;

            // A previous PID is untrusted until confirmed to still belong to a browser
            // and its top-level window is the actual app window.
            if (DashboardPid > 0)
            {
                try
                {
                    Process p = Process.GetProcessById(DashboardPid);
                    IntPtr handle = p.MainWindowHandle;
                    if (IsDashboardBrowserProcess(p) && handle != IntPtr.Zero &&
                        IsWindowVisible(handle))
                    {
                        StringBuilder title = new StringBuilder(512);
                        GetWindowText(handle, title, title.Capacity);
                        if (IsDashboardTitle(title.ToString().Trim())) found = handle;
                    }
                }
                catch { }
                if (found == IntPtr.Zero) DashboardPid = 0;
            }

            // Only exact dashboard titles in known browser processes may be focused.
            // Never steal focus from AGY, VS Code, browsers with editor tabs or other apps.
            if (found == IntPtr.Zero)
            {
                EnumWindows(delegate(IntPtr handle, IntPtr state)
                {
                    if (!IsWindowVisible(handle)) return true;
                    StringBuilder title = new StringBuilder(512);
                    GetWindowText(handle, title, title.Capacity);
                    if (!IsDashboardTitle(title.ToString().Trim())) return true;
                    try
                    {
                        uint pid;
                        GetWindowThreadProcessId(handle, out pid);
                        Process proc = Process.GetProcessById((int)pid);
                        if (!IsDashboardBrowserProcess(proc)) return true;
                        found = handle;
                        DashboardPid = (int)pid;
                        return false;
                    }
                    catch { return true; }
                }, IntPtr.Zero);
            }

            if (found == IntPtr.Zero) return false;
            try
            {
                ShowWindow(found, IsIconic(found) ? SW_RESTORE : SW_SHOW);
                BringWindowToTop(found);
                SetForegroundWindow(found);
                return true;
            }
            catch { return false; }
        }
    }

    // Minimal pre-download sheet: only the decisions the user actually needs.
    // Unlike the legacy 560x395 window there is no fake turbo/resume marketing.
    // Native download dialogs must use the same theme as the dashboard, which
    // runs in a separate browser process and cannot share localStorage.
    public static class NativeDialogTheme
    {
        private static readonly object Sync = new object();
        public static string ThemeFile {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "FastDownloader", "ui-theme.txt"); }
        }
        public static string Normalize(string value)
        {
            string theme = (value ?? "").Trim().ToLowerInvariant();
            return theme == "light" || theme == "zaxcore" ? theme : "dark";
        }
        public static void Save(string theme)
        {
            theme = Normalize(theme);
            lock (Sync)
            {
                string dir = Path.GetDirectoryName(ThemeFile);
                Directory.CreateDirectory(dir);
                File.WriteAllText(ThemeFile, theme, new UTF8Encoding(false));
            }
        }
        public static string Read()
        {
            try { if (File.Exists(ThemeFile)) return Normalize(File.ReadAllText(ThemeFile)); }
            catch { }
            return "dark";
        }
    }

    public static class WindowsSafeFileName
    {
        // Win32 reserved names and forbidden punctuation are not always rejected
        // by Path.GetInvalidFileNameChars when tests run on non-Windows hosts.
        public static string Normalize(string incoming)
        {
            string name = (incoming ?? "").Trim().Trim('"');
            StringBuilder safe = new StringBuilder();
            foreach (char c in name)
            {
                if (c < 32 || "\\/:*?\"<>|".IndexOf(c) >= 0 ||
                    Array.IndexOf(Path.GetInvalidFileNameChars(), c) >= 0)
                    safe.Append(c == ':' ? " -" : "-");
                else
                    safe.Append(c);
            }
            name = Regex.Replace(safe.ToString(), @"[ ]{2,}", " ").Trim().TrimEnd(' ', '.');
            // Win32 reserves these basenames even when an extension is present.
            string stem = name.Split('.')[0].TrimEnd(' ');
            if (Regex.IsMatch(stem, @"^(CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])$",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
                name = "_" + name;
            if (string.IsNullOrWhiteSpace(name))
                name = "Download_" + DateTime.Now.ToString("yyyyMMdd_HHmmss");
            return name;
        }
    }

    // A genuinely native, theme-aware download confirmation, with no system
    // MessageBox for predictable filename issues and no nested browser window.
    public class DownloadConfirmDialog : Form
    {
        private sealed class Colors
        {
            public Color Base, Panel, Input, Border, Text, Muted, Accent, AccentText, Secondary, SecondaryText;
            public static Colors For(string theme)
            {
                if (theme == "light") return new Colors {
                    Base = Color.FromArgb(247, 250, 252), Panel = Color.White,
                    Input = Color.FromArgb(250, 252, 254), Border = Color.FromArgb(211, 223, 232),
                    Text = Color.FromArgb(20, 36, 51), Muted = Color.FromArgb(100, 116, 130),
                    Accent = Color.FromArgb(5, 150, 105), AccentText = Color.White,
                    Secondary = Color.FromArgb(234, 241, 246), SecondaryText = Color.FromArgb(34, 52, 68)
                };
                if (theme == "zaxcore") return new Colors {
                    Base = Color.FromArgb(30, 31, 34), Panel = Color.FromArgb(38, 40, 44),
                    Input = Color.FromArgb(44, 47, 52), Border = Color.FromArgb(67, 72, 78),
                    Text = Color.FromArgb(237, 240, 243), Muted = Color.FromArgb(156, 163, 173),
                    Accent = Color.FromArgb(63, 207, 122), AccentText = Color.FromArgb(20, 43, 28),
                    Secondary = Color.FromArgb(51, 57, 64), SecondaryText = Color.FromArgb(226, 235, 238)
                };
                return new Colors {
                    Base = Color.FromArgb(11, 15, 23), Panel = Color.FromArgb(19, 27, 39),
                    Input = Color.FromArgb(22, 32, 46), Border = Color.FromArgb(43, 59, 77),
                    Text = Color.FromArgb(241, 246, 248), Muted = Color.FromArgb(143, 162, 178),
                    Accent = Color.FromArgb(35, 211, 158), AccentText = Color.FromArgb(6, 38, 30),
                    Secondary = Color.FromArgb(32, 45, 61), SecondaryText = Color.FromArgb(227, 237, 241)
                };
            }
        }

        private sealed class Surface : Panel
        {
            public Color Fill = Color.FromArgb(22, 32, 46);
            public Color Stroke = Color.FromArgb(43, 59, 77);
            public int Corner = 11;
            public Surface()
            {
                SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint |
                         ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            }
            protected override void OnPaint(PaintEventArgs e)
            {
                e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                using (var path = MakePath(new Rectangle(0, 0, Width - 1, Height - 1), Corner))
                using (var fill = new SolidBrush(Fill))
                using (var border = new Pen(Stroke, 1F)) {
                    e.Graphics.FillPath(fill, path);
                    e.Graphics.DrawPath(border, path);
                }
            }
        }

        private sealed class Action : Button
        {
            public Color Fill, TextInk, BorderInk, CornerInk;
            public int Corner = 11;
            public bool AccentCorners;
            private bool hovered;
            public Action()
            {
                FlatStyle = FlatStyle.Flat;
                FlatAppearance.BorderSize = 0;
                Cursor = Cursors.Hand;
                SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint |
                         ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
                Font = new Font("Segoe UI", 9.5F, FontStyle.Bold);
            }
            protected override void OnMouseEnter(EventArgs e) { hovered = true; Invalidate(); base.OnMouseEnter(e); }
            protected override void OnMouseLeave(EventArgs e) { hovered = false; Invalidate(); base.OnMouseLeave(e); }
            protected override void OnPaint(PaintEventArgs e)
            {
                e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                var bg = hovered && Enabled ? ControlPaint.Light(Fill, .13F) : Fill;
                if (!Enabled) bg = ControlPaint.Dark(Fill, .10F);
                using (var path = MakePath(new Rectangle(0, 0, Width - 1, Height - 1), Corner))
                using (var brush = new SolidBrush(bg))
                using (var border = new Pen(BorderInk.IsEmpty ? bg : BorderInk, 1)) {
                    e.Graphics.FillPath(brush, path);
                    e.Graphics.DrawPath(border, path);
                }
                if (AccentCorners) {
                    using (var cornerPen = new Pen(CornerInk.IsEmpty ? TextInk : CornerInk, 1.5F)) {
                        const int inset = 2, leg = 8;
                        e.Graphics.DrawLine(cornerPen, inset, inset + leg, inset, inset);
                        e.Graphics.DrawLine(cornerPen, inset, inset, inset + leg, inset);
                        e.Graphics.DrawLine(cornerPen, Width - inset - leg, inset, Width - inset, inset);
                        e.Graphics.DrawLine(cornerPen, Width - inset, inset, Width - inset, inset + leg);
                        e.Graphics.DrawLine(cornerPen, Width - inset, Height - inset - leg, Width - inset, Height - inset);
                        e.Graphics.DrawLine(cornerPen, Width - inset - leg, Height - inset, Width - inset, Height - inset);
                        e.Graphics.DrawLine(cornerPen, inset, Height - inset - leg, inset, Height - inset);
                        e.Graphics.DrawLine(cornerPen, inset, Height - inset, inset + leg, Height - inset);
                    }
                }
                TextRenderer.DrawText(e.Graphics, Text, Font,
                    new Rectangle(5, 1, Width - 10, Height - 2), Enabled ? TextInk : ControlPaint.Dark(TextInk),
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
                    TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);
                if (Focused && ShowFocusCues)
                    ControlPaint.DrawFocusRectangle(e.Graphics, new Rectangle(4, 4, Width - 8, Height - 8));
            }
        }

        private static System.Drawing.Drawing2D.GraphicsPath MakePath(Rectangle r, int radius)
        {
            var path = new System.Drawing.Drawing2D.GraphicsPath();
            int d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
            if (d < 1) { path.AddRectangle(r); return path; }
            path.AddArc(r.Left, r.Top, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Top, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.Left, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        public bool Confirmed { get; private set; }
        public bool StartNow { get; private set; }
        public string FileName { get { return txtFileName.Text.Trim(); } }
        public string SaveDirectory { get { return txtSaveDir.Text.Trim(); } }
        public string Category {
            get { return cmbCategory.SelectedItem == null ? "General" :
                cmbCategory.SelectedItem.ToString(); }
        }

        private readonly TextBox txtFileName;
        private readonly TextBox txtSaveDir;
        private readonly ComboBox cmbCategory;
        private readonly Label fileHint;
        private readonly Button btnStart;
        private readonly Button btnLater;
        private readonly Button btnCancel;
        private readonly ToolTip tooltip;
        private readonly string baseDownloadsFolder;
        private readonly Colors palette;
        private Point dragStart, locationStart;
        private bool dragging;

        protected override CreateParams CreateParams
        {
            get {
                var cp = base.CreateParams;
                cp.ClassStyle |= 0x00020000; // Native Windows drop shadow
                return cp;
            }
        }

        private Label Caption(string text, int x, int y, int width)
        {
            return new Label {
                Text = text, Location = new Point(x, y), Size = new Size(width, 18),
                ForeColor = palette.Muted, BackColor = Color.Transparent,
                Font = new Font("Segoe UI", 8F, FontStyle.Bold)
            };
        }

        private TextBox Input(string value, int width)
        {
            return new TextBox {
                Text = value ?? "", Width = width, Height = 28,
                BorderStyle = BorderStyle.None, BackColor = palette.Input,
                ForeColor = palette.Text,
                Font = new Font("Segoe UI", 10F)
            };
        }

        private Surface InputBox(int x, int y, int width, int height)
        {
            return new Surface {
                Location = new Point(x, y), Size = new Size(width, height),
                Fill = palette.Input, Stroke = palette.Border, Corner = 9
            };
        }

        private Action Button(string text, int x, int y, int w, int h, bool primary, bool quiet = false)
        {
            return new Action {
                Text = text, Location = new Point(x, y), Size = new Size(w, h),
                Corner = 10,
                Fill = primary ? palette.Accent : quiet ? palette.Base : palette.Secondary,
                TextInk = primary ? palette.AccentText : quiet ? palette.Muted : palette.SecondaryText,
                BorderInk = quiet ? palette.Border : Color.Empty,
                CornerInk = palette.Accent,
                AccentCorners = !quiet
            };
        }

        private Label DisplayText(string text, int x, int y, int width, int height, float size, bool bold, Color color)
        {
            return new Label {
                Text = text, Location = new Point(x, y), Size = new Size(width, height),
                BackColor = Color.Transparent, ForeColor = color,
                Font = new Font("Segoe UI", size, bold ? FontStyle.Bold : FontStyle.Regular),
                AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft
            };
        }

        public DownloadConfirmDialog(PendingDownloadInfo pending, string baseDownloadsFolder)
        {
            this.baseDownloadsFolder = baseDownloadsFolder;
            this.palette = Colors.For(NativeDialogTheme.Read());
            Confirmed = false;
            StartNow = true;
            Text = "FastDownloader — New download";
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = true;
            StartPosition = FormStartPosition.CenterScreen;
            TopMost = true;
            AutoScaleMode = AutoScaleMode.Dpi;
            ClientSize = new Size(700, 450);
            BackColor = palette.Base;
            ForeColor = palette.Text;
            Font = new Font("Segoe UI", 9F);
            DoubleBuffered = true;
            tooltip = new ToolTip { AutoPopDelay = 15000, InitialDelay = 250, ReshowDelay = 150 };
            UpdateCornerRegion();

            // Clear hierarchy and intentional use of space, no separate dark
            // header/footer slabs or browser-like HTML control pretending to be native.
            var iconTile = new Surface {
                Location = new Point(24, 23), Size = new Size(46, 46),
                Fill = palette.Secondary, Stroke = palette.Border, Corner = 12
            };
            var arrow = DisplayText("↓", 0, 3, 46, 38, 20, true, palette.Accent);
            arrow.TextAlign = ContentAlignment.MiddleCenter;
            iconTile.Controls.Add(arrow);
            Controls.Add(iconTile);

            var headline = DisplayText("New download", 88, 18, 400, 32, 16F, true, palette.Text);
            var tagline = DisplayText("Choose how and where to save this file", 89, 50, 400, 22, 9.5F, false, palette.Muted);
            Controls.Add(headline);
            Controls.Add(tagline);

            var readyChip = new Surface {
                Location = new Point(526, 29), Size = new Size(104, 27),
                Fill = palette.Panel, Stroke = palette.Border, Corner = 13
            };
            var readyLabel = DisplayText("●  READY", 8, 1, 88, 24, 8F, true, palette.Accent);
            readyLabel.TextAlign = ContentAlignment.MiddleCenter;
            readyChip.Controls.Add(readyLabel);
            Controls.Add(readyChip);

            var exit = Button("×", 646, 25, 38, 32, false, true);
            exit.Font = new Font("Segoe UI", 11F);
            exit.TabStop = false;
            exit.Click += (s, e) => CancelDownload();
            Controls.Add(exit);

            // A thin separator is a lighter, more precise visual structure.
            var divider = new Panel { Location = new Point(24, 90), Size = new Size(652, 1), BackColor = palette.Border };
            Controls.Add(divider);
            foreach (Control headerPart in new Control[] { iconTile, headline, tagline }) {
                headerPart.MouseDown += (s, e) => {
                    dragging = e.Button == MouseButtons.Left;
                    if (dragging) { dragStart = Cursor.Position; locationStart = Location; }
                };
                headerPart.MouseMove += (s, e) => {
                    if (!dragging || e.Button != MouseButtons.Left) return;
                    var p = Cursor.Position;
                    Location = new Point(locationStart.X + p.X - dragStart.X,
                        locationStart.Y + p.Y - dragStart.Y);
                };
                headerPart.MouseUp += (s, e) => dragging = false;
            }

            string sourceUrl = pending == null ? "" : pending.url ?? "";
            string category = pending == null || string.IsNullOrWhiteSpace(pending.category)
                ? "General" : pending.category;
            if (category == "General" && MediaUrlHelper.IsMediaPlatformUrl(sourceUrl))
                category = "Video";

            string initialName = pending == null ? "" : pending.filename ?? "";
            string low = initialName.ToLowerInvariant().Trim();
            if (string.IsNullOrWhiteSpace(initialName) || low == "browser download" ||
                low == "download" || low == "main" || low == "facebook" ||
                low.Contains("unknown_video")) {
                string candidate = pending == null ? "" : pending.title ?? "";
                string clow = candidate.ToLowerInvariant();
                initialName = !string.IsNullOrWhiteSpace(candidate) && clow != "download" &&
                    clow != "main" && !clow.Contains("unknown_video") ?
                    candidate : "Download_" + DateTime.Now.ToString("yyyyMMdd_HHmmss");
            }
            if (string.IsNullOrEmpty(Path.GetExtension(initialName))) {
                if (category == "Video") initialName += ".mp4";
                else if (category == "Music") initialName += ".mp3";
            }
            string safeName = WindowsSafeFileName.Normalize(initialName);
            // Keep the edit fields in a focused left column and use the right
            // column for the source and category details already needed here.
            Controls.Add(Caption("FILE NAME", 26, 108, 640));
            var nameBox = InputBox(24, 130, 652, 46);
            txtFileName = Input(safeName, 626);
            txtFileName.Location = new Point(14, 13);
            txtFileName.TabIndex = 0;
            if (Regex.IsMatch(safeName, @"[\u0600-\u06FF]")) txtFileName.RightToLeft = RightToLeft.Yes;
            nameBox.Controls.Add(txtFileName);
            Controls.Add(nameBox);

            fileHint = DisplayText(safeName != initialName ?
                "Filename cleaned for Windows: unsupported characters replaced." :
                "Filename is editable. Unsupported Windows characters are corrected automatically.",
                27, 178, 640, 20, 8F, false, palette.Muted);
            Controls.Add(fileHint);
            txtFileName.TextChanged += (s, e) => {
                string current = txtFileName.Text;
                fileHint.Text = WindowsSafeFileName.Normalize(current) != current.Trim() ?
                    "Unsupported filename characters will be replaced automatically." :
                    "Ready to save";
            };
            txtFileName.Leave += (s, e) => NormalizeFilename();

            Controls.Add(Caption("SAVE LOCATION", 26, 213, 640));
            var pathBox = InputBox(24, 233, 652, 44);
            txtSaveDir = Input(baseDownloadsFolder ?? "", 510);
            txtSaveDir.Location = new Point(14, 12);
            txtSaveDir.TabIndex = 1;
            pathBox.Controls.Add(txtSaveDir);
            var browse = Button("Browse", 539, 6, 101, 32, false);
            browse.Font = new Font("Segoe UI", 9F, FontStyle.Bold);
            browse.TabIndex = 2;
            browse.Click += (s, e) => {
                using (var folder = new FolderBrowserDialog()) {
                    folder.Description = "Select a folder for this download";
                    folder.SelectedPath = Directory.Exists(txtSaveDir.Text) ?
                        txtSaveDir.Text : this.baseDownloadsFolder;
                    folder.ShowNewFolderButton = true;
                    if (folder.ShowDialog(this) == DialogResult.OK)
                        txtSaveDir.Text = folder.SelectedPath;
                }
            };
            pathBox.Controls.Add(browse);
            Controls.Add(pathBox);

            string host = "Direct link";
            try {
                var uri = new Uri(sourceUrl);
                host = uri.Host.StartsWith("www.") ? uri.Host.Substring(4) : uri.Host;
            } catch { }

            // Use the full dialog width for the two editable fields, then place
            // category and source side by side to keep the form balanced.
            Controls.Add(Caption("CATEGORY", 26, 291, 218));
            var categoryBox = InputBox(24, 315, 220, 42);
            cmbCategory = new ComboBox {
                Location = new Point(10, 9), Size = new Size(200, 24),
                DropDownStyle = ComboBoxStyle.DropDownList,
                FlatStyle = FlatStyle.Flat, BackColor = palette.Input,
                ForeColor = palette.Text,
                Font = new Font("Segoe UI", 9F), TabIndex = 3
            };
            cmbCategory.DrawMode = DrawMode.OwnerDrawFixed;
            cmbCategory.ItemHeight = 20;
            cmbCategory.DrawItem += (s, e) => {
                if (e.Index < 0) return;
                bool selected = (e.State & DrawItemState.Selected) != 0;
                using (var brush = new SolidBrush(selected ? palette.Secondary : palette.Input))
                    e.Graphics.FillRectangle(brush, e.Bounds);
                TextRenderer.DrawText(e.Graphics, cmbCategory.Items[e.Index].ToString(), cmbCategory.Font,
                    e.Bounds, palette.Text,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
            };
            cmbCategory.Items.AddRange(new object[] {
                "General", "Compressed", "Programs", "Video", "Music", "Documents"
            });
            int index = cmbCategory.Items.IndexOf(category);
            cmbCategory.SelectedIndex = index < 0 ? 0 : index;
            categoryBox.Controls.Add(cmbCategory);
            Controls.Add(categoryBox);

            Controls.Add(Caption("SOURCE", 266, 291, 410));
            var sourceBox = InputBox(264, 315, 412, 42);
            var sourceName = DisplayText(host, 10, 5, 268, 31, 9F, true, palette.Text);
            sourceName.AutoEllipsis = true;
            tooltip.SetToolTip(sourceName, sourceUrl);
            sourceBox.Controls.Add(sourceName);
            var copy = Button("Copy link", 286, 6, 116, 30, false);
            copy.Font = new Font("Segoe UI", 8.5F, FontStyle.Bold);
            copy.TabIndex = 4;
            tooltip.SetToolTip(copy, sourceUrl);
            copy.Click += (s, e) => {
                if (string.IsNullOrEmpty(sourceUrl)) return;
                try { Clipboard.SetText(sourceUrl); copy.Text = "Copied ✓"; }
                catch { copy.Text = "Unavailable"; }
            };
            sourceBox.Controls.Add(copy);
            Controls.Add(sourceBox);

            var rule = new Panel { Location = new Point(24, 375), Size = new Size(652, 1), BackColor = palette.Border };
            Controls.Add(rule);
            btnCancel = Button("Cancel", 24, 392, 132, 40, false, true);
            btnCancel.TabIndex = 6;
            btnCancel.Click += (s, e) => CancelDownload();
            btnLater = Button("Save for later", 168, 392, 186, 40, false);
            btnLater.TabIndex = 5;
            btnLater.Click += (s, e) => ConfirmDownload(false);
            btnStart = Button("↓  Start download", 366, 392, 310, 40, true);
            btnStart.TabIndex = 4;
            btnStart.Click += (s, e) => ConfirmDownload(true);
            Controls.Add(btnCancel);
            Controls.Add(btnLater);
            Controls.Add(btnStart);

            AcceptButton = btnStart;
            CancelButton = btnCancel;
            Shown += (s, e) => { txtFileName.Focus(); txtFileName.SelectAll(); };
            Resize += (s, e) => UpdateCornerRegion();
            FormClosed += (s, e) => tooltip.Dispose();
        }

        private void NormalizeFilename()
        {
            string original = txtFileName.Text;
            string normalized = WindowsSafeFileName.Normalize(original);
            if (original != normalized) {
                txtFileName.Text = normalized;
                fileHint.Text = "Filename corrected for Windows compatibility.";
            }
        }

        private void ConfirmDownload(bool startNow)
        {
            NormalizeFilename();
            if (string.IsNullOrWhiteSpace(SaveDirectory)) {
                fileHint.Text = "Choose a destination folder before downloading.";
                txtSaveDir.Focus();
                return;
            }
            try {
                Directory.CreateDirectory(SaveDirectory);
            } catch (Exception ex) {
                fileHint.Text = "Cannot save to that folder: " + ex.Message;
                txtSaveDir.Focus();
                return;
            }
            Confirmed = true;
            StartNow = startNow;
            DialogResult = DialogResult.OK;
            Close();
        }

        private void CancelDownload()
        {
            Confirmed = false;
            StartNow = false;
            DialogResult = DialogResult.Cancel;
            Close();
        }

        private void UpdateCornerRegion()
        {
            if (Width < 24 || Height < 24) return;
            using (var path = MakePath(new Rectangle(0, 0, Width, Height), 15)) {
                Region old = Region;
                Region = new Region(path);
                if (old != null) old.Dispose();
            }
        }
    }

    public class UnifiedTaskInfo
    {
        public string Gid { get; set; }
        public string Name { get; set; }
        public long TotalLength { get; set; }
        public long CompletedLength { get; set; }
        public long DownloadSpeed { get; set; }
        public int Progress { get; set; }
        public long Eta { get; set; }
        public string Status { get; set; }
        public string FilePath { get; set; }
        public string Url { get; set; }
        public string Engine { get; set; }
        public string StatusMessage { get; set; }
        public int NumConnections { get; set; }

        public UnifiedTaskInfo()
        {
            NumConnections = 0;
            Status = "connecting";
        }
    }

    public class ModernProgressBar : Control
    {
        private int val = 0;
        public int Value
        {
            get { return val; }
            set
            {
                int clamped = Math.Max(0, Math.Min(100, value));
                if (val != clamped)
                {
                    val = clamped;
                    Invalidate();
                }
            }
        }

        public ModernProgressBar()
        {
            this.SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
            this.BackColor = Color.FromArgb(28, 30, 36);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Graphics g = e.Graphics;
            int w = ClientSize.Width;
            int h = ClientSize.Height;
            if (w < 2 || h < 2) return;

            // Anti-aliased rounded rail reused by the transfer window and tray.
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.Clear(BackColor);
            using (var rail = RoundedPath(new Rectangle(0, 0, w, h), h / 2))
            using (var railBrush = new SolidBrush(Color.FromArgb(48, 57, 71)))
            {
                g.FillPath(railBrush, rail);
            }

            int filled = (int)Math.Round((val / 100.0) * w);
            if (filled > 0)
            {
                using (var fillBrush = new SolidBrush(Color.FromArgb(36, 199, 151)))
                {
                    if (filled < 4)
                        g.FillRectangle(fillBrush, 0, 0, filled, h);
                    else
                    {
                        using (var fill = RoundedPath(new Rectangle(0, 0, filled, h),
                            Math.Min(h / 2, filled / 2)))
                            g.FillPath(fillBrush, fill);
                    }
                }
            }
        }

        private static System.Drawing.Drawing2D.GraphicsPath RoundedPath(Rectangle rect, int radius)
        {
            var path = new System.Drawing.Drawing2D.GraphicsPath();
            int d = Math.Max(2, radius * 2);
            path.AddArc(rect.Left, rect.Top, d, d, 180, 90);
            path.AddArc(rect.Right - d, rect.Top, d, d, 270, 90);
            path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
            path.AddArc(rect.Left, rect.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }
    }

    public class ChunkVisualizerPanel : Panel
    {
        private int numChunks = 16;
        private int progressPct = 0;
        private bool isDownloading = true;

        public ChunkVisualizerPanel()
        {
            this.DoubleBuffered = true;
            this.BackColor = Color.FromArgb(18, 19, 22);
        }

        public void UpdateProgress(int pct, bool downloading)
        {
            if (this.progressPct != pct || this.isDownloading != downloading)
            {
                this.progressPct = pct;
                this.isDownloading = downloading;
                this.Invalidate();
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Graphics g = e.Graphics;

            int w = this.ClientSize.Width;
            int h = this.ClientSize.Height;
            if (w <= 0 || h <= 0) return;

            int gap = 2;
            int blockWidth = (w - (numChunks - 1) * gap) / numChunks;
            if (blockWidth < 2) blockWidth = 2;

            int filledBlocks = (int)((progressPct / 100.0) * numChunks);
            if (progressPct > 0 && filledBlocks == 0) filledBlocks = 1;

            using (Brush darkBrush = new SolidBrush(Color.FromArgb(34, 37, 46)))
            using (Brush filledBrush = new SolidBrush(Color.FromArgb(16, 185, 129)))
            using (Brush activeBrush = new SolidBrush(Color.FromArgb(6, 182, 212)))
            {
                for (int i = 0; i < numChunks; i++)
                {
                    int x = i * (blockWidth + gap);
                    Rectangle rect = new Rectangle(x, 1, blockWidth, h - 2);

                    if (i < filledBlocks)
                    {
                        g.FillRectangle(filledBrush, rect);
                    }
                    else if (i == filledBlocks && isDownloading && progressPct < 100)
                    {
                        g.FillRectangle(activeBrush, rect);
                    }
                    else
                    {
                        g.FillRectangle(darkBrush, rect);
                    }
                }
            }
        }
    }

    // Compact transfer window: engine-reported metrics only, no simulated streams.
    public class DownloadProgressDialog : Form
    {
        private readonly EngineManager engine;
        private readonly string gid;
        private readonly string saveDir;
        private readonly System.Windows.Forms.Timer pollTimer;
        private readonly Label lblStatus;
        private readonly Label lblPct;
        private readonly Label lblSizeInfo;
        private readonly Label lblSpeed;
        private readonly Label lblTimeLeft;
        private readonly Label lblResume;
        private readonly Label lblConnections;
        private readonly ModernProgressBar progBar;
        private readonly CheckBox chkOpenComplete;
        private readonly CheckBox chkShutdown;
        private readonly Button btnPauseResume;
        private readonly Button btnCancel;
        private readonly Button btnHide;
        private readonly ToolTip statusTooltip;

        private bool isPaused;
        private bool isRepairingFfmpeg;
        private string ffmpegRepairStatus = "";
        private bool hasCompleted;
        private readonly DateTime openedAt = DateTime.UtcNow;
        private static readonly Color Surface = Color.FromArgb(20, 24, 32);
        private static readonly Color PanelColor = Color.FromArgb(29, 35, 45);
        private static readonly Color Secondary = Color.FromArgb(163, 179, 197);
        private static readonly Color Accent = Color.FromArgb(36, 199, 151);

        public DownloadProgressDialog(EngineManager engine, string gid, string filename, string url, string saveDir)
        {
            this.engine = engine;
            this.gid = gid;
            this.saveDir = saveDir;

            // Keep the native title bar short even for very long Arabic video titles.
            Text = "FastDownloader - Transfer";
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = true;
            StartPosition = FormStartPosition.CenterScreen;
            AutoScaleMode = AutoScaleMode.Font;
            ClientSize = new Size(452, 306);
            BackColor = Surface;
            ForeColor = Color.White;
            Font = new Font("Segoe UI", 9F);

            try
            {
                string iconPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "app.ico");
                if (File.Exists(iconPath)) Icon = new Icon(iconPath);
            }
            catch { }

            statusTooltip = new ToolTip { AutoPopDelay = 10000, InitialDelay = 350, ReshowDelay = 250 };

            Panel header = new Panel { Dock = DockStyle.Top, Height = 76, BackColor = Surface };
            Label brand = new Label {
                Text = "FASTDOWNLOADER  /  TRANSFER", Location = new Point(17, 7),
                Size = new Size(410, 19), ForeColor = Accent,
                Font = new Font("Segoe UI", 8F, FontStyle.Bold)
            };
            Label fileTitle = new Label {
                Text = string.IsNullOrWhiteSpace(filename) ? "New download" : filename,
                Location = new Point(17, 27), Size = new Size(418, 22),
                Font = new Font("Segoe UI", 10F, FontStyle.Bold),
                ForeColor = Color.White, AutoEllipsis = true
            };
            lblStatus = new Label {
                Text = "Connecting to source...", Location = new Point(17, 52),
                Size = new Size(418, 19), ForeColor = Secondary,
                Font = new Font("Segoe UI", 8.5F), AutoEllipsis = true
            };
            statusTooltip.SetToolTip(fileTitle, filename ?? "");
            if (!string.IsNullOrEmpty(url)) statusTooltip.SetToolTip(brand, url);
            header.Controls.Add(brand);
            header.Controls.Add(fileTitle);
            header.Controls.Add(lblStatus);
            Controls.Add(header);

            progBar = new ModernProgressBar {
                Location = new Point(17, 89), Size = new Size(349, 10)
            };
            Controls.Add(progBar);
            lblPct = new Label {
                Text = "--", Location = new Point(375, 83),
                Size = new Size(61, 24), TextAlign = ContentAlignment.MiddleRight,
                Font = new Font("Segoe UI", 10F, FontStyle.Bold)
            };
            Controls.Add(lblPct);

            Panel stats = new Panel {
                Location = new Point(14, 112), Size = new Size(424, 67),
                BackColor = PanelColor
            };
            stats.Controls.Add(StatCaption("DOWNLOADED", 12, 8, 145));
            stats.Controls.Add(StatCaption("SPEED", 164, 8, 108));
            stats.Controls.Add(StatCaption("TIME LEFT", 288, 8, 122));
            lblSizeInfo = StatValue("0 B / unknown", 12, 29, 147);
            lblSpeed = StatValue("0 B/s", 164, 29, 112);
            lblTimeLeft = StatValue("Waiting", 288, 29, 121);
            stats.Controls.Add(lblSizeInfo);
            stats.Controls.Add(lblSpeed);
            stats.Controls.Add(lblTimeLeft);
            Controls.Add(stats);

            lblConnections = new Label {
                Text = "Connections: --", Location = new Point(17, 186),
                Size = new Size(156, 20), ForeColor = Secondary,
                Font = new Font("Segoe UI", 8F), AutoEllipsis = true
            };
            lblResume = new Label {
                Text = "Resume: depends on source", Location = new Point(177, 186),
                Size = new Size(258, 20), ForeColor = Secondary,
                Font = new Font("Segoe UI", 8F), AutoEllipsis = true
            };
            Controls.Add(lblConnections);
            Controls.Add(lblResume);

            chkOpenComplete = new CheckBox {
                Text = "Open when complete", Location = new Point(17, 209),
                Size = new Size(200, 22), ForeColor = Secondary,
                Font = new Font("Segoe UI", 8.5F)
            };
            chkShutdown = new CheckBox {
                // The existing action puts Windows to sleep; do not label it as power off.
                Text = "Sleep PC when done", Location = new Point(232, 209),
                Size = new Size(205, 22), ForeColor = Secondary,
                Font = new Font("Segoe UI", 8.5F)
            };
            Controls.Add(chkOpenComplete);
            Controls.Add(chkShutdown);

            Label limitLabel = new Label {
                Text = "Speed limit", Location = new Point(17, 236),
                Size = new Size(78, 18), ForeColor = Secondary,
                Font = new Font("Segoe UI", 8F)
            };
            ComboBox cmbSpeedLimit = new ComboBox {
                Location = new Point(99, 232), Size = new Size(158, 24),
                DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Flat,
                BackColor = PanelColor, ForeColor = Color.White
            };
            cmbSpeedLimit.Items.AddRange(new object[] {
                "Unlimited", "500 KB/s", "1 MB/s", "2 MB/s", "5 MB/s", "10 MB/s"
            });
            cmbSpeedLimit.SelectedIndex = 0;
            cmbSpeedLimit.SelectedIndexChanged += (s, e) => {
                switch (cmbSpeedLimit.SelectedIndex)
                {
                    case 0: engine.SetSpeedLimit("0"); break;
                    case 1: engine.SetSpeedLimit("500K"); break;
                    case 2: engine.SetSpeedLimit("1M"); break;
                    case 3: engine.SetSpeedLimit("2M"); break;
                    case 4: engine.SetSpeedLimit("5M"); break;
                    case 5: engine.SetSpeedLimit("10M"); break;
                }
            };
            Controls.Add(limitLabel);
            Controls.Add(cmbSpeedLimit);

            Panel footer = new Panel {
                Dock = DockStyle.Bottom, Height = 47,
                BackColor = Color.FromArgb(26, 31, 41)
            };
            btnPauseResume = ActionButton("Pause", 128, 99, false);
            btnCancel = ActionButton("Cancel", 234, 96, false);
            btnHide = ActionButton("Hide", 337, 98, true);

            btnPauseResume.Click += (s, e) => {
                if (!btnPauseResume.Enabled || isRepairingFfmpeg) return;
                var current = engine.GetTaskInfo(gid);
                if (current != null && current.Status == "error" &&
                    (current.StatusMessage ?? "").StartsWith("FFmpeg missing", StringComparison.OrdinalIgnoreCase))
                {
                    if (engine.VideoUpdateService == null) return;
                    DialogResult accepted = MessageBox.Show(this,
                        "High-quality video/audio needs FFmpeg. Repair downloads about 196 MB " +
                        "from the official verified source. Continue?",
                        "Install video merger", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
                    if (accepted != DialogResult.Yes) return;
                    isRepairingFfmpeg = true;
                    btnPauseResume.Enabled = false;
                    btnPauseResume.Text = "Repairing";
                    ffmpegRepairStatus = "Downloading verified video tools...";
                    ThreadPool.QueueUserWorkItem(_ =>
                    {
                        var result = engine.VideoUpdateService.RepairFfmpeg(message =>
                        {
                            ffmpegRepairStatus = message;
                        });
                        try
                        {
                            if (IsDisposed) return;
                            BeginInvoke((Action)(() =>
                            {
                                isRepairingFfmpeg = false;
                                if (result.ok) engine.ResumeTask(gid);
                                else
                                {
                                    // Keep the task's error state and its useful repair explanation.
                                    foreach (YtTaskInfo item in engine.GetYtTasksSnapshot())
                                        if (item.Gid == gid) { item.StatusMessage = result.message; break; }
                                }
                                PollProgress();
                            }));
                        }
                        catch { }
                    });
                    return;
                }
                if (isPaused)
                {
                    engine.ResumeTask(gid);
                    isPaused = false;
                    btnPauseResume.Text = "Pause";
                    lblStatus.Text = "Reconnecting...";
                    lblStatus.ForeColor = Secondary;
                }
                else
                {
                    engine.PauseTask(gid);
                    isPaused = true;
                    btnPauseResume.Text = "Resume";
                    lblStatus.Text = "Paused";
                    lblStatus.ForeColor = Color.FromArgb(245, 176, 82);
                }
            };
            btnCancel.Click += (s, e) => {
                if (MessageBox.Show(this, "Remove this download from the list?",
                    "Cancel download", MessageBoxButtons.YesNo,
                    MessageBoxIcon.Question) != DialogResult.Yes) return;
                pollTimer.Stop();
                engine.RemoveTask(gid);
                Close();
            };
            btnHide.Click += (s, e) => Close();

            footer.Controls.Add(btnPauseResume);
            footer.Controls.Add(btnCancel);
            footer.Controls.Add(btnHide);
            Controls.Add(footer);

            AcceptButton = btnHide;
            CancelButton = btnHide;
            pollTimer = new System.Windows.Forms.Timer { Interval = 500 };
            pollTimer.Tick += (s, e) => PollProgress();
            Shown += (s, e) => PollProgress();
            FormClosing += (s, e) => pollTimer.Stop();
            pollTimer.Start();
        }

        private static Label StatCaption(string text, int x, int y, int w)
        {
            return new Label {
                Text = text, Location = new Point(x, y), Size = new Size(w, 18),
                Font = new Font("Segoe UI", 7.5F, FontStyle.Bold),
                ForeColor = Color.FromArgb(155, 171, 190)
            };
        }

        private static Label StatValue(string text, int x, int y, int w)
        {
            return new Label {
                Text = text, Location = new Point(x, y), Size = new Size(w, 25),
                AutoEllipsis = true,
                Font = new Font("Segoe UI", 10F, FontStyle.Bold),
                ForeColor = Color.White
            };
        }

        private static Button ActionButton(string label, int x, int width, bool primary)
        {
            Button button = new Button {
                Text = label, Location = new Point(x, 8), Size = new Size(width, 30),
                FlatStyle = FlatStyle.Flat, Cursor = Cursors.Hand,
                Font = new Font("Segoe UI", 8.5F, primary ? FontStyle.Bold : FontStyle.Regular),
                BackColor = primary ? Accent : Color.FromArgb(40, 48, 61),
                ForeColor = primary ? Color.FromArgb(12, 36, 31) : Color.White
            };
            button.FlatAppearance.BorderSize = 0;
            return button;
        }

        private void PollProgress()
        {
            if (hasCompleted) return;
            UnifiedTaskInfo task = engine.GetTaskInfo(gid);
            if (task == null)
            {
                lblStatus.Text = (DateTime.UtcNow - openedAt).TotalSeconds > 20 ?
                    "Download engine not responding. Check the connection." :
                    "Connecting to download engine...";
                lblStatus.ForeColor = Color.FromArgb(245, 176, 82);
                statusTooltip.SetToolTip(lblStatus, lblStatus.Text);
                return;
            }

            progBar.Value = task.Progress;
            lblPct.Text = task.TotalLength > 0 ?
                Math.Min(100.0, task.CompletedLength * 100.0 / task.TotalLength)
                    .ToString("0.0", CultureInfo.InvariantCulture) + "%" :
                (task.CompletedLength > 0 ? "..." : "--");
            lblSizeInfo.Text = UrlProbeHelper.FormatBytes(task.CompletedLength) +
                " / " + (task.TotalLength > 0 ? UrlProbeHelper.FormatBytes(task.TotalLength) : "unknown");
            lblSpeed.Text = UrlProbeHelper.FormatBytes(task.DownloadSpeed) + "/s";
            lblTimeLeft.Text = task.Eta > 0 ? UrlProbeHelper.FormatEta(task.Eta) :
                (task.Progress >= 100 ? "00:00" :
                 (task.CompletedLength == 0 ? "Waiting" : "Calculating"));
            lblConnections.Text = task.Engine == "aria2" ?
                "Connections: " + task.NumConnections.ToString(CultureInfo.InvariantCulture) :
                "Video stream";
            lblResume.Text = task.Engine == "yt-dlp" ?
                "Resume: source-dependent" : "Resume: if supported";
            lblPct.ForeColor = task.Status == "error" ? Color.FromArgb(248, 113, 113) : Color.White;

            if (task.Status == "paused" || task.Status == "waiting")
            {
                isPaused = true;
                btnPauseResume.Enabled = task.Status == "paused";
                btnPauseResume.Text = "Resume";
                lblStatus.Text = task.Status == "waiting" ? "Queued, waiting for a slot" : "Paused";
                lblStatus.ForeColor = Color.FromArgb(245, 176, 82);
            }
            else if (task.Status == "downloading" || task.Status == "active" ||
                     task.Status == "processing")
            {
                isPaused = false;
                btnPauseResume.Enabled = true;
                btnPauseResume.Text = "Pause";
                lblStatus.Text = task.Status == "processing" ?
                    (string.IsNullOrEmpty(task.StatusMessage) ? "Merging media..." : task.StatusMessage) :
                    (!string.IsNullOrEmpty(task.StatusMessage) ? task.StatusMessage :
                     (task.DownloadSpeed > 0 ? "Downloading..." : "Checking source..."));
                lblStatus.ForeColor = task.DownloadSpeed > 0 ? Accent : Secondary;
            }
            else if (task.Status == "error" || task.Status == "removed")
            {
                isPaused = true;
                bool canRetry = task.Engine == "yt-dlp" && task.Status == "error";
                btnPauseResume.Enabled = canRetry;
                btnPauseResume.Text = canRetry &&
                    (task.StatusMessage ?? "").StartsWith("FFmpeg missing", StringComparison.OrdinalIgnoreCase) ?
                    "Repair" : (canRetry ? "Retry" : "Failed");
                lblStatus.Text = !string.IsNullOrEmpty(task.StatusMessage) ?
                    task.StatusMessage : "Transfer failed. Check the link.";
                lblStatus.ForeColor = Color.FromArgb(248, 113, 113);
                lblTimeLeft.Text = "--";
            }
            if (isRepairingFfmpeg)
            {
                lblStatus.Text = ffmpegRepairStatus;
                lblStatus.ForeColor = Secondary;
                btnPauseResume.Enabled = false;
                btnPauseResume.Text = "Repairing";
            }
            statusTooltip.SetToolTip(lblStatus, lblStatus.Text);

            if (task.Status != "complete" && task.Status != "completed") return;
            hasCompleted = true;
            pollTimer.Stop();
            string finalPath = task.FilePath;
            if (string.IsNullOrEmpty(finalPath) && !string.IsNullOrEmpty(saveDir))
                finalPath = Path.Combine(saveDir, task.Name);
            if (chkOpenComplete.Checked && !string.IsNullOrEmpty(finalPath) && File.Exists(finalPath))
            {
                try { Process.Start(finalPath); } catch { }
            }
            if (chkShutdown.Checked)
            {
                try { Application.SetSuspendState(PowerState.Suspend, false, false); } catch { }
            }
            Close();
            if (DownloaderAppContext.Instance != null)
                DownloaderAppContext.Instance.ShowCompleteDialog(task.Gid, task.Name, finalPath, task.TotalLength);
        }
    }

    // A small, borderless Windows notification: no redundant title bar or large footer.
    // The full file card supports native drag-and-drop into Explorer/Desktop.
    public class DownloadCompleteDialog : Form
    {
        private readonly string filePath;
        private readonly ToolTip tooltip;
        private Point fileDragStart;
        private Point windowDragStart;
        private Point windowStartLocation;
        private bool fileDragArmed;
        private bool windowDragArmed;

        private static readonly Color BackgroundInk = Color.FromArgb(16, 21, 30);
        private static readonly Color CardInk = Color.FromArgb(29, 37, 50);
        private static readonly Color TextDim = Color.FromArgb(155, 172, 192);
        private static readonly Color Mint = Color.FromArgb(53, 216, 169);

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams p = base.CreateParams;
                p.ExStyle |= 0x00000008; // Topmost; match previous completion alert.
                p.ClassStyle |= 0x00020000; // CS_DROPSHADOW for the borderless form.
                return p;
            }
        }

        public DownloadCompleteDialog(string filename, string filePath, long totalLength)
        {
            this.filePath = filePath;
            Text = "FastDownloader - Download ready";
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = true;
            StartPosition = FormStartPosition.CenterScreen;
            TopMost = true;
            AutoScaleMode = AutoScaleMode.Font;
            ClientSize = new Size(440, 180);
            BackColor = BackgroundInk;
            ForeColor = Color.White;
            Font = new Font("Segoe UI", 9F);
            DoubleBuffered = true;
            UpdateCornerRegion();

            tooltip = new ToolTip { AutoPopDelay = 10000, InitialDelay = 250, ReshowDelay = 150 };
            string fullName = !string.IsNullOrWhiteSpace(filename) ? filename :
                (!string.IsNullOrWhiteSpace(filePath) ? Path.GetFileName(filePath) : "Downloaded file");
            string displaySize = totalLength > 0 ? UrlProbeHelper.FormatBytes(totalLength) : "Saved";
            bool fileAvailable = !string.IsNullOrWhiteSpace(filePath) && File.Exists(filePath);

            Panel success = new Panel {
                Location = new Point(16, 15), Size = new Size(30, 30),
                BackColor = Mint
            };
            RoundRegion(success, 15);
            Label check = new Label {
                Text = "✓", Dock = DockStyle.Fill, ForeColor = BackgroundInk,
                BackColor = Color.Transparent,
                TextAlign = ContentAlignment.MiddleCenter,
                Font = new Font("Segoe UI", 13F, FontStyle.Bold)
            };
            success.Controls.Add(check);

            Label heading = new Label {
                Text = "Download ready", Location = new Point(56, 14),
                Size = new Size(324, 23), AutoEllipsis = true,
                Font = new Font("Segoe UI", 11F, FontStyle.Bold),
                ForeColor = Color.White
            };
            Label subheading = new Label {
                Text = fileAvailable ? "Saved to your computer" : "File unavailable on disk",
                Location = new Point(56, 37), Size = new Size(325, 19),
                Font = new Font("Segoe UI", 8.5F),
                ForeColor = TextDim
            };

            MiniActionButton close = new MiniActionButton {
                Text = "×", Location = new Point(402, 13), Size = new Size(25, 26),
                Primary = false, Borderless = true,
                Font = new Font("Segoe UI", 13F),
                AccessibleName = "Close notification"
            };
            close.Click += (sender, e) => Close();
            Controls.Add(success);
            Controls.Add(heading);
            Controls.Add(subheading);
            Controls.Add(close);

            Panel fileCard = new Panel {
                Location = new Point(16, 67), Size = new Size(408, 60),
                BackColor = CardInk, Cursor = fileAvailable ? Cursors.SizeAll : Cursors.Default
            };
            RoundRegion(fileCard, 10);

            Panel typeSquare = new Panel {
                Location = new Point(12, 11), Size = new Size(40, 39),
                BackColor = Color.FromArgb(43, 59, 75)
            };
            RoundRegion(typeSquare, 8);
            string extension = Path.GetExtension(fullName).TrimStart('.').ToUpperInvariant();
            if (string.IsNullOrWhiteSpace(extension) || extension.Length > 4) extension = "FILE";
            Label ext = new Label {
                Text = extension, Dock = DockStyle.Fill,
                ForeColor = Mint, BackColor = Color.Transparent,
                TextAlign = ContentAlignment.MiddleCenter,
                Font = new Font("Segoe UI", extension.Length > 3 ? 7F : 9F, FontStyle.Bold),
                Cursor = fileCard.Cursor
            };
            typeSquare.Controls.Add(ext);

            Label fileName = new Label {
                Text = fullName, Location = new Point(63, 10),
                Size = new Size(328, 22), AutoEllipsis = true,
                TextAlign = ContentAlignment.MiddleLeft,
                ForeColor = Color.White, Cursor = fileCard.Cursor,
                Font = new Font("Segoe UI", 9.5F, FontStyle.Bold)
            };
            // Arabic names remain readable even when the extension uses Latin letters.
            if (Regex.IsMatch(fullName, @"[\u0600-\u06FF]"))
                fileName.RightToLeft = RightToLeft.Yes;

            Label detail = new Label {
                Text = displaySize + (fileAvailable ? "  ·  Drag to Desktop or folder" : "  ·  Missing file"),
                Location = new Point(63, 33), Size = new Size(328, 19),
                ForeColor = TextDim, Cursor = fileCard.Cursor,
                Font = new Font("Segoe UI", 8F),
                AutoEllipsis = true
            };
            typeSquare.Cursor = fileCard.Cursor;
            foreach (Control c in new Control[] { fileCard, typeSquare, ext, fileName, detail })
            {
                c.MouseDown += StartFileDrag;
                c.MouseMove += ContinueFileDrag;
                c.MouseUp += (sender, e) => fileDragArmed = false;
                tooltip.SetToolTip(c, fileAvailable ? filePath : "File not found");
            }
            fileCard.Controls.Add(typeSquare);
            fileCard.Controls.Add(fileName);
            fileCard.Controls.Add(detail);
            Controls.Add(fileCard);

            MiniActionButton open = new MiniActionButton {
                Text = "Open file", Primary = true,
                Location = new Point(16, 139), Size = new Size(125, 30),
                Enabled = fileAvailable, AccessibleName = "Open downloaded file"
            };
            open.Click += (sender, e) => {
                if (!string.IsNullOrEmpty(this.filePath) && File.Exists(this.filePath))
                {
                    try { Process.Start(this.filePath); }
                    catch { }
                }
                Close();
            };

            MiniActionButton folder = new MiniActionButton {
                Text = "Show in folder",
                Location = new Point(150, 139), Size = new Size(154, 30),
                AccessibleName = "Show file in Windows Explorer"
            };
            folder.Click += (sender, e) => {
                if (!string.IsNullOrEmpty(this.filePath) && File.Exists(this.filePath))
                {
                    try { Process.Start("explorer.exe",
                        "/select,\"" + this.filePath.Replace('/', '\\') + "\""); }
                    catch { }
                }
                else if (!string.IsNullOrEmpty(this.filePath))
                {
                    string parent = Path.GetDirectoryName(this.filePath);
                    if (!string.IsNullOrEmpty(parent) && Directory.Exists(parent))
                    {
                        try { Process.Start("explorer.exe", parent); } catch { }
                    }
                }
                Close();
            };

            MiniActionButton copy = new MiniActionButton {
                Text = "Copy path", Borderless = true,
                Location = new Point(313, 139), Size = new Size(111, 30),
                Enabled = !string.IsNullOrEmpty(this.filePath),
                AccessibleName = "Copy full file path"
            };
            copy.Click += (sender, e) => {
                if (string.IsNullOrEmpty(this.filePath)) return;
                try {
                    Clipboard.SetText(this.filePath);
                    copy.Text = "Copied ✓";
                } catch { }
            };

            Controls.Add(open);
            Controls.Add(folder);
            Controls.Add(copy);
            AcceptButton = open;
            CancelButton = close;

            // Drag the borderless notification by its heading, never by the file card.
            foreach (Control c in new Control[] { this, success, check, heading, subheading })
            {
                c.MouseDown += (sender, e) => {
                    windowDragArmed = e.Button == MouseButtons.Left;
                    if (!windowDragArmed) return;
                    windowDragStart = Cursor.Position;
                    windowStartLocation = Location;
                };
                c.MouseMove += (sender, e) => {
                    if (!windowDragArmed || e.Button != MouseButtons.Left) return;
                    Point pos = Cursor.Position;
                    Location = new Point(windowStartLocation.X + pos.X - windowDragStart.X,
                        windowStartLocation.Y + pos.Y - windowDragStart.Y);
                };
                c.MouseUp += (sender, e) => windowDragArmed = false;
            }

            Resize += (sender, e) => UpdateCornerRegion();
            FormClosed += (sender, e) => tooltip.Dispose();
        }

        private void StartFileDrag(object sender, MouseEventArgs e)
        {
            fileDragArmed = e.Button == MouseButtons.Left &&
                !string.IsNullOrEmpty(filePath) && File.Exists(filePath);
            if (fileDragArmed) fileDragStart = Cursor.Position;
        }

        private void ContinueFileDrag(object sender, MouseEventArgs e)
        {
            if (!fileDragArmed || e.Button != MouseButtons.Left) return;
            Point current = Cursor.Position;
            Size distance = SystemInformation.DragSize;
            if (Math.Abs(current.X - fileDragStart.X) < distance.Width / 2 &&
                Math.Abs(current.Y - fileDragStart.Y) < distance.Height / 2)
                return;

            fileDragArmed = false;
            if (!File.Exists(filePath)) return;
            try
            {
                DataObject payload = new DataObject(DataFormats.FileDrop, new string[] { filePath });
                DragDropEffects effect = ((Control)sender).DoDragDrop(payload,
                    DragDropEffects.Copy | DragDropEffects.Move);
                if (effect == DragDropEffects.Move && !File.Exists(filePath)) Close();
            }
            catch { }
        }

        private void UpdateCornerRegion()
        {
            using (var path = RoundedPath(new Rectangle(0, 0, Width, Height), 13))
            {
                Region old = Region;
                Region = new Region(path);
                if (old != null) old.Dispose();
            }
        }

        private static void RoundRegion(Control control, int radius)
        {
            using (var path = RoundedPath(new Rectangle(0, 0, control.Width, control.Height), radius))
                control.Region = new Region(path);
        }

        private static System.Drawing.Drawing2D.GraphicsPath RoundedPath(Rectangle r, int radius)
        {
            var path = new System.Drawing.Drawing2D.GraphicsPath();
            int d = radius * 2;
            path.AddArc(r.Left, r.Top, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Top, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.Left, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        private sealed class MiniActionButton : Button
        {
            private bool hover;
            public bool Primary { get; set; }
            public bool Borderless { get; set; }

            public MiniActionButton()
            {
                SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
                FlatStyle = FlatStyle.Flat;
                FlatAppearance.BorderSize = 0;
                Cursor = Cursors.Hand;
                ForeColor = Color.White;
                Font = new Font("Segoe UI", 8.5F, FontStyle.Bold);
            }

            protected override void OnMouseEnter(EventArgs e)
            {
                hover = true;
                Invalidate();
                base.OnMouseEnter(e);
            }

            protected override void OnMouseLeave(EventArgs e)
            {
                hover = false;
                Invalidate();
                base.OnMouseLeave(e);
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                e.Graphics.Clear(BackgroundInk);
                Color background = !Enabled ? Color.FromArgb(36, 43, 53) :
                    Primary ? (hover ? Color.FromArgb(93, 233, 185) : Mint) :
                    (Borderless ? BackgroundInk :
                        (hover ? Color.FromArgb(53, 65, 81) : Color.FromArgb(39, 49, 63)));
                using (var path = RoundedPath(new Rectangle(1, 1, Width - 2, Height - 2), 8))
                using (var brush = new SolidBrush(background))
                    e.Graphics.FillPath(brush, path);
                Color color = !Enabled ? TextDim : (Primary ? BackgroundInk :
                    (hover ? Color.White : Color.FromArgb(221, 232, 243)));
                TextRenderer.DrawText(e.Graphics, Text, Font, ClientRectangle, color,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
                    TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            }
        }
    }

    // Tray flyout follows the same compact visual language as the transfer dialog.
    // Rows are reused during live updates, preventing 1-second full-list flicker.
    public class TrayDownloadsForm : Form
    {
        private sealed class TrayTransfer
        {
            public string Name;
            public string StatusMessage;
            public long Completed;
            public long Total;
            public long Speed;
            public double ExactProgress;
            public bool Failed;
        }

        private sealed class TransferRow
        {
            public Panel Card;
            public Label Name;
            public Label Percent;
            public Label Detail;
            public ModernProgressBar Progress;
        }

        private readonly EngineManager engine;
        private readonly Action openDashboard;
        private readonly FlowLayoutPanel list;
        private readonly Label headerLabel;
        private readonly Label emptyLabel;
        private readonly ToolTip tooltip;
        private readonly System.Windows.Forms.Timer refreshTimer;
        private readonly List<TransferRow> rows = new List<TransferRow>();
        private int refreshInFlight;
        private static readonly Color BackgroundColor = Color.FromArgb(20, 24, 32);
        private static readonly Color CardColor = Color.FromArgb(30, 37, 48);
        private static readonly Color TextMuted = Color.FromArgb(164, 181, 199);

        public TrayDownloadsForm(EngineManager engine, Action openDashboard)
        {
            this.engine = engine;
            this.openDashboard = openDashboard;
            FormBorderStyle = FormBorderStyle.FixedSingle;
            ShowInTaskbar = false;
            ControlBox = false;
            StartPosition = FormStartPosition.Manual;
            AutoScaleMode = AutoScaleMode.Font;
            TopMost = true;
            ClientSize = new Size(358, 164);
            BackColor = BackgroundColor;
            ForeColor = Color.White;
            Font = new Font("Segoe UI", 9F);

            Panel header = new Panel {
                Dock = DockStyle.Top, Height = 45, BackColor = BackgroundColor
            };
            headerLabel = new Label {
                Text = "Downloads", Location = new Point(13, 11),
                Size = new Size(299, 22), AutoEllipsis = true,
                Font = new Font("Segoe UI", 10F, FontStyle.Bold),
                ForeColor = Color.White
            };
            Button close = new Button {
                Text = "×", Location = new Point(322, 9), Size = new Size(26, 26),
                FlatStyle = FlatStyle.Flat, Cursor = Cursors.Hand,
                BackColor = CardColor, ForeColor = TextMuted,
                Font = new Font("Segoe UI", 11F)
            };
            close.FlatAppearance.BorderSize = 0;
            close.Click += (s, e) => Hide();
            header.Controls.Add(headerLabel);
            header.Controls.Add(close);

            Panel footer = new Panel {
                Dock = DockStyle.Bottom, Height = 46,
                BackColor = Color.FromArgb(25, 31, 41)
            };
            Button open = new Button {
                Text = "Open dashboard", Location = new Point(12, 7),
                Size = new Size(334, 31), FlatStyle = FlatStyle.Flat,
                BackColor = Color.FromArgb(36, 199, 151),
                ForeColor = Color.FromArgb(12, 36, 31),
                Cursor = Cursors.Hand, Font = new Font("Segoe UI", 9F, FontStyle.Bold)
            };
            open.FlatAppearance.BorderSize = 0;
            open.Click += (s, e) => { Hide(); this.openDashboard(); };
            footer.Controls.Add(open);

            list = new FlowLayoutPanel {
                Dock = DockStyle.Fill, AutoScroll = true,
                FlowDirection = FlowDirection.TopDown, WrapContents = false,
                Padding = new Padding(11, 7, 7, 5), BackColor = BackgroundColor
            };
            emptyLabel = new Label {
                Text = "No active transfers\nCompleted and failed downloads remain in the dashboard.",
                Width = 328, Height = 63, TextAlign = ContentAlignment.MiddleCenter,
                ForeColor = TextMuted, Font = new Font("Segoe UI", 8.5F),
                Margin = new Padding(0, 0, 0, 0)
            };
            list.Controls.Add(emptyLabel);
            Controls.Add(list);
            Controls.Add(footer);
            Controls.Add(header);

            tooltip = new ToolTip { AutoPopDelay = 10000, InitialDelay = 300, ReshowDelay = 250 };
            refreshTimer = new System.Windows.Forms.Timer { Interval = 1200 };
            refreshTimer.Tick += (s, e) => RefreshTransfers();
            Deactivate += (s, e) => Hide();
            VisibleChanged += (s, e) => {
                if (Visible) { refreshTimer.Start(); RefreshTransfers(); }
                else refreshTimer.Stop();
            };
            FormClosed += (s, e) => {
                refreshTimer.Stop();
                refreshTimer.Dispose();
                tooltip.Dispose();
            };
        }

        public void ShowNearTray()
        {
            RepositionNearTray();
            Show();
            BringToFront();
        }

        private void RepositionNearTray()
        {
            Rectangle area = Screen.FromPoint(Cursor.Position).WorkingArea;
            Location = new Point(Math.Max(area.Left + 4, area.Right - Width - 8),
                Math.Max(area.Top + 4, area.Bottom - Height - 8));
        }

        private void RefreshTransfers()
        {
            if (Interlocked.Exchange(ref refreshInFlight, 1) != 0) return;
            ThreadPool.QueueUserWorkItem(_ => {
                try
                {
                    var snapshot = new List<TrayTransfer>();
                    foreach (var task in engine.GetActiveAriaTasks())
                    {
                        if (!task.ContainsKey("status") ||
                            Convert.ToString(task["status"]) != "active") continue;
                        long downloaded = ParseLong(task, "completedLength");
                        long total = ParseLong(task, "totalLength");
                        long speed = ParseLong(task, "downloadSpeed");
                        string filename = "Download";
                        ArrayList files;
                        if (task.ContainsKey("files") && (files = task["files"] as ArrayList) != null &&
                            files.Count > 0)
                        {
                            Dictionary<string, object> firstFile = files[0] as Dictionary<string, object>;
                            if (firstFile != null && firstFile.ContainsKey("path"))
                            {
                                string path = Convert.ToString(firstFile["path"]);
                                if (!string.IsNullOrEmpty(path)) filename = Path.GetFileName(path);
                            }
                        }
                        snapshot.Add(new TrayTransfer {
                            Name = filename, Completed = downloaded, Total = total, Speed = speed,
                            StatusMessage = speed <= 0 && downloaded <= 0 ? "Connecting to source" : "Receiving data",
                            ExactProgress = total > 0 ? downloaded * 100.0 / total : -1
                        });
                    }
                    foreach (var task in engine.GetYtTasksSnapshot())
                    {
                        if (task.Status != "downloading" && task.Status != "processing" &&
                            task.Status != "error") continue;
                        snapshot.Add(new TrayTransfer {
                            Name = task.Name, Completed = task.CompletedLength,
                            Total = task.TotalLength, Speed = task.DownloadSpeed,
                            Failed = task.Status == "error",
                            StatusMessage = task.Status == "error" ? task.StatusMessage :
                                (task.Status == "processing" ? "Finalizing video" :
                                 (task.DownloadSpeed > 0 ? "Receiving data" :
                                  (task.StatusMessage ?? "Connecting to source"))),
                            ExactProgress = task.TotalLength > 0 ?
                                task.CompletedLength * 100.0 / task.TotalLength : task.ProgressExact
                        });
                    }
                    if (!IsDisposed && IsHandleCreated)
                    {
                        BeginInvoke((Action)(() => {
                            try { if (Visible) RenderTransfers(snapshot); }
                            finally { Interlocked.Exchange(ref refreshInFlight, 0); }
                        }));
                    }
                    else Interlocked.Exchange(ref refreshInFlight, 0);
                }
                catch { Interlocked.Exchange(ref refreshInFlight, 0); }
            });
        }

        private static long ParseLong(Dictionary<string, object> dict, string key)
        {
            long number;
            return dict.ContainsKey(key) && dict[key] != null &&
                long.TryParse(Convert.ToString(dict[key]), out number) ? number : 0;
        }

        private TransferRow CreateRow()
        {
            var row = new TransferRow();
            row.Card = new Panel {
                Width = 330, Height = 70, Margin = new Padding(0, 0, 0, 8),
                BackColor = CardColor
            };
            row.Name = new Label {
                Text = "Download", Location = new Point(11, 7),
                Size = new Size(252, 22), AutoEllipsis = true,
                Font = new Font("Segoe UI", 8.5F, FontStyle.Bold),
                ForeColor = Color.White
            };
            row.Percent = new Label {
                Text = "--", Location = new Point(262, 7),
                Size = new Size(57, 22), TextAlign = ContentAlignment.MiddleRight,
                ForeColor = Color.FromArgb(36, 199, 151),
                Font = new Font("Segoe UI", 8.5F, FontStyle.Bold)
            };
            row.Progress = new ModernProgressBar {
                Location = new Point(11, 33), Size = new Size(308, 7)
            };
            row.Detail = new Label {
                Location = new Point(11, 47), Size = new Size(308, 18),
                AutoEllipsis = true, ForeColor = TextMuted,
                Font = new Font("Segoe UI", 8F)
            };
            row.Card.Controls.Add(row.Name);
            row.Card.Controls.Add(row.Percent);
            row.Card.Controls.Add(row.Progress);
            row.Card.Controls.Add(row.Detail);
            rows.Add(row);
            list.Controls.Add(row.Card);
            return row;
        }

        private void RenderTransfers(List<TrayTransfer> transfers)
        {
            int active = transfers.Count(t => !t.Failed);
            int failed = transfers.Count(t => t.Failed);
            headerLabel.Text = "Downloads  ·  " + active + " active" +
                (failed > 0 ? "  /  " + failed + " failed" : "");
            emptyLabel.Visible = transfers.Count == 0;
            int visibleCount = Math.Min(20, transfers.Count);
            list.SuspendLayout();
            try
            {
                while (rows.Count < visibleCount) CreateRow();
                for (int i = 0; i < rows.Count; i++)
                {
                    TransferRow row = rows[i];
                    row.Card.Visible = i < visibleCount;
                    if (i >= visibleCount) continue;
                    TrayTransfer task = transfers[i];
                    double pct = Math.Max(0.0, Math.Min(100.0, task.ExactProgress));
                    row.Name.Text = string.IsNullOrWhiteSpace(task.Name) ? "Download" : task.Name;
                    row.Percent.Text = task.Failed ? "FAILED" :
                        (task.Total > 0 ? pct.ToString("0.0", CultureInfo.InvariantCulture) + "%" : "--");
                    row.Percent.ForeColor = task.Failed ?
                        Color.FromArgb(248, 113, 113) : Color.FromArgb(36, 199, 151);
                    row.Progress.Value = task.Total > 0 ? (int)Math.Round(pct) : 0;
                    string amount = UrlProbeHelper.FormatBytes(task.Completed) +
                        (task.Total > 0 ? " / " + UrlProbeHelper.FormatBytes(task.Total) : "");
                    string speed = task.Failed ? "" : "  ·  " + UrlProbeHelper.FormatBytes(task.Speed) + "/s";
                    row.Detail.Text = (task.Failed ?
                        (!string.IsNullOrEmpty(task.StatusMessage) ? task.StatusMessage : "Download failed") :
                        (amount + speed));
                    tooltip.SetToolTip(row.Name, task.Name ?? "Download");
                    tooltip.SetToolTip(row.Detail, task.Failed ? task.StatusMessage : task.StatusMessage + " · " + amount);
                }
            }
            finally { list.ResumeLayout(); }

            int bodyHeight = transfers.Count == 0 ? 73 : Math.Min(4, visibleCount) * 78 + 15;
            int newHeight = 45 + 46 + bodyHeight;
            if (ClientSize.Height != newHeight)
            {
                ClientSize = new Size(358, newHeight);
                RepositionNearTray();
            }
        }
    }

    public class DownloaderAppContext : ApplicationContext
    {
        public static EngineManager CurrentEngine { get; private set; }
        public static DownloaderAppContext Instance { get; private set; }
        private SynchronizationContext syncContext;
        private EngineManager engine;
        private UpdateManager updateManager;
        private HttpBridgeServer bridge;
        private NotifyIcon trayIcon;
        private System.Windows.Forms.Timer schedulerTimer;
        private ClipboardListener clipWindow;
        private string lastClipboardUrl = "";
        private MenuItem autoCaptureMenuItem;
        private MenuItem notificationsMenuItem;
        private TrayDownloadsForm trayDownloadsForm;
        private readonly object notificationLock = new object();
        private readonly Dictionary<string, DateTime> recentNotifications = new Dictionary<string, DateTime>();
        private readonly object completedGidsLock = new object();
        private HashSet<string> completedGids = new HashSet<string>();
        // Prevent overlapping completion scans; never block the tray's UI thread on RPC.
        private int completionScanInFlight;

        public DownloaderAppContext()
        {
            try {
            Instance = this;
            syncContext = SynchronizationContext.Current;
            engine = new EngineManager();
            CurrentEngine = engine;
            engine.StartAria2();

            // Setup System Tray
            Icon appIcon = SystemIcons.Application;
            try
            {
                string icoPath = Path.Combine(engine.AppDir, "app.ico");
                if (File.Exists(icoPath))
                {
                    appIcon = new Icon(icoPath);
                }
            }
            catch { }

            try
            {
                trayIcon = new NotifyIcon
                {
                    Icon = appIcon,
                    Text = "⚡ FastDownloader Pro",
                    Visible = true
                };
                trayIcon.MouseClick += (s, e) => { if (e.Button == MouseButtons.Left) ToggleTrayDownloads(); };
                trayIcon.DoubleClick += (s, e) => { if (trayDownloadsForm != null) trayDownloadsForm.Hide(); LaunchDefaultBrowser(); };
                trayIcon.BalloonTipClicked += (s, e) => LaunchDefaultBrowser();
            }
            catch { }

            autoCaptureMenuItem = new MenuItem(engine.AutoCaptureEnabled ? "✔ Auto-Grab (Clipboard & Browser)" : "   Auto-Grab (Clipboard & Browser)");
            autoCaptureMenuItem.Click += (s, e) =>
            {
                engine.AutoCaptureEnabled = !engine.AutoCaptureEnabled;
                engine.SaveSettings();
                UpdateTrayAutoCaptureText();
                if (trayIcon != null)
                {
                    ShowNotification(2000, "⚡ FastDownloader",
                        engine.AutoCaptureEnabled ? "🎯 Auto-Grab is now ON" : "⏸️ Auto-Grab is now OFF",
                        ToolTipIcon.Info);
                }
            };

            ContextMenu trayMenu = new ContextMenu();
            trayMenu.Popup += (s, e) => UpdateTrayNotificationText();
            trayMenu.MenuItems.Add("📊 Active Downloads", (s, e) => ToggleTrayDownloads());
            trayMenu.MenuItems.Add("⚡ Open Dashboard", (s, e) => LaunchDefaultBrowser());
            trayMenu.MenuItems.Add("➕ Add Download...", (s, e) => LaunchDefaultBrowser());
            trayMenu.MenuItems.Add("-");
            trayMenu.MenuItems.Add("▶ Resume All Downloads", (s, e) =>
            {
                engine.ResumeAll();
                if (trayIcon != null) ShowNotification(1500, "⚡ FastDownloader", "All downloads resumed", ToolTipIcon.Info);
            });
            trayMenu.MenuItems.Add("⏸ Pause All Downloads", (s, e) =>
            {
                engine.PauseAll();
                if (trayIcon != null) ShowNotification(1500, "⚡ FastDownloader", "All downloads paused", ToolTipIcon.Info);
            });
            trayMenu.MenuItems.Add("-");

            MenuItem speedMenu = new MenuItem("🚀 Speed Limit");
            speedMenu.MenuItems.Add("Unlimited", (s, e) => { engine.SetSpeedLimit("0"); if (trayIcon != null) ShowNotification(1500, "Speed Limit", "Unlimited speed set", ToolTipIcon.Info); });
            speedMenu.MenuItems.Add("1 MB/s", (s, e) => { engine.SetSpeedLimit("1M"); if (trayIcon != null) ShowNotification(1500, "Speed Limit", "Speed limited to 1 MB/s", ToolTipIcon.Info); });
            speedMenu.MenuItems.Add("5 MB/s", (s, e) => { engine.SetSpeedLimit("5M"); if (trayIcon != null) ShowNotification(1500, "Speed Limit", "Speed limited to 5 MB/s", ToolTipIcon.Info); });
            speedMenu.MenuItems.Add("10 MB/s", (s, e) => { engine.SetSpeedLimit("10M"); if (trayIcon != null) ShowNotification(1500, "Speed Limit", "Speed limited to 10 MB/s", ToolTipIcon.Info); });
            trayMenu.MenuItems.Add(speedMenu);

            trayMenu.MenuItems.Add(autoCaptureMenuItem);
            notificationsMenuItem = new MenuItem("");
            UpdateTrayNotificationText();
            notificationsMenuItem.Click += (s, e) =>
            {
                engine.NotificationsEnabled = !engine.NotificationsEnabled;
                engine.SaveSettings();
                UpdateTrayNotificationText();
            };
            trayMenu.MenuItems.Add(notificationsMenuItem);
            trayMenu.MenuItems.Add("📁 Open Downloads Folder", (s, e) => Process.Start("explorer.exe", engine.DownloadsFolder));
            trayMenu.MenuItems.Add("-");
            trayMenu.MenuItems.Add("Exit FastDownloader", (s, e) =>
            {
                if (trayIcon != null) trayIcon.Visible = false;
                if (trayDownloadsForm != null) trayDownloadsForm.Close();
                engine.StopAria2();
                if (updateManager != null) updateManager.Stop();
                if (bridge != null) bridge.Stop();
                Application.Exit();
            });
            if (trayIcon != null) trayIcon.ContextMenu = trayMenu;

            // Setup HTTP Bridge Server & Update Manager
            // use existing syncContext field
            Action<string> notifyAction = (msg) =>
            {
                if (syncContext != null)
                {
                    syncContext.Post((state) =>
                    {
                        try
                        {
                            UpdateTrayAutoCaptureText();
                            if (trayIcon != null)
                            {
                                ShowNotification(3000, "⚡ FastDownloader", msg, ToolTipIcon.Info);
                            }
                        }
                        catch { }
                    }, null);
                }
                else
                {
                    try
                    {
                        UpdateTrayAutoCaptureText();
                        if (trayIcon != null)
                        {
                            ShowNotification(3000, "⚡ FastDownloader", msg, ToolTipIcon.Info);
                        }
                    }
                    catch { }
                }
            };

            updateManager = new UpdateManager(engine, notifyAction);
            engine.VideoUpdateService = updateManager;
            bridge = new HttpBridgeServer(engine, notifyAction, updateManager);
            bridge.Start();
            updateManager.SetBridgeStopAction(bridge.Stop);
            updateManager.StartBackgroundScheduler();

            // Setup Clipboard Listener
            try
            {
                clipWindow = new ClipboardListener(OnClipboardUpdated);
            }
            catch { }

            // Background Queue Scheduler Timer
            schedulerTimer = new System.Windows.Forms.Timer();
            // Scheduler boundaries are minute-based; polling 5× per minute
            // instead of 60× cuts idle RPC/UI churn without affecting transfers.
            schedulerTimer.Interval = 5000;
            schedulerTimer.Tick += (s, e) => CheckSchedulerTick();
            schedulerTimer.Start();

            // Open the independent FastDownloader desktop dashboard
            LaunchDefaultBrowser();
            } catch (Exception ex) { try { File.AppendAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "startup.log"), "[DownloaderAppContext CTOR CRASH] " + ex.ToString() + "\r\n"); } catch {} throw; }
        }

        private void ShowNotification(int milliseconds, string title, string message, ToolTipIcon icon)
        {
            if (!engine.NotificationsEnabled || trayIcon == null) return;
            string key = title + "\n" + message;
            lock (notificationLock)
            {
                DateTime last;
                if (recentNotifications.TryGetValue(key, out last) &&
                    (DateTime.UtcNow - last).TotalSeconds < 8) return;
                recentNotifications[key] = DateTime.UtcNow;
                if (recentNotifications.Count > 100)
                {
                    foreach (var old in recentNotifications.Where(x =>
                        (DateTime.UtcNow - x.Value).TotalMinutes > 2).Select(x => x.Key).ToList())
                        recentNotifications.Remove(old);
                }
            }
            try { trayIcon.ShowBalloonTip(milliseconds, title, message, icon); } catch { }
        }

        private void UpdateTrayNotificationText()
        {
            if (notificationsMenuItem != null)
                notificationsMenuItem.Text = engine.NotificationsEnabled ?
                    "✔ Desktop Notifications" : "   Desktop Notifications (Muted)";
        }

        private void ToggleTrayDownloads()
        {
            if (trayDownloadsForm == null || trayDownloadsForm.IsDisposed)
                trayDownloadsForm = new TrayDownloadsForm(engine, LaunchDefaultBrowser);
            if (trayDownloadsForm.Visible) trayDownloadsForm.Hide();
            else trayDownloadsForm.ShowNearTray();
        }

        private void UpdateTrayAutoCaptureText()
        {
            try
            {
                if (autoCaptureMenuItem != null)
                {
                    autoCaptureMenuItem.Text = engine.AutoCaptureEnabled ? "✔ Auto-Grab (Clipboard & Browser)" : "   Auto-Grab (Clipboard & Browser)";
                }
            }
            catch { }
        }

        private void OnClipboardUpdated()
        {
            try
            {
                if (!engine.AutoCaptureEnabled) return;
                if (Clipboard.ContainsText())
                {
                    string text = Clipboard.GetText().Trim();
                    if (!string.IsNullOrEmpty(text) && text != lastClipboardUrl && IsDownloadableUrl(text))
                    {
                        lastClipboardUrl = text;
                        ShowNotification(4000, "⚡ Link Intercepted!",
                            "Found downloadable link on clipboard:\n" + (text.Length > 60 ? text.Substring(0, 60) + "..." : text) + "\nClick to download!",
                            ToolTipIcon.Info);
                    }
                }
            }
            catch { }
        }

        private bool IsDownloadableUrl(string text)
        {
            if (text.StartsWith("magnet:?xt=", StringComparison.OrdinalIgnoreCase)) return true;
            if (text.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || text.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                string lower = text.ToLower();
                string[] exts = new string[] { ".zip", ".exe", ".iso", ".rar", ".7z", ".tar", ".gz", ".mp4", ".mkv", ".pdf", ".dmg", ".msi" };
                foreach (var ext in exts) if (lower.Contains(ext)) return true;
                if (MediaUrlHelper.IsMediaPlatformUrl(lower)) return true;
            }
            return false;
        }

        public void PromptDownload(PendingDownloadInfo pending)
        {
            if (pending == null) return;
            Thread t = new Thread(delegate()
            {
                ShowConfirmDialog(pending);
            });
            t.SetApartmentState(ApartmentState.STA);
            t.IsBackground = true;
            t.Start();
        }

        private void ShowConfirmDialog(PendingDownloadInfo pending)
        {
            try
            {
                // Probing and native messaging may finish AFTER another route has
                // already completed this video. Drop only stale automatic prompts.
                if (pending.automaticIntercept &&
                    (engine.AlreadyHasVideoTransfer(pending.url) ||
                     (MediaUrlHelper.IsMediaPlatformUrl(pending.referer) &&
                      engine.AlreadyHasVideoTransfer(pending.referer))))
                {
                    PendingDownloadInfo stale;
                    engine.RemovePending(pending.pendingId, out stale);
                    return;
                }
                try { File.AppendAllText(Path.Combine(engine.AppDir, "startup.log"), DateTime.Now.ToString() + " ShowConfirmDialog started for " + pending.filename + "\r\n"); } catch { }
                using (var dlg = new DownloadConfirmDialog(pending, engine.DownloadsFolder))
                {
                    dlg.TopMost = true;
                    dlg.StartPosition = FormStartPosition.CenterScreen;
                    dlg.Shown += (s, e) =>
                    {
                        try
                        {
                            dlg.Activate();
                            dlg.BringToFront();
                            WindowManager.SetForegroundWindow(dlg.Handle);
                        }
                        catch { }
                    };

                    DialogResult res = dlg.ShowDialog();
                    try { File.AppendAllText(Path.Combine(engine.AppDir, "startup.log"), DateTime.Now.ToString() + " ShowConfirmDialog result: " + res + ", Confirmed: " + dlg.Confirmed + "\r\n"); } catch { }
                    PendingDownloadInfo ignored;
                    if (res == DialogResult.OK && dlg.Confirmed)
                    {
                        engine.RemovePending(pending.pendingId, out ignored);
                        string gid = engine.StartConfirmedDownload(pending, dlg.FileName, dlg.SaveDirectory, dlg.Category, dlg.StartNow);
                        if (string.IsNullOrEmpty(gid))
                        {
                            engine.RestorePending(pending);
                            MessageBox.Show("The download engine could not start this task. Your request was kept in the pending list. Check that aria2/yt-dlp is installed, then try again.",
                                "FastDownloader — Download not started", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        }
                        else if (dlg.StartNow)
                        {
                            ShowProgressDialog(gid, dlg.FileName, pending.url, dlg.SaveDirectory);
                        }
                        else if (trayIcon != null)
                        {
                            ShowNotification(2000, "⚡ FastDownloader", "Queued: " + dlg.FileName, ToolTipIcon.Info);
                        }
                    }
                    else
                    {
                        // Cancelled!
                        engine.RemovePending(pending.pendingId, out ignored);
                        if (trayIcon != null)
                        {
                            ShowNotification(1500, "⚡ FastDownloader", "Download cancelled.", ToolTipIcon.Info);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                try { File.AppendAllText(Path.Combine(engine.AppDir, "dialog_err.log"), "Dialog err: " + ex + "\r\n"); } catch { }
            }
        }

        public void ShowProgressDialog(string gid, string filename, string url, string saveDir)
        {
            if (string.IsNullOrEmpty(gid)) return;
            Thread t = new Thread(delegate()
            {
                try
                {
                    using (var dlg = new DownloadProgressDialog(engine, gid, filename, url, saveDir))
                    {
                        dlg.StartPosition = FormStartPosition.CenterScreen;
                        dlg.Shown += (s, e) =>
                        {
                            try
                            {
                                dlg.Activate();
                                dlg.BringToFront();
                                WindowManager.SetForegroundWindow(dlg.Handle);
                            }
                            catch { }
                        };
                        dlg.ShowDialog();
                    }
                }
                catch (Exception ex)
                {
                    try { File.AppendAllText(Path.Combine(engine.AppDir, "dialog_err.log"), "ProgressDialog err: " + ex + "\r\n"); } catch { }
                }
            });
            t.SetApartmentState(ApartmentState.STA);
            t.IsBackground = true;
            t.Start();
        }

        public void ShowCompleteDialog(string gid, string filename, string filePath, long totalLength)
        {
            lock (completedGidsLock)
            {
                if (completedGids.Contains(gid)) return;
                completedGids.Add(gid);
            }
            if (!engine.NotificationsEnabled) return;

            Thread t = new Thread(delegate()
            {
                try
                {
                    using (var dlg = new DownloadCompleteDialog(filename, filePath, totalLength))
                    {
                        dlg.TopMost = true;
                        dlg.StartPosition = FormStartPosition.CenterScreen;
                        dlg.Shown += (s, e) =>
                        {
                            try
                            {
                                dlg.Activate();
                                dlg.BringToFront();
                                WindowManager.SetForegroundWindow(dlg.Handle);
                                System.Media.SystemSounds.Asterisk.Play();
                            }
                            catch { }
                        };
                        dlg.ShowDialog();
                    }
                }
                catch (Exception ex)
                {
                    try { File.AppendAllText(Path.Combine(engine.AppDir, "dialog_err.log"), "CompleteDialog err: " + ex + "\r\n"); } catch { }
                }
            });
            t.SetApartmentState(ApartmentState.STA);
            t.IsBackground = true;
            t.Start();
        }

        public void LaunchDefaultBrowser()
        {
            LaunchDashboard(engine.AppDir);
        }

        // Prefer the user's default Chromium-based browser (Brave, Chrome, Edge)
        // and launch the dashboard as a standalone, chromeless desktop window.
        // Never open a regular browser tab automatically.
        private static bool IsSupportedDashboardBrowser(string executablePath)
        {
            if (string.IsNullOrWhiteSpace(executablePath)) return false;
            string fileName = Path.GetFileName(executablePath);
            return string.Equals(fileName, "brave.exe", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(fileName, "chrome.exe", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(fileName, "msedge.exe", StringComparison.OrdinalIgnoreCase);
        }

        private static string ExtractBrowserExecutable(string shellCommand)
        {
            if (string.IsNullOrWhiteSpace(shellCommand)) return null;
            Match match = Regex.Match(shellCommand,
                @"^\s*(?:""([^""]+\.exe)""|(.+?\.exe)(?=\s|$))",
                RegexOptions.IgnoreCase);
            if (!match.Success) return null;
            string candidate = match.Groups[1].Success ? match.Groups[1].Value : match.Groups[2].Value;
            candidate = Environment.ExpandEnvironmentVariables(candidate.Trim());
            return IsSupportedDashboardBrowser(candidate) && Path.IsPathRooted(candidate) &&
                   File.Exists(candidate) ? candidate : null;
        }

        private static string FindChromiumAppHost()
        {
            // Respect the user's existing default browser whenever it supports
            // --app. This also reuses that browser's existing profile safely.
            try
            {
                using (RegistryKey choice = Registry.CurrentUser.OpenSubKey(
                    @"Software\Microsoft\Windows\Shell\Associations\UrlAssociations\https\UserChoice"))
                {
                    string progId = choice == null ? null : choice.GetValue("ProgId") as string;
                    if (!string.IsNullOrWhiteSpace(progId))
                    {
                        using (RegistryKey open = Registry.ClassesRoot.OpenSubKey(
                            progId + @"\shell\open\command"))
                        {
                            string cmd = open == null ? null : open.GetValue(null) as string;
                            string browserPath = ExtractBrowserExecutable(cmd);
                            if (browserPath != null) return browserPath;
                        }
                    }
                }
            }
            catch { /* Registry unavailable; try installed browser paths. */ }

            string[] roots = new string[] {
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)
            };
            string[] subpaths = new string[] {
                @"BraveSoftware\Brave-Browser\Application\brave.exe",
                @"Google\Chrome\Application\chrome.exe",
                @"Microsoft\Edge\Application\msedge.exe"
            };
            foreach (string path in subpaths)
            {
                foreach (string root in roots)
                {
                    if (string.IsNullOrWhiteSpace(root)) continue;
                    string candidate = Path.Combine(root, path);
                    if (File.Exists(candidate)) return candidate;
                }
            }
            return null;
        }

        public static void LaunchDashboard(string appDir)
        {
            const string dashboardUrl = "http://127.0.0.1:6801/";
            if (WindowManager.FocusExistingWindow()) return;
            try
            {
                string browser = FindChromiumAppHost();
                if (browser == null)
                {
                    MessageBox.Show(
                        "FastDownloader needs a Chromium app window host (Brave, Chrome, or Edge).\n" +
                        "No supported browser was found. Install or repair your browser, then reopen FastDownloader.",
                        "FastDownloader - Standalone Window",
                        MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }

                // Launch a real separate application-style window, not a tab.
                // No private profile, CDP port, or destructive cleanup flags.
                Process.Start(new ProcessStartInfo
                {
                    FileName = browser,
                    Arguments = "--app=\"" + dashboardUrl + "\" --new-window --window-size=1400,880",
                    WorkingDirectory = Path.GetDirectoryName(browser),
                    UseShellExecute = false,
                    CreateNoWindow = false
                });
            }
            catch (Exception ex)
            {
                try
                {
                    File.AppendAllText(Path.Combine(appDir, "startup.log"),
                        DateTime.Now.ToString("o") + " Standalone dashboard launch error: " + ex + "\r\n");
                }
                catch { }
                try
                {
                    MessageBox.Show("FastDownloader could not open its standalone dashboard.\n" +
                        "Please verify Brave, Chrome, or Edge is installed and launch the app again.",
                        "FastDownloader - Standalone Window",
                        MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
                catch { }
            }
        }

        private void CheckSchedulerTick()
        {
            DateTime now = DateTime.Now;
            string nowTimeStr = now.ToString("HH:mm");

            foreach (var kvp in engine.GetQueuesSnapshot())
            {
                string queueName = kvp.Key;
                QueueConfig cfg = kvp.Value;
                if (!cfg.Enabled) continue;

                if (nowTimeStr == cfg.StartTime && !cfg.Active)
                {
                    cfg.Active = true;
                    ShowNotification(3000, "⏱️ Scheduler Triggered", queueName + " started automatically!", ToolTipIcon.Info);
                    engine.ResumeAll();
                }

                if (nowTimeStr == cfg.StopTime && cfg.Active)
                {
                    cfg.Active = false;
                    ShowNotification(3000, "⏱️ Scheduler Triggered", queueName + " paused by schedule.", ToolTipIcon.Info);
                    engine.PauseAll();
                }

                // Check auto-shutdown
                if (cfg.Shutdown && cfg.Active && cfg.Enabled)
                {
                    var tasks = engine.GetAriaTasks();
                    bool anyActive = false;
                    int queueCompletedCount = 0;
                    foreach (var t in tasks)
                    {
                        if (t.ContainsKey("status") && t["status"].ToString() == "active")
                        {
                            anyActive = true;
                            break;
                        }
                        if (t.ContainsKey("status") && (t["status"].ToString() == "complete" || t["status"].ToString() == "completed"))
                        {
                            queueCompletedCount++;
                        }
                    }

                    // Only shutdown if enabled, currently active, and actually completed scheduled tasks
                    if (!anyActive && queueCompletedCount > 0 && cfg.Active)
                    {
                        cfg.Shutdown = false;
                        cfg.Active = false;
                        ShowNotification(5000, "Auto-Shutdown", "All scheduled downloads finished! PC will shut down in 60 seconds.", ToolTipIcon.Warning);
                        Process.Start("shutdown.exe", "/s /t 60");
                    }
                }
            }

            // A background poll keeps native dialogs/tray responsive even if
            // aria2 is slow or unavailable. The scheduler itself is only 5s.
            if (Interlocked.Exchange(ref completionScanInFlight, 1) == 0)
            {
                ThreadPool.QueueUserWorkItem(_ =>
                {
                    try
                    {
                        var ariaList = engine.GetAriaTasks();
                        foreach (var t in ariaList)
                        {
                            if (!t.ContainsKey("status") || Convert.ToString(t["status"]) != "complete" ||
                                !t.ContainsKey("gid")) continue;
                            string g = Convert.ToString(t["gid"]);
                            bool already;
                            lock (completedGidsLock) { already = completedGids.Contains(g); }
                            if (already) continue;
                            UnifiedTaskInfo info = engine.GetTaskInfo(g);
                            if (info != null)
                                ShowCompleteDialog(g, info.Name, info.FilePath, info.TotalLength);
                        }

                        foreach (var yt in engine.GetYtTasksSnapshot())
                        {
                            if (yt.Status != "completed") continue;
                            bool already;
                            lock (completedGidsLock) { already = completedGids.Contains(yt.Gid); }
                            if (already) continue;
                            UnifiedTaskInfo info = engine.GetTaskInfo(yt.Gid);
                            if (info != null)
                                ShowCompleteDialog(yt.Gid, info.Name, info.FilePath, info.TotalLength);
                        }
                    }
                    catch { }
                    finally { Interlocked.Exchange(ref completionScanInFlight, 0); }
                });
            }
        }
    }

    public static class NativeMessagingHost
    {
        public static void Run()
        {
            string appDir = AppDomain.CurrentDomain.BaseDirectory;
            using (Stream stdin = Console.OpenStandardInput())
            using (Stream stdout = Console.OpenStandardOutput())
            {
                byte[] lenBytes = new byte[4];
                while (true)
                {
                    int totalRead = 0;
                    while (totalRead < 4)
                    {
                        int r = stdin.Read(lenBytes, totalRead, 4 - totalRead);
                        if (r <= 0) return;
                        totalRead += r;
                    }

                    int msgLen = BitConverter.ToInt32(lenBytes, 0);
                    if (msgLen <= 0 || msgLen > 10 * 1024 * 1024) return;

                    byte[] msgBytes = new byte[msgLen];
                    totalRead = 0;
                    while (totalRead < msgLen)
                    {
                        int r = stdin.Read(msgBytes, totalRead, msgLen - totalRead);
                        if (r <= 0) return;
                        totalRead += r;
                    }

                    string json = Encoding.UTF8.GetString(msgBytes);
                    string respJson = ProcessMessage(json, appDir);

                    byte[] respBytes = Encoding.UTF8.GetBytes(respJson);
                    byte[] respLenBytes = BitConverter.GetBytes(respBytes.Length);

                    stdout.Write(respLenBytes, 0, 4);
                    stdout.Write(respBytes, 0, respBytes.Length);
                    stdout.Flush();
                }
            }
        }

        private static string ProcessMessage(string json, string appDir)
        {
            try
            {
                var dict = JsonHelper.ParseDict(json);
                string action = dict.ContainsKey("action") ? dict["action"].ToString() : "";

                if (action == "ping")
                {
                    return "{\"ok\":true,\"message\":\"pong\"}";
                }

                if (action == "openApp")
                {
                    EnsureAppRunning(appDir);
                    ThreadPool.QueueUserWorkItem(delegate
                    {
                        try
                        {
                            DownloaderAppContext.LaunchDashboard(appDir);
                        }
                        catch { }
                    });
                    return "{\"ok\":true,\"message\":\"App opened\"}";
                }

                if (action == "probe")
                {
                    string pUrl = dict.ContainsKey("url") ? dict["url"].ToString() : "";
                    string cookies = dict.ContainsKey("cookies") ? dict["cookies"].ToString() : "";
                    string userAgent = dict.ContainsKey("userAgent") ? dict["userAgent"].ToString() : "";
                    Dictionary<string, object> headers = null;
                    if (dict.ContainsKey("headers") && dict["headers"] is Dictionary<string, object>)
                    {
                        headers = (Dictionary<string, object>)dict["headers"];
                    }
                    var probeRes = UrlProbeHelper.Probe(pUrl, appDir, cookies, userAgent, headers);
                    return JsonHelper.Serialize(probeRes);
                }

                if (action == "intercept" || action == "download")
                {
                    EnsureAppRunning(appDir);
                    try { return NativeHandoffPipe.Send(json); }
                    catch { return "{\"ok\":false,\"error\":\"Authenticated local handoff unavailable; keep browser download\"}"; }
                }

                return "{\"ok\":true}";
            }
            catch (Exception ex)
            {
                return "{\"ok\":false,\"error\":\"" + ex.Message.Replace("\"", "\\\"") + "\"}";
            }
        }

        private static void EnsureAppRunning(string appDir)
        {
            try
            {
                Process[] existing = Process.GetProcessesByName("FastDownloader");
                int currentPid = Process.GetCurrentProcess().Id;
                bool isRunning = false;
                foreach (Process p in existing)
                {
                    if (p.Id != currentPid)
                    {
                        isRunning = true;
                        break;
                    }
                }

                if (!isRunning)
                {
                    string exePath = Path.Combine(appDir, "FastDownloader.exe");
                    ProcessStartInfo psi = new ProcessStartInfo
                    {
                        FileName = exePath,
                        WorkingDirectory = appDir,
                        UseShellExecute = true
                    };
                    Process.Start(psi);
                }

                // Active health check polling: wait up to 6 seconds for bridge to respond
                for (int attempt = 0; attempt < 20; attempt++)
                {
                    try
                    {
                        HttpWebRequest testReq = (HttpWebRequest)WebRequest.Create("http://127.0.0.1:6801/api/status");
                        testReq.Timeout = 300;
                        using (HttpWebResponse testResp = (HttpWebResponse)testReq.GetResponse())
                        {
                            if (testResp.StatusCode == HttpStatusCode.OK) break;
                        }
                    }
                    catch
                    {
                        Thread.Sleep(250);
                    }
                }
            }
            catch { }
        }
    }

    static class Program
    {
        private static Mutex appMutex;

        [STAThread]
                public static void EnsureUiAssets(string appDir)
        {
            try
            {
                using (var stream = System.Reflection.Assembly.GetExecutingAssembly().GetManifestResourceStream("FastDownloader.ui.index.html"))
                {
                    if (stream != null)
                    {
                        string uiDir = Path.Combine(appDir, "ui");
                        if (!Directory.Exists(uiDir)) Directory.CreateDirectory(uiDir);
                        string uiPath = Path.Combine(uiDir, "index.html");
                        using (var reader = new StreamReader(stream, Encoding.UTF8))
                        {
                            string content = reader.ReadToEnd();
                            File.WriteAllText(uiPath, content, Encoding.UTF8);
                        }
                    }
                }
            }
            catch { }
        }

        static void Main(string[] args)
        {
            string appDir = AppDomain.CurrentDomain.BaseDirectory;
            EnsureUiAssets(appDir);

            if (args != null && args.Length > 0)
            {
                for (int i = 0; i < args.Length; i++)
                {
                    if (args[i].StartsWith("chrome-extension://") || args[i] == "--native")
                    {
                        NativeMessagingHost.Run();
                        return;
                    }
                }
            }

            bool createdNew = false;
            try { File.AppendAllText(Path.Combine(appDir, "startup.log"), DateTime.Now.ToString() + " Main entered.\r\n"); } catch {}
            try
            {
                appMutex = new Mutex(true, "FastDownloader_SingleInstance_Mutex_98a72b", out createdNew);
            }
            catch
            {
                createdNew = false;
            }

            try { File.AppendAllText(Path.Combine(appDir, "startup.log"), DateTime.Now.ToString() + " createdNew=" + createdNew + "\r\n"); } catch {}
            if (!createdNew)
            {
                DownloaderAppContext.LaunchDashboard(appDir);
                return;
            }

            AppDomain.CurrentDomain.UnhandledException += (s, e) =>
            {
                try { File.AppendAllText(Path.Combine(appDir, "startup.log"), DateTime.Now.ToString() + " [CRASH UnhandledException] " + e.ExceptionObject + "\r\n"); } catch {}
            };
            Application.ThreadException += (s, e) =>
            {
                try { File.AppendAllText(Path.Combine(appDir, "startup.log"), DateTime.Now.ToString() + " [CRASH ThreadException] " + e.Exception + "\r\n"); } catch {}
            };
            AppDomain.CurrentDomain.ProcessExit += (s, e) =>
            {
                try { File.AppendAllText(Path.Combine(appDir, "startup.log"), DateTime.Now.ToString() + " ProcessExit triggered.\r\n"); } catch {}
                try { if (DownloaderAppContext.CurrentEngine != null) DownloaderAppContext.CurrentEngine.StopAria2(); } catch { }
            };

            try
            {
                try { File.AppendAllText(Path.Combine(appDir, "startup.log"), "Before BrowserInstaller\r\n"); } catch {}
                BrowserInstaller.RegisterNativeMessagingHost(appDir);
                try { File.AppendAllText(Path.Combine(appDir, "startup.log"), "Before VisualStyles\r\n"); } catch {}
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                try { File.AppendAllText(Path.Combine(appDir, "startup.log"), "Before new DownloaderAppContext\r\n"); } catch {}
                var ctx = new DownloaderAppContext();
                try { File.AppendAllText(Path.Combine(appDir, "startup.log"), DateTime.Now.ToString() + " Entering Application.Run\r\n"); } catch {}
                Application.Run(ctx);
                try { File.AppendAllText(Path.Combine(appDir, "startup.log"), DateTime.Now.ToString() + " Application.Run exited cleanly\r\n"); } catch {}
            }
            catch (Exception ex)
            {
                try { File.AppendAllText(Path.Combine(appDir, "startup.log"), DateTime.Now.ToString() + " [CRASH Main Catch] " + ex + "\r\n"); } catch {}
            }
            finally
            {
                ReleaseSingleInstanceMutex();
            }
        }

        public static void ReleaseSingleInstanceMutex()
        {
            if (appMutex != null)
            {
                try { appMutex.ReleaseMutex(); } catch { }
                try { appMutex.Close(); } catch { }
                appMutex = null;
            }
        }
    }
}
