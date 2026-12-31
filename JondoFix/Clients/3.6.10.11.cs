// The names of the client 3.6.10.11 (and 3.6.10.10, which has the same ones).
//
// The client's own classes come with scrambled names that change with every version. This folder has one
// file per client with the same list of names, and it is the only place of the mod where the scrambled
// ones are written: JondoFix.csproj compiles the file of the client it is built for. See «The client mod» in docs/protocol-targets.md.
global using AddressableIcons = Il2Cpp.rd;
global using ChangeCharacterAction = Il2Cpp.cww;
global using MapComplementaryInfo = Il2Cpp.ccn;
global using MenuEntry = Il2CppCore.Services.UI.MainMenu.BannerMenu.fmp;
global using MessageBus = Il2Cpp.ezp;
global using MonsterGroup = Il2Cpp.ein;
global using MonsterOfGroup = Il2Cpp.fl;
global using NoticeAction = Il2Cpp.bfv;
global using NpcQuestion = Il2Cpp.cjk;
global using ReconnectHandler = Il2Cpp.ecx;
global using ReconnectToken = Il2Cpp.kqr;
global using ReconnectTokenHandler = Il2Cpp.ecy;
global using RefreshOgrinesAction = Il2Cpp.djp;
global using ShopConfirmation = Il2Cpp.cqs;
global using ShopConfirmationReceiver = Il2Cpp.fxw;
global using ShopPurchase = Il2Cpp.djg;
global using WebService = Il2Cpp.dwe;

using System.Reflection;
using Il2CppAnkama.SpinConnection;
using Il2CppCore.Services.UI.MainMenu;
using UnityEngine.UIElements;

namespace JondoFix
{
    internal static class ClientNames
    {
        internal const string Version = "3.6.10.11";

        /// <summary>The shop's place in the bar of buttons.</summary>
        internal const int ShopEntry = 10;

        /// <summary>How the scene names an actor: this, whatever it is, and its id after the last <see cref="BeforeActorId"/>.</summary>
        internal const string ActorPrefix = "entity_";
        internal const char BeforeActorId = '_';

        /// <summary>The map's manager, for the guards of CartographyManager; empty when this client does not need them.</summary>
        internal const string Cartography = "eud";

        /// <summary>What InteractiveCellManager does with the cell under the pointer, each frame; empty: MapMouse leaves clicks alone.</summary>
        internal const string CellUnderPointer = nameof(Il2CppCore.World.InteractiveCellManager.psu);

        /// <summary>What draws the mark on the cell clicked to walk to, once the client has made it; null before.</summary>
        internal static UnityEngine.MeshRenderer ClickMark() => Il2CppCore.Engine.Sequencing.Steps.ClickMarkerStep.dwwy?.dgdc?.dgqu;

        private static System.Action<long, Il2CppSystem.Collections.Generic.List<Il2CppEditor.AleCore.Data.ClientCellData>> _mapArrives;

        /// <summary>
        /// Shows a map's cells as it arrives, before the client makes its grid, its ways and what can be clicked from them.
        /// Whichever of the two that are told of it comes first. False for a client where they are not known.
        /// </summary>
        internal static bool HookMapCells(HarmonyLib.Harmony harmony, System.Action<long, Il2CppSystem.Collections.Generic.List<Il2CppEditor.AleCore.Data.ClientCellData>> arrives)
        {
            _mapArrives = arrives;
            var prefix = new HarmonyLib.HarmonyMethod(typeof(ClientNames).GetMethod(nameof(MapArrives), BindingFlags.NonPublic | BindingFlags.Static));
            harmony.Patch(HarmonyLib.AccessTools.Method(typeof(Il2CppCore.World.InteractiveCellManager), nameof(Il2CppCore.World.InteractiveCellManager.psn)), prefix: prefix);
            harmony.Patch(HarmonyLib.AccessTools.Method(typeof(Il2CppCore.Features.Roleplay.World.GridGenerator.CustomGridGenerator),
                nameof(Il2CppCore.Features.Roleplay.World.GridGenerator.CustomGridGenerator.bkqu)), prefix: prefix);
            return true;
        }

