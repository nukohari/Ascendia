using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Il2CppCore.DataCenter.Metadata.Item;
using MelonLoader;
using UnityEngine;
using UnityEngine.UIElements;

namespace JondoFix
{
    /// <summary>
    /// The Ascended Forge's window: a button for the Ascended Dofus and one for the gear on the left. On the right either every
    /// Dofus with what it takes; or one of them, with what the character has of it and what it gives at each rank; or the gear the character wears, where a piece and the
    /// shards of a rarity are chosen and the piece is shown as it would be.
    /// </summary>
    /// <remarks>
    /// The server says all of it and does all of it (<c>ascendia/forge</c>). It opens from the menu, from the "Recipe"
    /// that a right click on an Ascended Dofus offers (AscendiaItemMenu.cs), and when Dorrin calls for it: the server counts the calls in what the menu asks for (<c>ascendia/hud</c>).
    /// </remarks>
    internal static partial class AscendiaHud
    {
        private const string TheForge = "forge", Gear = "gear", EveryDofus = "dofus";
        private const float ForgeWide = 1000f, ForgeHigh = 744f, ForgeListWide = 286f, ForgeAgain = 4f, ForgeAbout = ForgeWide - 48f - ForgeListWide - 16f;
        /// <summary>How soon after a talk the menu is asked again, and for how long: Dorrin may have called for the forge.</summary>
        private const float Hurried = 0.35f, HurryFor = 2.5f;
        private static readonly Color Short = new Color(1f, 0.62f, 0.54f), Shaded = new Color(0.59f, 0.65f, 1f, 0.07f);
        private static readonly string[] Ranks = { "I", "II", "III", "IV", "V", "VI", "VII", "VIII", "IX", "X" };

        /// <summary>The server's last answer, whole, and as it was written, to know when it changed.</summary>
        private static JsonElement? _forge;
        private static string _forgeText = "", _forgeSaid = "", _forgeDrawn = "", _forgeOn = "", _forgeRarity = "", _forgeConfirm = "";
        private static bool _forgeAsking, _forgeDoing, _forgeDone, _forgeWasOpen;
        private static int _forgeRank, _forgeCalls = -1, _forgeTurn;
        private static long _forgePiece;
        private static float _forgeAskedAt, _forgeConfirmedAt, _hurryUntil;
        private static VisualElement _forgeRows, _forgeCard;

        /// <summary>The client's talk window closed.</summary>
        internal static void TalkEnded() => _hurryUntil = Time.realtimeSinceStartup + HurryFor;

        /// <summary>What the menu's answer says of the forge.</summary>
        private static void ForgeCalled(int calls, string what)
        {
            bool called = _forgeCalls >= 0 && calls > _forgeCalls;
            _forgeCalls = calls;
            if (!called || _state == null || !_state.ForgeOn) return;
            _hurryUntil = 0f;
            ShowForge(what);
        }

        /// <summary>The recipe that makes an item, or null: for what is not made in the forge, or while the forge is off.</summary>
        internal static string RecipeOf(int item) => _state != null && _state.ForgeOn && _state.ForgeMakes.TryGetValue(item, out string recipe) ? recipe : null;

        /// <summary>Opens the window on a recipe, from the next frame on: what asks for it is the client's own menu, which is closing.</summary>
        internal static void ShowRecipe(string recipe) => ToUnity.Enqueue(() => { if (InWorld) ShowForge(recipe); });

        private static void ShowForge(string what)
        {
            var window = Windows[TheForge];
            if (!window.IsOpen && !window.Open()) return;
            OpenForge(what);
            if (Shown) Place();
        }

        /// <param name="what">The recipe to show, or the gear; empty to leave it to the server.</param>
        private static void OpenForge(string what)
        {
            _forgeOn = what;
            _forgeRows = _forgeCard = null;
            _forge = null;
            _forgeText = _forgeSaid = _forgeDrawn = _forgeConfirm = "";
            _forgeRank = 0;
            _forgePiece = 0;
            _forgeDoing = false;
            _forgeTurn++;
            _forgeWasOpen = true;
            DrawForge();
            AskForge("open");
        }

