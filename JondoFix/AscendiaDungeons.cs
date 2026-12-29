using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Il2CppCore.UILogic.Components.Figma;
using MelonLoader;
using UnityEngine;
using UnityEngine.UIElements;

namespace JondoFix
{
    /// <summary>
    /// The dungeon window: every dungeon of the game by level on the left, found by its name, its boss or its place, and the
    /// chosen one on the right, with a button that takes the character to its door.
    /// </summary>
    /// <remarks>
    /// The list, the words and the trip are the server's (<c>ascendia/dungeons</c>). It is asked for when the window opens and
    /// when the button is pressed; the search and the filters only hide lines of it. The favorites are kept on this computer.
    /// </remarks>
    internal static partial class AscendiaHud
    {
        private const string Dungeons = "dungeons";
        private const float DungeonsWide = 1124f, DungeonsHigh = 790f, ListWide = 430f, Portrait = 44f, HallHigh = 202f;
        private static readonly (string Name, int From, int To)[] Bands =
            { ("All", 0, int.MaxValue), ("1-50", 0, 50), ("51-100", 51, 100), ("101-150", 101, 150), ("151-200", 151, int.MaxValue) };
        private static readonly Color Edge = new Color(0.06f, 0.42f, 0.47f), Deep = new Color(0f, 0.09f, 0.153f), Raised = new Color(0.012f, 0.122f, 0.192f),
                                      AchievementTile = new Color(0.03f, 0.18f, 0.267f), Open = new Color(0.56f, 0.89f, 0.42f), Shut = new Color(0.36f, 0.385f, 0.55f);

        private sealed class DungeonRow
        {
            public int Id, Level, Stars, Portrait, Key;
            public string Name, Bosses, Place, Door, Keeper, Search;
            public bool Open;
            public double Percent;
            public List<(int Id, int Points, bool Had)> Achievements;
            public Mechanics Mechanics;
            public VisualElement Line, Star;
        }

        /// <summary>The boss's special rules a run can still leave out, and whether this character may.</summary>
        private sealed class Mechanics
        {
            public List<string> Left;
            public bool Unlocked, Off, Mine;
            public string Note;
        }

        private static readonly List<(string Name, int Players, int Experience, int Drops)> DungeonGroups = new List<(string, int, int, int)>();
        private static readonly List<DungeonRow> DungeonRows = new List<DungeonRow>();
        private static VisualElement _favoriteButton, _filterRows, _dungeonCount, _dungeonCard, _dungeonHint;
        private static TextInput _dungeonSearch;
        private static ScrollView _dungeonList;
        private static HashSet<int> _favorites;
        private static string _dungeonsText = "", _dungeonsSaid = "", _dungeonTyped = "";
        private static int _band, _dungeonFor, _dungeonChosen, _dungeonTogether;
        private static bool _dungeonsAsking, _dungeonGoing, _dungeonsToLevel, _onlyFavorites, _onlyOpen, _filtering;

        private static void OpenDungeons()
        {
            LoadFavorites();
            var body = Windows[Dungeons].Body;
            Ground(body, Dungeons);
            body.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
            DungeonRows.Clear();
            _dungeonsText = _dungeonsSaid = _dungeonTyped = "";
            _band = 0;
            _onlyFavorites = _onlyOpen = _filtering = false;
            _dungeonsToLevel = true;

            var left = new VisualElement();
            left.style.width = new StyleLength(ListWide);
            left.style.flexShrink = new StyleFloat(0f);
            left.style.marginRight = new StyleLength(16f);
            body.Add(left);

            var top = AdminItemsUi.Row();
            top.style.flexShrink = new StyleFloat(0f);
            top.style.alignItems = new StyleEnum<Align>(Align.Center);
            top.style.marginBottom = new StyleLength(10f);
            left.Add(top);
            _dungeonSearch = new TextInput();
            _dungeonSearch.placeholderText = "Search";
            _dungeonSearch.style.flexGrow = new StyleFloat(1f);
            _dungeonSearch.style.flexShrink = new StyleFloat(1f);
            _dungeonSearch.style.flexBasis = new StyleLength(0f);
            _dungeonSearch.style.marginRight = new StyleLength(8f);
            top.Add(_dungeonSearch);
            _favoriteButton = new VisualElement();
            _favoriteButton.style.flexShrink = new StyleFloat(0f);
            top.Add(_favoriteButton);
            top.Add(DungeonPress("", "dungeon_filter", false, () =>
            {
                _filtering = !_filtering;
                DrawFilters();
            }));
            _filterRows = new VisualElement();
            _filterRows.style.flexShrink = new StyleFloat(0f);
            left.Add(_filterRows);

            _dungeonList = new ScrollView(ScrollViewMode.Vertical);
            _dungeonList.style.flexGrow = new StyleFloat(1f);
            _dungeonList.style.flexBasis = new StyleLength(0f);
            // Without it the list would push the window's bottom down instead of scrolling.
            _dungeonList.style.minHeight = new StyleLength(0f);
            left.Add(_dungeonList);
            _dungeonCount = new VisualElement();
            _dungeonCount.style.flexShrink = new StyleFloat(0f);
            _dungeonCount.style.height = new StyleLength(24f);
            _dungeonCount.style.justifyContent = new StyleEnum<Justify>(Justify.FlexEnd);
            left.Add(_dungeonCount);

            _dungeonCard = new VisualElement();
            _dungeonCard.style.flexGrow = new StyleFloat(1f);
            _dungeonCard.style.flexBasis = new StyleLength(0f);
            _dungeonCard.style.minWidth = new StyleLength(0f);
            _dungeonCard.style.overflow = new StyleEnum<Overflow>(Overflow.Hidden);
            Framed(_dungeonCard, Deep, Edge, 8f);
            body.Add(_dungeonCard);

            DrawFilters();
            Sift();
            AskDungeons(0);
        }

