// LAR Hub - Standalone Windows desktop hub and relay server for the LAR Foundry VTT ecosystem.
// Lovebringer's Animated Realms - https://www.patreon.com/larbattlemaps
// Repository: https://github.com/Lovebringer-F/Lar-hub

using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Security;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Win32;

namespace LarHub
{
    internal static class HubMeta
    {
        public const string HUB_VERSION = "1.0.5";
        public const string HUB_NAME = "LAR Hub";
        public const int DEFAULT_PORT = 30001;
        public const string CATALOG_URL = "https://raw.githubusercontent.com/Lovebringer-F/Lar-hub/main/catalog.json";
        public const string REPO_URL = "https://github.com/Lovebringer-F/Lar-hub";
        public const string RELEASES_URL = "https://github.com/Lovebringer-F/Lar-hub/releases/latest";
        public const string PATREON_URL = "https://www.patreon.com/larbattlemaps";
        public const string RUN_KEY_PATH = @"Software\Microsoft\Windows\CurrentVersion\Run";
        public const string RUN_VALUE_NAME = "LAR-Hub";
    }

    static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            try
            {
                ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072 | SecurityProtocolType.Tls;
                ServicePointManager.DefaultConnectionLimit = 64;
                ServicePointManager.Expect100Continue = false;
            }
            catch { }

            ServicePointManager.ServerCertificateValidationCallback = delegate(
                object sender,
                X509Certificate certificate,
                X509Chain chain,
                SslPolicyErrors sslPolicyErrors)
            {
                return true;
            };

            bool startMinimized = false;
            if (args != null)
            {
                for (int i = 0; i < args.Length; i++)
                {
                    if (string.Equals(args[i], "--minimized", StringComparison.OrdinalIgnoreCase))
                    {
                        startMinimized = true;
                    }
                }
            }