        private static void TickForge()
        {
            if (!Windows[TheForge].IsOpen)
            {
                if (!_forgeWasOpen) return;
                _forgeWasOpen = false;
                _forgeTurn++;
                AskForge("leave");
                return;
            }
            if (_forgeConfirm.Length > 0 && Time.realtimeSinceStartup - _forgeConfirmedAt > ConfirmFor)
            {
                _forgeConfirm = "";
                DrawForge();
            }
            if (!_forgeAsking && !_forgeDoing && Time.realtimeSinceStartup - _forgeAskedAt >= ForgeAgain) AskForge("");
        }

        /// <param name="what">What to do with what is chosen, or nothing to only look.</param>
        private static void AskForge(string what)
        {
            bool does = what == "craft" || what == "ascend";
            // One press, one piece: the next waits for the server's answer.
            if (does && _forgeDoing) return;
            _forgeAsking = true;
            _forgeDoing |= does;
            _forgeAskedAt = Time.realtimeSinceStartup;
            _forgeConfirm = "";
            // Each time it opens is a turn of its own, and an answer from an earlier one is not for this one.
            int turn = _forgeTurn;
            long piece = _forgePiece;
            var request = new Dictionary<string, object> { ["token"] = MonsterGroupTooltip.Token, ["do"] = what, ["recipe"] = _forgeOn, ["piece"] = piece, ["rarity"] = _forgeRarity };
            Task.Run(async () =>
            {
                var (code, body) = await AdminItemsUi.PostAsync("ascendia/forge", request);
                JsonElement? answer = null;
                try
                {
                    if (code == 200) using (var doc = JsonDocument.Parse(body)) answer = doc.RootElement.Clone();
                }
                catch (Exception ex) { ToUnity.Enqueue(() => MelonLogger.Warning($"[JondoFix] Forge: {ex.Message}")); }
                ToUnity.Enqueue(() =>
                {
                    if (turn != _forgeTurn || what == "leave") return;
                    _forgeAsking = false;
                    if (does) _forgeDoing = false;
                    if (answer == null)
                    {
                        _forgeDone = false;
                        _forgeSaid = code == 409 ? "Try again in a moment." : "The server did not answer. Try again.";
                        DrawForge();
                        return;
                    }
                    var all = answer.Value;
                    if (does)
                    {
                        _forgeSaid = all.GetProperty("said").GetString() ?? "";
                        _forgeDone = all.GetProperty("done").GetBoolean();
                        // The quest's box goes on at once.
                        if (_forgeDone) _hurryUntil = Time.realtimeSinceStartup + HurryFor;
                    }
                    // Another piece was picked meanwhile: its own answer is on its way, but for what was done.
                    if (piece != _forgePiece && !does) return;
                    _forge = answer;
                    _forgeText = body;
                    if (_forgeOn.Length == 0) _forgeOn = all.GetProperty("chosen").GetString() ?? "";
                    if (!Known(all, _forgeOn)) _forgeOn = Known(all, EveryDofus) ? EveryDofus : Gear;
                    // Ascended or taken off: it can't be chosen any more.
                    if (_forgePiece != 0 && !PiecesOf(all).Any(p => p.GetProperty("uid").GetInt64() == _forgePiece)) _forgePiece = 0;
                    DrawForge();
                });
            });
        }

        private static bool Known(JsonElement all, string what)
            => what == Gear ? all.GetProperty(Gear).ValueKind == JsonValueKind.Object : what == EveryDofus ? all.GetProperty("recipes").GetArrayLength() > 0 : all.GetProperty("recipes").EnumerateArray().Any(r => r.GetProperty("id").GetString() == what);

        private static List<JsonElement> PiecesOf(JsonElement all)
            => all.GetProperty(Gear).ValueKind == JsonValueKind.Object ? all.GetProperty(Gear).GetProperty("pieces").EnumerateArray().ToList() : new List<JsonElement>();

