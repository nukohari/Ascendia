using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using Jondo.Unity.Protocol.Connection.Wire;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Protocol.Game.Wire;
using C = Jondo.Unity.Protocol.Connection;

namespace Ascendia.Smoke;

/// <summary>One player with no Dofus client: the same frames over the same socket, and what came back.</summary>
internal sealed class Player(IPAddress? from = null) : IDisposable
{
    private readonly IPEndPoint _from = new(from ?? Host.Home, 0);
    private static readonly GameCodec Codec = new();
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(20);
    private readonly ConcurrentQueue<GamePayload> _seen = new();
    private readonly SemaphoreSlim _writing = new(1, 1);
    private readonly CancellationTokenSource _closing = new();
    private TcpClient? _tcp;
    private bool _fightMap;
    private volatile bool _ended;

    public int ServerId { get; private set; }
    public long Id { get; private set; }
    public long Map { get; private set; }
    public int Cell { get; private set; } = -1;
    public ConcurrentDictionary<long, ActorPositionInformation> Actors { get; } = new();
    public ConcurrentDictionary<int, (int Gid, int Position)> Bag { get; } = new();
    public ConcurrentDictionary<long, int> Fighters { get; } = new();
    public ConcurrentDictionary<long, byte> Dead { get; } = new();
    /// <summary>The monsters of the last fight: which one, its grade, and the whole life the client was told.</summary>
    public ConcurrentDictionary<long, (int Gid, int Grade, long Life)> Monsters { get; } = new();
    public long Kamas { get; private set; }
    public long Experience { get; private set; }
    public bool Ended => _ended;

    /// <summary>The connection server and the game socket, up to the character list.</summary>
    public async Task<IReadOnlyList<Character>> ConnectAsync(string login, string token)
    {
        string ticket = await TicketAsync(login, token);
        _tcp = new TcpClient(_from) { NoDelay = true };
        await _tcp.ConnectAsync("127.0.0.1", 5555);
        _ = ReadAsync(_tcp.GetStream());
        await SendAsync(new IdentificationRequest(ticket, "en"));
        await SendAsync(new ModdedClientFlagRequest());
        await SendAsync(new CharacterListRequest());
        return (await ExpectAsync<CharacterListEvent>()).Characters;
    }

    private async Task<string> TicketAsync(string login, string token)
    {
        using var tcp = new TcpClient(_from) { NoDelay = true };
        await tcp.ConnectAsync("127.0.0.1", 5555);
        var codec = new ConnectionCodec();
        async Task<T> Ask<T>(string id, C.RequestContent content) where T : class
        {
            await WriteAsync(tcp.GetStream(), codec.Encode(new C.ConnectionRequest(id, content)));
            byte[] frame = await FrameAsync(tcp.GetStream()).WaitAsync(Patience) ?? throw new Failure("the connection server hung up");
            return (codec.Decode(frame) as C.ConnectionResponse)?.Content as T ?? throw new Failure($"no {typeof(T).Name}");
        }
        var who = await Ask<C.IdentificationResponse>("1", new C.IdentificationRequest("smoke", new C.TokenIdentification(token, null)));
        if (who.Result is not C.IdentificationSuccess ok) throw new Failure($"{login} was not identified: {who.Result}");
        var open = ok.ServerList?.Servers.Where(s => s.Server?.Status == C.ConnectionServerStatus.Online).ToList() ?? [];
        Failure.Unless(open.Count == 1, $"one open server expected, {open.Count} offered");
        ServerId = open[0].Server!.Id;
        var chosen = await Ask<C.SelectServerResponse>("2", new C.SelectServerRequest(ServerId));
        return (chosen.Result as C.SelectServerSuccess)?.Ticket ?? throw new Failure($"no ticket: {chosen.Result}");
    }

    public async Task<IReadOnlyList<Character>> CreateAsync(string name, int breed, int head)
    {
        int mark = _seen.Count;
        await SendAsync(new CharacterCreationRequest(new CharacterRemodelingInformation(name, head, [-1, -1, -1, -1, -1], null, 0, Gender.Male, breed)));
        var result = await ExpectAsync<CharacterCreationResultEvent>(from: mark);
        Failure.Unless(result.Result == CharacterCreationResult.CreateOk, $"creation answered {result.Result}");
        return (await ExpectAsync<CharacterListEvent>(from: mark)).Characters;
    }

