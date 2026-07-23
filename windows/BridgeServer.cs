using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace TraderDashBridge;

/// <summary>
/// Tiny loopback HTTP server the Chrome extension talks to. Wire-compatible
/// with the original Ruby bridge: GET /sym?s=TICKER loads a symbol into
/// ZeroPro, plus status/log/health endpoints and the self-hosted extension
/// update feed. Loopback only - never exposed to the network.
/// </summary>
public sealed class BridgeServer
{
    public const string Host = "127.0.0.1";
    public const int Port = 39871;

    // Extension identity (derived from the pinned manifest key). Also used by
    // ChromeProbe's is-it-installed check and the self-hosted update feed.
    public const string ExtId = "hljakpmhpbpkpbigamdbehejaebgpomi";
    private const string ExtVersion = "2.0";                          // must match extension/manifest.json

    private static readonly Regex SymbolRe = new(@"\A[A-Z][A-Z0-9.\-]{0,9}\z", RegexOptions.Compiled);

    private readonly ZeroProWorker _worker;
    private readonly string _crxPath;
    private TcpListener? _listener;
    private volatile bool _stopping;
    private volatile bool _running;

    private string? _lastSymbol;
    private DateTime? _lastDashContact;   // a live Trader Dash tab (src=dash)
    private DateTime? _lastExtContact;    // any extension contact (dash or login pages)
    private string? _linkColor;           // e.g. "rgb(2, 157, 255)" - reported by the dash tab
    private bool _dashAnnounced;
    private readonly object _sync = new();

    /// <summary>Raised when a client asks the bridge to shut down (tray Quit / /shutdown).</summary>
    public event Action? ShutdownRequested;

    public BridgeServer(ZeroProWorker worker)
    {
        _worker = worker;
        _crxPath = Path.Combine(AppContext.BaseDirectory, "extension.crx");
    }

    public string? LastSymbol { get { lock (_sync) return _lastSymbol; } }

    public bool IsRunning => _running;

    public bool DashOnline
    {
        get { lock (_sync) return _lastDashContact is not null && DateTime.UtcNow - _lastDashContact < TimeSpan.FromSeconds(8); }
    }

    public bool ExtOnline
    {
        get { lock (_sync) return _lastExtContact is not null && DateTime.UtcNow - _lastExtContact < TimeSpan.FromSeconds(8); }
    }

    public string? LastLinkColor { get { lock (_sync) return _linkColor; } }