        // ─── Drawing ────────────────────────────────────────────────────────────────────

        private static void DrawForge()
        {
            var window = Windows[TheForge];
            if (!window.IsOpen) return;
            Ground(window.Body, TheForge);
            if (_forge == null)
            {
                window.Body.Clear();
                Write(window.Body, _forgeSaid.Length > 0 ? _forgeSaid : "One moment...", 20f, Faint);
                return;
            }
            // Drawn again only when something changed: what is replaced while it is pressed loses the click.
            string now = string.Join("|", AscendiaArt.Version, AskedFor(TheForge), _forgeOn, _forgeRank, _forgePiece, _forgeRarity, _forgeConfirm, _forgeDoing, _forgeSaid, _forgeDone, _forgeText);
            if (now == _forgeDrawn) return;
            _forgeDrawn = now;

            var all = _forge.Value;
            if (_forgeRows == null) LayOutForge(window.Body);
            _forgeRows.Clear();
            var recipes = all.GetProperty("recipes").EnumerateArray().ToList();
            if (recipes.Count > 0)
            {
                int ready = recipes.Count(r => r.GetProperty("ready").GetBoolean());
                var row = ForgeRow(EveryDofus, "Dofus", ready > 0 ? $"{ready} ready to craft" : $"See all {recipes.Count} recipes", ready > 0 ? Good : Faint, _forgeOn != Gear);
                row.Insert(0, ItemPicture(recipes[0].GetProperty("item").GetInt32(), 46f));
            }
            var gear = all.GetProperty(Gear);
            if (gear.ValueKind == JsonValueKind.Object)
            {
                var icon = DungeonIcon(ForgeRow(Gear, "Ascended gear", "Make a worn piece stronger", Faint, _forgeOn == Gear), TheForge, 46f, 0f);
                icon.SendToBack();
            }

            _forgeCard.Clear();
            if (_forgeOn == Gear) DrawGear(_forgeCard, gear);
            else if (_forgeOn == EveryDofus) DrawEveryDofus(_forgeCard, recipes);
            else DrawRecipe(_forgeCard, recipes.First(r => r.GetProperty("id").GetString() == _forgeOn));
        }

        private static void LayOutForge(VisualElement into)
        {
            into.Clear();
            var halves = AdminItemsUi.Row();
            halves.style.flexGrow = new StyleFloat(1f);
            halves.style.alignItems = new StyleEnum<Align>(Align.Stretch);
            halves.style.minHeight = new StyleLength(0f);
            into.Add(halves);
            var well = new VisualElement();
            well.style.width = new StyleLength(ForgeListWide);
            well.style.flexShrink = new StyleFloat(0f);
            well.style.marginRight = new StyleLength(16f);
            well.style.paddingLeft = well.style.paddingRight = well.style.paddingTop = well.style.paddingBottom = new StyleLength(9f);
            AscendiaArt.Back(well, "panel", Dark);
            halves.Add(well);
            var list = new ScrollView(ScrollViewMode.Vertical);
            list.style.flexGrow = new StyleFloat(1f);
            list.style.flexBasis = new StyleLength(0f);
            well.Add(list);
            _forgeRows = new VisualElement();
            list.Add(_forgeRows);
            _forgeCard = new VisualElement();
            _forgeCard.style.width = new StyleLength(ForgeAbout);
            _forgeCard.style.flexShrink = new StyleFloat(0f);
            halves.Add(_forgeCard);
        }

        /// <param name="on">Whether it is what is shown, or what is shown belongs to it.</param>
        private static VisualElement ForgeRow(string id, string name, string status, Color colour, bool on)
        {
            var row = Box(_forgeRows, 62f);
            row.style.marginBottom = new StyleLength(5f);
            var words = new VisualElement();
            words.pickingMode = PickingMode.Ignore;
            words.style.flexGrow = new StyleFloat(1f);
            words.style.flexBasis = new StyleLength(0f);
            words.style.minWidth = new StyleLength(0f);
            words.style.marginLeft = new StyleLength(10f);
            Cut(Line(words, name, 16f, Color.white, true));
            Cut(Line(words, status, 13f, colour));
            row.Add(words);
            Light(row, on ? "row_current" : "row", on ? Chosen : Tile, on ? "row_current" : "row_hover", on ? Chosen : TileLit);
            // From one Dofus the button leads back to them all.
            if (id != _forgeOn) OnPress(row, () => Turn(id));
            return row;
        }