    public async Task EnterAsync(long character)
    {
        Id = character;
        await SendAsync(new CharacterSelectionRequest(character));
        var selected = await ExpectAsync<CharacterSelectionEvent>();
        Failure.Unless(selected is CharacterSelectionEventCaseSuccess, "the character was refused");
        await SendAsync(new SequenceNumberRequest(1));
        await ExpectAsync<MapComplementaryInformationEvent>();
        await UntilAsync(() => Cell >= 0, "its own actor on the map");
        _ = Task.Run(async () =>
        {
            try { while (!_closing.IsCancellationRequested) { await Task.Delay(5000, _closing.Token); await SendAsync(new PingRequest(true)); } }
            catch (Exception) { }
        });
    }

    public int Mark => _seen.Count;

    public async Task<T> ExpectAsync<T>(Func<T, bool>? wanted = null, int from = 0, int seconds = 20) where T : GamePayload
    {
        for (var end = DateTime.UtcNow.AddSeconds(seconds); DateTime.UtcNow < end; await Task.Delay(30))
            if (_seen.Skip(from).OfType<T>().FirstOrDefault(m => wanted?.Invoke(m) ?? true) is { } found) return found;
        throw new Failure($"no {typeof(T).Name} in {seconds} s");
    }

    public bool Saw<T>(int from) where T : GamePayload => _seen.Skip(from).OfType<T>().Any();

    public T? Last<T>(int from) where T : GamePayload => _seen.Skip(from).OfType<T>().LastOrDefault();

    /// <summary>Where the next turn of its own begins after that mark, or zero.</summary>
    public int TurnAfter(int from)
        => _seen.Select((m, i) => (m, i)).Skip(from).Where(x => x.m is FightTurnEvent t && t.CharacterId == Id).Select(x => x.i + 1).FirstOrDefault();

    public bool Acted(int from) => _seen.Skip(from).OfType<GameActionFightEvent>().Any(a => a.SourceId == Id);

    /// <summary>Life taken from somebody else since that mark.</summary>
    public bool SawDamage(int from)
        => _seen.Skip(from).OfType<GameActionFightEvent>().Any(a => a.SourceId == Id && a.Payload is FightActionCaseLifePointsLost l && l.Value.TargetId != Id);

    /// <summary>What each of its casts since that mark took from its action points.</summary>
    public List<int> Spent(int from)
        => _seen.Skip(from).OfType<GameActionFightEvent>().Where(a => a.SourceId == Id && a.ActionType == 102)
            .Select(a => a.Payload).OfType<FightActionCasePointsVariation>().Where(v => v.Value.TargetId == Id).Select(v => -v.Value.Delta).ToList();

    /// <summary>How many blows of one of the damage effects it has dealt since that mark.</summary>
    public int Blows(int from, int effect)
        => _seen.Skip(from).OfType<GameActionFightEvent>().Count(a => a.SourceId == Id && a.ActionType == effect && a.Payload is FightActionCaseLifePointsLost);

    public static async Task UntilAsync(Func<bool> done, string what, int seconds = 20)
    {
        for (var end = DateTime.UtcNow.AddSeconds(seconds); DateTime.UtcNow < end; await Task.Delay(50)) if (done()) return;
        throw new Failure($"waited {seconds} s for {what}");
    }

    public Task SayAsync(string text) => SendAsync(new ChatChannelMessageRequest(text, ChatChannel.General));

    /// <summary>A walk as a click starts it, the walking time, and the word that it arrived.</summary>
    public async Task WalkAsync(IReadOnlyList<int> path)
    {
        int mark = Mark;
        await SendAsync(new MapMovementRequest(Map, Board.Corners(path), false));
        await ExpectAsync<GameMapMovementEvent>(m => m.CharacterId == Id, mark, 5);
        await Task.Delay(path.Count * 280);
        await SendAsync(new MapMovementConfirmRequest());
        await Task.Delay(300);
    }

    public async Task SendAsync(GameRequest request)
    {
        await _writing.WaitAsync();
        try { await WriteAsync(_tcp!.GetStream(), Codec.Encode(new GameFrame(request, -1))); }
        finally { _writing.Release(); }
    }

    private async Task ReadAsync(NetworkStream stream)
    {
        try
        {
            while (await FrameAsync(stream) is { } frame)
            {
                GamePayload content;
                // The server also sends messages the semantic profile does not map: those are the client's affair.
                try { content = Codec.Decode(frame).Content; } catch (Exception) { continue; }
                await TakeInAsync(content);
                _seen.Enqueue(content);
            }
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or SocketException or InvalidOperationException) { }
        _ended = true;
    }