        private static void TickDungeons()
        {
            if (!Windows[Dungeons].IsOpen || _dungeonSearch == null) return;
            string typed = AdminItemsUi.Fold((_dungeonSearch.text ?? "").Trim());
            if (typed != _dungeonTyped)
            {
                _dungeonTyped = typed;
                Sifted();
            }
            // Opened at the character's own level, once the lines have their places.
            if (!_dungeonsToLevel || DungeonRows.Count == 0 || !(DungeonRows[DungeonRows.Count - 1].Line.layout.y > 0f)) return;
            _dungeonsToLevel = false;
            var chosen = DungeonRows.FirstOrDefault(r => r.Id == _dungeonChosen);
            if (chosen != null) _dungeonList.scrollOffset = new Vector2(0f, chosen.Line.layout.y);
        }

        /// <param name="go">The dungeon to go to the door of, or 0 to only list them.</param>
        /// <param name="mechanics">The dungeon whose boss mechanics to turn off or on, or 0.</param>
        private static void AskDungeons(int go, int mechanics = 0, bool off = false)
        {
            if (_dungeonGoing || (go == 0 && mechanics == 0 && _dungeonsAsking)) return;
            _dungeonsAsking = true;
            _dungeonGoing = go != 0;
            var request = new Dictionary<string, object> { ["token"] = MonsterGroupTooltip.Token, ["go"] = go, ["mechanics"] = mechanics, ["off"] = off ? 1 : 0 };
            Task.Run(async () =>
            {
                var (code, body) = await AdminItemsUi.PostAsync("ascendia/dungeons", request);
                ToUnity.Enqueue(() =>
                {
                    _dungeonsAsking = false;
                    if (go != 0) _dungeonGoing = false;
                    var window = Windows[Dungeons];
                    if (!window.IsOpen) return;
                    try
                    {
                        if (code != 200) _dungeonsSaid = code == 409 ? "Try again in a moment." : "The server did not answer. Try again.";
                        else
                        {
                            using var doc = JsonDocument.Parse(body);
                            var root = doc.RootElement;
                            if (root.GetProperty("gone").GetBoolean())
                            {
                                window.Close();
                                Place();
                                return;
                            }
                            _dungeonsSaid = root.GetProperty("said").GetString() ?? "";
                            _dungeonFor = root.GetProperty("level").GetInt32();
                            _dungeonTogether = root.GetProperty("together").GetInt32();
                            string list = root.GetProperty("dungeons").GetRawText() + root.GetProperty("groups").GetRawText() + _dungeonTogether;
                            if (list != _dungeonsText)
                            {
                                _dungeonsText = list;
                                DungeonGroups.Clear();
                                foreach (var g in root.GetProperty("groups").EnumerateArray())
                                    DungeonGroups.Add((g.GetProperty("name").GetString() ?? "", g.GetProperty("players").GetInt32(), g.GetProperty("experience").GetInt32(), g.GetProperty("drops").GetInt32()));
                                DrawDungeons(root.GetProperty("dungeons"));
                                DrawChosen();
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        _dungeonsSaid = "The list could not be read.";
                        MelonLogger.Warning($"[JondoFix] Dungeons: {ex.Message}");
                    }
                    Sift();
                    Hint();
                });
            });
        }

        // ─── The list ───────────────────────────────────────────────────────────────────

        private static void DrawFavoriteButton()
        {
            _favoriteButton.Clear();
            _favoriteButton.Add(DungeonPress($"Favorites ({DungeonRows.Count(r => _favorites.Contains(r.Id))})", "dungeon_star", _onlyFavorites, () =>
            {
                _onlyFavorites = !_onlyFavorites;
                Sifted();
            }));
        }

        private static void DrawFilters()
        {
            _filterRows.Clear();
            if (!_filtering) return;
            var levels = AdminItemsUi.Row();
            levels.style.marginBottom = new StyleLength(8f);
            _filterRows.Add(levels);
            for (int i = 0; i < Bands.Length; i++)
            {
                int band = i;
                levels.Add(DungeonPress(Bands[i].Name, null, i == _band, () =>
                {
                    _band = band;
                    DrawFilters();
                    Sifted();
                }));
            }
            var second = AdminItemsUi.Row();
            second.style.marginBottom = new StyleLength(10f);
            _filterRows.Add(second);
            second.Add(DungeonPress("Only those I can enter now", "dungeon_key", _onlyOpen, () =>
            {
                _onlyOpen = !_onlyOpen;
                DrawFilters();
                Sifted();
            }));
        }

        /// <summary>A button with a picture before its words, darker while what it turns on is on.</summary>
        private static VisualElement DungeonPress(string text, string picture, bool on, Action press)
        {
            var button = AdminItemsUi.Row();
            button.style.height = new StyleLength(34f);
            button.style.flexShrink = new StyleFloat(0f);
            button.style.alignItems = new StyleEnum<Align>(Align.Center);
            button.style.paddingLeft = button.style.paddingRight = new StyleLength(10f);
            button.style.marginRight = new StyleLength(text.Length > 0 ? 7f : 0f);
            if (on) Light(button, "card_chosen", Chosen, "card_chosen", Chosen);
            else Light(button, "button", new Color(0.42f, 0.33f, 0.14f, 1f), "button_hover", new Color(0.56f, 0.44f, 0.18f, 1f));
            if (picture != null) DungeonIcon(button, picture, 17f, text.Length > 0 ? 6f : 0f);
            if (text.Length > 0) Line(button, text, 14f, Color.white, true);
            OnPress(button, press);
            return button;
        }

        private static void DrawDungeons(JsonElement dungeons)
        {
            var at = _dungeonList.scrollOffset;
            DungeonRows.Clear();
            _dungeonList.Clear();
            foreach (var one in dungeons.EnumerateArray())
            {
                string Text(string name) => one.GetProperty(name).GetString() ?? "";
                int Whole(string name) => one.GetProperty(name).GetInt32();
                string area = Text("area");
                var row = new DungeonRow
                {
                    Id = Whole("id"), Level = Whole("level"), Stars = Whole("stars"), Portrait = Whole("portrait"), Key = Whole("key"), Percent = one.GetProperty("percent").GetDouble(),
                    Name = Text("name"), Bosses = Text("bosses"), Place = $"{area} [{Whole("x")},{Whole("y")}]", Door = Text("door"), Keeper = Text("keeper"), Open = one.GetProperty("open").GetBoolean(),
                    Achievements = one.GetProperty("achievements").EnumerateArray().Select(a => (a.GetProperty("id").GetInt32(), a.GetProperty("points").GetInt32(), a.GetProperty("had").GetBoolean())).ToList(),
                    Mechanics = ReadMechanics(one),
                };
                row.Search = AdminItemsUi.Fold($"{row.Name} {row.Bosses} {area}");
                DungeonRows.Add(row);
            }
            if (DungeonRows.All(r => r.Id != _dungeonChosen) && DungeonRows.Count > 0)
                _dungeonChosen = (DungeonRows.FirstOrDefault(r => r.Level >= _dungeonFor) ?? DungeonRows[DungeonRows.Count - 1]).Id;
            foreach (var row in DungeonRows) DrawDungeonRow(row);
            _dungeonList.scrollOffset = at;
        }

        /// <summary>Null for a dungeon with nothing of the kind, and from a server that does not know of them.</summary>
        private static Mechanics ReadMechanics(JsonElement dungeon)
        {
            if (!dungeon.TryGetProperty("mechanics", out var it) || it.ValueKind != JsonValueKind.Object) return null;
            return new Mechanics
            {
                Left = it.GetProperty("left").EnumerateArray().Select(m => m.GetString() ?? "").ToList(), Note = it.GetProperty("note").GetString() ?? "",
                Unlocked = it.GetProperty("unlocked").GetBoolean(), Off = it.GetProperty("off").GetBoolean(), Mine = it.GetProperty("mine").GetBoolean(),
            };
        }

        private static void DrawDungeonRow(DungeonRow row)
        {
            var line = Box(_dungeonList, 56f);
            line.style.marginBottom = new StyleLength(5f);
            line.style.marginRight = new StyleLength(4f);
            line.style.paddingLeft = new StyleLength(0f);
            row.Line = line;
            LightRow(row);

            // The star is beside what chooses the dungeon, not in it: a press on it is not one on the line too.
            var choose = AdminItemsUi.Row();
            choose.style.alignItems = new StyleEnum<Align>(Align.Center);
            choose.style.flexGrow = new StyleFloat(1f);
            choose.style.flexBasis = new StyleLength(0f);
            choose.style.minWidth = new StyleLength(0f);
            choose.style.height = new StyleLength(56f);
            choose.style.paddingLeft = new StyleLength(10f);
            line.Add(choose);
            BossPicture(choose, row.Portrait, Portrait).style.marginRight = new StyleLength(10f);
            var words = new VisualElement();
            words.pickingMode = PickingMode.Ignore;
            words.style.flexGrow = new StyleFloat(1f);
            words.style.flexBasis = new StyleLength(0f);
            words.style.minWidth = new StyleLength(0f);
            Cut(Line(words, row.Name, 16f, Color.white, true));
            Line(words, $"Level {row.Level.ToString(CultureInfo.InvariantCulture)}", 13f, Faint);
            choose.Add(words);
            var dot = new VisualElement();
            dot.pickingMode = PickingMode.Ignore;
            dot.style.width = dot.style.height = new StyleLength(9f);
            dot.style.flexShrink = new StyleFloat(0f);
            dot.style.marginLeft = new StyleLength(8f);
            dot.style.backgroundColor = new StyleColor(row.Open ? Open : Shut);
            Round(dot, 4.5f);
            choose.Add(dot);
            OnPress(choose, () => Choose(row));

            var star = new VisualElement();
            star.style.width = new StyleLength(46f);
            star.style.height = new StyleLength(56f);
            star.style.flexShrink = new StyleFloat(0f);
            star.style.alignItems = new StyleEnum<Align>(Align.Center);
            star.style.justifyContent = new StyleEnum<Justify>(Justify.Center);
            line.Add(star);
            row.Star = DungeonIcon(star, _favorites.Contains(row.Id) ? "dungeon_star" : "dungeon_star_empty", 23f, 0f);
            OnPress(star, () =>
            {
                if (!_favorites.Remove(row.Id)) _favorites.Add(row.Id);
                SaveFavorites();
                AscendiaArt.Back(row.Star, _favorites.Contains(row.Id) ? "dungeon_star" : "dungeon_star_empty", Color.clear);
                Sift();
            });
        }

        private static void LightRow(DungeonRow row)
        {
            if (row.Id == _dungeonChosen) Light(row.Line, "row_current", Chosen, "row_current", Chosen);
            else Light(row.Line, "row", Tile, "row_hover", TileLit);
        }

        private static void Choose(DungeonRow row)
        {
            if (_dungeonGoing || row.Id == _dungeonChosen) return;
            var before = DungeonRows.FirstOrDefault(r => r.Id == _dungeonChosen);
            _dungeonChosen = row.Id;
            if (before != null) LightRow(before);
            LightRow(row);
            _dungeonsSaid = "";
            DrawChosen();
        }

        /// <summary>What to show was changed by hand: from the top.</summary>
        private static void Sifted()
        {
            _dungeonsToLevel = false;
            Sift();
            _dungeonList.scrollOffset = Vector2.zero;
        }

        /// <summary>Shows the lines that fit what is typed and the filters.</summary>
        private static void Sift()
        {
            string[] words = _dungeonTyped.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            int shown = 0;
            foreach (var row in DungeonRows)
            {
                bool fits = row.Level >= Bands[_band].From && row.Level <= Bands[_band].To && (!_onlyFavorites || _favorites.Contains(row.Id)) && (!_onlyOpen || row.Open)
                            && words.All(w => row.Search.Contains(w));
                row.Line.style.display = new StyleEnum<DisplayStyle>(fits ? DisplayStyle.Flex : DisplayStyle.None);
                if (fits) shown++;
            }
            DrawFavoriteButton();
            _dungeonCount.Clear();
            Centred(_dungeonCount, DungeonRows.Count == 0 ? (_dungeonsSaid.Length > 0 ? _dungeonsSaid : "One moment...") : shown == 1 ? "1 dungeon"
                : shown == 0 && _onlyFavorites && _favorites.Count == 0 ? "Press a star to keep a dungeon here" : $"{shown} dungeons", 14f, Faint);
        }

        // ─── The chosen one ─────────────────────────────────────────────────────────────

        private static void DrawChosen()
        {
            _dungeonCard.Clear();
            _dungeonHint = null;
            var row = DungeonRows.FirstOrDefault(r => r.Id == _dungeonChosen);
            if (row == null) return;

            var hall = new VisualElement();
            hall.style.height = new StyleLength(HallHigh);
            hall.style.flexShrink = new StyleFloat(0f);
            AscendiaArt.Back(hall, "dungeon_hall", Raised);
            _dungeonCard.Add(hall);
            // Where the picture has its circle and had its stars, whatever size it is shown at.
            BossPicture(Within(hall, 14.7f, 46.9f), row.Portrait, 68f);
            if (row.Stars > 0)
            {
                var stars = Within(hall, 66.9f, 10f);
                for (int i = 0; i < 5; i++) DungeonIcon(stars, i < row.Stars ? "dungeon_star" : "dungeon_star_none", 19f, i < 4 ? 6f : 0f);
            }
            Centred(Within(hall, 80f, 17f), row.Name, 22f, Color.white, true);

            var into = new VisualElement();
            into.style.flexGrow = new StyleFloat(1f);
            into.style.flexBasis = new StyleLength(0f);
            into.style.minHeight = new StyleLength(0f);
            into.style.paddingLeft = into.style.paddingRight = new StyleLength(16f);
            into.style.paddingTop = new StyleLength(10f);
            into.style.paddingBottom = new StyleLength(8f);
            _dungeonCard.Add(into);

            var facts = AdminItemsUi.Row();
            facts.style.height = new StyleLength(54f);
            facts.style.flexShrink = new StyleFloat(0f);
            facts.style.marginBottom = new StyleLength(9f);
            Framed(facts, Raised, Edge, 6f);
            into.Add(facts);
            Fact(facts, "dungeon_level", "Level", row.Level.ToString(CultureInfo.InvariantCulture), 0.5f, false);
            Fact(facts, "dungeon_place", "Entrance", row.Place, 1f, row.Keeper.Length > 0);
            if (row.Keeper.Length > 0) Fact(facts, "dungeon_keeper", "Guardian", row.Keeper, 1f, false);

            var key = AdminItemsUi.Row();
            key.style.height = new StyleLength(46f);
            key.style.flexShrink = new StyleFloat(0f);
            key.style.alignItems = new StyleEnum<Align>(Align.Center);
            key.style.paddingLeft = key.style.paddingRight = new StyleLength(12f);
            key.style.marginBottom = new StyleLength(9f);
            Framed(key, row.Open ? new Color(0.09f, 0.15f, 0.12f) : Raised, row.Open ? new Color(0.365f, 0.643f, 0.278f) : Edge, 6f);
            into.Add(key);
            DungeonIcon(key, "dungeon_key", 23f, 10f);
            Line(key, row.Door, 15f, row.Open ? Good : Color.white, true).style.marginRight = new StyleLength(14f);
            string named = KeyName(row.Key);
            if (named.Length > 0 && row.Percent > 0) named += $" - {row.Percent.ToString("0.##", CultureInfo.InvariantCulture)}% from its monsters";
            var about = new VisualElement();
            about.pickingMode = PickingMode.Ignore;
            about.style.flexGrow = new StyleFloat(1f);
            about.style.flexBasis = new StyleLength(0f);
            about.style.minWidth = new StyleLength(0f);
            var aboutLine = Line(about, named, 13f, Faint);
            Cut(aboutLine);
            aboutLine.style.alignItems = new StyleEnum<Align>(Align.FlexEnd);
            key.Add(about);

            DrawMechanics(into, row);
            DrawAchievements(into, row);
            DrawGroups(into);

            var go = new VisualElement();
            go.style.height = new StyleLength(46f);
            go.style.flexShrink = new StyleFloat(0f);
            go.style.justifyContent = new StyleEnum<Justify>(Justify.Center);
            Light(go, "button", new Color(0.42f, 0.33f, 0.14f, 1f), "button_hover", new Color(0.56f, 0.44f, 0.18f, 1f));
            Centred(go, "Go to the entrance", 17f, Color.white, true);
            OnPress(go, () =>
            {
                if (_dungeonGoing) return;
                AskDungeons(row.Id);
                _dungeonsSaid = $"To {row.Name}...";
                Hint();
            });
            into.Add(go);
            _dungeonHint = new VisualElement();
            _dungeonHint.style.height = new StyleLength(26f);
            _dungeonHint.style.flexShrink = new StyleFloat(0f);
            _dungeonHint.style.justifyContent = new StyleEnum<Justify>(Justify.FlexEnd);
            into.Add(_dungeonHint);
            Hint();
        }

        /// <summary>A strip across the hall, its top and height in hundredths of it, with what it holds in the middle.</summary>
        private static VisualElement Within(VisualElement hall, float top, float high)
        {
            var strip = AdminItemsUi.Row();
            strip.pickingMode = PickingMode.Ignore;
            strip.style.position = new StyleEnum<Position>(Position.Absolute);
            strip.style.left = strip.style.right = new StyleLength(0f);
            strip.style.top = new StyleLength(new Length(top, LengthUnit.Percent));
            strip.style.height = new StyleLength(new Length(high, LengthUnit.Percent));
            strip.style.alignItems = new StyleEnum<Align>(Align.Center);
            strip.style.justifyContent = new StyleEnum<Justify>(Justify.Center);
            hall.Add(strip);
            return strip;
        }

        private static void Hint()
        {
            if (_dungeonHint == null) return;
            _dungeonHint.Clear();
            var row = DungeonRows.FirstOrDefault(r => r.Id == _dungeonChosen);
            bool told = _dungeonsSaid.Length > 0;
            Centred(_dungeonHint, told ? _dungeonsSaid : row == null || row.Keeper.Length == 0 ? "The trip is free." : $"The trip is free. Talk to {row.Keeper} there to go in{(row.Key != 0 ? " with the key" : "")}.", 14f, told ? Gold : Faint);
        }

        private static void Fact(VisualElement into, string picture, string title, string text, float share, bool edged)
        {
            var fact = AdminItemsUi.Row();
            fact.style.flexGrow = new StyleFloat(share);
            fact.style.flexBasis = new StyleLength(0f);
            fact.style.minWidth = new StyleLength(0f);
            fact.style.alignItems = new StyleEnum<Align>(Align.Center);
            fact.style.paddingLeft = new StyleLength(12f);
            fact.style.paddingRight = new StyleLength(6f);
            if (into.hierarchy.childCount > 0)
            {
                fact.style.borderLeftWidth = new StyleFloat(1f);
                fact.style.borderLeftColor = new StyleColor(Edge);
            }
            into.Add(fact);
            DungeonIcon(fact, picture, 23f, 10f);
            var words = new VisualElement();
            words.pickingMode = PickingMode.Ignore;
            words.style.flexGrow = new StyleFloat(1f);
            words.style.flexBasis = new StyleLength(0f);
            words.style.minWidth = new StyleLength(0f);
            Line(words, title, 13f, Faint);
            Cut(Line(words, text, 15f, Color.white, true));
            fact.Add(words);
        }

        /// <summary>What the dungeons pay for playing them together. Not buttons: the server counts who wins the fight.</summary>
        private static void DrawGroups(VisualElement into)
        {
            if (DungeonGroups.Count == 0) return;
            int now = DungeonGroups.FindLastIndex(g => _dungeonTogether >= g.Players);
            var cards = AdminItemsUi.Row();
            cards.style.height = new StyleLength(62f);
            cards.style.flexShrink = new StyleFloat(0f);
            cards.style.marginBottom = new StyleLength(9f);
            into.Add(cards);
            for (int i = 0; i < DungeonGroups.Count; i++)
            {
                var (name, players, experience, drops) = DungeonGroups[i];
                var card = new VisualElement();
                card.pickingMode = PickingMode.Ignore;
                card.style.flexGrow = new StyleFloat(1f);
                card.style.flexBasis = new StyleLength(0f);
                card.style.minWidth = new StyleLength(0f);
                card.style.justifyContent = new StyleEnum<Justify>(Justify.Center);
                card.style.marginRight = new StyleLength(i < DungeonGroups.Count - 1 ? 8f : 0f);
                Framed(card, i == now ? AchievementTile : Raised, i == now ? Gold : Edge, 6f);
                cards.Add(card);
                bool last = i == DungeonGroups.Count - 1;
                int most = last ? players : DungeonGroups[i + 1].Players - 1;
                string who = last && players > 1 ? $"{players}+ players" : most > players ? $"{players}-{most} players" : players == 1 ? "1 player" : $"{players} players";
                Centred(card, $"{name} - {who}", 14f, i == now ? Gold : Color.white, true);
                Centred(card, experience <= 0 && drops <= 0 ? "No bonus" : experience == drops ? $"+{experience}% XP and drops" : $"+{experience}% XP, +{drops}% drops", 13f, experience > 0 || drops > 0 ? Good : Faint);
            }
        }

        /// <summary>The boss's special rules, and the choice of a run without them.</summary>
        private static void DrawMechanics(VisualElement into, DungeonRow row)
        {
            if (row.Mechanics is not { } it) return;
            var box = new VisualElement();
            box.style.flexShrink = new StyleFloat(0f);
            box.style.marginBottom = new StyleLength(9f);
            box.style.paddingLeft = box.style.paddingRight = new StyleLength(12f);
            box.style.paddingTop = box.style.paddingBottom = new StyleLength(7f);
            Framed(box, it.Off ? AchievementTile : Raised, it.Off ? Gold : Edge, 6f);
            into.Add(box);
            var head = AdminItemsUi.Row();
            head.style.alignItems = new StyleEnum<Align>(Align.Center);
            box.Add(head);
            var words = new VisualElement();
            words.pickingMode = PickingMode.Ignore;
            words.style.flexGrow = new StyleFloat(1f);
            words.style.flexBasis = new StyleLength(0f);
            words.style.minWidth = new StyleLength(0f);
            Line(words, "Boss mechanics", 15f, Color.white, true);
            Cut(Line(words, it.Note, 13f, it.Off ? Gold : Faint));
            head.Add(words);
            if (it.Left.Count == 0) return;
            MechanicsButton(head, row, "On", false);
            MechanicsButton(head, row, it.Unlocked ? "Off" : "Off (locked)", true);
            foreach (string one in it.Left)
                Cut(Line(box, "- " + one, 13f, it.Off ? Faint : Color.white));
        }

        private static void MechanicsButton(VisualElement into, DungeonRow row, string text, bool off)
        {
            var it = row.Mechanics;
            bool now = it.Off == off, can = it.Mine && it.Unlocked && !now;
            var button = new VisualElement();
            button.style.height = new StyleLength(34f);
            button.style.width = new StyleLength(off && !it.Unlocked ? 112f : 66f);
            button.style.flexShrink = new StyleFloat(0f);
            button.style.marginLeft = new StyleLength(7f);
            button.style.justifyContent = new StyleEnum<Justify>(Justify.Center);
            Centred(button, text, 14f, now || can ? Color.white : Faint, true);
            // What is chosen is the bright one. The other is dark, and lights up a little under the mouse if it can be pressed.
            if (now) Light(button, "button", new Color(0.56f, 0.44f, 0.18f, 1f), "button", new Color(0.56f, 0.44f, 0.18f, 1f));
            else
            {
                Framed(button, Deep, Edge, 6f);
                if (can) Light(button, "", Deep, "", AchievementTile);
            }
            into.Add(button);
            if (can) OnPress(button, () => AskDungeons(0, row.Id, off));
        }

        private static void DrawAchievements(VisualElement into, DungeonRow row)
        {
            var box = new VisualElement();
            box.style.flexGrow = new StyleFloat(1f);
            box.style.flexBasis = new StyleLength(0f);
            box.style.minHeight = new StyleLength(0f);
            box.style.marginBottom = new StyleLength(10f);
            box.style.paddingLeft = new StyleLength(12f);
            box.style.paddingRight = new StyleLength(8f);
            box.style.paddingBottom = new StyleLength(6f);
            Framed(box, Raised, Edge, 6f);
            into.Add(box);
            var head = AdminItemsUi.Row();
            head.style.height = new StyleLength(36f);
            head.style.flexShrink = new StyleFloat(0f);
            head.style.alignItems = new StyleEnum<Align>(Align.Center);
            head.style.justifyContent = new StyleEnum<Justify>(Justify.SpaceBetween);
            head.style.paddingRight = new StyleLength(4f);
            box.Add(head);
            var title = AdminItemsUi.Row();
            title.style.alignItems = new StyleEnum<Align>(Align.Center);
            head.Add(title);
            DungeonIcon(title, "dungeon_trophy", 21f, 9f);
            Line(title, row.Achievements.Count > 0 ? "Achievements" : "No achievements here", 15f, Color.white, true);
            if (row.Achievements.Count == 0) return;
            Line(head, $"{row.Achievements.Count(a => a.Had)}/{row.Achievements.Count}", 15f, Gold, true);

            var list = new ScrollView(ScrollViewMode.Vertical);
            list.style.flexGrow = new StyleFloat(1f);
            list.style.flexBasis = new StyleLength(0f);
            list.style.minHeight = new StyleLength(0f);
            box.Add(list);
            foreach (var (id, points, had) in row.Achievements)
            {
                var one = AdminItemsUi.Row();
                one.style.height = new StyleLength(33f);
                one.style.flexShrink = new StyleFloat(0f);
                one.style.alignItems = new StyleEnum<Align>(Align.Center);
                one.style.marginBottom = new StyleLength(4f);
                one.style.marginRight = new StyleLength(4f);
                one.style.paddingLeft = one.style.paddingRight = new StyleLength(10f);
                one.style.backgroundColor = new StyleColor(AchievementTile);
                Round(one, 4f);
                list.Add(one);
                DungeonIcon(one, "dungeon_trophy", 19f, 9f).style.opacity = new StyleFloat(had ? 1f : 0.4f);
                var name = new VisualElement();
                name.pickingMode = PickingMode.Ignore;
                name.style.flexGrow = new StyleFloat(1f);
                name.style.flexBasis = new StyleLength(0f);
                name.style.minWidth = new StyleLength(0f);
                Cut(Line(name, MonsterGroupTooltip.AchievementName(id), 14f, had ? Color.white : Faint));
                one.Add(name);
                Line(one, $"{points} pts", 13f, Faint).style.marginRight = new StyleLength(10f);
                DungeonIcon(one, had ? "dungeon_done" : null, 16f, 0f);
            }
        }

        // ─── Pieces ─────────────────────────────────────────────────────────────────────

        private static VisualElement BossPicture(VisualElement into, int monster, float size)
        {
            var picture = DungeonIcon(into, monster > 0 ? null : "dungeons", size, 0f);
            picture.style.overflow = new StyleEnum<Overflow>(Overflow.Hidden);
            if (monster > 0)
            {
                var icon = MonsterGroupTooltip.MonsterIcon(monster, size);
                Bare(icon);
                picture.Add(icon);
            }
            return picture;
        }

        /// <summary>Without the square the client's tile puts behind its picture.</summary>
        private static void Bare(VisualElement element)
        {
            element.style.backgroundColor = new StyleColor(Color.clear);
            for (int i = 0; i < element.hierarchy.childCount; i++) Bare(element.hierarchy[i]);
        }

        /// <summary>One of Ascendia's pictures in a square, or the square alone.</summary>
        private static VisualElement DungeonIcon(VisualElement into, string picture, float size, float after)
        {
            var icon = new VisualElement();
            icon.pickingMode = PickingMode.Ignore;
            icon.style.width = icon.style.height = new StyleLength(size);
            icon.style.flexShrink = new StyleFloat(0f);
            icon.style.marginRight = new StyleLength(after);
            if (picture != null) AscendiaArt.Back(icon, picture, Color.clear);
            into.Add(icon);
            return icon;
        }

        private static void Framed(VisualElement element, Color ground, Color edge, float radius)
        {
            element.style.backgroundColor = new StyleColor(ground);
            element.style.borderLeftWidth = element.style.borderRightWidth = element.style.borderTopWidth = element.style.borderBottomWidth = new StyleFloat(1f);
            element.style.borderLeftColor = element.style.borderRightColor = element.style.borderTopColor = element.style.borderBottomColor = new StyleColor(edge);
            Round(element, radius);
        }

        /// <summary>A line of text that ends in dots where it has no more room.</summary>
        private static void Cut(VisualElement line)
        {
            line.style.overflow = new StyleEnum<Overflow>(Overflow.Hidden);
            var label = line.hierarchy[0];
            label.style.flexShrink = new StyleFloat(1f);
            label.style.maxWidth = new StyleLength(new Length(100f, LengthUnit.Percent));
            label.style.overflow = new StyleEnum<Overflow>(Overflow.Hidden);
            label.style.textOverflow = new StyleEnum<TextOverflow>(TextOverflow.Ellipsis);
        }

        // ─── The favorites ──────────────────────────────────────────────────────────────

        private static string FavoritesFile => Path.Combine(MelonLoader.Utils.MelonEnvironment.UserDataDirectory, "AscendiaDungeons.json");

        private static void LoadFavorites()
        {
            if (_favorites != null) return;
            _favorites = new HashSet<int>();
            try { if (File.Exists(FavoritesFile)) _favorites = new HashSet<int>(JsonSerializer.Deserialize<int[]>(File.ReadAllText(FavoritesFile)) ?? new int[0]); }
            catch (Exception ex) { MelonLogger.Warning($"[JondoFix] Dungeons: {FavoritesFile} was not read: {ex.Message}"); }
        }

        private static void SaveFavorites()
        {
            try { File.WriteAllText(FavoritesFile, JsonSerializer.Serialize(_favorites.OrderBy(id => id).ToArray())); }
            catch (Exception ex) { MelonLogger.Warning($"[JondoFix] Dungeons: the favorites were not kept: {ex.Message}"); }
        }

        private static string KeyName(int item)
        {
            if (item == 0) return "";
            try { return Il2CppCore.DataCenter.Metadata.Item.ItemData.GetItemById(item)?.name ?? ""; }
            catch { return ""; }
        }
    }
}