        /// <summary>Shows another page of the window.</summary>
        private static void Turn(string to)
        {
            if (_forgeDoing) return;
            _forgeOn = to;
            _forgeRank = 0;
            _forgeSaid = _forgeConfirm = "";
            DrawForge();
        }

        private static void Heading(VisualElement into, string text, float above)
        {
            var line = Line(into, text, 17f, Color.white, true);
            line.style.marginTop = new StyleLength(above);
            line.style.marginBottom = new StyleLength(6f);
        }

        /// <summary>A picture beside a name in large letters and a line under it.</summary>
        private static void ForgeHead(VisualElement into, VisualElement picture, float height, string name, string about)
        {
            var head = AdminItemsUi.Row();
            head.style.height = new StyleLength(height);
            head.style.flexShrink = new StyleFloat(0f);
            head.style.alignItems = new StyleEnum<Align>(Align.Center);
            into.Add(head);
            head.Add(picture);
            var words = new VisualElement();
            words.style.marginLeft = new StyleLength(16f);
            words.style.flexGrow = new StyleFloat(1f);
            words.style.flexBasis = new StyleLength(0f);
            words.style.minWidth = new StyleLength(0f);
            Cut(Line(words, name, 25f, Color.white, true));
            Line(words, about, 15f, Faint);
            head.Add(words);
        }

        /// <summary>The one button, at the bottom of the window, and what there is to say about it.</summary>
        private static void ForgeFoot(VisualElement into, string text, bool can, string note, Color colour, bool asked, Action press)
        {
            var space = new VisualElement();
            space.style.flexGrow = new StyleFloat(1f);
            into.Add(space);
            var button = Press(_forgeDoing ? "One moment..." : text, can && !_forgeDoing, press);
            button.style.height = new StyleLength(46f);
            button.style.marginRight = new StyleLength(0f);
            if (asked && can) Ring(button, 0f);
            into.Add(button);
            // What came of the last press stays until something else is chosen.
            if (_forgeSaid.Length > 0) (note, colour) = (_forgeSaid, _forgeDone ? Good : Short);
            Cut(Centred(into, note, 14f, colour));
        }

        // ─── Every Dofus ────────────────────────────────────────────────────────────────

