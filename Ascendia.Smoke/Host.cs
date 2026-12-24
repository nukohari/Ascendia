using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Data.Sqlite;
using Thrift;
using Thrift.Protocol;
using Thrift.Transport.Client;
using Zaap;

namespace Ascendia.Smoke;

/// <summary>The server under test, on a data root of its own so the developer's databases are never touched.</summary>
internal sealed class Host : IDisposable
{
    private static readonly int[] Ports = [5555, 5556, 6337, 8888, 15881];
    /// <summary>Addresses of this computer, for players of different homes: one account at a time plays from each.</summary>
    public static readonly IPAddress Home = IPAddress.Loopback, OtherHome = IPAddress.Parse("127.0.0.2"), ThirdHome = IPAddress.Parse("127.0.0.3");
    private static readonly Dictionary<IPAddress, HttpClient> Web = new[] { Home, OtherHome, ThirdHome }.ToDictionary(a => a, From);
    private const string Ready = "ALL EMULATION SERVICES ONLINE";
    private readonly string _binary;
    private readonly List<string> _log = [];
    private Process? _process;

    public string Root { get; } = Path.Combine(Path.GetTempPath(), "ascendia-smoke-" + Guid.NewGuid().ToString("N")[..8]);

    public Host(string repository, string binary)
    {
        _binary = binary;
        var busy = IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Select(l => l.Port).Intersect(Ports).ToList();
        Failure.Unless(busy.Count == 0, $"ports in use: {string.Join(", ", busy)}. Stop the running server first");
        Directory.CreateDirectory(Root);
        File.Copy(Path.Combine(repository, ".jondo-root"), Path.Combine(Root, ".jondo-root"));
        Directory.CreateDirectory(Path.Combine(Root, "config"));
        File.Copy(Path.Combine(repository, "ascendia", "server_settings.example.json"), Path.Combine(Root, "config", "server_settings.json"));
        // No Ascended Monsters among the weak ones, whose life other steps check, and nothing else from level 21.
        File.WriteAllText(Path.Combine(Root, "config", "ascendia_balance.json"), """
            { "ascendedMonsters": { "chances": [ { "fromLevel": 1, "percent": {} }, { "fromLevel": 21, "percent": { "legendary": 100 } } ] } }
            """);
        foreach (string folder in new[] { "datos", "content" })
            foreach (string file in Directory.EnumerateFiles(Path.Combine(repository, folder), "*", SearchOption.AllDirectories))
            {
                string copy = Path.Combine(Root, Path.GetRelativePath(repository, file));
                Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
                File.Copy(file, copy);
            }
        // Somebody to trade shards with, when the game has nobody for it yet.
        string characters = Path.Combine(Root, "content", "ascendia", "characters.json");
        var cast = JsonNode.Parse(File.ReadAllText(characters))!;
        var list = cast["characters"]!.AsArray();
        if (list.Any(c => c!["trades"] != null)) return;
        list.Add(JsonNode.Parse("""{ "name": "Trader", "map": 191105026, "cell": 259, "orientation": 1, "picture": "dorrin", "height": 112, "feet": [0.5, 0.1], "npc": 4910, "nameId": 793290, "look": "{1|10,2019,1079||53}", "trades": "shards" }"""));
        File.WriteAllText(characters, cast.ToJsonString());
    }

    public string Log { get { lock (_log) return string.Join('\n', _log); } }

    public async Task<TimeSpan> StartAsync()
    {
        var start = new ProcessStartInfo(_binary, "--headless")
        {
            WorkingDirectory = Root, UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
        };
        start.Environment["JONDO_EMULATOR_ROOT"] = Root;
        start.Environment.Remove("JONDO_CONTENT_ROOT");
        start.Environment.Remove("JONDO_PUBLIC_BIND");
        start.Environment.Remove("JONDO_TEST_KEY");
        int before = Log.Split(Ready).Length;
        var clock = Stopwatch.StartNew();
        _process = Process.Start(start)!;
        _process.OutputDataReceived += Keep;
        _process.ErrorDataReceived += Keep;
        _process.BeginOutputReadLine();
        _process.BeginErrorReadLine();
        while (clock.Elapsed < TimeSpan.FromMinutes(5))
        {
            Failure.Unless(!_process.HasExited, $"the server left with code {(_process.HasExited ? _process.ExitCode : 0)}\n{Log}");
            if (Log.Split(Ready).Length > before) return clock.Elapsed;
            await Task.Delay(250);
        }
        throw new Failure("the server was not ready in five minutes");
    }