    /// <summary>Binds the port (retrying while a previous instance lets go) and serves in the background.</summary>
    public bool Start()
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                _listener = new TcpListener(IPAddress.Parse(Host), Port);
                _listener.Start();
                break;
            }
            catch (SocketException)
            {
                if (attempt > 5)
                {
                    Log.Info($"!! Port {Port} is still in use - another bridge may be running. Exiting.");
                    return false;
                }
                Log.Info($"Port {Port} busy; retrying ({attempt}/5)...");
                Thread.Sleep(1000);
            }
        }
        Log.Info($"Bridge listening on http://{Host}:{Port}   (GET /sym?s=TICKER)");
        Log.Info("Waiting for symbols from Trader Dash...");
        _running = true;
        var accept = new Thread(AcceptLoop) { IsBackground = true, Name = "bridge-accept" };
        accept.Start();
        return true;
    }

    public void Stop()
    {
        _stopping = true;
        _running = false;
        try { _listener?.Stop(); } catch { /* already closed */ }
        Log.Info("Bridge stopped.");
    }

    /// <summary>
    /// An already-open Trader Dash tab's extension pings /alive every ~5s. Give
    /// it a few seconds to reach the freshly-started bridge; if it does, don't
    /// open a duplicate tab.
    /// </summary>
    public bool WaitForDashContact(TimeSpan window)
    {
        var deadline = DateTime.UtcNow + window;
        while (DateTime.UtcNow < deadline)
        {
            if (DashOnline) return true;
            Thread.Sleep(500);
        }
        return DashOnline;
    }

    private void AcceptLoop()
    {
        while (!_stopping)
        {
            TcpClient client;
            try { client = _listener!.AcceptTcpClient(); }
            catch { break; }                        // listener closed by Stop()
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try { Handle(client); }
                catch (Exception e) { Log.Info($"connection error: {e.GetType().Name}: {e.Message}"); }
                finally { try { client.Close(); } catch { } }
            });
        }
    }

    private void Handle(TcpClient client)
    {
        client.ReceiveTimeout = 5000;
        client.SendTimeout = 5000;
        var stream = client.GetStream();
        var reader = new StreamReader(stream, Encoding.ASCII, false, 1024, leaveOpen: true);

        var requestLine = reader.ReadLine();
        if (string.IsNullOrEmpty(requestLine)) return;
        // Drain headers (we don't need them) until the blank line.
        while (reader.ReadLine() is { } h && h.Length != 0) { }

        var parts = requestLine.Split(' ');
        var method = parts.Length > 0 ? parts[0] : "";
        var path = parts.Length > 1 ? parts[1] : "/";

        if (method == "OPTIONS") { Respond(stream, 204, ""); return; }

        var qIdx = path.IndexOf('?');
        var route = qIdx >= 0 ? path[..qIdx] : path;
        var query = qIdx >= 0 ? path[(qIdx + 1)..] : null;

        switch (route)
        {
            case "/sym":
                HandleSymbol(stream, query);
                break;
            case "/health":
            case "/ping":
                Respond(stream, 200, "ok");
                break;
            case "/alive":
                // src=ext: a login/entry page (extension alive, dash not up).
                // Anything else (including the old extension's plain /alive) is
                // the dash tab itself. c: the synced link colour. s: the current
                // symbol, so a freshly started bridge syncs without user action.
                MarkAlive(ParseParam(query, "src") != "ext", ParseParam(query, "c"));
                TrySymbolFromPing(ParseParam(query, "s"));
                Respond(stream, 200, "ok");
                break;
            case "/dash-open":
                Respond(stream, 200, DashOnline ? "yes" : "no");
                break;
            case "/status":
                RespondJson(stream, StatusJson());
                break;
            case "/log":
                Respond(stream, 200, Log.Text);
                break;
            case "/shutdown":
                Respond(stream, 200, "bye");
                Task.Run(() => { Thread.Sleep(200); ShutdownRequested?.Invoke(); });
                break;
            case "/update.xml":
                RespondRaw(stream, "application/xml; charset=utf-8", Encoding.UTF8.GetBytes(UpdateXml()));
                break;
            case "/extension.crx":
                ServeCrx(stream);
                break;
            case "/":
                Respond(stream, 200, "ZeroPro Symbol Bridge is running.\nGET /sym?s=TICKER to load a symbol.");
                break;
            default:
                Respond(stream, 404, "not found");
                break;
        }
    }

    /// <summary>
    /// Called whenever the extension contacts us (ping or symbol). Tracks
    /// extension liveness, dash-tab liveness, and the reported link colour, and
    /// gives the user visible proof in the log that the watcher is running.
    /// </summary>
    private void MarkAlive(bool dashTab, string? linkColor)
    {
        lock (_sync)
        {
            var now = DateTime.UtcNow;
            _lastExtContact = now;
            if (!string.IsNullOrEmpty(linkColor)) _linkColor = linkColor;
            if (!dashTab) return;
            if (!_dashAnnounced || (_lastDashContact is not null && now - _lastDashContact > TimeSpan.FromSeconds(30)))
            {
                Log.Info("Trader Dash tab connected (extension active).");
                _dashAnnounced = true;
            }
            _lastDashContact = now;
        }
    }

    /// <summary>
    /// Symbol piggybacked on an alive ping: load it if it's valid and new.
    /// Silent on invalid/duplicate - pings arrive every ~2s.
    /// </summary>
    private void TrySymbolFromPing(string? raw)
    {
        var sym = (raw ?? "").Trim().ToUpperInvariant();
        if (!SymbolRe.IsMatch(sym)) return;
        lock (_sync)
        {
            if (sym == _lastSymbol) return;
            _lastSymbol = sym;
        }
        var resp = _worker.Load(sym);
        Log.Info($"load {sym}  -> {(resp.StartsWith("OK:", StringComparison.Ordinal) ? "ok" : resp)}");
    }

    private void HandleSymbol(Stream stream, string? query)
    {
        MarkAlive(dashTab: true, ParseParam(query, "c"));
        var raw = ParseParam(query, "s");
        var sym = (raw ?? "").Trim().ToUpperInvariant();
        if (!SymbolRe.IsMatch(sym))
        {
            Log.Info($"reject: '{raw}' (invalid symbol)");
            Respond(stream, 400, "invalid symbol");
            return;
        }

        // Only load on an ACTUAL change. The page may re-send the same symbol
        // repeatedly (rescan timer); reloading it each time makes ZeroPro grab
        // focus over and over. Ignore repeats of the current symbol entirely.
        lock (_sync)
        {
            if (sym == _lastSymbol) { Respond(stream, 200, $"dup {sym}"); return; }
            _lastSymbol = sym;
        }

        var resp = _worker.Load(sym);
        if (resp.StartsWith("OK:", StringComparison.Ordinal))
        {
            Log.Info($"load {sym}  -> ok");
            Respond(stream, 200, resp);
        }
        else
        {
            Log.Info($"load {sym}  -> {resp}");
            Respond(stream, 502, resp);
        }
    }

    private static string? ParseParam(string? query, string key)
    {
        if (query is null) return null;
        foreach (var pair in query.Split('&'))
        {
            var kv = pair.Split('=', 2);
            if (kv[0] == key) return WebUtility.UrlDecode(kv.Length > 1 ? kv[1] : "");
        }
        return null;
    }

    /// <summary>JSON snapshot for the status window / curious clients.</summary>
    private string StatusJson()
    {
        string sym, color;
        lock (_sync)
        {
            sym = (_lastSymbol ?? "").Replace("\\", "").Replace("\"", "");
            color = (_linkColor ?? "").Replace("\\", "").Replace("\"", "");
        }
        var dash = DashOnline ? "connected" : "not detected";
        var ext = ExtOnline ? "online" : "offline";
        return $"{{\"worker\":\"ready\",\"dash\":\"{dash}\",\"ext\":\"{ext}\",\"color\":\"{color}\",\"symbol\":\"{sym}\",\"policy\":{(IsPolicySet() ? "true" : "false")}}}";
    }

    /// <summary>Chrome Omaha update manifest pointing at our self-hosted crx.</summary>
    private static string UpdateXml() =>
        "<?xml version='1.0' encoding='UTF-8'?>\n" +
        "<gupdate xmlns='http://www.google.com/update2/response' protocol='2.0'>\n" +
        $"  <app appid='{ExtId}'>\n" +
        $"    <updatecheck codebase='http://{Host}:{Port}/extension.crx' version='{ExtVersion}' />\n" +
        "  </app>\n</gupdate>\n";

    private void ServeCrx(Stream stream)
    {
        try
        {
            var body = File.ReadAllBytes(_crxPath);
            RespondRaw(stream, "application/x-chrome-extension", body);
        }
        catch
        {
            Respond(stream, 404, "crx not found");
        }
    }

    /// <summary>Is our force-install policy present in the registry?</summary>
    public static bool IsPolicySet()
    {
        try
        {
            using var reg = Registry.CurrentUser.OpenSubKey(@"Software\Policies\Google\Chrome\ExtensionInstallForcelist");
            if (reg is null) return false;
            foreach (var name in reg.GetValueNames())
                if (reg.GetValue(name)?.ToString()?.Contains(ExtId) == true) return true;
        }
        catch { /* no registry access */ }
        return false;
    }

    private static void RespondJson(Stream stream, string body)
    {
        var bytes = Encoding.UTF8.GetBytes(body);
        var head = "HTTP/1.1 200 OK\r\n" +
                   "Access-Control-Allow-Origin: *\r\n" +
                   "Content-Type: application/json; charset=utf-8\r\n" +
                   $"Content-Length: {bytes.Length}\r\n" +
                   "Connection: close\r\n\r\n";
        stream.Write(Encoding.ASCII.GetBytes(head));
        stream.Write(bytes);
    }

    private static void RespondRaw(Stream stream, string contentType, byte[] body)
    {
        var head = "HTTP/1.1 200 OK\r\n" +
                   $"Content-Type: {contentType}\r\n" +
                   $"Content-Length: {body.Length}\r\n" +
                   "Connection: close\r\n\r\n";
        stream.Write(Encoding.ASCII.GetBytes(head));
        stream.Write(body);
    }

    private static void Respond(Stream stream, int code, string body)
    {
        var reason = code switch
        {
            200 => "OK", 204 => "No Content", 400 => "Bad Request",
            404 => "Not Found", 502 => "Bad Gateway", 503 => "Service Unavailable",
            _ => "OK",
        };
        var bytes = Encoding.UTF8.GetBytes(body);
        var head = $"HTTP/1.1 {code} {reason}\r\n" +
                   "Access-Control-Allow-Origin: *\r\n" +
                   "Access-Control-Allow-Methods: GET, OPTIONS\r\n" +
                   "Content-Type: text/plain; charset=utf-8\r\n" +
                   $"Content-Length: {bytes.Length}\r\n" +
                   "Connection: close\r\n\r\n";
        stream.Write(Encoding.ASCII.GetBytes(head));
        stream.Write(bytes);
    }
}
