using System;
using System.Collections.Generic;
using System.Globalization;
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
    /// The dungeon window: every dungeon of the game by level, found by its name, its boss or its place. A click on one takes
    /// the character to its door.
    /// </summary>
    /// <remarks>
    /// The list, the words and the trip are the server's (<c>ascendia/dungeons</c>). It is asked for when the window opens and
    /// when a dungeon is pressed; the search and the levels only hide lines of it.
    /// </remarks>
    internal static partial class AscendiaHud
    {
        private const string Dungeons = "dungeons";
        private const float DungeonWords = 404f, DungeonDoor = 158f, Portrait = 48f;
        private static readonly (string Name, int From, int To)[] Bands =
            { ("All", 0, int.MaxValue), ("1 - 50", 0, 50), ("51 - 100", 51, 100), ("101 - 150", 101, 150), ("151 - 200", 151, int.MaxValue) };

        private sealed class DungeonRow
        {
            public VisualElement Line;
            public int Level;
            public string Search;
        }

        private static readonly List<DungeonRow> DungeonRows = new List<DungeonRow>();
        private static VisualElement _bandRow, _dungeonNote;
        private static TextInput _dungeonSearch;
        private static ScrollView _dungeonList;
        private static string _dungeonsText = "", _dungeonsSaid = "", _dungeonTyped = "";
        private static int _band, _dungeonFor;
        private static bool _dungeonsAsking, _dungeonGoing, _dungeonsToLevel;

        private static void OpenDungeons()
        {
            var body = Windows[Dungeons].Body;
            Ground(body, Dungeons);
            DungeonRows.Clear();
            _dungeonsText = _dungeonsSaid = _dungeonTyped = "";
            _band = 0;
            _dungeonsToLevel = true;

            _dungeonSearch = new TextInput();
            _dungeonSearch.placeholderText = "Search a dungeon, a boss or a place";
            _dungeonSearch.style.flexShrink = new StyleFloat(0f);
            _dungeonSearch.style.marginBottom = new StyleLength(10f);
            body.Add(_dungeonSearch);
            _bandRow = AdminItemsUi.Row();
            _bandRow.style.flexShrink = new StyleFloat(0f);
            _bandRow.style.height = new StyleLength(34f);
            body.Add(_bandRow);
            DrawBands();
            _dungeonNote = new VisualElement();
            _dungeonNote.style.flexShrink = new StyleFloat(0f);
            _dungeonNote.style.height = new StyleLength(30f);
            _dungeonNote.style.justifyContent = new StyleEnum<Justify>(Justify.Center);
            body.Add(_dungeonNote);

            var well = new VisualElement();
            well.style.flexGrow = new StyleFloat(1f);
            // Without it the list would push the window's bottom down instead of scrolling.
            well.style.minHeight = new StyleLength(0f);
            well.style.paddingLeft = well.style.paddingTop = well.style.paddingBottom = new StyleLength(9f);
            well.style.paddingRight = new StyleLength(5f);
            AscendiaArt.Back(well, "panel", Dark);
            body.Add(well);
            _dungeonList = new ScrollView(ScrollViewMode.Vertical);
            _dungeonList.style.flexGrow = new StyleFloat(1f);
            _dungeonList.style.flexBasis = new StyleLength(0f);
            well.Add(_dungeonList);
            NoteDungeons();
            AskDungeons(0);
        }

        private static void TickDungeons()
        {
            if (!Windows[Dungeons].IsOpen || _dungeonSearch == null) return;
            string typed = AdminItemsUi.Fold((_dungeonSearch.text ?? "").Trim());
            if (typed != _dungeonTyped)
            {
                _dungeonTyped = typed;
                _dungeonsToLevel = false;
                _dungeonsSaid = "";
                Sift();
            }
            // Opened at the character's own level, once the lines have their places.
            if (!_dungeonsToLevel || DungeonRows.Count == 0 || !(DungeonRows[DungeonRows.Count - 1].Line.layout.y > 0f)) return;
            _dungeonsToLevel = false;
            var first = DungeonRows.FirstOrDefault(r => r.Level >= _dungeonFor) ?? DungeonRows[DungeonRows.Count - 1];
            _dungeonList.scrollOffset = new Vector2(0f, first.Line.layout.y);
        }

        /// <param name="go">The dungeon to go to the door of, or 0 to only list them.</param>
        private static void AskDungeons(int go)
        {
            if (_dungeonGoing || (go == 0 && _dungeonsAsking)) return;
            _dungeonsAsking = true;
            _dungeonGoing = go != 0;
            var request = new Dictionary<string, object> { ["token"] = MonsterGroupTooltip.Token, ["go"] = go };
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
                            string list = root.GetProperty("dungeons").GetRawText();
                            if (list != _dungeonsText)
                            {
                                _dungeonsText = list;
                                DrawDungeons(root.GetProperty("dungeons"));
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        _dungeonsSaid = "The list could not be read.";
                        MelonLogger.Warning($"[JondoFix] Dungeons: {ex.Message}");
                    }
                    Sift();
                });
            });
        }

        private static void DrawBands()
        {
            _bandRow.Clear();
            for (int i = 0; i < Bands.Length; i++)
            {
                int band = i;
                var button = Press(Bands[i].Name, true, () =>
                {
                    _band = band;
                    _dungeonsToLevel = false;
                    _dungeonsSaid = "";
                    DrawBands();
                    Sift();
                    _dungeonList.scrollOffset = Vector2.zero;
                });
                if (i == _band) Light(button, "card_chosen", Chosen, "card_chosen", Chosen);
                _bandRow.Add(button);
            }
        }

        private static void DrawDungeons(JsonElement dungeons)
        {
            var at = _dungeonList.scrollOffset;
            DungeonRows.Clear();
            _dungeonList.Clear();
            foreach (var one in dungeons.EnumerateArray())
            {
                int id = one.GetProperty("id").GetInt32(), level = one.GetProperty("level").GetInt32();
                string name = one.GetProperty("name").GetString() ?? "", bosses = one.GetProperty("bosses").GetString() ?? "", area = one.GetProperty("area").GetString() ?? "";
                bool open = one.GetProperty("open").GetBoolean();
                var line = Box(_dungeonList, 60f);
                line.style.marginBottom = new StyleLength(4f);
                line.style.marginRight = new StyleLength(4f);
                Light(line, "row", Tile, "row_hover", TileLit);

                var badge = new VisualElement();
                badge.pickingMode = PickingMode.Ignore;
                badge.style.width = new StyleLength(50f);
                badge.style.flexShrink = new StyleFloat(0f);
                Centred(badge, level.ToString(CultureInfo.InvariantCulture), 19f, Gold, true);
                line.Add(badge);

                var portrait = new VisualElement();
                portrait.pickingMode = PickingMode.Ignore;
                portrait.style.width = portrait.style.height = new StyleLength(Portrait);
                portrait.style.marginRight = new StyleLength(10f);
                portrait.style.flexShrink = new StyleFloat(0f);
                portrait.style.overflow = new StyleEnum<Overflow>(Overflow.Hidden);
                if (one.TryGetProperty("portrait", out var boss) && boss.GetInt32() > 0) portrait.Add(MonsterGroupTooltip.MonsterIcon(boss.GetInt32(), Portrait));
                else AscendiaArt.Back(portrait, "dungeons", Color.clear);
                line.Add(portrait);

                var words = new VisualElement();
                words.pickingMode = PickingMode.Ignore;
                words.style.width = new StyleLength(DungeonWords);
                words.style.flexShrink = new StyleFloat(0f);
                Cut(Line(words, name, 17f, Color.white, true));
                string place = $"{area} [{one.GetProperty("x").GetInt32()},{one.GetProperty("y").GetInt32()}]";
                Cut(Line(words, bosses.Length > 0 ? $"{place}  -  {bosses}" : place, 14f, Faint));
                line.Add(words);

                var door = new VisualElement();
                door.pickingMode = PickingMode.Ignore;
                door.style.width = new StyleLength(DungeonDoor);
                door.style.flexShrink = new StyleFloat(0f);
                Line(door, one.GetProperty("door").GetString() ?? "", 14f, open ? Good : Off).style.alignItems = new StyleEnum<Align>(Align.FlexEnd);
                line.Add(door);

                OnPress(line, () =>
                {
                    if (_dungeonGoing) return;
                    AskDungeons(id);
                    _dungeonsSaid = $"To {name}...";
                    NoteDungeons();
                });
                DungeonRows.Add(new DungeonRow { Line = line, Level = level, Search = AdminItemsUi.Fold($"{name} {bosses} {area}") });
            }
            _dungeonList.scrollOffset = at;
        }

        /// <summary>A line of text that ends in dots where it has no more room.</summary>
        private static void Cut(VisualElement line)
        {
            line.style.overflow = new StyleEnum<Overflow>(Overflow.Hidden);
            var label = line.hierarchy[0];
            label.style.flexShrink = new StyleFloat(1f);
            label.style.maxWidth = new StyleLength(DungeonWords);
            label.style.overflow = new StyleEnum<Overflow>(Overflow.Hidden);
            label.style.textOverflow = new StyleEnum<TextOverflow>(TextOverflow.Ellipsis);
        }

        /// <summary>Shows the lines that fit what is typed and the levels chosen.</summary>
        private static void Sift()
        {
            string[] words = _dungeonTyped.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            int shown = 0;
            foreach (var row in DungeonRows)
            {
                bool fits = row.Level >= Bands[_band].From && row.Level <= Bands[_band].To && words.All(w => row.Search.Contains(w));
                row.Line.style.display = new StyleEnum<DisplayStyle>(fits ? DisplayStyle.Flex : DisplayStyle.None);
                if (fits) shown++;
            }
            if (_dungeonTyped.Length > 0) _dungeonList.scrollOffset = Vector2.zero;
            NoteDungeons(shown);
        }

        private static void NoteDungeons(int shown = -1)
        {
            if (_dungeonNote == null) return;
            _dungeonNote.Clear();
            bool told = _dungeonsSaid.Length > 0;
            string note = told ? _dungeonsSaid : DungeonRows.Count == 0 ? "One moment..." : shown == 0 ? "No dungeon like that."
                : "Click a dungeon to go to its door. The trip is free.";
            Line(_dungeonNote, note, 15f, told ? Gold : Faint);
        }
    }
}
