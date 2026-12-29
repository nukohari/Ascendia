using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text.Json;
using System.Threading.Tasks;
using MelonLoader;
using UnityEngine;
using UnityEngine.InputSystem;

namespace JondoFix
{
    /// <summary>
    /// A double click on the world map, large or small: the character runs there by itself, by the quickest way, zaaps included.
    /// </summary>
    /// <remarks>
    /// The client can already run across the world on foot, and does each leg here. What it does not know in this version is the
    /// zaaps: the way is chosen by TravelRoute.cs over the client's own graph, with the zaaps and fares the server gives
    /// (<c>ascendia/travel</c>), and the server makes the trip from the zaap's map (<c>ascendia/travel/zaap</c>), after its own
    /// checks. A click elsewhere, a fight or anything else that stops the client's run ends the whole journey.
    /// With Shift held the double click is the client's own, which for an administrator is a teleport.
    /// </remarks>
    internal static class AutoTravel
    {
        /// <summary>How much of a frame reading the graph may take, in milliseconds.</summary>
        private const long Slice = 4;
        /// <summary>From a map loaded to running on from it, and how long each thing waited for may take, in seconds.</summary>
        private const float Settle = 0.5f, ToStart = 2f, ToFinish = 5f, ToAnswer = 20f;

        private enum Step { None, Planning, ToZaap, AtZaap, Arriving, OnFoot, Running }

        private static readonly ConcurrentQueue<Action> ToUnity = new ConcurrentQueue<Action>();
        private static bool _hooked, _known, _started;
        private static int _errors, _journey;
        private static Step _step;
        private static float _since;
        private static long _loaded;
        private static float _loadedAt;
        private static long _cellsMap;
        private static Il2CppSystem.Collections.Generic.List<Il2CppEditor.AleCore.Data.ClientCellData> _cells;

        private static TravelRoute _world, _reading;
        private static IEnumerator<bool> _reader;
        private static HashSet<long> _barred;

        private sealed class Answer
        {
            public long Map;
            public int Cell;
            public TravelRoute.Zaaps Zaaps;
        }

        private static List<long> _wanted;
        private static Answer _answer;
        private static TravelRoute.Way _way;

        /// <summary>From the mod's OnUpdate.</summary>
        internal static void Tick()
        {
            try
            {
                if (!_hooked)
                {
                    _hooked = true;
                    _known = ClientNames.HookTravel(new HarmonyLib.Harmony("jondo.autotravel"), Clicked, MapReady);
                }
                if (!_known) return;
                while (ToUnity.TryDequeue(out var action)) action();
                if (_step != Step.None) Advance();
            }
            catch (Exception ex)
            {
                _step = Step.None;
                if (_errors++ < 5) MelonLogger.Warning($"[JondoFix] Travel: {ex.Message}");
            }
        }

        /// <summary>A map's cells, as it arrives: they tell which part of it the character stands in.</summary>
        internal static void MapArrives(long map, Il2CppSystem.Collections.Generic.List<Il2CppEditor.AleCore.Data.ClientCellData> cells)
        {
            _cellsMap = map;
            _cells = cells;
        }

        private static void MapReady(long map)
        {
            _loaded = map;
            _loadedAt = Time.realtimeSinceStartup;
        }

        /// <returns>Whether the double click is dealt with here.</returns>
        private static bool Clicked(List<long> maps)
        {
            var keys = Keyboard.current;
            bool shift = keys != null && keys.shiftKey.isPressed;
            if (shift || MonsterGroupTooltip.Token.Length == 0)
            {
                MelonLogger.Msg("[JondoFix] Travel: left to the client, " + (shift ? "as Shift is held." : "as the server has given no session yet."));
                return false;
            }
            _journey++;
            _step = Step.None;
            if (maps.Count == 0)
            {
                ClientNames.Say("There is no map to run to there.");
                return true;
            }
            _wanted = maps;
            _answer = null;
            Go(Step.Planning);
            int journey = _journey;
            Post("ascendia/travel", new Dictionary<string, object>(), (code, body) =>
            {
                if (journey != _journey || _step != Step.Planning) return;
                // The server has said in the chat why not, when it is held.
                if (code == 200) _answer = Read(body);
                if (_answer != null) return;
                _step = Step.None;
                MelonLogger.Msg($"[JondoFix] Travel: the server answered {code}.");
                if (code != 409) ClientNames.Say("The server did not answer. Try again.");
            });
            return true;
        }

        private static void Go(Step step)
        {
            _step = step;
            _started = false;
            _since = Time.realtimeSinceStartup;
        }

        private static void Advance()
        {
            float waited = Time.realtimeSinceStartup - _since;
            switch (_step)
            {
                case Step.Planning:
                    if (ReadWorld() && _answer != null) Plan();
                    else if (waited > ToAnswer)
                    {
                        _step = Step.None;
                        MelonLogger.Msg($"[JondoFix] Travel: given up after {waited:0} s: world read {_world != null}, server answered {_answer != null}.");
                        ClientNames.Say("The way could not be worked out. Try again.");
                    }
                    break;

                case Step.ToZaap:
                    bool running = ClientNames.Running;
                    _started |= running;
                    if (_loaded == _way.FromZaap)
                    {
                        if (running ? Time.realtimeSinceStartup - _loadedAt > ToFinish : Settled) TakeZaap();
                    }
                    else if (running || ClientNames.LooksForTheWay) break;
                    else if (_started) Ended(_way.FromZaap); // Stopped on the way: by a click, a fight...
                    else if (waited > ToStart) RunOn(); // It found no way there: the whole of it on foot, then.
                    break;

                case Step.AtZaap:
                    if (waited > ToAnswer)
                    {
                        _step = Step.None;
                        MelonLogger.Msg("[JondoFix] Travel: the server did not answer for the zaap.");
                    }
                    break;

                case Step.Arriving:
                    if (_loaded == _way.ToZaap && Settled)
                    {
                        if (_way.ToZaap == _way.Destination) Ended(_way.Destination);
                        else RunOn();
                    }
                    else if (waited > ToAnswer) Ended(_way.ToZaap);
                    break;

                case Step.OnFoot:
                    if (ClientNames.Running) Go(Step.Running);
                    else if (!ClientNames.LooksForTheWay && waited > ToStart)
                    {
                        _step = Step.None;
                        MelonLogger.Msg($"[JondoFix] Travel: the client found no way to {_way.Destination} from {_loaded}.");
                        ClientNames.Say("You cannot run there from here.");
                    }
                    break;

                case Step.Running:
                    // The client's own affair: only its end is told to the log.
                    if (!ClientNames.Running) Ended(_way.Destination);
                    break;
            }
        }