        /// <summary>Every Dofus the forge makes, the ones made already too, each with what it takes. A press shows the whole recipe.</summary>
        private static void DrawEveryDofus(VisualElement into, List<JsonElement> recipes)
        {
            Heading(into, "Every Dofus you can craft", 0f);
            var well = Well(into);
            well.style.marginTop = new StyleLength(0f);
            well.style.flexGrow = new StyleFloat(1f);
            var list = new ScrollView(ScrollViewMode.Vertical);
            list.style.flexGrow = new StyleFloat(1f);
            list.style.flexBasis = new StyleLength(0f);
            well.Add(list);
            foreach (var recipe in recipes)
            {
                string id = recipe.GetProperty("id").GetString(), status = recipe.GetProperty("status").GetString();
                int item = recipe.GetProperty("item").GetInt32();
                // A server from before the list does not say it.
                bool made = recipe.TryGetProperty("made", out var had) && had.GetBoolean();
                var row = Box(list.contentContainer, 104f);
                row.style.marginBottom = new StyleLength(6f);
                row.Add(ItemPicture(item, 76f));
                var words = new VisualElement();
                words.pickingMode = PickingMode.Ignore;
                words.style.flexGrow = new StyleFloat(1f);
                words.style.flexBasis = new StyleLength(0f);
                words.style.minWidth = new StyleLength(0f);
                words.style.marginLeft = new StyleLength(10f);
                Cut(Line(words, recipe.GetProperty("name").GetString(), 18f, Color.white, true));
                Line(words, $"Level {DataOf(item)?.level ?? 0}", 14f, Faint);
                Cut(Line(words, status, 14f, recipe.GetProperty("ready").GetBoolean() ? Good : made ? Faint : Gold));
                row.Add(words);
                var needs = recipe.GetProperty("needs").EnumerateArray().ToList();
                // Four stand at their ease; more of them stand closer.
                float wide = Math.Min(86f, 344f / Math.Max(1, needs.Count)), picture = Math.Min(48f, wide - 6f);
                foreach (var need in needs)
                {
                    int held = need.GetProperty("held").GetInt32(), count = need.GetProperty("count").GetInt32();
                    var one = new VisualElement();
                    one.pickingMode = PickingMode.Ignore;
                    one.style.width = new StyleLength(wide);
                    one.style.flexShrink = new StyleFloat(0f);
                    one.style.alignItems = new StyleEnum<Align>(Align.Center);
                    one.Add(ItemPicture(need.GetProperty("item").GetInt32(), picture));
                    Centred(one, made ? Number(count) : $"{Number(held)} / {Number(count)}", 13f, made ? Faint : held >= count ? Good : Short, true);
                    row.Add(one);
                }
                Light(row, "row", Tile, "row_hover", TileLit);
                OnPress(row, () => Turn(id));
            }
            Centred(into, "Click a Dofus to see what it gives and to craft it.", 14f, Faint).style.marginTop = new StyleLength(8f);
        }

        // ─── A Dofus ────────────────────────────────────────────────────────────────────

        private static void DrawRecipe(VisualElement into, JsonElement recipe)
        {
            ForgeHead(into, ItemPicture(recipe.GetProperty("item").GetInt32(), 108f), 116f, recipe.GetProperty("name").GetString(), recipe.GetProperty("about").GetString());
            Divider(into);

            Heading(into, "What it needs", 0f);
            var needs = Well(into);
            needs.style.marginTop = new StyleLength(0f);
            int nth = 0;
            foreach (var need in recipe.GetProperty("needs").EnumerateArray())
            {
                int held = need.GetProperty("held").GetInt32(), count = need.GetProperty("count").GetInt32();
                var row = Box(needs, 50f);
                row.style.paddingRight = new StyleLength(10f);
                if (nth++ % 2 == 0) row.style.backgroundColor = new StyleColor(Shaded);
                row.Add(ItemPicture(need.GetProperty("item").GetInt32(), 42f));
                var words = new VisualElement();
                words.style.marginLeft = new StyleLength(12f);
                words.style.flexGrow = new StyleFloat(1f);
                Line(words, need.GetProperty("name").GetString(), 16f, Color.white);
                string from = need.GetProperty("from").GetString() ?? "";
                if (from.Length > 0) Line(words, from, 13f, Faint);
                row.Add(words);
                Line(row, $"{Number(held)} / {Number(count)}", 17f, held >= count ? Good : Short, true);
            }

            Heading(into, "What you get", 12f);
            var ranks = recipe.GetProperty("ranks").EnumerateArray().ToList();
            _forgeRank = Math.Min(_forgeRank, ranks.Count - 1);
            if (ranks.Count > 1)
            {
                var chips = AdminItemsUi.Row();
                chips.style.flexShrink = new StyleFloat(0f);
                chips.style.marginBottom = new StyleLength(7f);
                into.Add(chips);
                for (int i = 0; i < ranks.Count; i++)
                {
                    int rank = i;
                    bool on = i == _forgeRank;
                    var chip = new VisualElement();
                    chip.style.flexGrow = new StyleFloat(1f);
                    chip.style.flexBasis = new StyleLength(0f);
                    chip.style.height = new StyleLength(30f);
                    chip.style.marginRight = new StyleLength(i < ranks.Count - 1 ? 6f : 0f);
                    chip.style.justifyContent = new StyleEnum<Justify>(Justify.Center);
                    Framed(chip, Deep, on ? Gold : Edge, 6f);
                    Centred(chip, $"Rank {(i < Ranks.Length ? Ranks[i] : (i + 1).ToString(CultureInfo.InvariantCulture))}", 14f, on ? Gold : Faint, on);
                    chips.Add(chip);
                    if (on) continue;
                    Light(chip, "", Deep, "", AchievementTile);
                    OnPress(chip, () =>
                    {
                        _forgeRank = rank;
                        DrawForge();
                    });
                }
            }
            var gives = ranks[_forgeRank].GetProperty("gives").EnumerateArray().Select(g => (g.GetProperty("name").GetString(), g.GetProperty("value").GetString())).ToList();
            var table = Well(into);
            table.style.marginTop = new StyleLength(0f);
            foreach (var (cell, i) in Columns(table, gives.Count))
            {
                Fill(cell, gives[i].Item1, Faint);
                Line(cell, gives[i].Item2, 15f, Good, true);
            }

            var cost = ranks[_forgeRank].GetProperty("cost").EnumerateArray().Select(c => $"{Number(c.GetProperty("count").GetInt32())} {Capital(c.GetProperty("id").GetString())}").ToList();
            bool can = recipe.GetProperty("can").GetBoolean();
            ForgeFoot(into, "Craft", can, cost.Count > 0 ? $"Raising it to this rank costs {string.Join(", ", cost)} shards." : recipe.GetProperty("note").GetString(), Faint,
                AskedFor(TheForge), () => AskForge("craft"));
        }