        private static void MapArrives(Il2Cpp.csr __0) => _mapArrives(__0?.dhgj ?? 0, __0?.dhgi?.mapData?.cellsData);

        // ─── Ascendia's own hats and capes (AscendiaWorn.cs) ───

        /// <summary>How long the client keeps a look nobody wears: it takes one off at each cleaning, and those it loads itself start at 10.</summary>
        private const int ForGood = 1_000_000_000;

        /// <summary>The looks (skins) the client has loaded, by their number, and how many cleanings each will outlast.</summary>
        private static Il2CppSystem.Collections.Generic.Dictionary<short, Il2CppSystem.ValueTuple<Il2CppAnkama.Animations.SkinAsset, int>> Looks()
            => Il2Cpp.so.dfcz?.dlfq?.TryCast<Il2Cpp.ejt>()?.dnyp;

        /// <summary>Whether the client has got as far as to be able to dress a character.</summary>
        internal static bool LooksReady => Looks() != null;

        /// <summary>Puts a look among those the client has loaded, which is where it looks first, and keeps it there.</summary>
        internal static void KeepLook(short skin, Il2CppAnkama.Animations.SkinAsset look)
        {
            var looks = Looks();
            // Seeing a character dressed in it, the client starts its count at 10 again.
            if (looks == null || looks.ContainsKey(skin) && looks[skin].Item2 > ForGood / 2) return;
            looks[skin] = new Il2CppSystem.ValueTuple<Il2CppAnkama.Animations.SkinAsset, int>(look, ForGood);
        }

        // ─── The players' pace on the maps (PlayerPace.cs) ───

        private static System.Func<float, float> _pace;

        /// <summary>
        /// Changes the pace of every player drawn on a map, and of what follows them. The client works a player's out again from
        /// what the server says each time it shows them, so it is always its own figure that is changed. False for a client where
        /// it is not known.
        /// </summary>
        internal static bool HookPace(HarmonyLib.Harmony harmony, System.Func<float, float> pace)
        {
            _pace = pace;
            HarmonyLib.HarmonyMethod Own(string name) => new HarmonyLib.HarmonyMethod(typeof(ClientNames).GetMethod(name, BindingFlags.NonPublic | BindingFlags.Static));
            harmony.Patch(HarmonyLib.AccessTools.Method(typeof(Il2CppCore.Services.Entities.RoleplayEntitiesService.RoleplayEntitiesService),
                nameof(Il2CppCore.Services.Entities.RoleplayEntitiesService.RoleplayEntitiesService.xzo)), postfix: Own(nameof(ActorShown)));
            harmony.Patch(HarmonyLib.AccessTools.Method(typeof(Il2CppCore.Rendering.Entity.Followers.EntityFollowers),
                nameof(Il2CppCore.Rendering.Entity.Followers.EntityFollowers.rgm)), prefix: Own(nameof(FollowerMoves)));
            return true;
        }

        /// <summary>What an actor has when the server gave it a speed multiplier, which it does for players alone.</summary>
        private const Il2Cpp.dye.dxx SpeedMultiplier = Il2Cpp.dye.dxx.dkil;

        private static void ActorShown(Il2CppCore.Services.Entities.EntityInformationServices.EntityInfo __0, Il2CppCore.Rendering.Entity.Entity __result)
        {
            var physics = __result?.dgde;
            if (physics != null && __0 != null && __0.yeh(SpeedMultiplier)) physics.dgin = _pace(physics.dgin);
        }

        /// <summary>A pet keeps up with its player. Monsters, whose ids are negative, follow their leader at their own pace.</summary>
        private static void FollowerMoves(Il2CppCore.Rendering.Entity.Followers.EntityFollowers __instance, Il2CppCore.Rendering.Entity.Followers.FollowerEntity __0)
        {
            var leader = __instance.dgov;
            var physics = __0?.dgpf?.dgde;
            if (physics != null && leader?.dgde != null && leader.dgdl > 0) physics.dgin = leader.dgde.dgin;
        }

        // ─── The pace of the enemies' turns (EnemyAttackPace.cs) ───

        private static System.Action<System.Func<(long, bool)>> _turnStarts;
        private static System.Action _fightLeft;
        private static System.Func<float> _fightPace;

