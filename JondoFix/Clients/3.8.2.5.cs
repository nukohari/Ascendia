// The names of the client 3.8.2.5.
//
// The client's own classes come with scrambled names that change with every version. This folder has one
// file per client with the same list of names, and it is the only place of the mod where the scrambled
// ones are written: JondoFix.csproj compiles the file of the client it is built for. See «The client mod» in docs/protocol-targets.md.
global using AddressableIcons = Il2Cpp.sf;
global using ChangeCharacterAction = Il2Cpp.cye;
global using MapComplementaryInfo = Il2Cpp.cde;
global using MenuEntry = Il2CppCore.Services.UI.MainMenu.BannerMenu.gdz;
global using MessageBus = Il2Cpp.fpd;
global using MonsterGroup = Il2Cpp.eyc;
global using MonsterOfGroup = Il2Cpp.fh;
global using NoticeAction = Il2Cpp.bfx;
global using NpcQuestion = Il2Cpp.ckk;
global using ReconnectHandler = Il2Cpp.esk;
global using ReconnectToken = Il2Cpp.ksv;
global using ReconnectTokenHandler = Il2Cpp.esk;
global using RefreshOgrinesAction = Il2Cpp.dlh;
global using ShopConfirmation = Il2Cpp.cru;
global using ShopConfirmationReceiver = Il2Cpp.gpe;
global using ShopPurchase = Il2Cpp.dky;
global using WebService = Il2Cpp.eno;

using Il2CppCore.Services.UI.MainMenu;
using UnityEngine.UIElements;

namespace JondoFix
{
    internal static class ClientNames
    {
        internal const string Version = "3.8.2.5";

        /// <summary>The shop's place in the bar of buttons.</summary>
        internal const int ShopEntry = 10;

        /// <summary>How the scene names an actor: this, whatever it is, and its id after the last <see cref="BeforeActorId"/>.</summary>
        internal const string ActorPrefix = "Entity ";
        internal const char BeforeActorId = ' ';

        /// <summary>The map's manager, for the guards of CartographyManager; empty when this client does not need them.</summary>
        internal const string Cartography = "";

        /// <summary>What InteractiveCellManager does with the cell under the pointer; empty: MapMouse leaves clicks alone.</summary>
        internal const string CellUnderPointer = "";

        /// <summary>What draws the mark on the cell clicked to walk to: not looked for in this client.</summary>
        internal static UnityEngine.MeshRenderer ClickMark() => null;

        /// <summary>Not known in this client: it keeps every cell of its own map.</summary>
        internal static bool HookMapCells(HarmonyLib.Harmony harmony, System.Action<long, Il2CppSystem.Collections.Generic.List<Il2CppEditor.AleCore.Data.ClientCellData>> arrives) => false;

        // Ascendia's own hats and capes: where this client keeps the looks it has loaded is not known.
        internal static bool LooksReady => false;
        internal static void KeepLook(short skin, Il2CppAnkama.Animations.SkinAsset look) { }

        // Running across the world: this client's own autopilot already takes the zaaps, and is left alone.
        internal static bool HookTravel(HarmonyLib.Harmony harmony, System.Func<System.Collections.Generic.List<long>, bool> doubleClicked, System.Action<long> mapReady) => false;
        internal static bool Running => false;
        internal static bool LooksForTheWay => false;
        internal static void RunTo(long map) { }
        internal static void Say(string text) { }
        internal static System.Collections.Generic.IEnumerable<bool> ReadWorld(TravelRoute route, System.Collections.Generic.HashSet<long> barred) { yield break; }
        internal static bool RoadIsOpen(int id) => false;

        /// <summary>Where this client keeps a player's pace is not known yet: it stays the usual one.</summary>
        internal static bool HookPace(HarmonyLib.Harmony harmony, System.Func<float, float> pace) => false;

        /// <summary>How this client plays a fight's sequences is not known yet: enemies attack at the usual pace.</summary>
        internal static bool HookFightTurns(HarmonyLib.Harmony harmony, System.Action<System.Func<(long, bool)>> starts, System.Action left, System.Func<float> pace) => false;
        internal static void SetTweenPace(float times) { }
        internal static void AdvanceAnimations(float seconds) { }

        /// <summary>The window of an NPC's shop is not known yet in this client: its portrait stays the client's own.</summary>
        internal static bool HookNpcShop(HarmonyLib.Harmony harmony, System.Action<long?, VisualElement> shown) => false;

