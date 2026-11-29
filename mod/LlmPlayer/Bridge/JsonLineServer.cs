using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using LlmPlayer.Core.Bridge;

namespace LlmPlayer.Bridge;

/// <summary>One connected client, as the main thread sees it.</summary>
public interface IBridgeClient
{
    bool Closed { get; }
    bool IsController { get; }
    ClientRole Role { get; }
    /// <summary>Queue a reply line for this client only.</summary>
    void Send(string line);
}

/// <summary>
/// Newline-delimited JSON over TCP. Background threads only: accept, read+parse, write.
/// It never touches game state; the main thread drains <see cref="Inbound"/> and answers each request to the client
/// that sent it. Several clients, one controller (<see cref="ClientPolicy"/>): the first client is the controller;
/// others may read meanwhile and take over on their first action (the old controller is closed, as when the only
/// client reconnects) unless they said <c>hello {role: "read"}</c>, which keeps them read-only. Events go to the
/// controller only. <c>hello</c> is answered here, off the main thread (no game state involved).
/// </summary>
public sealed class JsonLineServer
{
    private const int MaxOutbound = 4096;

    private readonly Action<string> _log;
    private readonly object _lock = new();
    private readonly List<Connection> _clients = new(); // guarded by _lock
    private Connection? _controller;                     // guarded by _lock (reads: Volatile)
    private TcpListener? _listener;
    private Thread? _acceptThread;
    private volatile bool _running;

    public ConcurrentQueue<(IBridgeClient Client, int Id, string Method, JsonElement Params)> Inbound { get; } = new();

    public string? Endpoint { get; private set; }
    public bool HasClient => Volatile.Read(ref _controller) is { Closed: false };

    public JsonLineServer(Action<string> log) => _log = log;

    /// <summary>Binds synchronously (throws SocketException if the port is taken), then accepts on a background thread.</summary>
    public void Start(string bind, int port)
    {
        if (_running) return;
        if (!IPAddress.TryParse(bind, out var address))
        {
            _log($"invalid BindAddress '{bind}', using 0.0.0.0");
            address = IPAddress.Any;
        }
        _listener = new TcpListener(address, port);
        _listener.Start();
        _running = true;
        Endpoint = $"{address}:{port}";
        _acceptThread = new Thread(AcceptLoop) { IsBackground = true, Name = "LlmPlayer.Accept" };
        _acceptThread.Start();
        _log($"listening on {Endpoint}");
    }

    public void Stop()
    {
        _running = false;
        try { _listener?.Stop(); } catch { /* ignore */ }
        _listener = null;
        List<Connection> all;
        lock (_lock)
        {
            all = _clients.ToList();
            _clients.Clear();
            _controller = null;
        }
        foreach (var c in all) c.Close();
        Inbound.Clear();
    }

    /// <summary>Serialize (camelCase) and queue for the controlling client. Dropped if there is none.</summary>
    public void Send(object message) => SendLine(message as string ?? WireProtocol.Serialize(message));

    /// <summary>Queue an already-serialized JSON line (no trailing newline) for the controlling client (events).</summary>
    public void SendLine(string line) => Volatile.Read(ref _controller)?.Enqueue(line);

    /// <summary>Main thread: <paramref name="client"/> sent an action and may (not read-only): it becomes the
    /// controller; the previous one is closed ("new client replaces the previous one").</summary>
    public void Promote(IBridgeClient client)
    {
        if (client is not Connection conn || conn.Closed) return;
        Connection? old;
        lock (_lock)
        {
            if (ReferenceEquals(_controller, conn)) return;
            old = _controller;
            Volatile.Write(ref _controller, conn);
        }
        if (old != null)
        {
            _log("new client replaces the previous one (it sent an action)");
            old.Close();
        }
        else _log("client took control of the bridge (first action)");
    }

    private void AcceptLoop()
    {
        while (_running)
        {
            TcpClient client;
            try
            {
                client = _listener!.AcceptTcpClient();
            }
            catch (Exception e) when (e is SocketException or ObjectDisposedException or InvalidOperationException)
            {
                if (_running) _log($"accept failed: {e.Message}");
                return;
            }

            client.NoDelay = true;
            var conn = new Connection(this, client);
            bool full, controller;
            lock (_lock)
            {
                _clients.RemoveAll(c => c.Closed);
                full = _clients.Count >= ClientPolicy.MaxClients;
                controller = false;
                if (!full)
                {
                    _clients.Add(conn);
                    if (_controller is null or { Closed: true })
                    {
                        Volatile.Write(ref _controller, conn);
                        controller = true;
                    }
                }
            }
            if (full)
            {
                _log($"refusing client from {client.Client.RemoteEndPoint}: {ClientPolicy.MaxClients} clients connected");
                try
                {
                    var bytes = Encoding.UTF8.GetBytes(WireProtocol.Error(null, "too_many_clients", $"at most {ClientPolicy.MaxClients} bridge clients") + "\n");
                    client.GetStream().Write(bytes, 0, bytes.Length);
                }
                catch { /* ignore */ }
                try { client.Close(); } catch { /* ignore */ }
                continue;
            }
            _log($"client connected from {client.Client.RemoteEndPoint}{(controller ? " (controller)" : " (reader until its first action)")}");
            conn.Start();
        }
    }