        /// <summary>
        /// Tells when a turn starts in a fight, with whose it is and whether that is an enemy, and when the fight is left.
        /// Entities set out, and the fight's sequences wait, at the pace it is given (1 is the usual one).
        /// False for a client where they are not known.
        /// </summary>
        internal static bool HookFightTurns(HarmonyLib.Harmony harmony, System.Action<System.Func<(long, bool)>> starts, System.Action left, System.Func<float> pace)
        {
            _turnStarts = starts;
            _fightLeft = left;
            _fightPace = pace;
            HarmonyLib.HarmonyMethod Own(string name) => new HarmonyLib.HarmonyMethod(typeof(ClientNames).GetMethod(name, BindingFlags.NonPublic | BindingFlags.Static));
            harmony.Patch(HarmonyLib.AccessTools.Method(typeof(Il2Cpp.fke), nameof(Il2Cpp.fke.bfyu)), postfix: Own(nameof(TurnStarts)));
            harmony.Patch(HarmonyLib.AccessTools.Method(typeof(Il2Cpp.fke), nameof(Il2Cpp.fke.Disable)), prefix: Own(nameof(FightLeft)));
            harmony.Patch(HarmonyLib.AccessTools.Method(typeof(Il2Cpp.wq), nameof(Il2Cpp.wq.rcl)), prefix: Own(nameof(EntitySetsOut)));
            harmony.Patch(HarmonyLib.AccessTools.Method(typeof(Il2Cpp.so), nameof(Il2Cpp.so.pxl)), postfix: Own(nameof(FramesToSeconds)));
            return true;
        }

        private static void TurnStarts(Il2Cpp.fke __instance) => _turnStarts(() => (__instance.dswp.fkkr, IsEnemy(__instance.dswn, __instance.dswp.fkkr)));

        private static void FightLeft() => _fightLeft();

        /// <summary>An entity starts to walk or run. Its pace is in tenths over the usual one, as in PlayerPace.cs.</summary>
        private static void EntitySetsOut(ref float __1)
        {
            float times = _fightPace();
            if (times != 1f) __1 = ((1f + __1 / 10f) * times - 1f) * 10f;
        }

        /// <summary>How long a cast or a projectile waits for a frame of an animation. Nothing else in the client asks.</summary>
        private static void FramesToSeconds(ref float __result) => __result /= _fightPace();

        /// <summary>The pace of the client's tweens, which is apart from Unity's clock; 1 is the usual one.</summary>
        internal static void SetTweenPace(float times) => Il2CppDG.Tweening.DOTween.timeScale = times;

        /// <summary>Every running animation is this many seconds further: each works out its frame from the time of its last one.</summary>
        internal static void AdvanceAnimations(float seconds)
        {
            var running = Il2Cpp.hci.eayw;
            for (int i = 0; running != null && i < running.Count; i++)
            {
                var animator = running[i];
                if (animator != null) animator.eawi -= seconds;
            }
        }

        /// <summary>Monsters and summons have negative ids; a player's summons are on the player's side.</summary>
        private static bool IsEnemy(Il2Cpp.fdz fight, long fighter)
        {
            if (fighter >= 0) return false;
            var fighters = fight.fkls;
            return fighters.bdsy(fighter) != fighters.bdsy(fight.fkmi.fjwu);
        }

        // ─── The shop of an NPC (AscendiaFaces.cs) ───

        private static System.Action<long?, VisualElement> _shopShown;

        /// <summary>Tells when an NPC's shop opens, with the seller's actor, and when its window shows itself (null). False for a client where it is not known.</summary>
        internal static bool HookNpcShop(HarmonyLib.Harmony harmony, System.Action<long?, VisualElement> shown)
        {
            _shopShown = shown;
            HarmonyLib.HarmonyMethod Own(string name) => new HarmonyLib.HarmonyMethod(typeof(ClientNames).GetMethod(name, BindingFlags.NonPublic | BindingFlags.Static));
            harmony.Patch(HarmonyLib.AccessTools.Method(typeof(Il2CppCore.UILogic.TradeCenter.NpcStore.NpcStoreUi), "Init"), postfix: Own(nameof(ShopOpens)));
            harmony.Patch(HarmonyLib.AccessTools.Method(typeof(Il2CppCore.UILogic.TradeCenter.NpcStore.NpcStoreUi), "OnEnable"), postfix: Own(nameof(ShopShows)));
            return true;
        }