            bool isRu = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("ru", StringComparison.OrdinalIgnoreCase);
            bool createdNew = false;
            using (Mutex mutex = new Mutex(true, "LAR-Hub-Desktop-Server-Singleton", out createdNew))
            {
                if (!createdNew)
                {
                    HubSettings existingSettings = HubSettings.Load();
                    int p = existingSettings.Port > 0 ? existingSettings.Port : HubMeta.DEFAULT_PORT;
                    if (!startMinimized)
                    {
                        LarHubTrayApp.OpenHubWindowStatic(p);
                    }
                    else
                    {
                        MessageBox.Show(
                            isRu
                                ? "LAR Hub уже запущен!\nПроверьте значок рядом с часами (в трее Windows)."
                                : "LAR Hub is already running!\nCheck the tray icon next to the Windows clock.",
                            HubMeta.HUB_NAME,
                            MessageBoxButtons.OK,
                            MessageBoxIcon.Information
                        );
                    }
                    return;
                }

                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.Run(new LarHubTrayApp(startMinimized));
            }
        }
    }

    internal sealed class HubSettings
    {
        public int Port = HubMeta.DEFAULT_PORT;
        public bool OpenOnStart = true;

        public static string DataDir
        {
            get
            {
                string dir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "LAR-Hub");
                try { if (!Directory.Exists(dir)) Directory.CreateDirectory(dir); } catch { }
                return dir;
            }
        }

        private static string SettingsPath
        {
            get { return Path.Combine(DataDir, "settings.json"); }
        }

        public static HubSettings Load()
        {
            HubSettings s = new HubSettings();
            try
            {
                if (File.Exists(SettingsPath))
                {
                    string raw = File.ReadAllText(SettingsPath, Encoding.UTF8);
                    JavaScriptSerializer ser = new JavaScriptSerializer();
                    Dictionary<string, object> dict = ser.DeserializeObject(raw) as Dictionary<string, object>;
                    if (dict != null)
                    {
                        object pObj;
                        int p;
                        if (dict.TryGetValue("port", out pObj) && pObj != null && int.TryParse(pObj.ToString(), out p) && p >= 1024 && p <= 65535)
                        {
                            s.Port = p;
                        }
                        object openObj;
                        if (dict.TryGetValue("openOnStart", out openObj) && openObj is bool)
                        {
                            s.OpenOnStart = (bool)openObj;
                        }
                    }
                }
            }
            catch { }

            string envPort = Environment.GetEnvironmentVariable("PORT");
            int parsedEnv;
            if (!string.IsNullOrEmpty(envPort) && int.TryParse(envPort, out parsedEnv) && parsedEnv >= 1024 && parsedEnv <= 65535)
            {
                s.Port = parsedEnv;
            }

            return s;
        }

        public void Save()
        {
            try
            {
                Dictionary<string, object> dict = new Dictionary<string, object>();
                dict["port"] = Port;
                dict["openOnStart"] = OpenOnStart;
                JavaScriptSerializer ser = new JavaScriptSerializer();
                File.WriteAllText(SettingsPath, ser.Serialize(dict), Encoding.UTF8);
            }
            catch { }
        }
    }

    internal sealed class CatalogManager
    {
        private readonly string _baseDir;
        private readonly Action<string> _log;
        private readonly object _lock = new object();

        private Dictionary<string, object> _rawCatalog;
        private Dictionary<string, Dictionary<string, object>> _remoteManifests = new Dictionary<string, Dictionary<string, object>>(StringComparer.OrdinalIgnoreCase);
        private string _source = "embedded";
        private string _lastChecked = "";

        public CatalogManager(string baseDir, Action<string> log)
        {
            _baseDir = baseDir;
            _log = log;
            LoadInitialCatalog();
        }

        private static string CachePath
        {
            get { return Path.Combine(HubSettings.DataDir, "catalog-cache.json"); }
        }

        private static JavaScriptSerializer CreateSerializer()
        {
            JavaScriptSerializer ser = new JavaScriptSerializer();
            ser.MaxJsonLength = 32 * 1024 * 1024;
            return ser;
        }

        private void LoadInitialCatalog()
        {
            string raw = null;
            string src = "embedded";

            try
            {
                if (File.Exists(CachePath))
                {
                    raw = File.ReadAllText(CachePath, Encoding.UTF8);
                    src = "cache";
                }
            }
            catch { }

            if (string.IsNullOrEmpty(raw))
            {
                try
                {
                    string localCat = Path.Combine(_baseDir, "catalog.json");
                    if (File.Exists(localCat))
                    {
                        raw = File.ReadAllText(localCat, Encoding.UTF8);
                        src = "local";
                    }
                }
                catch { }
            }

            if (string.IsNullOrEmpty(raw))
            {
                raw = ReadEmbeddedText("hub.catalog.json");
                src = "embedded";
            }

            if (!string.IsNullOrEmpty(raw))
            {
                try
                {
                    Dictionary<string, object> parsed = CreateSerializer().DeserializeObject(raw) as Dictionary<string, object>;
                    if (parsed != null)
                    {
                        lock (_lock)
                        {
                            _rawCatalog = parsed;
                            _source = src;
                        }
                        return;
                    }
                }
                catch { }
            }

            lock (_lock)
            {
                _rawCatalog = new Dictionary<string, object>();
                _rawCatalog["hubLatestVersion"] = HubMeta.HUB_VERSION;
                _rawCatalog["hubDownloadUrl"] = HubMeta.RELEASES_URL;
                _rawCatalog["hubRepoUrl"] = HubMeta.REPO_URL;
                _rawCatalog["patreonUrl"] = HubMeta.PATREON_URL;
                _rawCatalog["modules"] = new object[0];
                _source = "fallback";
            }
        }

        public static string ReadEmbeddedText(string resourceName)
        {
            byte[] bytes = ReadEmbeddedBytes(resourceName);
            return bytes != null ? Encoding.UTF8.GetString(bytes) : null;
        }

        public static byte[] ReadEmbeddedBytes(string resourceName)
        {
            try
            {
                Assembly asm = Assembly.GetExecutingAssembly();
                using (Stream s = asm.GetManifestResourceStream(resourceName))
                {
                    if (s == null) return null;
                    using (MemoryStream ms = new MemoryStream())
                    {
                        byte[] buf = new byte[8192];
                        int n;
                        while ((n = s.Read(buf, 0, buf.Length)) > 0) ms.Write(buf, 0, n);
                        return ms.ToArray();
                    }
                }
            }
            catch
            {
                return null;
            }
        }

        private static string FetchUrlText(string url, int timeoutMs)
        {
            HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
            req.Method = "GET";
            req.Timeout = timeoutMs;
            req.ReadWriteTimeout = timeoutMs;
            req.UserAgent = "LAR-Hub/" + HubMeta.HUB_VERSION;
            req.KeepAlive = false;

            using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
            using (Stream rs = resp.GetResponseStream())
            using (StreamReader sr = new StreamReader(rs, Encoding.UTF8))
            {
                return sr.ReadToEnd();
            }
        }

        public void RefreshRemoteAsync()
        {
            ThreadPool.QueueUserWorkItem(delegate { RefreshRemoteSync(); });
        }

        public void RefreshRemoteSync()
        {
            JavaScriptSerializer ser = CreateSerializer();
            Dictionary<string, object> fetchedCatalog = null;

            try
            {
                string raw = FetchUrlText(HubMeta.CATALOG_URL, 7000);
                Dictionary<string, object> parsed = ser.DeserializeObject(raw) as Dictionary<string, object>;
                if (parsed != null)
                {
                    fetchedCatalog = parsed;
                    try { File.WriteAllText(CachePath, raw, Encoding.UTF8); } catch { }
                    lock (_lock)
                    {
                        _rawCatalog = parsed;
                        _source = "remote";
                    }
                    Log("[Catalog] Synced remote catalog.json from GitHub");
                }
            }
            catch (Exception ex)
            {
                Log("[Catalog] Remote fetch skipped (" + ex.Message + "), using cached catalog");
            }

            Dictionary<string, object> activeCat;
            lock (_lock)
            {
                activeCat = fetchedCatalog ?? _rawCatalog;
            }

            Dictionary<string, Dictionary<string, object>> manifests = new Dictionary<string, Dictionary<string, object>>(StringComparer.OrdinalIgnoreCase);
            object modsObj;
            if (activeCat != null && activeCat.TryGetValue("modules", out modsObj) && modsObj is IList)
            {
                IList list = (IList)modsObj;
                for (int i = 0; i < list.Count; i++)
                {
                    Dictionary<string, object> mod = list[i] as Dictionary<string, object>;
                    if (mod == null) continue;
                    string id = GetStr(mod, "id");
                    string manifestUrl = GetStr(mod, "manifestUrl");
                    if (string.IsNullOrEmpty(id) || string.IsNullOrEmpty(manifestUrl)) continue;
                    try
                    {
                        string mRaw = FetchUrlText(manifestUrl, 6000);
                        Dictionary<string, object> mParsed = ser.DeserializeObject(mRaw) as Dictionary<string, object>;
                        if (mParsed != null)
                        {
                            manifests[id] = mParsed;
                        }
                    }
                    catch { }
                }
            }

            lock (_lock)
            {
                foreach (KeyValuePair<string, Dictionary<string, object>> kv in manifests)
                {
                    _remoteManifests[kv.Key] = kv.Value;
                }
                _lastChecked = DateTime.Now.ToString("HH:mm");
            }
        }

        public Dictionary<string, object> BuildCatalogResponse(Dictionary<string, Dictionary<string, object>> installedModules)
        {
            Dictionary<string, object> cat;
            Dictionary<string, Dictionary<string, object>> manifests;
            string source;
            string lastChecked;

            lock (_lock)
            {
                cat = _rawCatalog;
                manifests = new Dictionary<string, Dictionary<string, object>>(_remoteManifests, StringComparer.OrdinalIgnoreCase);
                source = _source;
                lastChecked = _lastChecked;
            }

            string hubLatest = GetStr(cat, "hubLatestVersion");
            if (string.IsNullOrEmpty(hubLatest)) hubLatest = HubMeta.HUB_VERSION;
            string hubDownload = GetStr(cat, "hubDownloadUrl");
            if (string.IsNullOrEmpty(hubDownload)) hubDownload = HubMeta.RELEASES_URL;
            string hubRepo = GetStr(cat, "hubRepoUrl");
            if (string.IsNullOrEmpty(hubRepo)) hubRepo = HubMeta.REPO_URL;
            string patreonUrl = GetStr(cat, "patreonUrl");
            if (string.IsNullOrEmpty(patreonUrl)) patreonUrl = HubMeta.PATREON_URL;

            List<Dictionary<string, object>> outModules = new List<Dictionary<string, object>>();
            object modsObj;
            if (cat != null && cat.TryGetValue("modules", out modsObj) && modsObj is IList)
            {
                IList list = (IList)modsObj;
                for (int i = 0; i < list.Count; i++)
                {
                    Dictionary<string, object> m = list[i] as Dictionary<string, object>;
                    if (m == null) continue;
                    string id = GetStr(m, "id");
                    if (string.IsNullOrEmpty(id)) continue;

                    Dictionary<string, object> remoteMan = null;
                    manifests.TryGetValue(id, out remoteMan);

                    Dictionary<string, object> inst = null;
                    if (installedModules != null) installedModules.TryGetValue(id, out inst);

                    string title = GetStr(m, "title");
                    if (string.IsNullOrEmpty(title) && remoteMan != null) title = GetStr(remoteMan, "title");
                    if (string.IsNullOrEmpty(title)) title = id;

                    object descObj = null;
                    m.TryGetValue("description", out descObj);
                    if (descObj == null && remoteMan != null) remoteMan.TryGetValue("description", out descObj);

                    string latestVer = remoteMan != null ? GetStr(remoteMan, "version") : "";
                    if (string.IsNullOrEmpty(latestVer)) latestVer = GetStr(m, "version");

                    bool isInstalled = (inst != null);
                    string instVer = isInstalled ? GetStr(inst, "version") : "";
                    bool isActive = isInstalled && inst.ContainsKey("active") && inst["active"] is bool && (bool)inst["active"];
                    bool updateAvail = isInstalled && !string.IsNullOrEmpty(latestVer) && !string.IsNullOrEmpty(instVer) && CompareVersions(instVer, latestVer) < 0;

                    Dictionary<string, object> item = new Dictionary<string, object>();
                    item["id"] = id;
                    item["title"] = title;
                    item["badge"] = GetStr(m, "badge");
                    item["description"] = descObj ?? "";
                    item["manifestUrl"] = GetStr(m, "manifestUrl");
                    item["githubUrl"] = GetStr(m, "githubUrl");
                    item["marketplaceUrl"] = GetStr(m, "marketplaceUrl");
                    item["launchPath"] = GetStr(m, "launchPath");
                    object launchLblObj = null;
                    m.TryGetValue("launchLabel", out launchLblObj);
                    if (launchLblObj != null) item["launchLabel"] = launchLblObj;
                    item["latestVersion"] = latestVer;
                    item["installed"] = isInstalled;
                    item["installedVersion"] = instVer;
                    item["active"] = isActive;
                    item["updateAvailable"] = updateAvail;
                    outModules.Add(item);
                }
            }

            Dictionary<string, object> res = new Dictionary<string, object>();
            res["hubCurrentVersion"] = HubMeta.HUB_VERSION;
            res["hubLatestVersion"] = hubLatest;
            res["hubUpdateAvailable"] = CompareVersions(HubMeta.HUB_VERSION, hubLatest) < 0;
            res["hubDownloadUrl"] = hubDownload;
            res["hubRepoUrl"] = hubRepo;
            res["patreonUrl"] = patreonUrl;
            res["source"] = source;
            res["lastChecked"] = lastChecked;
            res["modules"] = outModules;
            return res;
        }

        public static int CompareVersions(string a, string b)
        {
            int[] pa = ParseVersionParts(a);
            int[] pb = ParseVersionParts(b);
            int max = pa.Length > pb.Length ? pa.Length : pb.Length;
            for (int i = 0; i < max; i++)
            {
                int va = i < pa.Length ? pa[i] : 0;
                int vb = i < pb.Length ? pb[i] : 0;
                if (va != vb) return va < vb ? -1 : 1;
            }
            return 0;
        }

        private static int[] ParseVersionParts(string ver)
        {
            if (string.IsNullOrEmpty(ver)) return new int[] { 0 };
            string clean = ver.Trim().TrimStart('v', 'V');
            int dash = clean.IndexOf('-');
            if (dash >= 0) clean = clean.Substring(0, dash);
            string[] parts = clean.Split('.');
            int[] nums = new int[parts.Length];
            for (int i = 0; i < parts.Length; i++)
            {
                int val;
                nums[i] = int.TryParse(parts[i], out val) ? val : 0;
            }
            return nums;
        }

        private static string GetStr(Dictionary<string, object> dict, string key)
        {
            if (dict == null) return "";
            object val;
            if (!dict.TryGetValue(key, out val) || val == null) return "";
            return val.ToString().Trim();
        }

        private void Log(string msg)
        {
            if (_log != null) _log("[" + DateTime.Now.ToString("HH:mm:ss") + "] " + msg);
        }
    }

    internal sealed class BufferedNetReader
    {
        private readonly Stream _stream;
        private readonly byte[] _buf = new byte[8192];
        private int _pos;
        private int _len;

        public BufferedNetReader(Stream stream)
        {
            _stream = stream;
        }

        public int ReadByte()
        {
            if (_pos >= _len)
            {
                _len = _stream.Read(_buf, 0, _buf.Length);
                _pos = 0;
                if (_len <= 0) return -1;
            }
            return _buf[_pos++];
        }

        public bool ReadExact(byte[] target, int offset, int count)
        {
            int remaining = count;
            int dst = offset;
            while (remaining > 0)
            {
                int avail = _len - _pos;
                if (avail > 0)
                {
                    int take = avail < remaining ? avail : remaining;
                    Buffer.BlockCopy(_buf, _pos, target, dst, take);
                    _pos += take;
                    dst += take;
                    remaining -= take;
                }
                else
                {
                    int n = _stream.Read(target, dst, remaining);
                    if (n <= 0) return false;
                    dst += n;
                    remaining -= n;
                }
            }
            return true;
        }

        public string ReadHttpHeaders(int maxBytes)
        {
            MemoryStream ms = new MemoryStream();
            int state = 0;
            while (ms.Length < maxBytes)
            {
                int b = ReadByte();
                if (b < 0) return null;
                ms.WriteByte((byte)b);

                if (b == '\r')
                {
                    if (state == 0 || state == 2) state++;
                    else state = 1;
                }
                else if (b == '\n')
                {
                    if (state == 1) state = 2;
                    else if (state == 3)
                    {
                        return Encoding.ASCII.GetString(ms.ToArray());
                    }
                    else state = 0;
                }
                else
                {
                    state = 0;
                }
            }
            return null;
        }
    }

    internal sealed class WsClient
    {
        private const int MAX_PAYLOAD_BYTES = 16 * 1024 * 1024;

        private readonly TcpClient _tcp;
        private readonly NetworkStream _stream;
        private readonly BufferedNetReader _reader;
        private readonly object _sendLock = new object();
        private readonly System.Threading.Timer _pingTimer;
        private volatile bool _closed;

        public bool IsOpen { get { return !_closed; } }
        public Action<WsClient, string> OnMessage;
        public Action<WsClient> OnClose;

        public WsClient(TcpClient tcp, NetworkStream stream, BufferedNetReader reader)
        {
            _tcp = tcp;
            _stream = stream;
            _reader = reader;
            _pingTimer = new System.Threading.Timer(delegate
            {
                if (!_closed) SendFrame(0x9, new byte[0]);
            }, null, 25000, 25000);
        }

        public void SendText(string text)
        {
            if (_closed || text == null) return;
            byte[] payload = Encoding.UTF8.GetBytes(text);
            SendFrame(0x1, payload);
        }

        public void Close()
        {
            Close(1000);
        }

        public void Close(int code)
        {
            if (_closed) return;
            byte[] payload = new byte[2];
            payload[0] = (byte)((code >> 8) & 0xff);
            payload[1] = (byte)(code & 0xff);
            SendFrame(0x8, payload);
            MarkClosed();
        }

        private void SendFrame(byte opcode, byte[] payload)
        {
            if (_closed) return;
            int len = payload != null ? payload.Length : 0;
            byte[] header;

            if (len < 126)
            {
                header = new byte[2];
                header[0] = (byte)(0x80 | (opcode & 0x0f));
                header[1] = (byte)len;
            }
            else if (len < 65536)
            {
                header = new byte[4];
                header[0] = (byte)(0x80 | (opcode & 0x0f));
                header[1] = 126;
                header[2] = (byte)((len >> 8) & 0xff);
                header[3] = (byte)(len & 0xff);
            }
            else
            {
                header = new byte[10];
                header[0] = (byte)(0x80 | (opcode & 0x0f));
                header[1] = 127;
                ulong ulen = (ulong)len;
                for (int i = 0; i < 8; i++)
                {
                    header[9 - i] = (byte)((ulen >> (8 * i)) & 0xff);
                }
            }

            lock (_sendLock)
            {
                if (_closed) return;
                try
                {
                    _stream.Write(header, 0, header.Length);
                    if (len > 0) _stream.Write(payload, 0, len);
                    _stream.Flush();
                }
                catch
                {
                    MarkClosed();
                }
            }
        }

        public void RunReadLoop()
        {
            MemoryStream fragStream = null;
            int fragOpcode = -1;
            byte[] header2 = new byte[2];
            byte[] ext2 = new byte[2];
            byte[] ext8 = new byte[8];
            byte[] maskKey = new byte[4];

            try
            {
                while (!_closed)
                {
                    if (!_reader.ReadExact(header2, 0, 2)) break;

                    bool fin = (header2[0] & 0x80) != 0;
                    int opcode = header2[0] & 0x0f;
                    bool masked = (header2[1] & 0x80) != 0;
                    long payloadLen = header2[1] & 0x7f;

                    if (payloadLen == 126)
                    {
                        if (!_reader.ReadExact(ext2, 0, 2)) break;
                        payloadLen = ((long)ext2[0] << 8) | ext2[1];
                    }
                    else if (payloadLen == 127)
                    {
                        if (!_reader.ReadExact(ext8, 0, 8)) break;
                        ulong ulen = 0;
                        for (int i = 0; i < 8; i++) ulen = (ulen << 8) | ext8[i];
                        if (ulen > (ulong)MAX_PAYLOAD_BYTES)
                        {
                            Close(1009);
                            break;
                        }
                        payloadLen = (long)ulen;
                    }

                    if (payloadLen > MAX_PAYLOAD_BYTES)
                    {
                        Close(1009);
                        break;
                    }

                    if (masked)
                    {
                        if (!_reader.ReadExact(maskKey, 0, 4)) break;
                    }

                    byte[] payload = new byte[(int)payloadLen];
                    if (payloadLen > 0)
                    {
                        if (!_reader.ReadExact(payload, 0, (int)payloadLen)) break;
                        if (masked)
                        {
                            for (int i = 0; i < payload.Length; i++)
                            {
                                payload[i] = (byte)(payload[i] ^ maskKey[i & 3]);
                            }
                        }
                    }

                    if (opcode == 0x8)
                    {
                        SendFrame(0x8, new byte[0]);
                        break;
                    }
                    if (opcode == 0x9)
                    {
                        SendFrame(0xA, payload);
                        continue;
                    }
                    if (opcode == 0xA)
                    {
                        continue;
                    }

                    if (opcode == 0x1 || opcode == 0x2)
                    {
                        if (fragStream != null) { fragStream.Dispose(); fragStream = null; }
                        fragOpcode = opcode;
                        if (fin)
                        {
                            if (opcode == 0x1) DispatchText(payload);
                            fragOpcode = -1;
                        }
                        else
                        {
                            fragStream = new MemoryStream();
                            fragStream.Write(payload, 0, payload.Length);
                        }
                    }
                    else if (opcode == 0x0 && fragOpcode != -1 && fragStream != null)
                    {
                        if (fragStream.Length + payload.Length > MAX_PAYLOAD_BYTES)
                        {
                            Close(1009);
                            break;
                        }
                        fragStream.Write(payload, 0, payload.Length);
                        if (fin)
                        {
                            byte[] full = fragStream.ToArray();
                            fragStream.Dispose();
                            fragStream = null;
                            int completedOpcode = fragOpcode;
                            fragOpcode = -1;
                            if (completedOpcode == 0x1) DispatchText(full);
                        }
                    }
                }
            }
            catch
            {

            }
            finally
            {
                if (fragStream != null) { try { fragStream.Dispose(); } catch { } }
                MarkClosed();
            }
        }

        private void DispatchText(byte[] bytes)
        {
            Action<WsClient, string> handler = OnMessage;
            if (handler == null) return;
            try
            {
                string msg = Encoding.UTF8.GetString(bytes);
                handler(this, msg);
            }
            catch { }
        }

        private void MarkClosed()
        {
            bool shouldNotify = false;
            lock (_sendLock)
            {
                if (!_closed)
                {
                    _closed = true;
                    shouldNotify = true;
                }
            }

            if (shouldNotify)
            {
                try { _pingTimer.Dispose(); } catch { }
                try { _stream.Close(); } catch { }
                try { _tcp.Close(); } catch { }
                Action<WsClient> handler = OnClose;
                if (handler != null)
                {
                    try { handler(this); } catch { }
                }
            }
        }
    }

    internal sealed class LarHubServer
    {
        private const string WS_GUID = "258EAFA5-E914-47DA-95CA-C5AB0DC85B11";
        private const int MAX_ASSET_BYTES = 32 * 1024 * 1024;
        private const string COMPANION_FOUNDRY_PREFIX = "/modules/lar-daggerheart-irl/companion/";

        private readonly string _baseDir;
        private readonly string _localCompanionDir;
        private readonly int _port;
        private readonly CatalogManager _catalog;
        private readonly Func<List<string>> _getLogs;
        private readonly Func<Dictionary<string, object>> _getSettings;
        private readonly Action<Dictionary<string, object>> _applySettings;
        private readonly Action _requestRestart;
        private readonly Action<string> _log;
        private readonly Action _onStatsChanged;

        private readonly object _stateLock = new object();
        private TcpListener _listener;
        private Thread _acceptThread;
        private volatile bool _running;

        private WsClient _foundrySocket;
        private readonly List<WsClient> _playerSockets = new List<WsClient>();
        private string _foundryOrigin;
        private Dictionary<string, object> _cachedState;
        private string _cachedMindmapRaw;
        private Dictionary<string, Dictionary<string, object>> _installedModules = new Dictionary<string, Dictionary<string, object>>(StringComparer.OrdinalIgnoreCase);

        public bool IsRunning { get { return _running; } }
        public int Port { get { return _port; } }

        public bool IsFoundryConnected
        {
            get
            {
                lock (_stateLock)
                {
                    return _foundrySocket != null && _foundrySocket.IsOpen;
                }
            }
        }

        public int PlayerCount
        {
            get
            {
                lock (_stateLock)
                {
                    return _playerSockets.Count;
                }
            }
        }

        public int InstalledModulesCount
        {
            get
            {
                lock (_stateLock)
                {
                    return _installedModules.Count;
                }
            }
        }

        public Dictionary<string, Dictionary<string, object>> GetInstalledModulesSnapshot()
        {
            lock (_stateLock)
            {
                return new Dictionary<string, Dictionary<string, object>>(_installedModules, StringComparer.OrdinalIgnoreCase);
            }
        }

        public LarHubServer(
            string baseDir,
            int port,
            CatalogManager catalog,
            Func<List<string>> getLogs,
            Func<Dictionary<string, object>> getSettings,
            Action<Dictionary<string, object>> applySettings,
            Action requestRestart,
            Action<string> log,
            Action onStatsChanged)
        {
            _baseDir = baseDir;
            _localCompanionDir = ResolveLocalCompanionDir(baseDir);
            _port = port;
            _catalog = catalog;
            _getLogs = getLogs;
            _getSettings = getSettings;
            _applySettings = applySettings;
            _requestRestart = requestRestart;
            _log = log;
            _onStatsChanged = onStatsChanged;
            _cachedState = CreateDefaultState();
        }

        private static string ResolveLocalCompanionDir(string baseDir)
        {
            string sibling = Path.GetFullPath(Path.Combine(baseDir, "..", "companion"));
            if (Directory.Exists(sibling)) return sibling;
            string nested = Path.Combine(baseDir, "companion");
            if (Directory.Exists(nested)) return nested;
            return null;
        }

        private static Dictionary<string, object> CreateDefaultState()
        {
            Dictionary<string, object> cfg = new Dictionary<string, object>();
            cfg["joystickEnabled"] = true;
            cfg["mindmapEnabled"] = false;

            Dictionary<string, object> state = new Dictionary<string, object>();
            state["type"] = "full_state";
            state["gmFear"] = 0;
            state["gmFearMax"] = 12;
            state["clientConfig"] = cfg;
            state["actors"] = new ArrayList();
            return state;
        }

        private static JavaScriptSerializer CreateSerializer()
        {
            JavaScriptSerializer ser = new JavaScriptSerializer();
            ser.MaxJsonLength = 32 * 1024 * 1024;
            return ser;
        }

        public void Start()
        {
            _listener = new TcpListener(IPAddress.Any, _port);
            _listener.Start();
            _running = true;

            _acceptThread = new Thread(AcceptLoop);
            _acceptThread.IsBackground = true;
            _acceptThread.Start();
        }

        public void Stop()
        {
            _running = false;
            try { if (_listener != null) _listener.Stop(); } catch { }

            WsClient foundry;
            WsClient[] players;
            lock (_stateLock)
            {
                foundry = _foundrySocket;
                _foundrySocket = null;
                players = _playerSockets.ToArray();
                _playerSockets.Clear();
            }

            if (foundry != null) { try { foundry.Close(1001); } catch { } }
            for (int i = 0; i < players.Length; i++)
            {
                try { players[i].Close(1001); } catch { }
            }
        }

        private void AcceptLoop()
        {
            while (_running)
            {
                try
                {
                    TcpClient client = _listener.AcceptTcpClient();
                    client.NoDelay = true;
                    ThreadPool.QueueUserWorkItem(HandleClient, client);
                }
                catch
                {
                    if (!_running) break;
                    Thread.Sleep(50);
                }
            }
        }

        private void HandleClient(object stateObj)
        {
            TcpClient tcp = (TcpClient)stateObj;
            NetworkStream stream = null;
            bool keepOpenForWs = false;

            try
            {
                tcp.ReceiveTimeout = 10000;
                stream = tcp.GetStream();
                BufferedNetReader reader = new BufferedNetReader(stream);

                string headerBlock = reader.ReadHttpHeaders(32768);
                if (string.IsNullOrEmpty(headerBlock)) return;

                string[] lines = headerBlock.Split(new string[] { "\r\n" }, StringSplitOptions.None);
                if (lines.Length == 0) return;

                string[] reqParts = lines[0].Split(' ');
                if (reqParts.Length < 2) return;

                string method = reqParts[0].ToUpperInvariant();
                string rawTarget = reqParts[1];
                string pathPart = rawTarget;
                string queryPart = "";
                int qIdx = rawTarget.IndexOf('?');
                if (qIdx >= 0)
                {
                    pathPart = rawTarget.Substring(0, qIdx);
                    queryPart = rawTarget.Substring(qIdx + 1);
                }

                Dictionary<string, string> headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                for (int i = 1; i < lines.Length; i++)
                {
                    string line = lines[i];
                    if (string.IsNullOrEmpty(line)) continue;
                    int colon = line.IndexOf(':');
                    if (colon > 0)
                    {
                        headers[line.Substring(0, colon).Trim()] = line.Substring(colon + 1).Trim();
                    }
                }

                string upgrade;
                if (headers.TryGetValue("Upgrade", out upgrade) &&
                    upgrade.Equals("websocket", StringComparison.OrdinalIgnoreCase))
                {
                    if (pathPart != "/dh-companion")
                    {
                        WriteSimpleResponse(stream, 404, "Not Found", "text/plain; charset=utf-8", "Not Found");
                        return;
                    }

                    string wsKey;
                    if (!headers.TryGetValue("Sec-WebSocket-Key", out wsKey) || string.IsNullOrEmpty(wsKey))
                    {
                        WriteSimpleResponse(stream, 400, "Bad Request", "text/plain; charset=utf-8", "Missing Sec-WebSocket-Key");
                        return;
                    }

                    string acceptKey = ComputeWsAccept(wsKey.Trim());
                    string handshake =
                        "HTTP/1.1 101 Switching Protocols\r\n" +
                        "Upgrade: websocket\r\n" +
                        "Connection: Upgrade\r\n" +
                        "Sec-WebSocket-Accept: " + acceptKey + "\r\n\r\n";
                    byte[] hsBytes = Encoding.ASCII.GetBytes(handshake);
                    stream.Write(hsBytes, 0, hsBytes.Length);
                    stream.Flush();

                    tcp.ReceiveTimeout = 0;
                    keepOpenForWs = true;

                    Dictionary<string, string> query = ParseQueryString(queryPart);
                    string role;
                    bool isFoundry = query.TryGetValue("role", out role) && role == "foundry";
                    HandleWebSocket(tcp, stream, reader, isFoundry);
                    return;
                }

                if (method == "POST")
                {
                    int contentLength = 0;
                    string clStr;
                    if (headers.TryGetValue("Content-Length", out clStr)) int.TryParse(clStr, out contentLength);
                    string bodyStr = "";
                    if (contentLength > 0 && contentLength <= 262144)
                    {
                        byte[] bodyBytes = new byte[contentLength];
                        if (reader.ReadExact(bodyBytes, 0, contentLength))
                        {
                            bodyStr = Encoding.UTF8.GetString(bodyBytes);
                        }
                    }
                    HandleHttpPost(stream, pathPart, bodyStr);
                    return;
                }

                if (method != "GET" && method != "HEAD")
                {
                    WriteSimpleResponse(stream, 405, "Method Not Allowed", "text/plain; charset=utf-8", "Method Not Allowed");
                    return;
                }

                bool headOnly = (method == "HEAD");
                HandleHttpGet(stream, pathPart, queryPart, headOnly);
            }
            catch { }
            finally
            {
                if (!keepOpenForWs)
                {
                    try { if (stream != null) stream.Close(); } catch { }
                    try { tcp.Close(); } catch { }
                }
            }
        }

        private void HandleHttpPost(NetworkStream stream, string pathPart, string bodyStr)
        {
            JavaScriptSerializer ser = CreateSerializer();

            if (pathPart == "/api/hub/check-updates")
            {
                _catalog.RefreshRemoteSync();
                Dictionary<string, object> cat = _catalog.BuildCatalogResponse(GetInstalledModulesSnapshot());
                WriteSimpleResponse(stream, 200, "OK", "application/json; charset=utf-8", ser.Serialize(cat));
                return;
            }

            if (pathPart == "/api/hub/settings")
            {
                try
                {
                    Dictionary<string, object> req = ser.DeserializeObject(bodyStr) as Dictionary<string, object>;
                    if (req != null && _applySettings != null)
                    {
                        _applySettings(req);
                    }
                    WriteSimpleResponse(stream, 200, "OK", "application/json; charset=utf-8", "{\"ok\":true}");
                }
                catch (Exception ex)
                {
                    WriteSimpleResponse(stream, 400, "Bad Request", "application/json; charset=utf-8", "{\"ok\":false,\"error\":\"" + EscapeJson(ex.Message) + "\"}");
                }
                return;
            }

            if (pathPart == "/api/hub/restart")
            {
                WriteSimpleResponse(stream, 200, "OK", "application/json; charset=utf-8", "{\"ok\":true}");
                if (_requestRestart != null)
                {
                    ThreadPool.QueueUserWorkItem(delegate
                    {
                        Thread.Sleep(250);
                        _requestRestart();
                    });
                }
                return;
            }

            WriteSimpleResponse(stream, 404, "Not Found", "application/json; charset=utf-8", "{\"error\":\"Not Found\"}");
        }

        private void HandleHttpGet(NetworkStream stream, string pathPart, string queryPart, bool headOnly)
        {
            JavaScriptSerializer ser = CreateSerializer();

            // Hub Web UI routes
            if (pathPart == "/hub" || pathPart == "/hub/" || pathPart == "/hub/index.html")
            {
                ServeHubResource(stream, "index.html", "hub.index.html", "text/html; charset=utf-8", headOnly);
                return;
            }
            if (pathPart == "/hub/hub.css")
            {
                ServeHubResource(stream, "hub.css", "hub.hub.css", "text/css; charset=utf-8", headOnly);
                return;
            }
            if (pathPart == "/hub/hub.js")
            {
                ServeHubResource(stream, "hub.js", "hub.hub.js", "application/javascript; charset=utf-8", headOnly);
                return;
            }
            if (pathPart == "/hub/logo.png")
            {
                ServeHubResource(stream, "logo.png", "hub.logo.png", "image/png", headOnly);
                return;
            }

            // Hub API routes
            if (pathPart == "/api/hub/status")
            {
                Dictionary<string, object> st = new Dictionary<string, object>();
                st["hubName"] = HubMeta.HUB_NAME;
                st["hubVersion"] = HubMeta.HUB_VERSION;
                st["port"] = _port;
                st["foundryConnected"] = IsFoundryConnected;
                st["playersCount"] = PlayerCount;
                st["installedModulesCount"] = InstalledModulesCount;
                st["urls"] = LarHubTrayApp.GetSortedLocalUrls(_port);
                WriteSimpleResponse(stream, 200, "OK", "application/json; charset=utf-8", headOnly ? "" : ser.Serialize(st));
                return;
            }

            if (pathPart == "/api/hub/catalog")
            {
                Dictionary<string, object> cat = _catalog.BuildCatalogResponse(GetInstalledModulesSnapshot());
                WriteSimpleResponse(stream, 200, "OK", "application/json; charset=utf-8", headOnly ? "" : ser.Serialize(cat));
                return;
            }

            if (pathPart == "/api/hub/logs")
            {
                Dictionary<string, object> obj = new Dictionary<string, object>();
                obj["logs"] = _getLogs != null ? _getLogs() : new List<string>();
                WriteSimpleResponse(stream, 200, "OK", "application/json; charset=utf-8", headOnly ? "" : ser.Serialize(obj));
                return;
            }

            if (pathPart == "/api/hub/settings")
            {
                Dictionary<string, object> obj = _getSettings != null ? _getSettings() : new Dictionary<string, object>();
                WriteSimpleResponse(stream, 200, "OK", "application/json; charset=utf-8", headOnly ? "" : ser.Serialize(obj));
                return;
            }

            if (pathPart == "/health")
            {
                string json = "{\"ok\":true,\"hubVersion\":\"" + HubMeta.HUB_VERSION + "\",\"port\":" + _port + ",\"foundry\":" + (IsFoundryConnected ? "true" : "false") + ",\"players\":" + PlayerCount + "}";
                WriteSimpleResponse(stream, 200, "OK", "application/json; charset=utf-8", headOnly ? "" : json);
                return;
            }

            if (pathPart == "/favicon.ico")
            {
                byte[] logo = LoadHubResourceBytes("logo.png", "hub.logo.png");
                if (logo != null) WriteBytesResponse(stream, 200, "OK", "image/png", "public, max-age=3600", logo, headOnly);
                else WriteBytesResponse(stream, 204, "No Content", null, null, new byte[0], true);
                return;
            }

            if (pathPart == "/foundry-asset")
            {
                Dictionary<string, string> q = ParseQueryString(queryPart);
                string rawPath;
                if (!q.TryGetValue("path", out rawPath) || string.IsNullOrEmpty(rawPath))
                {
                    WriteSimpleResponse(stream, 400, "Bad Request", "text/plain; charset=utf-8", "Invalid asset path");
                    return;
                }

                string safePath = BuildSafeFoundryPath(rawPath);
                if (safePath == null)
                {
                    WriteSimpleResponse(stream, 400, "Bad Request", "text/plain; charset=utf-8", "Invalid asset path");
                    return;
                }

                string origin = GetFoundryOrigin();
                string baseUrl = (string.IsNullOrEmpty(origin) ? "http://127.0.0.1:30000" : origin).TrimEnd('/');
                ProxyFoundryUrl(stream, baseUrl + safePath, true, headOnly, "public, max-age=300", false);
                return;
            }

            // Generic multi-companion proxy: /c/<moduleId>/... -> Foundry /modules/<moduleId>/companion/...
            if (pathPart.StartsWith("/c/", StringComparison.OrdinalIgnoreCase))
            {
                string rest = pathPart.Substring(3);
                int slash = rest.IndexOf('/');
                if (slash < 0 && !string.IsNullOrEmpty(rest) && rest.IndexOf('.') < 0 && rest.IndexOf(':') < 0)
                {
                    WriteRedirectResponse(stream, "/c/" + rest + "/");
                    return;
                }
                string modId = slash >= 0 ? rest.Substring(0, slash) : rest;
                string subRest = slash >= 0 ? rest.Substring(slash + 1) : "";
                if (!string.IsNullOrEmpty(modId) && modId.IndexOf('.') < 0 && modId.IndexOf(':') < 0)
                {
                    bool modIsHtml = string.IsNullOrEmpty(subRest) || subRest.EndsWith("/", StringComparison.Ordinal) || subRest.EndsWith(".html", StringComparison.OrdinalIgnoreCase);
                    string targetSub = (string.IsNullOrEmpty(subRest) || subRest.EndsWith("/", StringComparison.Ordinal)) ? subRest + "index.html" : subRest;
                    string origin = GetFoundryOrigin();
                    if (!string.IsNullOrEmpty(origin))
                    {
                        string safeModPath = BuildSafeFoundryPath("/modules/" + modId + "/companion/" + targetSub);
                        if (safeModPath != null)
                        {
                            ProxyFoundryUrl(stream, origin.TrimEnd('/') + safeModPath, true, headOnly, "no-cache", modIsHtml);
                            return;
                        }
                    }
                    if (modIsHtml)
                    {
                        ServeWaitingForFoundryPage(stream, headOnly);
                        return;
                    }
                }
            }

            // Companion UI routes (served from local companion/ override if present, otherwise proxied live from Foundry VTT!)
            string companionSubPath = null;
            bool isHtmlPage = false;
            if (pathPart == "/" || pathPart == "/index.html")
            {
                companionSubPath = "index.html";
                isHtmlPage = true;
            }
            else if (pathPart == "/mindmap" || pathPart == "/mindmap/")
            {
                companionSubPath = "mindmap.html";
                isHtmlPage = true;
            }
            else
            {
                companionSubPath = CleanRelativePath(pathPart);
            }

            if (companionSubPath != null)
            {
                if (!string.IsNullOrEmpty(_localCompanionDir))
                {
                    string localFile = ResolveLocalFile(_localCompanionDir, companionSubPath);
                    if (localFile != null && File.Exists(localFile))
                    {
                        ServeStaticFile(stream, localFile, GetMimeType(localFile), "no-cache", headOnly);
                        return;
                    }
                }

                string origin = GetFoundryOrigin();
                if (!string.IsNullOrEmpty(origin))
                {
                    string safeSub = BuildSafeFoundryPath(COMPANION_FOUNDRY_PREFIX + companionSubPath);
                    if (safeSub != null)
                    {
                        ProxyFoundryUrl(stream, origin.TrimEnd('/') + safeSub, true, headOnly, "no-cache", isHtmlPage);
                        return;
                    }
                }

                if (isHtmlPage)
                {
                    ServeWaitingForFoundryPage(stream, headOnly);
                    return;
                }
            }

            WriteSimpleResponse(stream, 404, "Not Found", "text/plain; charset=utf-8", "Not Found");
        }

        private byte[] LoadHubResourceBytes(string fileName, string embeddedName)
        {
            try
            {
                string localPath = Path.Combine(Path.Combine(_baseDir, "hub"), fileName);
                if (File.Exists(localPath)) return File.ReadAllBytes(localPath);
            }
            catch { }
            return CatalogManager.ReadEmbeddedBytes(embeddedName);
        }

        private void ServeHubResource(NetworkStream stream, string fileName, string embeddedName, string contentType, bool headOnly)
        {
            byte[] bytes = LoadHubResourceBytes(fileName, embeddedName);
            if (bytes == null)
            {
                WriteSimpleResponse(stream, 404, "Not Found", "text/plain; charset=utf-8", "Hub resource not found");
                return;
            }
            WriteBytesResponse(stream, 200, "OK", contentType, "no-cache", bytes, headOnly);
        }

        private void ServeWaitingForFoundryPage(NetworkStream stream, bool headOnly)
        {
            string html =
                "<!DOCTYPE html><html lang=\"ru\"><head><meta charset=\"UTF-8\">" +
                "<meta name=\"viewport\" content=\"width=device-width,initial-scale=1\">" +
                "<meta http-equiv=\"refresh\" content=\"4\">" +
                "<title>LAR Hub — Waiting for Foundry VTT</title>" +
                "<style>body{margin:0;min-height:100vh;display:flex;align-items:center;justify-content:center;background:#0e1016;color:#eae8f2;font-family:'Segoe UI',sans-serif;padding:20px;box-sizing:border-box}" +
                ".card{max-width:380px;width:100%;text-align:center;background:#161924;border:1px solid rgba(212,168,79,0.45);border-radius:14px;padding:26px 22px;box-shadow:0 12px 32px rgba(0,0,0,0.5)}" +
                "img{width:64px;height:64px;border-radius:12px;border:1px solid rgba(212,168,79,0.45);margin-bottom:12px}" +
                "h1{margin:0 0 8px;font-family:Georgia,serif;font-size:20px;color:#f3e6c4}" +
                "p{margin:0 0 14px;font-size:13px;color:#9da3b8;line-height:1.5}" +
                ".pill{display:inline-block;padding:5px 12px;border-radius:999px;background:rgba(251,191,36,0.14);border:1px solid rgba(251,191,36,0.4);color:#fde68a;font-size:12px;font-weight:600;margin-bottom:14px}" +
                ".links{display:flex;gap:8px;justify-content:center;margin-top:8px}" +
                "a{padding:7px 12px;border-radius:8px;font-size:12px;font-weight:600;text-decoration:none;border:1px solid #2b3042;background:#1f2433;color:#f3e6c4}" +
                "a.gold{background:#d4a84f;border-color:#f0c050;color:#14151b}</style></head><body>" +
                "<div class=\"card\"><img src=\"/hub/logo.png\" alt=\"LAR\">" +
                "<h1>LAR Hub</h1>" +
                "<div class=\"pill\">Ожидание Foundry VTT • Waiting for Foundry...</div>" +
                "<p>Откройте мир в Foundry VTT с активным модулем <b>LAR - Daggerheart IRL</b>. Страница обновится автоматически.</p>" +
                "<div class=\"links\"><a href=\"/hub\">LAR Hub</a><a class=\"gold\" href=\"" + HubMeta.PATREON_URL + "\" target=\"_blank\">Patreon</a></div>" +
                "</div></body></html>";
            byte[] data = Encoding.UTF8.GetBytes(html);
            WriteBytesResponse(stream, 200, "OK", "text/html; charset=utf-8", "no-cache", data, headOnly);
        }

        private string GetFoundryOrigin()
        {
            lock (_stateLock) { return _foundryOrigin; }
        }

        private static string CleanRelativePath(string reqPath)
        {
            if (string.IsNullOrEmpty(reqPath)) return null;
            string cleaned = reqPath.Replace('\\', '/').TrimStart('/');
            if (cleaned.StartsWith("companion/", StringComparison.OrdinalIgnoreCase)) cleaned = cleaned.Substring(10);
            if (string.IsNullOrEmpty(cleaned)) return null;
            string[] segs = cleaned.Split('/');
            List<string> safe = new List<string>();
            for (int i = 0; i < segs.Length; i++)
            {
                string s = SafeUnescape(segs[i]);
                if (string.IsNullOrEmpty(s)) continue;
                if (s == "." || s == ".." || s.IndexOf(':') >= 0 || s.IndexOf('\\') >= 0 || s.IndexOf('/') >= 0) return null;
                safe.Add(s);
            }
            return safe.Count > 0 ? string.Join("/", safe.ToArray()) : null;
        }

        private static string ResolveLocalFile(string rootDir, string relPath)
        {
            try
            {
                string rootFull = Path.GetFullPath(rootDir);
                if (!rootFull.EndsWith(Path.DirectorySeparatorChar.ToString())) rootFull += Path.DirectorySeparatorChar;
                string combined = Path.Combine(rootFull, relPath.Replace('/', Path.DirectorySeparatorChar));
                string full = Path.GetFullPath(combined);
                if (!full.StartsWith(rootFull, StringComparison.OrdinalIgnoreCase)) return null;
                return full;
            }
            catch
            {
                return null;
            }
        }

        private static void ServeStaticFile(NetworkStream stream, string filePath, string contentType, string cacheControl, bool headOnly)
        {
            byte[] data = File.ReadAllBytes(filePath);
            WriteBytesResponse(stream, 200, "OK", contentType, cacheControl, data, headOnly);
        }

        private void ProxyFoundryUrl(NetworkStream stream, string targetUrl, bool allowLocalhostFallback, bool headOnly, string cacheControl, bool fallbackWaitingPage)
        {
            Uri parsed;
            if (!Uri.TryCreate(targetUrl, UriKind.Absolute, out parsed))
            {
                WriteSimpleResponse(stream, 400, "Bad Request", "text/plain; charset=utf-8", "Bad URL");
                return;
            }

            if (allowLocalhostFallback && string.Equals(parsed.Host, "localhost", StringComparison.OrdinalIgnoreCase))
            {
                UriBuilder lb = new UriBuilder(parsed);
                lb.Host = "127.0.0.1";
                parsed = lb.Uri;
            }

            try
            {
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(parsed);
                req.Method = "GET";
                req.Timeout = 10000;
                req.ReadWriteTimeout = 10000;
                req.KeepAlive = true;
                req.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;

                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                {
                    int code = (int)resp.StatusCode;
                    if (code >= 400)
                    {
                        LogLine("[Proxy] HTTP " + code + " for " + parsed.AbsolutePath);
                        if (fallbackWaitingPage) ServeWaitingForFoundryPage(stream, headOnly);
                        else WriteSimpleResponse(stream, code, resp.StatusDescription, "text/plain; charset=utf-8", "Not found");
                        return;
                    }

                    string expectedMime = GetMimeType(parsed.AbsolutePath);
                    string upstreamCt = resp.ContentType ?? "";
                    if (expectedMime != "application/octet-stream" &&
                        !expectedMime.StartsWith("text/html", StringComparison.OrdinalIgnoreCase) &&
                        upstreamCt.StartsWith("text/html", StringComparison.OrdinalIgnoreCase))
                    {
                        LogLine("[Proxy] Foundry returned HTML instead of " + expectedMime + " for " + parsed.AbsolutePath + " (redirected to " + resp.ResponseUri + ")");
                        WriteSimpleResponse(stream, 502, "Bad Gateway", "text/plain; charset=utf-8", "Foundry redirected static file request");
                        return;
                    }

                    // Prefer known MIME type by file extension because Foundry serves module .html files as text/plain for XSS protection.
                    string ct = expectedMime != "application/octet-stream"
                        ? expectedMime
                        : (string.IsNullOrEmpty(upstreamCt) ? "application/octet-stream" : upstreamCt);

                    byte[] body;
                    using (Stream rs = resp.GetResponseStream())
                    using (MemoryStream ms = new MemoryStream())
                    {
                        byte[] buf = new byte[16384];
                        int read;
                        while (rs != null && (read = rs.Read(buf, 0, buf.Length)) > 0)
                        {
                            if (ms.Length + read > MAX_ASSET_BYTES) break;
                            ms.Write(buf, 0, read);
                        }
                        body = ms.ToArray();
                    }

                    WriteBytesResponse(stream, 200, "OK", ct, cacheControl, body, headOnly);
                }
            }
            catch (WebException wex)
            {
                HttpWebResponse errResp = wex.Response as HttpWebResponse;
                if (errResp != null)
                {
                    int code = (int)errResp.StatusCode;
                    string desc = errResp.StatusDescription;
                    errResp.Close();
                    LogLine("[Proxy] HTTP " + code + " for " + parsed.AbsolutePath);
                    if (fallbackWaitingPage) ServeWaitingForFoundryPage(stream, headOnly);
                    else WriteSimpleResponse(stream, code, desc, "text/plain; charset=utf-8", "Not found");
                    return;
                }

                if (allowLocalhostFallback && !string.Equals(parsed.Host, "127.0.0.1", StringComparison.OrdinalIgnoreCase))
                {
                    UriBuilder ub = new UriBuilder(parsed);
                    ub.Host = "127.0.0.1";
                    ProxyFoundryUrl(stream, ub.Uri.ToString(), false, headOnly, cacheControl, fallbackWaitingPage);
                    return;
                }

                LogLine("[Proxy] Failed " + parsed.ToString() + ": " + wex.Message);
                if (fallbackWaitingPage) ServeWaitingForFoundryPage(stream, headOnly);
                else WriteSimpleResponse(stream, 502, "Bad Gateway", "text/plain; charset=utf-8", "Failed to reach Foundry VTT");
            }
            catch (Exception ex)
            {
                LogLine("[Proxy] Error " + parsed.AbsolutePath + ": " + ex.Message);
                if (fallbackWaitingPage) ServeWaitingForFoundryPage(stream, headOnly);
                else WriteSimpleResponse(stream, 502, "Bad Gateway", "text/plain; charset=utf-8", "Failed to reach Foundry VTT");
            }
        }

        private void HandleWebSocket(TcpClient tcp, NetworkStream stream, BufferedNetReader reader, bool isFoundry)
        {
            WsClient ws = new WsClient(tcp, stream, reader);

            if (isFoundry)
            {
                lock (_stateLock)
                {
                    _foundrySocket = ws;
                }
                LogLine("[Foundry] " + (IsRu ? "Модуль Мастера подключён" : "GM module connected"));
                NotifyStats();

                List<string> urls = LarHubTrayApp.GetSortedLocalUrls(_port);
                Dictionary<string, object> info = new Dictionary<string, object>();
                info["type"] = "server_info";
                info["hubName"] = HubMeta.HUB_NAME;
                info["hubVersion"] = HubMeta.HUB_VERSION;
                info["port"] = _port;
                info["urls"] = urls;
                ws.SendText(CreateSerializer().Serialize(info));

                ws.OnMessage = delegate(WsClient sender, string raw)
                {
                    bool shouldBroadcast = ProcessFoundryMessage(raw);
                    if (shouldBroadcast) BroadcastToPlayers(raw);
                };

                ws.OnClose = delegate(WsClient sender)
                {
                    lock (_stateLock)
                    {
                        if (_foundrySocket == sender) _foundrySocket = null;
                    }
                    LogLine("[Foundry] " + (IsRu ? "Модуль Мастера отключился" : "GM module disconnected"));
                    NotifyStats();
                };
            }
            else
            {
                int count;
                string stateSnapshot;
                string mindmapSnapshot;
                lock (_stateLock)
                {
                    _playerSockets.Add(ws);
                    count = _playerSockets.Count;
                    stateSnapshot = CreateSerializer().Serialize(_cachedState);
                    mindmapSnapshot = _cachedMindmapRaw;
                }
                LogLine("[" + (IsRu ? "Игрок" : "Player") + "] " + (IsRu ? "Подключилось устройство (всего: " : "Device connected (total: ") + count + ")");
                NotifyStats();

                ws.SendText(stateSnapshot);
                if (!string.IsNullOrEmpty(mindmapSnapshot))
                {
                    ws.SendText(mindmapSnapshot);
                }

                ws.OnMessage = delegate(WsClient sender, string raw)
                {
                    WsClient targetFoundry;
                    lock (_stateLock) { targetFoundry = _foundrySocket; }
                    if (targetFoundry != null && targetFoundry.IsOpen)
                    {
                        targetFoundry.SendText(raw);
                    }
                };

                ws.OnClose = delegate(WsClient sender)
                {
                    int left;
                    lock (_stateLock)
                    {
                        _playerSockets.Remove(sender);
                        left = _playerSockets.Count;
                    }
                    LogLine("[" + (IsRu ? "Игрок" : "Player") + "] " + (IsRu ? "Устройство отключилось (осталось: " : "Device disconnected (left: ") + left + ")");
                    NotifyStats();
                };
            }

            ws.RunReadLoop();
        }

        private bool ProcessFoundryMessage(string raw)
        {
            try
            {
                JavaScriptSerializer ser = CreateSerializer();
                Dictionary<string, object> msg = ser.DeserializeObject(raw) as Dictionary<string, object>;
                if (msg == null) return true;

                object typeObj;
                if (!msg.TryGetValue("type", out typeObj) || typeObj == null) return true;
                string msgType = typeObj.ToString();

                lock (_stateLock)
                {
                    if (msgType == "foundry_info")
                    {
                        object originObj;
                        if (msg.TryGetValue("origin", out originObj) && originObj != null)
                        {
                            _foundryOrigin = originObj.ToString().TrimEnd('/');
                            LogLine("[Foundry] " + (IsRu ? "Адрес Foundry: " : "Foundry origin: ") + _foundryOrigin);
                        }

                        object modsObj;
                        if (msg.TryGetValue("installedModules", out modsObj) && modsObj is IList)
                        {
                            IList list = (IList)modsObj;
                            Dictionary<string, Dictionary<string, object>> map = new Dictionary<string, Dictionary<string, object>>(StringComparer.OrdinalIgnoreCase);
                            for (int i = 0; i < list.Count; i++)
                            {
                                Dictionary<string, object> m = list[i] as Dictionary<string, object>;
                                if (m != null && m.ContainsKey("id") && m["id"] != null)
                                {
                                    map[m["id"].ToString()] = m;
                                }
                            }
                            _installedModules = map;
                            LogLine("[Foundry] " + (IsRu ? "Получен список модулей (" : "Received installed modules (") + map.Count + ")");
                        }
                        NotifyStats();
                        return false;
                    }

                    if (msgType == "full_state")
                    {
                        object originObj;
                        if (msg.TryGetValue("foundryOrigin", out originObj) && originObj != null)
                        {
                            _foundryOrigin = originObj.ToString().TrimEnd('/');
                        }
                        _cachedState = msg;
                    }
                    else if (msgType == "client_config")
                    {
                        object cfgObj;
                        if (msg.TryGetValue("clientConfig", out cfgObj) && cfgObj != null)
                        {
                            _cachedState["clientConfig"] = cfgObj;
                        }
                    }
                    else if (msgType == "ranges_state")
                    {
                        object idObj;
                        object activeObj;
                        if (msg.TryGetValue("actorId", out idObj) && idObj != null)
                        {
                            string actorId = idObj.ToString();
                            bool active = msg.TryGetValue("active", out activeObj) && activeObj is bool && (bool)activeObj;
                            ArrayList actors = GetMutableActorsList();
                            for (int i = 0; i < actors.Count; i++)
                            {
                                Dictionary<string, object> a = actors[i] as Dictionary<string, object>;
                                if (a != null && a.ContainsKey("id") && a["id"] != null && a["id"].ToString() == actorId)
                                {
                                    a["rangesActive"] = active;
                                    break;
                                }
                            }
                        }
                    }
                    else if (msgType == "roster_update")
                    {
                        object actorsObj;
                        if (msg.TryGetValue("actors", out actorsObj) && actorsObj is IList)
                        {
                            _cachedState["actors"] = ToArrayList((IList)actorsObj);
                        }
                    }
                    else if (msgType == "fear_sync")
                    {
                        object fearObj;
                        if (msg.TryGetValue("gmFear", out fearObj)) _cachedState["gmFear"] = fearObj;
                        object fearMaxObj;
                        if (msg.TryGetValue("gmFearMax", out fearMaxObj) && fearMaxObj != null) _cachedState["gmFearMax"] = fearMaxObj;
                    }
                    else if (msgType == "actor_sync")
                    {
                        object actorObj;
                        if (msg.TryGetValue("actor", out actorObj))
                        {
                            Dictionary<string, object> actorDict = actorObj as Dictionary<string, object>;
                            if (actorDict != null && actorDict.ContainsKey("id") && actorDict["id"] != null)
                            {
                                string aid = actorDict["id"].ToString();
                                ArrayList actors = GetMutableActorsList();
                                bool replaced = false;
                                for (int i = 0; i < actors.Count; i++)
                                {
                                    Dictionary<string, object> existing = actors[i] as Dictionary<string, object>;
                                    if (existing != null && existing.ContainsKey("id") && existing["id"] != null && existing["id"].ToString() == aid)
                                    {
                                        actors[i] = actorDict;
                                        replaced = true;
                                        break;
                                    }
                                }
                                if (!replaced) actors.Add(actorDict);
                            }
                        }
                    }
                    else if (msgType == "mindmap_state")
                    {
                        _cachedMindmapRaw = raw;
                    }
                }
            }
            catch (Exception ex)
            {
                LogLine("[Foundry] " + (IsRu ? "Ошибка разбора JSON: " : "JSON parse error: ") + ex.Message);
            }

            return true;
        }

        private ArrayList GetMutableActorsList()
        {
            object obj;
            if (_cachedState.TryGetValue("actors", out obj))
            {
                ArrayList al = obj as ArrayList;
                if (al != null) return al;
                IList list = obj as IList;
                if (list != null)
                {
                    ArrayList copy = ToArrayList(list);
                    _cachedState["actors"] = copy;
                    return copy;
                }
            }
            ArrayList fresh = new ArrayList();
            _cachedState["actors"] = fresh;
            return fresh;
        }

        private static ArrayList ToArrayList(IList list)
        {
            ArrayList res = new ArrayList(list.Count);
            for (int i = 0; i < list.Count; i++) res.Add(list[i]);
            return res;
        }

        private void BroadcastToPlayers(string raw)
        {
            WsClient[] snapshot;
            lock (_stateLock)
            {
                snapshot = _playerSockets.ToArray();
            }
            for (int i = 0; i < snapshot.Length; i++)
            {
                if (snapshot[i].IsOpen) snapshot[i].SendText(raw);
            }
        }

        private static string ComputeWsAccept(string key)
        {
            using (SHA1 sha1 = SHA1.Create())
            {
                byte[] hash = sha1.ComputeHash(Encoding.ASCII.GetBytes(key + WS_GUID));
                return Convert.ToBase64String(hash);
            }
        }

        private static Dictionary<string, string> ParseQueryString(string query)
        {
            Dictionary<string, string> dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrEmpty(query)) return dict;
            string[] pairs = query.Split('&');
            for (int i = 0; i < pairs.Length; i++)
            {
                string pair = pairs[i];
                if (string.IsNullOrEmpty(pair)) continue;
                int eq = pair.IndexOf('=');
                if (eq >= 0)
                {
                    string k = SafeUnescape(pair.Substring(0, eq).Replace('+', ' '));
                    string v = SafeUnescape(pair.Substring(eq + 1).Replace('+', ' '));
                    dict[k] = v;
                }
                else
                {
                    string k = SafeUnescape(pair.Replace('+', ' '));
                    dict[k] = "";
                }
            }
            return dict;
        }

        private static string SafeUnescape(string value)
        {
            try { return Uri.UnescapeDataString(value); }
            catch { return value; }
        }

        private static string EscapeJson(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            return s.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\r", "").Replace("\n", " ");
        }

        private static string BuildSafeFoundryPath(string rawPath)
        {
            if (string.IsNullOrEmpty(rawPath)) return null;
            string cleaned = rawPath.Replace('\\', '/').TrimStart('/');
            if (cleaned.StartsWith("//")) return null;

            int firstSlash = cleaned.IndexOf('/');
            int colon = cleaned.IndexOf(':');
            if (colon >= 0 && (firstSlash < 0 || colon < firstSlash)) return null;

            string[] parts = cleaned.Split('/');
            List<string> encoded = new List<string>();
            for (int i = 0; i < parts.Length; i++)
            {
                string seg = parts[i];
                if (string.IsNullOrEmpty(seg)) continue;
                if (seg == "." || seg == "..") return null;
                encoded.Add(Uri.EscapeDataString(SafeUnescape(seg)));
            }
            if (encoded.Count == 0) return null;
            return "/" + string.Join("/", encoded.ToArray());
        }

        private static string GetMimeType(string filePath)
        {
            string ext = Path.GetExtension(filePath).ToLowerInvariant();
            if (ext == ".html" || ext == ".htm") return "text/html; charset=utf-8";
            if (ext == ".js" || ext == ".mjs") return "application/javascript; charset=utf-8";
            if (ext == ".css") return "text/css; charset=utf-8";
            if (ext == ".json") return "application/json; charset=utf-8";
            if (ext == ".svg") return "image/svg+xml";
            if (ext == ".png") return "image/png";
            if (ext == ".jpg" || ext == ".jpeg") return "image/jpeg";
            if (ext == ".webp") return "image/webp";
            if (ext == ".gif") return "image/gif";
            if (ext == ".ico") return "image/x-icon";
            if (ext == ".woff2") return "font/woff2";
            if (ext == ".woff") return "font/woff";
            return "application/octet-stream";
        }

        private static void WriteRedirectResponse(NetworkStream stream, string location)
        {
            StringBuilder sb = new StringBuilder();
            sb.Append("HTTP/1.1 302 Found\r\n");
            sb.Append("Location: ").Append(location).Append("\r\n");
            sb.Append("Content-Length: 0\r\n");
            sb.Append("Connection: close\r\n\r\n");
            byte[] headerBytes = Encoding.ASCII.GetBytes(sb.ToString());
            stream.Write(headerBytes, 0, headerBytes.Length);
            stream.Flush();
        }

        private static void WriteSimpleResponse(NetworkStream stream, int code, string reason, string contentType, string body)
        {
            byte[] data = string.IsNullOrEmpty(body) ? new byte[0] : Encoding.UTF8.GetBytes(body);
            WriteBytesResponse(stream, code, reason, contentType, "no-cache", data, false);
        }

        private static void WriteBytesResponse(NetworkStream stream, int code, string reason, string contentType, string cacheControl, byte[] data, bool headOnly)
        {
            StringBuilder sb = new StringBuilder();
            sb.Append("HTTP/1.1 ").Append(code).Append(' ').Append(reason).Append("\r\n");
            if (!string.IsNullOrEmpty(contentType)) sb.Append("Content-Type: ").Append(contentType).Append("\r\n");
            if (!string.IsNullOrEmpty(cacheControl)) sb.Append("Cache-Control: ").Append(cacheControl).Append("\r\n");
            if (code != 204) sb.Append("Content-Length: ").Append(data != null ? data.Length : 0).Append("\r\n");
            sb.Append("Connection: close\r\n\r\n");

            byte[] headerBytes = Encoding.ASCII.GetBytes(sb.ToString());
            stream.Write(headerBytes, 0, headerBytes.Length);
            if (!headOnly && code != 204 && data != null && data.Length > 0)
            {
                stream.Write(data, 0, data.Length);
            }
            stream.Flush();
        }

        private void LogLine(string text)
        {
            if (_log != null) _log("[" + DateTime.Now.ToString("HH:mm:ss") + "] " + text);
        }

        private void NotifyStats()
        {
            if (_onStatsChanged != null) _onStatsChanged();
        }

        private static bool IsRu
        {
            get { return CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("ru", StringComparison.OrdinalIgnoreCase); }
        }
    }

    public class LarHubTrayApp : ApplicationContext
    {
        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        private static extern bool DestroyIcon(IntPtr handle);

        private static readonly bool IsRu = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("ru", StringComparison.OrdinalIgnoreCase);

        private readonly string _baseDir;
        private readonly HubSettings _settings;
        private readonly CatalogManager _catalog;
        private readonly Control _uiControl;
        private readonly NotifyIcon _tray;
        private readonly ContextMenuStrip _menu;
        private readonly ToolStripMenuItem _statusItem;
        private readonly ToolStripMenuItem _toggleItem;
        private readonly ToolStripMenuItem _autostartItem;
        private readonly Icon _iconRunning;
        private readonly Icon _iconStopped;

        private readonly object _logLock = new object();
        private readonly List<string> _logs = new List<string>();
        private readonly int _maxLogs = 250;

        private LarHubServer _server;
        private bool _isRunning;

        private static string T(string ru, string en) { return IsRu ? ru : en; }

        public LarHubTrayApp(bool startMinimized)
        {
            _baseDir = AppDomain.CurrentDomain.BaseDirectory;
            _settings = HubSettings.Load();
            _catalog = new CatalogManager(_baseDir, AppendLog);

            _uiControl = new Control();
            IntPtr forceHandle = _uiControl.Handle;
            if (forceHandle == IntPtr.Zero) { }

            _iconRunning = CreateTrayIcon(Color.FromArgb(74, 222, 128));
            _iconStopped = CreateTrayIcon(Color.FromArgb(248, 113, 113));

            _menu = new ContextMenuStrip();

            _statusItem = new ToolStripMenuItem(T("Запуск...", "Starting..."));
            _statusItem.Enabled = false;
            _menu.Items.Add(_statusItem);
            _menu.Items.Add(new ToolStripSeparator());

            ToolStripMenuItem openHubItem = new ToolStripMenuItem(T("Открыть LAR Hub", "Open LAR Hub"));
            openHubItem.Font = new Font(openHubItem.Font, FontStyle.Bold);
            openHubItem.Click += delegate { OpenHubWindowStatic(_settings.Port); };
            _menu.Items.Add(openHubItem);

            ToolStripMenuItem openCompanionItem = new ToolStripMenuItem(T("Открыть компаньон в браузере", "Open companion in browser"));
            openCompanionItem.Click += delegate { OpenUrl("http://localhost:" + _settings.Port); };
            _menu.Items.Add(openCompanionItem);

            ToolStripMenuItem copyUrlItem = new ToolStripMenuItem(T("Скопировать ссылку для телефонов", "Copy phone link"));
            copyUrlItem.Click += delegate { CopyBestUrl(); };
            _menu.Items.Add(copyUrlItem);

            _menu.Items.Add(new ToolStripSeparator());

            _toggleItem = new ToolStripMenuItem(T("Остановить сервер", "Stop server"));
            _toggleItem.Click += delegate { ToggleServer(); };
            _menu.Items.Add(_toggleItem);

            ToolStripMenuItem restartItem = new ToolStripMenuItem(T("Перезапустить сервер", "Restart server"));
            restartItem.Click += delegate { RestartServer(); };
            _menu.Items.Add(restartItem);

            _autostartItem = new ToolStripMenuItem(T("Запускать вместе с Windows", "Start with Windows"));
            _autostartItem.CheckOnClick = true;
            _autostartItem.Checked = GetAutostart();
            _autostartItem.Click += delegate { SetAutostart(_autostartItem.Checked); };
            _menu.Items.Add(_autostartItem);

            _menu.Items.Add(new ToolStripSeparator());

            ToolStripMenuItem patreonItem = new ToolStripMenuItem(T("Поддержать на Patreon", "Support on Patreon"));
            patreonItem.Click += delegate { OpenUrl(HubMeta.PATREON_URL); };
            _menu.Items.Add(patreonItem);

            _menu.Items.Add(new ToolStripSeparator());

            ToolStripMenuItem exitItem = new ToolStripMenuItem(T("Выход", "Exit"));
            exitItem.Click += delegate { ExitApp(); };
            _menu.Items.Add(exitItem);

            _tray = new NotifyIcon();
            _tray.Icon = _iconStopped;
            _tray.Text = HubMeta.HUB_NAME;
            _tray.ContextMenuStrip = _menu;
            _tray.Visible = true;
            _tray.DoubleClick += delegate { OpenHubWindowStatic(_settings.Port); };

            SystemEvents.SessionEnding += OnSessionEnding;
            Application.ApplicationExit += OnApplicationExit;

            StartServer(startMinimized);
            _catalog.RefreshRemoteAsync();

            if (!startMinimized && _settings.OpenOnStart && _isRunning)
            {
                OpenHubWindowStatic(_settings.Port);
            }
        }

        private static GraphicsPath CreateRoundedRect(Rectangle bounds, int radius)
        {
            int d = radius * 2;
            GraphicsPath path = new GraphicsPath();
            path.AddArc(bounds.X, bounds.Y, d, d, 180, 90);
            path.AddArc(bounds.Right - d, bounds.Y, d, d, 270, 90);
            path.AddArc(bounds.Right - d, bounds.Bottom - d, d, d, 0, 90);
            path.AddArc(bounds.X, bounds.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        private static Icon CreateTrayIcon(Color statusColor)
        {
            using (Bitmap bmp = new Bitmap(32, 32))
            {
                using (Graphics g = Graphics.FromImage(bmp))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.Clear(Color.Transparent);

                    Rectangle tile = new Rectangle(1, 1, 29, 29);
                    using (GraphicsPath bgPath = CreateRoundedRect(tile, 6))
                    using (LinearGradientBrush bgBrush = new LinearGradientBrush(
                        tile,
                        Color.FromArgb(30, 32, 38),
                        Color.FromArgb(10, 11, 14),
                        LinearGradientMode.Vertical))
                    using (Pen rim = new Pen(Color.FromArgb(196, 156, 78), 1.8f))
                    {
                        g.FillPath(bgBrush, bgPath);
                        g.DrawPath(rim, bgPath);
                    }

                    Point[] letterL = new Point[]
                    {
                        new Point(7, 6),
                        new Point(17, 6),
                        new Point(17, 9),
                        new Point(15, 9),
                        new Point(15, 21),
                        new Point(22, 21),
                        new Point(23, 18),
                        new Point(25, 18),
                        new Point(25, 25),
                        new Point(7, 25),
                        new Point(7, 22),
                        new Point(9, 22),
                        new Point(9, 9),
                        new Point(7, 9)
                    };

                    using (LinearGradientBrush steelBrush = new LinearGradientBrush(
                        new Rectangle(6, 6, 20, 20),
                        Color.FromArgb(236, 238, 242),
                        Color.FromArgb(128, 134, 146),
                        LinearGradientMode.Vertical))
                    using (Pen steelOutline = new Pen(Color.FromArgb(46, 48, 54), 1.0f))
                    {
                        g.FillPolygon(steelBrush, letterL);
                        g.DrawPolygon(steelOutline, letterL);
                    }

                    using (SolidBrush dotBg = new SolidBrush(Color.FromArgb(12, 13, 18)))
                    {
                        g.FillEllipse(dotBg, 19, 19, 12, 12);
                    }
                    using (SolidBrush dot = new SolidBrush(statusColor))
                    {
                        g.FillEllipse(dot, 21, 21, 8, 8);
                    }
                }

                IntPtr hIcon = bmp.GetHicon();
                try
                {
                    using (Icon temp = Icon.FromHandle(hIcon))
                    {
                        return (Icon)temp.Clone();
                    }
                }
                finally
                {
                    DestroyIcon(hIcon);
                }
            }
        }

        private List<string> GetLogsSnapshot()
        {
            lock (_logLock)
            {
                return new List<string>(_logs);
            }
        }

        private Dictionary<string, object> GetSettingsApiDict()
        {
            Dictionary<string, object> d = new Dictionary<string, object>();
            d["port"] = _settings.Port;
            d["openOnStart"] = _settings.OpenOnStart;
            d["supportsAutostart"] = true;
            d["autostart"] = GetAutostart();
            return d;
        }

        private void ApplySettingsFromApi(Dictionary<string, object> req)
        {
            int prevPort = _settings.Port;

            object portObj;
            int newPort;
            if (req.TryGetValue("port", out portObj) && portObj != null && int.TryParse(portObj.ToString(), out newPort) && newPort >= 1024 && newPort <= 65535)
            {
                _settings.Port = newPort;
            }

            object openObj;
            if (req.TryGetValue("openOnStart", out openObj) && openObj is bool)
            {
                _settings.OpenOnStart = (bool)openObj;
            }

            _settings.Save();

            object autoObj;
            if (req.TryGetValue("autostart", out autoObj) && autoObj is bool)
            {
                bool enableAuto = (bool)autoObj;
                RunOnUI(delegate
                {
                    _autostartItem.Checked = enableAuto;
                    SetAutostart(enableAuto);
                });
            }

            if (_settings.Port != prevPort)
            {
                ThreadPool.QueueUserWorkItem(delegate
                {
                    Thread.Sleep(350);
                    RunOnUI(delegate { RestartServer(); });
                });
            }
        }

        private void StartServer(bool showBalloon)
        {
            if (_server != null && _server.IsRunning) return;

            try
            {
                _server = new LarHubServer(
                    _baseDir,
                    _settings.Port,
                    _catalog,
                    GetLogsSnapshot,
                    GetSettingsApiDict,
                    ApplySettingsFromApi,
                    delegate { RunOnUI(delegate { RestartServer(); }); },
                    AppendLog,
                    RefreshLiveStatus);
                _server.Start();

                List<string> urls = GetSortedLocalUrls(_settings.Port);
                string bestUrl = urls[0];

                AppendLog("=====================================================");
                AppendLog(" " + HubMeta.HUB_NAME + " v" + HubMeta.HUB_VERSION + " — " + T("Сервер запущен!", "Server started!"));
                AppendLog(" Hub Dashboard:   http://localhost:" + _settings.Port + "/hub");
                AppendLog(" Foundry VTT WS:  ws://localhost:" + _settings.Port + "/dh-companion");
                AppendLog(" " + T("Ссылки для телефонов:", "Phone links:"));
                for (int i = 0; i < urls.Count; i++) AppendLog("   -> " + urls[i]);
                AppendLog("=====================================================");

                RefreshLiveStatus();

                if (showBalloon)
                {
                    ShowTrayTip(
                        T("LAR Hub работает в фоне.\nСсылка: ", "LAR Hub is running in background.\nLink: ") + bestUrl,
                        ToolTipIcon.Info);
                }
            }
            catch (SocketException sex)
            {
                _server = null;
                string msg = (sex.SocketErrorCode == SocketError.AddressAlreadyInUse)
                    ? T("Порт " + _settings.Port + " уже занят другой программой.", "Port " + _settings.Port + " is already in use.")
                    : sex.Message;
                AppendLog("[ERROR] " + msg);
                UpdateStatusUI(false, T("Ошибка запуска (порт занят)", "Start error (port in use)"));
                ShowTrayTip(msg, ToolTipIcon.Error);
            }
            catch (Exception ex)
            {
                _server = null;
                AppendLog("[ERROR] " + ex.Message);
                UpdateStatusUI(false, T("Ошибка запуска", "Start error"));
                ShowTrayTip(ex.Message, ToolTipIcon.Error);
            }
        }

        private void StopServer()
        {
            LarHubServer srv = _server;
            _server = null;
            if (srv != null)
            {
                try { srv.Stop(); } catch { }
            }
            AppendLog("[" + DateTime.Now.ToString("HH:mm:ss") + "] " + T("Сервер остановлен.", "Server stopped."));
            UpdateStatusUI(false, T("Остановлен", "Stopped"));
        }

        private void ToggleServer()
        {
            if (_isRunning) StopServer();
            else StartServer(false);
        }

        private void RestartServer()
        {
            StopServer();
            StartServer(false);
        }

        private void RefreshLiveStatus()
        {
            LarHubServer srv = _server;
            if (srv == null || !srv.IsRunning)
            {
                UpdateStatusUI(false, T("Остановлен", "Stopped"));
                return;
            }

            string bestUrl = GetSortedLocalUrls(_settings.Port)[0];
            string foundryTag = srv.IsFoundryConnected ? "Foundry: OK" : T("Foundry: ожидание", "Foundry: waiting");
            string playersTag = T("Игроков: ", "Players: ") + srv.PlayerCount;
            UpdateStatusUI(true, bestUrl + " • " + foundryTag + " • " + playersTag);
        }

        private void UpdateStatusUI(bool running, string text)
        {
            _isRunning = running;
            RunOnUI(delegate
            {
                _tray.Icon = running ? _iconRunning : _iconStopped;
                string shortTip = HubMeta.HUB_NAME + ": " + text;
                if (shortTip.Length > 63) shortTip = shortTip.Substring(0, 60) + "...";
                _tray.Text = shortTip;
                _statusItem.Text = (running ? "● " : "○ ") + text;
                _toggleItem.Text = running ? T("Остановить сервер", "Stop server") : T("Запустить сервер", "Start server");
            });
        }

        private void AppendLog(string line)
        {
            if (string.IsNullOrEmpty(line)) return;
            lock (_logLock)
            {
                _logs.Add(line);
                if (_logs.Count > _maxLogs) _logs.RemoveAt(0);
            }
        }

        public static void OpenHubWindowStatic(int port)
        {
            string url = "http://localhost:" + port + "/hub";
            string appProfileDir = Path.Combine(HubSettings.DataDir, "webview-profile");
            try { if (!Directory.Exists(appProfileDir)) Directory.CreateDirectory(appProfileDir); } catch { }

            string[] browserCandidates = new string[]
            {
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), @"Microsoft\Edge\Application\msedge.exe"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"Microsoft\Edge\Application\msedge.exe"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"Google\Chrome\Application\chrome.exe"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), @"Google\Chrome\Application\chrome.exe"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Google\Chrome\Application\chrome.exe")
            };

            for (int i = 0; i < browserCandidates.Length; i++)
            {
                string exe = browserCandidates[i];
                if (!string.IsNullOrEmpty(exe) && File.Exists(exe))
                {
                    try
                    {
                        ProcessStartInfo psi = new ProcessStartInfo();
                        psi.FileName = exe;
                        psi.Arguments = "--app=\"" + url + "\" --window-size=980,740 --user-data-dir=\"" + appProfileDir + "\"";
                        psi.UseShellExecute = false;
                        Process.Start(psi);
                        return;
                    }
                    catch { }
                }
            }

            try { Process.Start(url); } catch { }
        }

        private void OpenUrl(string url)
        {
            try { Process.Start(url); }
            catch (Exception ex) { ShowTrayTip(ex.Message, ToolTipIcon.Error); }
        }

        private void CopyBestUrl()
        {
            string url = GetSortedLocalUrls(_settings.Port)[0];
            try
            {
                Clipboard.SetText(url);
                ShowTrayTip(T("Ссылка скопирована:\n", "Link copied:\n") + url, ToolTipIcon.Info);
            }
            catch { }
        }

        private sealed class ScoredUrl
        {
            public string Url;
            public int Score;
        }

        private static readonly string[] VirtualAdapterHints = new string[]
        {
            "virtual", "vmware", "vbox", "virtualbox", "hyper-v", "vethernet", "wsl",
            "docker", "tailscale", "wireguard", "zerotier", "hamachi", "radmin",
            "tap-", "tun", "vpn", "nordlynx", "proton", "loopback", "bluetooth", "km-test"
        };

        private static bool IsVirtualAdapter(string name, string desc)
        {
            string combined = ((name ?? "") + " " + (desc ?? "")).ToLowerInvariant();
            for (int i = 0; i < VirtualAdapterHints.Length; i++)
            {
                if (combined.IndexOf(VirtualAdapterHints[i], StringComparison.Ordinal) >= 0) return true;
            }
            return false;
        }

        internal static List<string> GetSortedLocalUrls(int port)
        {
            List<ScoredUrl> candidates = new List<ScoredUrl>();
            HashSet<string> seen = new HashSet<string>();

            try
            {
                NetworkInterface[] nics = NetworkInterface.GetAllNetworkInterfaces();
                for (int i = 0; i < nics.Length; i++)
                {
                    NetworkInterface nic = nics[i];
                    if (nic.OperationalStatus != OperationalStatus.Up) continue;
                    if (nic.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                    if (nic.NetworkInterfaceType == NetworkInterfaceType.Tunnel) continue;

                    IPInterfaceProperties props = nic.GetIPProperties();
                    bool hasGateway = props.GatewayAddresses != null && props.GatewayAddresses.Count > 0;
                    bool isVirt = IsVirtualAdapter(nic.Name, nic.Description);
                    bool isWifiOrEth = (nic.NetworkInterfaceType == NetworkInterfaceType.Wireless80211 ||
                                        nic.NetworkInterfaceType == NetworkInterfaceType.Ethernet);

                    foreach (UnicastIPAddressInformation addr in props.UnicastAddresses)
                    {
                        if (addr.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                        string ip = addr.Address.ToString();
                        if (ip.StartsWith("127.") || ip.StartsWith("169.254.")) continue;

                        string url = "http://" + ip + ":" + port;
                        if (seen.Contains(url)) continue;
                        seen.Add(url);

                        int score = 50;
                        if (isVirt) score += 100;
                        if (hasGateway) score -= 30;
                        if (isWifiOrEth) score -= 10;
                        if (ip.StartsWith("192.168.")) score -= 15;
                        else if (ip.StartsWith("10.")) score -= 8;
                        else if (ip.StartsWith("172.")) score -= 4;

                        ScoredUrl su = new ScoredUrl();
                        su.Url = url;
                        su.Score = score;
                        candidates.Add(su);
                    }
                }
            }
            catch { }

            candidates.Sort(delegate(ScoredUrl a, ScoredUrl b) { return a.Score.CompareTo(b.Score); });

            List<string> urls = new List<string>();
            for (int i = 0; i < candidates.Count; i++) urls.Add(candidates[i].Url);
            if (urls.Count == 0) urls.Add("http://localhost:" + port);
            return urls;
        }

        private bool GetAutostart()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(HubMeta.RUN_KEY_PATH, false))
                {
                    if (key == null) return false;
                    object val = key.GetValue(HubMeta.RUN_VALUE_NAME);
                    return val != null && val.ToString().IndexOf(Application.ExecutablePath, StringComparison.OrdinalIgnoreCase) >= 0;
                }
            }
            catch { return false; }
        }

        private void SetAutostart(bool enable)
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(HubMeta.RUN_KEY_PATH, true))
                {
                    if (key == null) return;
                    if (enable)
                    {
                        key.SetValue(HubMeta.RUN_VALUE_NAME, "\"" + Application.ExecutablePath + "\" --minimized");
                        ShowTrayTip(T("Добавлено в автозагрузку Windows.", "Added to Windows startup."), ToolTipIcon.Info);
                    }
                    else
                    {
                        key.DeleteValue(HubMeta.RUN_VALUE_NAME, false);
                        ShowTrayTip(T("Убрано из автозагрузки Windows.", "Removed from Windows startup."), ToolTipIcon.Info);
                    }
                }
            }
            catch (Exception ex)
            {
                ShowTrayTip(ex.Message, ToolTipIcon.Error);
                _autostartItem.Checked = GetAutostart();
            }
        }

        private void ShowTrayTip(string message, ToolTipIcon icon)
        {
            RunOnUI(delegate { _tray.ShowBalloonTip(3000, HubMeta.HUB_NAME, message, icon); });
        }

        private void RunOnUI(Action action)
        {
            try
            {
                if (_uiControl.IsDisposed || !_uiControl.IsHandleCreated) return;
                if (_uiControl.InvokeRequired) _uiControl.BeginInvoke(action);
                else action();
            }
            catch { }
        }

        private void OnSessionEnding(object sender, SessionEndingEventArgs e)
        {
            StopServer();
        }

        private void OnApplicationExit(object sender, EventArgs e)
        {
            StopServer();
            SystemEvents.SessionEnding -= OnSessionEnding;
            try
            {
                _tray.Visible = false;
                _tray.Dispose();
                _iconRunning.Dispose();
                _iconStopped.Dispose();
                _uiControl.Dispose();
            }
            catch { }
        }

        private void ExitApp()
        {
            StopServer();
            Application.Exit();
        }
    }
}