        private static string Capital(string word) => string.IsNullOrEmpty(word) ? "" : char.ToUpperInvariant(word[0]) + word.Substring(1);

        /// <summary>So many cells in two columns, read from left to right.</summary>
        private static IEnumerable<(VisualElement Cell, int Nth)> Columns(VisualElement into, int count)
        {
            VisualElement row = null;
            for (int i = 0; i < count; i++)
            {
                if (i % 2 == 0)
                {
                    row = AdminItemsUi.Row();
                    row.style.height = new StyleLength(24f);
                    row.style.flexShrink = new StyleFloat(0f);
                    into.Add(row);
                }
                var cell = AdminItemsUi.Row();
                cell.style.width = new StyleLength((ForgeAbout - 16f - 24f) / 2f);
                cell.style.marginLeft = new StyleLength(i % 2 == 0 ? 4f : 20f);
                cell.style.flexShrink = new StyleFloat(1f);
                cell.style.alignItems = new StyleEnum<Align>(Align.Center);
                row.Add(cell);
                yield return (cell, i);
            }
        }

        /// <summary>Words that take what room the figures beside them leave.</summary>
        private static void Fill(VisualElement cell, string text, Color colour)
        {
            var words = new VisualElement();
            words.pickingMode = PickingMode.Ignore;
            words.style.flexGrow = new StyleFloat(1f);
            words.style.flexBasis = new StyleLength(0f);
            words.style.minWidth = new StyleLength(0f);
            Cut(Line(words, text, 15f, colour));
            cell.Add(words);
        }

        // ─── Gear ───────────────────────────────────────────────────────────────────────