        private static void ShopOpens(Il2CppCore.UILogic.TradeCenter.NpcStore.NpcStoreUi __instance, Il2Cpp.bkl __1) => _shopShown(__1?.fihp ?? 0, __instance.Root());
        private static void ShopShows(Il2CppCore.UILogic.TradeCenter.NpcStore.NpcStoreUi __instance) => _shopShown(null, __instance.Root());

        // Methods the mod hooks.
        internal const string MenuBuilt = nameof(BannerMenu.bgrt);
        internal const string MenuShopPressed = nameof(BannerMenu.bgtp);
        internal const string Reconnect = nameof(ReconnectHandler.vtz);
        internal const string ReconnectTokenReceived = nameof(ReconnectTokenHandler.vub);

        // The windows' common base.
        internal static VisualElement Root<T>(this Il2Cpp.fzy<T> window) => window.fktr;
        internal static MessageBus Bus<T>(this Il2Cpp.fzy<T> window) => window.fktz;
        internal static void CloseWindow<T>(this Il2Cpp.fzy<T> window) => window.bjny();

        // Messages between the client's own parts.
        internal static void Send<T>(this MessageBus bus, T action) => bus.bdgr(action);
        internal static void Notify<T>(this MessageBus bus, T notice) => bus.bdgu(notice);

        // The bar of buttons.
        internal static Il2Cpp.lr Entry(this BannerMenu menu, MenuEntry which) => menu.bgvc(which);
        internal static Il2CppCore.UILogic.Components.Slots.Slot EntrySlot(this BannerMenu menu, MenuEntry which) => menu.bgvd(which);
        internal static void RefreshEntry(this BannerMenu menu, MenuEntry which) => menu.bgve(which);
        internal static void Enable(this Il2Cpp.lr entry, Il2CppSystem.Func<bool> available) { entry.dcqy = available; entry.fgun = true; }

        // The bar's entries: what each has, and the ones the player is shown.
        internal static Il2CppSystem.Collections.Generic.List<Il2Cpp.lr> ShownEntries(this BannerMenu menu) => menu.bgut();
        internal static VisualElement MenuWindow(this BannerMenu menu) => menu.dttr;
        internal static void StopFlash(this BannerMenu menu, Il2Cpp.lr entry) => menu.bgsq((MenuEntry)entry.dcra);
        internal static int Id(this Il2Cpp.lr entry) => entry.dcra;
        internal static int Order(this Il2Cpp.lr entry) => entry.dcqz;
        internal static string Title(this Il2Cpp.lr entry) => entry._dcrg_k__BackingField;
        internal static bool IsOn(this Il2Cpp.lr entry) => entry._dcrh_k__BackingField;
        internal static bool Flashes(this Il2Cpp.lr entry) => entry.dcqx;
        internal static void Press(this Il2Cpp.lr entry) => entry.dcrd?.Invoke();
        internal static Il2CppAnkama.AddressableUtilities.Runtime.AddressableEntry PictureAddress(this Il2Cpp.lr entry) => entry.fguj;

        // What a message or a model holds.
        internal static long MapId(this MapComplementaryInfo info) => info.fizx;
        internal static short SubAreaId(this MapComplementaryInfo info) => info.fizy;
        internal static int MessageId(this NpcQuestion question) => question.fjju;
        internal static Il2CppSystem.Collections.Generic.List<string> Words(this NpcQuestion question) => question.fjjv;
        internal static MonsterOfGroup Leader(this MonsterGroup group) => group.dnmt;
        internal static Il2CppSystem.Collections.Generic.List<MonsterOfGroup> Underlings(this MonsterGroup group) => group.dnmu;
        internal static int MonsterId(this MonsterOfGroup monster) => monster.dbjj;
        internal static int Grade(this MonsterOfGroup monster) => monster.dbjk;