    /// <summary>The stop button's own request, and a process that ends by itself with every port closed.</summary>
    public async Task<TimeSpan> StopAsync(string adminToken)
    {
        var clock = Stopwatch.StartNew();
        await PostAsync("apagar", new { token = adminToken });
        await _process!.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(60));
        Failure.Unless(_process.ExitCode == 0, $"exit code {_process.ExitCode}");
        var open = IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Select(l => l.Port).Intersect(Ports).ToList();
        Failure.Unless(open.Count == 0, $"still listening: {string.Join(", ", open)}");
        return clock.Elapsed;
    }

    /// <summary>Knocks on this computer's network addresses, as another machine would, and tells how many it tried.</summary>
    public static async Task<int> KnockFromTheNetworkAsync()
    {
        var addresses = NetworkInterface.GetAllNetworkInterfaces().Where(n => n.OperationalStatus == OperationalStatus.Up)
            .SelectMany(n => n.GetIPProperties().UnicastAddresses).Select(u => u.Address)
            .Where(a => !IPAddress.IsLoopback(a)).ToList();
        await Task.WhenAll(addresses.SelectMany(address => Ports.Select(async port =>
            {
                using var tcp = new TcpClient(address.AddressFamily);
                try { await tcp.ConnectAsync(address, port).WaitAsync(TimeSpan.FromSeconds(3)); }
                catch (Exception ex) when (ex is SocketException or TimeoutException) { return; }
                // Windows keeps the web port open on every address, so there it is the answer that counts.
                Failure.Unless(port == 8888, $"{address} port {port} accepts connections");
                await tcp.GetStream().WriteAsync("GET /api/estado HTTP/1.1\r\nHost: localhost:8888\r\nConnection: close\r\n\r\n"u8.ToArray());
                using var reader = new StreamReader(tcp.GetStream());
                string status = await reader.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(5)) ?? "";
                Failure.Unless(status.Contains(" 403 "), $"{address} port 8888 answered \"{status}\"");
            })));
        return addresses.Count;
    }

    private static HttpClient From(IPAddress address) => new(new SocketsHttpHandler
    {
        UseProxy = false,
        ConnectCallback = async (to, cancel) =>
        {
            var tcp = new TcpClient(new IPEndPoint(address, 0));
            await tcp.ConnectAsync(to.DnsEndPoint.Host, to.DnsEndPoint.Port, cancel);
            return tcp.GetStream();
        },
    }) { Timeout = TimeSpan.FromSeconds(20) };

    public static async Task<(HttpStatusCode Status, JsonElement Body)> PostAsync(string route, object body, IPAddress? from = null)
    {
        using var answer = await Web[from ?? Home].PostAsJsonAsync($"http://127.0.0.1:8888/api/{route}", body);
        string text = await answer.Content.ReadAsStringAsync();
        return (answer.StatusCode, JsonSerializer.Deserialize<JsonElement>(text.Length == 0 ? "{}" : text));
    }

    /// <summary>A refusal is an answer too: HTTP 200 with "bien" false and its reason.</summary>
    public static bool Accepted(JsonElement body) => body.TryGetProperty("bien", out var good) && good.GetBoolean();

    public static async Task<string> LoginAsync(string login, string password)
    {
        var (_, body) = await PostAsync("entrar", new { usuario = login, clave = password });
        Failure.Unless(Accepted(body), $"{login} could not log in: {body}");
        return body.GetProperty("token").GetString()!;
    }

    private static readonly Dictionary<string, (int Instance, string Hash)> Launches = [];

    /// <summary>What the launcher tells the server when the game it opened has ended.</summary>
    public static async Task GameClosedAsync(string launcherToken)
    {
        var (instance, hash) = Launches[launcherToken];
        var (_, body) = await PostAsync("fin-de-lanzamiento", new { token = launcherToken, instancia = instance, hash });
        Failure.Unless(Accepted(body), $"the launch was not closed: {body}");
    }

    /// <summary>The launcher registers the start; the client trades its hash for a game token at Zaap.</summary>
    public static async Task<string> GameTokenAsync(string launcherToken, IPAddress? from = null)
    {
        var (_, launch) = await PostAsync("lanzamiento", new { token = launcherToken, idioma = "en" }, from);
        Failure.Unless(Accepted(launch), $"launch refused: {launch}");
        Launches[launcherToken] = (launch.GetProperty("instancia").GetInt32(), launch.GetProperty("hash").GetString()!);
        using var tcp = new TcpClient(new IPEndPoint(from ?? Home, 0));
        await tcp.ConnectAsync(IPAddress.Loopback, 15881);
        using var transport = new TSocketTransport(tcp, new TConfiguration());
        using var protocol = new TBinaryProtocol(transport);
        using var zaap = new ZaapService.Client(protocol);
        string session = await zaap.connect("dofus", "dofus3", launch.GetProperty("instancia").GetInt32(), launch.GetProperty("hash").GetString()!);
        return await zaap.auth_getGameToken(session, 1);
    }

    public List<object?[]> Query(string database, string sql, params (string Name, object Value)[] values)
    {
        using var connection = new SqliteConnection($"Data Source={Path.Combine(Root, "bases", database)};Pooling=False");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        foreach (var (name, value) in values) command.Parameters.AddWithValue(name, value);
        using var reader = command.ExecuteReader();
        var rows = new List<object?[]>();
        while (reader.Read()) { var row = new object?[reader.FieldCount]; reader.GetValues(row!); rows.Add(row); }
        return rows;
    }

    private void Keep(object _, DataReceivedEventArgs line) { if (line.Data != null) lock (_log) _log.Add(line.Data); }

    public void Dispose()
    {
        if (_process is { HasExited: false }) { _process.Kill(true); _process.WaitForExit(); }
        try { Directory.Delete(Root, true); } catch (IOException) { Console.WriteLine($"Left behind: {Root}"); }
    }

    public static string FindBinary(string repository)
    {
        string name = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? "Jondo Server.exe" : "Jondo Server";
        return new[] { Path.Combine("host-artifacts", "bin", "Jondo.Unity.Server"), "publish" }.Select(f => Path.Combine(repository, f)).Where(Directory.Exists)
            .SelectMany(f => Directory.EnumerateFiles(f, name, SearchOption.AllDirectories))
            .OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault()
            ?? throw new Failure("no built server found. Build the solution first, or pass --server <path>");
    }
}