    private async Task TakeInAsync(GamePayload content)
    {
        switch (content)
        {
            case ContextCreationEvent c: _fightMap = c.Context == GameContext.Fight; Fighters.Clear(); Dead.Clear();
                if (_fightMap) Monsters.Clear();
                break;
            case MapCurrentEvent m:
                Actors.Clear();
                Map = m.MapId;
                bool fight = _fightMap;
                _fightMap = false;
                if (fight) await SendAsync(new FightPingsRequest());
                await SendAsync(new ContextReadyRequest(m.MapId));
                if (!fight) await SendAsync(new MapInformationRequest(checked((int)m.MapId)));
                break;
            case MapComplementaryInformationEvent i:
                foreach (var a in i.Actors) Meet(a);
                break;
            case GameRolePlayShowActorsEvent v:
                foreach (var a in v.Actors) Meet(a);
                break;
            case ContextRemoveElementEvent r: Actors.TryRemove(r.ElementId, out _); break;
            case GameMapMovementEvent w:
                int at = w.Cells[^1] & 0xFFF;
                if (w.CharacterId == Id) Cell = at;
                if (Fighters.ContainsKey(w.CharacterId)) Fighters[w.CharacterId] = at;
                break;
            case InventoryContentEvent b:
                Kamas = b.Kamas;
                foreach (var o in b.Objects) Bag[o.Item.Uid] = (o.Item.Gid, o.Position);
                break;
            case KamasUpdateEvent k: Kamas = k.Quantity; break;
            case ObjectMovementEvent o when Bag.TryGetValue(o.ObjectUid, out var had): Bag[o.ObjectUid] = (had.Gid, o.Position); break;
            case CharacterCharacteristicsEvent s: Experience = s.Stats.Experience; break;
            case FightFighterShowEvent f: Stand(f.Information); break;
            case FightSynchronizeEvent f: foreach (var x in f.Fighters) Stand(x); break;
            case FightIsTurnReadyEvent: await SendAsync(new FightTurnReadyRequest(true)); break;
            case SequenceEndEvent e: await SendAsync(new GameActionAcknowledgementRequest(true, e.ActionId)); break;
            case GameActionFightEvent g when g.Payload is FightActionCaseDeath d: Dead[d.Value.TargetId] = 1; break;
        }
    }

    private void Meet(ActorPositionInformation a)
    {
        Actors[a.ActorId] = a;
        if (a.ActorId == Id && a.Disposition.CellId is int cell) Cell = cell;
    }

    private void Stand(ActorPositionInformation a)
    {
        if (a.Disposition?.CellId is int cell) Fighters[a.ActorId] = cell;
        if (a.ActorInformation?.ActorCase is ActorInformationCaseFightActor { Value: { FightCharacteristics: { } sheet,
                FighterCase: FightFighterInformationCaseAiFighter { Value.FighterCase: FightAIFighterInformationCaseMonster { Value: var monster } } } })
            Monsters[a.ActorId] = (monster.MonsterGid, monster.CreatureGrade, sheet.Characteristics.Where(c => c.CharacteristicId is 0 or 11).Sum(Whole));
    }

    private static long Whole(CharacterCharacteristic c) => c.CharacteristicCase switch
    {
        CharacterCharacteristicCaseValue v => v.Value.Total,
        CharacterCharacteristicCaseDetailed d => (long)d.Value.Base + d.Value.Additional + d.Value.Equipment + d.Value.Context,
        _ => 0,
    };

    private static async Task WriteAsync(Stream stream, byte[] payload)
    {
        var bytes = new List<byte>(payload.Length + 5);
        uint n = (uint)payload.Length;
        while (n > 127) { bytes.Add((byte)(n | 128)); n >>= 7; }
        bytes.Add((byte)n);
        bytes.AddRange(payload);
        await stream.WriteAsync(bytes.ToArray());
    }

    private static async Task<byte[]?> FrameAsync(Stream stream)
    {
        int length = 0;
        var one = new byte[1];
        for (int shift = 0; ; shift += 7)
        {
            if (await stream.ReadAsync(one) == 0) return null;
            length |= (one[0] & 127) << shift;
            if (one[0] < 128) break;
        }
        var body = new byte[length];
        await stream.ReadExactlyAsync(body);
        return body;
    }

    public void Dispose() { _closing.Cancel(); _tcp?.Close(); }
}

internal sealed class Failure(string message) : Exception(message)
{
    public static void Unless(bool condition, string message) { if (!condition) throw new Failure(message); }
}