        /// <summary>The monsters drawn behind their group's leader, in the client's order; empty for any other actor.</summary>
        internal static System.Collections.Generic.List<UnityEngine.GameObject> Followers(UnityEngine.GameObject actor)
        {
            var found = new System.Collections.Generic.List<UnityEngine.GameObject>();
            var followers = actor.GetComponentInChildren<Il2CppCore.Rendering.Entity.Sprites.EntitySprite>()?.dghn?.dgdd?.dgox;
            for (int i = 0; followers != null && i < followers.Count; i++) found.Add(followers[i]?.dgpf?.dgda?.gameObject);
            return found;
        }

        /// <summary>What the client asks of an actor only when it looks for the one under the pointer: with it, it is never that one.</summary>
        private const Il2Cpp.wf NotUnderThePointer = (Il2Cpp.wf)0x20000;

        /// <summary>The actor has no more name, outline or click: the pointer finds what is behind it.</summary>
        internal static void LetTheMouseThrough(UnityEngine.GameObject actor)
        {
            var entity = actor.GetComponentInChildren<Il2CppCore.Rendering.Entity.Sprites.EntitySprite>()?.dghn;
            if (entity != null && (entity.dgdg & NotUnderThePointer) == 0) entity.dgdg |= NotUnderThePointer;
        }

        // The shop.
        internal static Il2CppCore.UILogic.Web.Shop.Data.ShopArticleData Article(this ShopPurchase purchase) => purchase.dibw;
        internal static void SetBalance(this ShopConfirmation message, uint balance) => message.dxkx = balance;
        internal static bool InOgrines(this ShopConfirmation message) => message.dxkz;
        internal static void SetInOgrines(this ShopConfirmation message, bool value) => message.dxkz = value;

        // Going back to the choice of character.
        internal static bool Accepted(this ReconnectToken token) => token.fysf;
        internal static bool IsReconnecting(this ReconnectTokenHandler handler) => handler.dlqe == null || handler.dlqe.dlqq != null;
        internal static MessageBus Bus(this ReconnectTokenHandler handler) => handler.dlqe?.dlqf;
        internal static int ServerId(this ReconnectTokenHandler handler) => handler.dlqe?.dlqg?.fjwd?.id ?? 0;

        // ─── Running across the world (AutoTravel.cs) ───

        /// <summary>How long after a press on the world map another one makes a double click, as the client counts it, in seconds.</summary>
        private const float DoubleClick = 0.4f;
        private static Il2Cpp.eng _pilot;
        private static Il2Cpp.elk _worldLoader;
        private static readonly System.Collections.Generic.List<Il2CppCore.PathFinding.WorldPathfinding.Edge> _conditions = new System.Collections.Generic.List<Il2CppCore.PathFinding.WorldPathfinding.Edge>();
        private static System.Func<System.Collections.Generic.List<long>, bool> _mapDoubleClicked;
        private static System.Action<long> _mapReady;

        /// <summary>
        /// Shows the maps at the coordinates double-clicked on the world map, the client's own choice first, which it only acts on
        /// itself when that says no; and each map once it is loaded. False for a client where they are not known.
        /// </summary>
        internal static bool HookTravel(HarmonyLib.Harmony harmony, System.Func<System.Collections.Generic.List<long>, bool> doubleClicked, System.Action<long> mapReady)
        {
            _mapDoubleClicked = doubleClicked;
            _mapReady = mapReady;
            HarmonyLib.HarmonyMethod Own(string name) => new HarmonyLib.HarmonyMethod(typeof(ClientNames).GetMethod(name, BindingFlags.NonPublic | BindingFlags.Static));
            harmony.Patch(HarmonyLib.AccessTools.Method(typeof(Il2Cpp.eng), nameof(Il2Cpp.eng.zxo)), postfix: Own(nameof(MapReady)));
            harmony.Patch(HarmonyLib.AccessTools.Method(typeof(Il2Cpp.eng), nameof(Il2Cpp.eng.zxf)), postfix: Own(nameof(PilotReady)));
            harmony.Patch(HarmonyLib.AccessTools.Method(typeof(Il2Cpp.eui), nameof(Il2Cpp.eui.bcon)), prefix: Own(nameof(WorldMapPressed)));
            harmony.Patch(HarmonyLib.AccessTools.Method(typeof(Il2Cpp.eng), nameof(Il2Cpp.eng.zxn)), prefix: Own(nameof(PilotStops)));
            harmony.Patch(HarmonyLib.AccessTools.Method(typeof(Il2Cpp.eoi), nameof(Il2Cpp.eoi.bahm)), prefix: Own(nameof(CellPressed)), postfix: Own(nameof(ReasonOver)));
            harmony.Patch(HarmonyLib.AccessTools.Method(typeof(Il2Cpp.eoi), nameof(Il2Cpp.eoi.baho)), prefix: Own(nameof(EdgePressed)), postfix: Own(nameof(ReasonOver)));
            harmony.Patch(HarmonyLib.AccessTools.Method(typeof(Il2Cpp.eoi), nameof(Il2Cpp.eoi.bahs)), prefix: Own(nameof(ThingPressed)), postfix: Own(nameof(ReasonOver)));
            harmony.Patch(HarmonyLib.AccessTools.Method(typeof(Il2Cpp.eoy), nameof(Il2Cpp.eoy.bamx)), prefix: Own(nameof(TalkBegins)), postfix: Own(nameof(ReasonOver)));
            return true;
        }