        // Methods the mod hooks.
        internal const string MenuBuilt = nameof(BannerMenu.bjwr);
        internal const string MenuShopPressed = nameof(BannerMenu.bjyn);
        internal const string Reconnect = nameof(ReconnectHandler.yqk);
        internal const string ReconnectTokenReceived = nameof(ReconnectTokenHandler.yqn);

        // The windows' common base.
        internal static VisualElement Root<T>(this Il2Cpp.gqx<T> window) => window.foyf;
        internal static MessageBus Bus<T>(this Il2Cpp.gqx<T> window) => window.foyo;
        internal static void CloseWindow<T>(this Il2Cpp.gqx<T> window) => window.bmnh();

        // Messages between the client's own parts.
        internal static void Send<T>(this MessageBus bus, T action) => bus.bgcf(action);
        internal static void Notify<T>(this MessageBus bus, T notice) => bus.bgci(notice);

        // The bar of buttons.
        internal static Il2Cpp.lr Entry(this BannerMenu menu, MenuEntry which) => menu.bkaa(which);
        internal static Il2CppCore.UILogic.Components.Slots.Slot EntrySlot(this BannerMenu menu, MenuEntry which) => menu.bkab(which);
        internal static void RefreshEntry(this BannerMenu menu, MenuEntry which) => menu.bkac(which);
        internal static void Enable(this Il2Cpp.lr entry, Il2CppSystem.Func<bool> available) { entry.dfdy = available; entry.fkuk = true; }

        // The bar's entries are not known for this client: its own menu stays where it is.
        internal static Il2CppSystem.Collections.Generic.List<Il2Cpp.lr> ShownEntries(this BannerMenu menu) => null;
        internal static VisualElement MenuWindow(this BannerMenu menu) => null;
        internal static void StopFlash(this BannerMenu menu, Il2Cpp.lr entry) { }
        internal static int Id(this Il2Cpp.lr entry) => 0;
        internal static int Order(this Il2Cpp.lr entry) => 0;
        internal static string Title(this Il2Cpp.lr entry) => "";
        internal static bool IsOn(this Il2Cpp.lr entry) => false;
        internal static bool Flashes(this Il2Cpp.lr entry) => false;
        internal static void Press(this Il2Cpp.lr entry) { }
        internal static Il2CppAnkama.AddressableUtilities.Runtime.AddressableEntry PictureAddress(this Il2Cpp.lr entry) => null;

        // What a message or a model holds.
        internal static long MapId(this MapComplementaryInfo info) => info.fmzc;
        internal static short SubAreaId(this MapComplementaryInfo info) => info.fmzd;
        internal static int MessageId(this NpcQuestion question) => question.fnjt;
        internal static Il2CppSystem.Collections.Generic.List<string> Words(this NpcQuestion question) => question.fnju;
        internal static MonsterOfGroup Leader(this MonsterGroup group) => group.dsuq;
        internal static Il2CppSystem.Collections.Generic.List<MonsterOfGroup> Underlings(this MonsterGroup group) => group.dsur;
        internal static int MonsterId(this MonsterOfGroup monster) => monster.ddvr;
        internal static int Grade(this MonsterOfGroup monster) => monster.ddvs;

        /// <summary>The monsters drawn behind their group's leader: where this client keeps them is not known yet.</summary>
        internal static System.Collections.Generic.List<UnityEngine.GameObject> Followers(UnityEngine.GameObject actor)
            => new System.Collections.Generic.List<UnityEngine.GameObject>();

        /// <summary>Not known in this client: the pointer still finds the actor, which has no name and no action.</summary>
        internal static void LetTheMouseThrough(UnityEngine.GameObject actor) { }

        // The shop.
        internal static Il2CppCore.UILogic.Web.Shop.Data.ShopArticleData Article(this ShopPurchase purchase) => purchase.dkjv;
        internal static void SetBalance(this ShopConfirmation message, uint balance) => message.ects = balance;
        internal static bool InOgrines(this ShopConfirmation message) => message.ectu;
        internal static void SetInOgrines(this ShopConfirmation message, bool value) => message.ectu = value;

        // Going back to the choice of character.
        internal static bool Accepted(this ReconnectToken token) => token.gczw;
        internal static bool IsReconnecting(this ReconnectTokenHandler handler) => handler.dqya != null;
        internal static MessageBus Bus(this ReconnectTokenHandler handler) => handler.dqxq;
        internal static int ServerId(this ReconnectTokenHandler handler) => handler.dqxr?.foat?.id ?? 0;

        // ─── What only this client needs ───

        /// <summary>This client's library takes the server's word for it: there is nothing to skip.</summary>
        internal static int SkipConnectionCheck(HarmonyLib.Harmony harmony) => 0;
    }
}