        private static void Ended(long meant)
        {
            _step = Step.None;
            MelonLogger.Msg(_loaded == meant ? $"[JondoFix] Travel: arrived at {meant}." : $"[JondoFix] Travel: the run ended at {_loaded}, before {meant}.");
        }

        private static bool Settled => Time.realtimeSinceStartup - _loadedAt > Settle;

        /// <summary>The last leg, all of it on foot.</summary>
        private static void RunOn()
        {
            Go(Step.OnFoot);
            ClientNames.RunTo(_way.Destination);
        }

        private static void Plan()
        {
            int zone = _cells != null && _cellsMap == _answer.Map && _answer.Cell >= 0 && _answer.Cell < _cells.Count ? _cells[_answer.Cell].GetLinkedRpZone() : -1;
            _way = _world.Find(_answer.Map, zone, _wanted, _answer.Zaaps, ClientNames.RoadIsOpen, _barred.Contains);
            _step = Step.None;
            if (_way == null)
            {
                MelonLogger.Msg($"[JondoFix] Travel: no way from {_answer.Map}, zone {zone}, to {string.Join(", ", _wanted)}.");
                ClientNames.Say("You cannot run there: no road leads to it from here, nor from a zaap you can take.");
                return;
            }
            MelonLogger.Msg($"[JondoFix] Travel: {_answer.Map} to {_way.Destination}, {_way.Maps} maps" + (_way.FromZaap == 0 ? "." : $", by the zaap of {_way.FromZaap} to {_way.ToZaap} for {_way.Fare}."));
            if (_way.Maps == 0) return;
            if (_way.FromZaap == 0)
            {
                RunOn();
                return;
            }
            ClientNames.Say(_way.Fare > 0 ? $"The quickest way there is by zaap, for {_way.Fare} kamas." : "The quickest way there is by zaap.");
            if (_way.FromZaap == _answer.Map) { TakeZaap(); return; }
            Go(Step.ToZaap);
            ClientNames.RunTo(_way.FromZaap);
        }

        private static void TakeZaap()
        {
            Go(Step.AtZaap);
            _loaded = 0;
            int journey = _journey;
            Post("ascendia/travel/zaap", new Dictionary<string, object> { ["from"] = _way.FromZaap, ["to"] = _way.ToZaap }, (code, body) =>
            {
                if (journey != _journey || _step != Step.AtZaap) return;
                if (code == 200) Go(Step.Arriving);
                else
                {
                    _step = Step.None;
                    MelonLogger.Msg($"[JondoFix] Travel: the server answered {code} for the zaap.");
                }
            });
        }

        /// <summary>The client's graph, read once, a few milliseconds of each frame. True when it is there.</summary>
        private static bool ReadWorld()
        {
            if (_world != null) return true;
            if (_reader == null)
            {
                _reading = new TravelRoute();
                _barred = new HashSet<long>();
                _reader = ClientNames.ReadWorld(_reading, _barred).GetEnumerator();
            }
            var clock = Stopwatch.StartNew();
            try
            {
                while (clock.ElapsedMilliseconds < Slice)
                {
                    if (!_reader.MoveNext())
                    {
                        _world = _reading;
                        _reader = null;
                        MelonLogger.Msg($"[JondoFix] Travel: the client's world is read: {_world.Places} places, {_barred.Count} maps not run through.");
                        return true;
                    }
                    if (!_reader.Current) break;
                }
            }
            catch { _reader = null; throw; }
            return false;
        }

        private static void Post(string route, Dictionary<string, object> body, Action<int, string> then)
        {
            body["token"] = MonsterGroupTooltip.Token;
            _ = Task.Run(async () =>
            {
                var (code, answer) = await AdminItemsUi.PostAsync(route, body);
                ToUnity.Enqueue(() => then(code, answer));
            });
        }

        private static Answer Read(string body)
        {
            using var document = JsonDocument.Parse(body);
            var root = document.RootElement;
            return new Answer
            {
                Map = root.GetProperty("map").GetInt64(),
                Cell = root.GetProperty("cell").GetInt32(),
                Zaaps = new TravelRoute.Zaaps
                {
                    From = Numbers(root.GetProperty("from")),
                    To = Numbers(root.GetProperty("to")),
                    Fares = Array.ConvertAll(Items(root.GetProperty("fares")), Numbers),
                },
            };
        }

        private static JsonElement[] Items(JsonElement list)
        {
            var items = new JsonElement[list.GetArrayLength()];
            for (int i = 0; i < items.Length; i++) items[i] = list[i];
            return items;
        }

        private static long[] Numbers(JsonElement list) => Array.ConvertAll(Items(list), item => item.GetInt64());
    }
}