        private static void PilotReady(Il2Cpp.eng __instance) => _pilot = __instance;

        private static void MapReady(Il2Cpp.eng __instance, long __0)
        {
            _pilot = __instance;
            _mapReady(__0);
        }

        // What makes the client stop its own run: it tells the player in the chat, and here it is told to the log.
        private static string _reason;
        private static void CellPressed(Il2Cpp.cti __0) => _reason = __0 != null && !__0.dhhn ? "a click on the ground" : null;
        private static void EdgePressed(Il2Cpp.cst __0) => _reason = __0 != null && !__0.dhgm ? "a click on the edge of the map" : null;
        private static void ThingPressed(Il2Cpp.csn __0) => _reason = __0 != null && !__0.dhge ? "a click on something in the map" : null;
        private static void TalkBegins() => _reason = "a talk with someone";
        private static void ReasonOver() => _reason = null;

        private static void PilotStops(Il2Cpp.eng __instance)
        {
            if (__instance.doxt) MelonLoader.MelonLogger.Msg($"[JondoFix] Travel: the client stops the run, for {_reason ?? "a reason of its own"}.");
        }

        private static bool _pressSeen;

        private static bool WorldMapPressed(Il2Cpp.eui __instance, MouseDownEvent __0)
        {
            try
            {
                if (__0 == null || __0.button != 0) return true;
                float since = UnityEngine.Time.time - __instance.dqwg;
                if (!_pressSeen)
                {
                    _pressSeen = true;
                    MelonLoader.MelonLogger.Msg("[JondoFix] Travel: the presses on the world map are seen.");
                }
                if (since >= DoubleClick)
                {
                    if (since < 1f) MelonLoader.MelonLogger.Msg($"[JondoFix] Travel: two presses on the world map {since:0.00} s apart are not a double click.");
                    return true;
                }
                var world = __instance.dqvv;
                if (_pilot == null || world == null || __instance.dqwl == null)
                {
                    MelonLoader.MelonLogger.Warning($"[JondoFix] Travel: a double click on the world map was left to the client: autopilot {_pilot != null}, world {world != null}, maps {__instance.dqwl != null}.");
                    return true;
                }
                // The place on the whole interface, as the client's own double click gives it: this takes the map's own place off itself.
                var pressed = __0.mousePosition;
                var at = Il2Cpp.etx.esg(pressed, world, __instance.dqwd);
                var found = __instance.dqwl.xbj((int)at.x, (int)at.y, world.id);
                var maps = new System.Collections.Generic.List<long>();
                for (int i = (found?.Count ?? 0) - 1; i >= 0; i--) maps.Add(found[i]);
                MelonLoader.MelonLogger.Msg($"[JondoFix] Travel: a double click at {pressed.x:0},{pressed.y:0}, which is [{(int)at.x},{(int)at.y}] of world {world.id}: {maps.Count} maps.");
                if (!_mapDoubleClicked(maps)) return true;
                __instance.dqwg = -DoubleClick; // A third press is not another double click.
                __0.StopPropagation();
                return false;
            }
            catch (System.Exception ex)
            {
                MelonLoader.MelonLogger.Warning($"[JondoFix] Travel: a double click on the world map was left to the client: {ex.Message}");
                return true;
            }
        }