        private static void DrawGear(VisualElement into, JsonElement gear)
        {
            var pieces = gear.GetProperty("pieces").EnumerateArray().ToList();
            var tiers = gear.GetProperty("tiers").EnumerateArray().ToList();
            string note = gear.GetProperty("note").GetString() ?? "";

            Heading(into, "Choose a piece you are wearing", 0f);
            var well = Well(into);
            well.style.marginTop = new StyleLength(0f);
            well.style.height = new StyleLength(72f);
            if (pieces.Count == 0)
            {
                Words(well, "Put on the piece you want to ascend. Dofus, pets and pieces that are Ascended already can't be.", 15f, Faint, ForgeAbout - 30f);
                ForgeFoot(into, "Ascend", false, note, Gold, false, () => { });
                return;
            }
            // There are nine places for gear, and they fit in one line.
            var row = AdminItemsUi.Row();
            well.Add(row);
            foreach (var piece in pieces) row.Add(Piece(piece));

            var chosen = pieces.FirstOrDefault(p => p.GetProperty("uid").GetInt64() == _forgePiece);
            if (chosen.ValueKind != JsonValueKind.Object)
            {
                ForgeFoot(into, "Ascend", false, note.Length > 0 ? note : "Choose the piece to make stronger. " + gear.GetProperty("rules").GetString(), note.Length > 0 ? Gold : Faint, false, () => { });
                return;
            }
            int item = chosen.GetProperty("item").GetInt32();
            var data = DataOf(item);
            ForgeHead(into, ItemPicture(item, 64f), 80f, data?.name ?? "", $"Level {data?.level ?? 0}.");

            Heading(into, "Choose the shards", 0f);
            var row2 = AdminItemsUi.Row();
            row2.style.flexShrink = new StyleFloat(0f);
            into.Add(row2);
            if (tiers.All(t => t.GetProperty("id").GetString() != _forgeRarity))
                // The best that can be paid, or the first to look at.
                _forgeRarity = (tiers.LastOrDefault(Affordable) is { ValueKind: JsonValueKind.Object } best ? best : tiers[0]).GetProperty("id").GetString();
            for (int i = 0; i < tiers.Count; i++) row2.Add(Tier(tiers[i], i == tiers.Count - 1));

            int at = tiers.FindIndex(t => t.GetProperty("id").GetString() == _forgeRarity);
            var tier = tiers[at];
            Heading(into, "What it becomes", 12f);
            var table = Well(into);
            table.style.marginTop = new StyleLength(0f);
            var about = gear.GetProperty("piece");
            bool told = about.ValueKind == JsonValueKind.Object && about.GetProperty("uid").GetInt64() == _forgePiece;
            if (!told) Line(table, "One moment...", 15f, Faint);
            else
            {
                var lines = about.GetProperty("lines").EnumerateArray().ToList();
                // A piece has a dozen lines at most in the game; should one have more, they scroll.
                var figures = new ScrollView(ScrollViewMode.Vertical);
                figures.style.height = new StyleLength(24f * Math.Min(6, (lines.Count + 1) / 2));
                figures.style.flexShrink = new StyleFloat(0f);
                table.Add(figures);
                foreach (var (cell, i) in Columns(figures.contentContainer, lines.Count))
                {
                    string now = lines[i].GetProperty("now").GetString();
                    var then = lines[i].GetProperty("then");
                    string after = then.GetArrayLength() > at ? then[at].GetString() : now;
                    Fill(cell, lines[i].GetProperty("name").GetString(), Color.white);
                    Line(cell, now, 15f, Faint);
                    bool grows = after != now;
                    if (grows) Line(cell, ">", 14f, Faint).style.marginLeft = new StyleLength(8f);
                    var figure = Line(cell, grows ? after : "stays", grows ? 15f : 13f, grows ? Good : Off, grows);
                    figure.style.minWidth = new StyleLength(42f);
                    figure.style.marginLeft = new StyleLength(6f);
                    figure.style.alignItems = new StyleEnum<Align>(Align.FlexEnd);
                }
            }

            int cost = tier.GetProperty("cost").GetInt32(), held = tier.GetProperty("held").GetInt32();
            string shards = $"{tier.GetProperty("name").GetString()} Ascension Shards";
            bool can = told && held >= cost && note.Length == 0;
            string asks = $"{_forgePiece} {_forgeRarity}";
            ForgeFoot(into, _forgeConfirm == asks ? "Sure? Press again" : "Ascend", can,
                note.Length > 0 ? note : held < cost ? $"You need {Number(cost - held)} more {shards}." : $"Uses {Number(cost)} {shards}. A piece is ascended only once.",
                note.Length > 0 ? Gold : Faint, false, () =>
                {
                    // It can't be undone, and the shards took a while to gather.
                    if (_forgeConfirm == asks) { AskForge("ascend"); DrawForge(); return; }
                    _forgeConfirm = asks;
                    _forgeSaid = "";
                    _forgeConfirmedAt = Time.realtimeSinceStartup;
                    DrawForge();
                });
        }