    /// <summary>A client closed: forget it; if it was the controller, the oldest client that may act takes over
    /// (events keep flowing to it), else there is none until a client sends an action.</summary>
    private void Forget(Connection conn)
    {
        lock (_lock)
        {
            _clients.Remove(conn);
            if (!ReferenceEquals(_controller, conn)) return;
            var next = _clients.FirstOrDefault(c => !c.Closed && c.Role != ClientRole.Read);
            Volatile.Write(ref _controller, next);
        }
    }

    /// <summary>hello {role}: a read client gives up the controller seat if it had it.</summary>
    private void SetRole(Connection conn, ClientRole role)
    {
        conn.Role = role;
        if (role != ClientRole.Read) return;
        lock (_lock)
        {
            if (!ReferenceEquals(_controller, conn)) return;
            Volatile.Write(ref _controller, _clients.FirstOrDefault(c => !c.Closed && c != conn && c.Role != ClientRole.Read));
        }
    }

    private sealed class Connection : IBridgeClient
    {
        private readonly JsonLineServer _server;
        private readonly TcpClient _client;
        private readonly BlockingCollection<string> _out = new(MaxOutbound);
        private int _closed;
        private volatile ClientRole _role;

        public bool Closed => Volatile.Read(ref _closed) != 0;
        public bool IsController => ReferenceEquals(Volatile.Read(ref _server._controller), this);
        public ClientRole Role { get => _role; set => _role = value; }

        public Connection(JsonLineServer server, TcpClient client)
        {
            _server = server;
            _client = client;
        }

        public void Start()
        {
            new Thread(ReadLoop) { IsBackground = true, Name = "LlmPlayer.Read" }.Start();
            new Thread(WriteLoop) { IsBackground = true, Name = "LlmPlayer.Write" }.Start();
        }

        public void Send(string line) => Enqueue(line);

        public void Enqueue(string line)
        {
            if (Closed) return;
            try
            {
                if (!_out.TryAdd(line))
                {
                    _server._log("client not reading (outbound queue full); disconnecting");
                    Close();
                }
            }
            catch (InvalidOperationException) { /* completed */ }
        }

        private void ReadLoop()
        {
            try
            {
                using var reader = new StreamReader(_client.GetStream(), new UTF8Encoding(false));
                string? line;
                while (!Closed && (line = reader.ReadLine()) != null)
                {
                    if (string.IsNullOrWhiteSpace(line)) continue;
                    var req = WireProtocol.ParseRequest(line);
                    if (!req.Ok)
                    {
                        Enqueue(req.ErrorLine!); // malformed: answer directly, no game state involved
                        continue;
                    }
                    if (req.Method == ClientPolicy.HelloMethod)
                    {
                        if (ClientPolicy.ParseHello(req.Params, out var why) is { } role)
                        {
                            _server.SetRole(this, role);
                            Enqueue(WireProtocol.Result(req.Id!.Value, new { Role = role, Controller = IsController }));
                        }
                        else Enqueue(WireProtocol.Error(req.Id, "bad_params", why!));
                        continue;
                    }
                    _server.Inbound.Enqueue((this, req.Id!.Value, req.Method, req.Params));
                }
            }
            catch (Exception e) when (e is IOException or ObjectDisposedException or SocketException or InvalidOperationException)
            {
                // connection dropped
            }
            finally
            {
                if (!Closed) _server._log(IsController ? "client disconnected (controller)" : "client disconnected");
                Close();
            }
        }

        private void WriteLoop()
        {
            try
            {
                var stream = _client.GetStream();
                foreach (var line in _out.GetConsumingEnumerable())
                {
                    var bytes = Encoding.UTF8.GetBytes(line + "\n");
                    stream.Write(bytes, 0, bytes.Length);
                }
            }
            catch (Exception e) when (e is IOException or ObjectDisposedException or SocketException or InvalidOperationException)
            {
                // connection dropped
            }
            finally
            {
                Close();
            }
        }

        public void Close()
        {
            if (Interlocked.Exchange(ref _closed, 1) != 0) return;
            _out.CompleteAdding();
            try { _client.Close(); } catch { /* ignore */ }
            _server.Forget(this);
        }
    }
}