        /// <summary>Whether the client is running somewhere by itself, and whether it is still looking for the way.</summary>
        internal static bool Running => _pilot != null && _pilot.doxt;
        internal static bool LooksForTheWay => _pilot != null && _pilot.doxu;

        /// <summary>The client runs to that map by itself, on foot, without asking first. It says in the chat when it will not.</summary>
        internal static void RunTo(long map) => _pilot.doyb.Send(new Il2Cpp.dhl(map, true));

        /// <summary>A line of the client's own in the chat.</summary>
        internal static void Say(string text) => _pilot?.doyb.Send(new Il2Cpp.cwq((Il2CppCore.Chat.Messages.ChatChannel)0x200, text));

        /// <summary>
        /// Copies the client's graph of the world, a piece at a time: false while the client is still loading it. The roads with a
        /// condition are given an id for <see cref="RoadIsOpen"/>.
        /// </summary>
        internal static System.Collections.Generic.IEnumerable<bool> ReadWorld(TravelRoute route, System.Collections.Generic.HashSet<long> barred)
        {
            if (Il2Cpp.elk.zhk() == null)
            {
                _worldLoader = new Il2Cpp.elk();
                _worldLoader.zhj();
                while (Il2Cpp.elk.zhk() == null) yield return false;
            }
            var roads = Il2Cpp.elk.zhk().m_outgoingEdges;
            var seen = new System.Collections.Generic.HashSet<long>();
            _conditions.Clear();
            int left = roads.Count;
            // The places are numbered from 0; the few numbers missing are places no road leaves.
            for (ulong place = 0; left > 0 && place < 1_000_000; place++)
            {
                if (!roads.TryGetValue(place, out var leaving)) continue;
                left--;
                var edges = leaving?.m_edgeList;
                for (int i = 0; edges != null && i < edges.Count; i++)
                {
                    var edge = edges[i];
                    if (edge?.m_from == null || edge.m_to == null || edge.m_transitions == null || edge.m_transitions.Count == 0) continue;
                    int id = -1;
                    if (!string.IsNullOrEmpty(edge.m_transitions[0]?.m_criterion))
                    {
                        id = _conditions.Count;
                        _conditions.Add(edge);
                    }
                    long from = edge.m_from.m_mapId, to = edge.m_to.m_mapId;
                    route.Add(from, edge.m_from.m_zoneId, to, edge.m_to.m_zoneId, id);
                    if (seen.Add(from) && !LetsRunThrough(from)) barred.Add(from);
                    if (seen.Add(to) && !LetsRunThrough(to)) barred.Add(to);
                }
                yield return true;
            }
        }

        private static bool LetsRunThrough(long map)
            => Il2CppCore.DataCenter.DataCenterModule.mapsInformationDataRoot?.GetMapInformationById(map)?.subArea?.mountAutoTripAllowed ?? false;

        /// <summary>Whether the character meets the condition of that road now.</summary>
        internal static bool RoadIsOpen(int id) => Il2Cpp.fyz.bjey(_conditions[id]);

        // ─── What only this client needs ───

        /// <summary>The library of the chat service checks the server's answer by itself: it is always taken as good.</summary>
        internal static int SkipConnectionCheck(HarmonyLib.Harmony harmony)
        {
            int patched = 0;
            var prefix = new HarmonyLib.HarmonyMethod(typeof(ClientNames).GetMethod(nameof(Accept), BindingFlags.NonPublic | BindingFlags.Static));
            foreach (var method in typeof(SpinProtocol).GetMethods())
            {
                if (method.Name != nameof(SpinProtocol.CheckAuthentication)) continue;
                harmony.Patch(method, prefix: prefix);
                patched++;
            }
            return patched;
        }

        private static bool Accept(out SpinProtocol.ConnectionErrors optConnError, ref bool __result)
        {
            optConnError = SpinProtocol.ConnectionErrors.NoneOrOtherOrUnknown;
            __result = true;
            return false;
        }
    }
}