        private static bool Affordable(JsonElement tier) => tier.GetProperty("held").GetInt32() >= tier.GetProperty("cost").GetInt32();

        /// <summary>A piece of gear to choose.</summary>
        private static VisualElement Piece(JsonElement piece)
        {
            long uid = piece.GetProperty("uid").GetInt64();
            bool on = uid == _forgePiece;
            var place = new VisualElement();
            place.style.width = place.style.height = new StyleLength(54f);
            place.style.flexShrink = new StyleFloat(0f);
            place.style.marginRight = new StyleLength(6f);
            place.style.alignItems = new StyleEnum<Align>(Align.Center);
            place.style.justifyContent = new StyleEnum<Justify>(Justify.Center);
            Round(place, 5f);
            Light(place, on ? "slot_chosen" : "slot", on ? Chosen : Tile, "slot_chosen", TileLit);
            place.Add(ItemPicture(piece.GetProperty("item").GetInt32(), 44f));
            if (!on) OnPress(place, () =>
            {
                if (_forgeDoing) return;
                _forgePiece = uid;
                _forgeSaid = _forgeConfirm = "";
                AskForge("");
                DrawForge();
            });
            return place;
        }

        /// <summary>The shards of a rarity to choose: how much more they give, and how many of them there are.</summary>
        private static VisualElement Tier(JsonElement tier, bool last)
        {
            string id = tier.GetProperty("id").GetString();
            bool on = id == _forgeRarity, can = Affordable(tier);
            var card = new VisualElement();
            card.style.flexGrow = new StyleFloat(1f);
            card.style.flexBasis = new StyleLength(0f);
            card.style.height = new StyleLength(92f);
            card.style.marginRight = new StyleLength(last ? 0f : 8f);
            card.style.paddingTop = new StyleLength(6f);
            card.style.alignItems = new StyleEnum<Align>(Align.Center);
            Round(card, 6f);
            Light(card, on ? "slot_chosen" : "slot", on ? Chosen : Tile, "slot_chosen", TileLit);
            var picture = Picture(card, 36f);
            AscendiaArt.Back(picture, "shard_" + id, Color.clear);
            Centred(card, $"+{tier.GetProperty("percent").GetInt32()}%", 16f, Color.white, true);
            Centred(card, $"{Number(tier.GetProperty("held").GetInt32())} / {Number(tier.GetProperty("cost").GetInt32())}", 13f, can ? Good : Short);
            if (!can && !on) card.style.opacity = new StyleFloat(0.6f);
            if (!on) OnPress(card, () =>
            {
                if (_forgeDoing) return;
                _forgeRarity = id;
                _forgeSaid = _forgeConfirm = "";
                DrawForge();
            });
            return card;
        }

        // ─── Items ──────────────────────────────────────────────────────────────────────

        private static ItemData DataOf(int item)
        {
            try { return ItemData.GetItemById(item); }
            catch { return null; }
        }

        /// <summary>An item's picture: Ascendia's own, with the boss on a card, or the client's.</summary>
        private static VisualElement ItemPicture(int item, float size)
        {
            string own = AscendiaItems.PictureOf(item);
            if (own != null)
            {
                var picture = new VisualElement();
                picture.pickingMode = PickingMode.Ignore;
                picture.style.width = picture.style.height = new StyleLength(size);
                picture.style.flexShrink = new StyleFloat(0f);
                var card = AscendiaItems.CardOf(item);
                if (card != null) picture.style.backgroundImage = new StyleBackground(card);
                else AscendiaArt.Back(picture, own, Color.clear);
                return picture;
            }
            var icon = MonsterGroupTooltip.ItemIcon(DataOf(item)?.iconId ?? 0, size);
            Bare(icon);
            return icon;
        }
    }
}
