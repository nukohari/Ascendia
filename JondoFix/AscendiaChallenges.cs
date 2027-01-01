using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using MelonLoader;
using UnityEngine;
using UnityEngine.UIElements;

namespace JondoFix
{
    /// <summary>
    /// The Challenge Center: the Ascension Pass with its two tracks, the daily and the weekly challenges, and the dungeon of the
    /// day. With it, the little cards that say what was completed (TickNews) and the number on the window's button.
    /// </summary>
    /// <remarks>
    /// Nothing of a season is written here: its name, picture, colour, tiers, rewards, words and figures are the server's
    /// (<c>ascendia/pass</c>), and so is every decision. The window asks when it opens, after each button, when the server's
    /// look at the buttons says something changed, and when one of its clocks runs out. It is drawn again only when something
    /// other than the clocks changed: what is replaced while it is pressed loses the click.
    /// </remarks>
    internal static partial class AscendiaHud
    {
        private const string Challenges = "challenges";
        private const float ChallengesWide = 1124f, ChallengesHigh = 800f, TrackLabel = 104f, CardWide = 122f, MilestoneWide = 144f, RewardHigh = 138f;
        private static readonly (string Id, string Name, string Picture)[] PassTabs =
            { ("pass", "Ascension Pass", "pass_tab"), ("daily", "Daily Challenges", "pass_daily"), ("weekly", "Weekly Challenges", "pass_weekly"), ("featured", "Featured Dungeon", "dungeons") };
        private static readonly Color Ice = new Color(0.56f, 0.90f, 1f), Ready = new Color(0.37f, 0.88f, 0.56f), ReadyGround = new Color(0.07f, 0.29f, 0.24f), Quiet = new Color(0.56f, 0.66f, 0.74f);

        /// <summary>A label that counts down by itself between two answers.</summary>
        private sealed class PassClock
        {
            public TextElement Label;
            public double Left;
            public string Before;
        }

        private static readonly List<PassClock> PassClocks = new List<PassClock>();
        /// <summary>The light edge of each card of the track, shown on the chosen one.</summary>
        private static readonly Dictionary<string, VisualElement> PassEdges = new Dictionary<string, VisualElement>();
        private static JsonElement? _pass;
        private static string _passText = "", _passDrawn = "", _passTab = "pass", _passSaid = "", _passTrack = "free";
        private static int _passRevision = -1, _passTier, _passTurn;
        private static float _passAt, _passAskedAt;
        private static bool _passAsking, _passDoing, _passToTier;
        private static Color _passAccent = Ice;
        private static ScrollView _passScroll;
        private static VisualElement _passChosen, _passToScrollTo, _passPreview;

        // ─── Opening and asking ─────────────────────────────────────────────────────────

        private static void OpenChallenges()
        {
            _passDrawn = _passSaid = "";
            _passToTier = true;
            _passTier = 0;
            _passChosen = _passPreview = null;
            _passScroll = null;
            _passRevision = -1;
            _passAsking = _passDoing = false;
            _passTurn++;
            var body = Windows[Challenges].Body;
            Ground(body, Challenges);
            if (_pass != null) DrawChallenges();
            else Centred(body, "One moment...", 16f, Faint);
            AskPass("");
        }

        /// <param name="what">"claim", "claimall", "travel", or nothing to only look.</param>
        private static void AskPass(string what, string season = "", int tier = 0, string track = "")
        {
            if (_passDoing || what.Length == 0 && _passAsking) return;
            _passAsking = true;
            _passDoing = what.Length > 0;
            _passAskedAt = Time.realtimeSinceStartup;
            // An answer to a look that was overtaken by a button would show what was before it.
            int turn = ++_passTurn;
            var request = new Dictionary<string, object> { ["token"] = MonsterGroupTooltip.Token, ["do"] = what, ["season"] = season, ["tier"] = tier, ["track"] = track };
            Task.Run(async () =>
            {
                var (code, body) = await AdminItemsUi.PostAsync("ascendia/pass", request);
                ToUnity.Enqueue(() =>
                {
                    if (turn != _passTurn) return;
                    _passAsking = _passDoing = false;
                    var window = Windows[Challenges];
                    if (!window.IsOpen) return;
                    try
                    {
                        if (code != 200) _passSaid = code == 409 ? "Try again in a moment." : code == 404 ? "The Challenge Center is closed for now." : "The server did not answer. Try again.";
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
                            string said = Regex.Replace(root.GetProperty("said").GetString() ?? "", "\\{item:(\\d+)\\}", m => KeyName(int.Parse(m.Groups[1].Value)) is { Length: > 0 } name ? name : "an item");
                            if (said.Length > 0 || what.Length > 0) _passSaid = said;
                            _passRevision = root.GetProperty("revision").GetInt32();
                            _passAt = Time.realtimeSinceStartup;
                            _passText = PassMoving.Replace(body, "");
                            _pass = root.Clone();
                        }
                    }
                    catch (Exception ex)
                    {
                        _passSaid = "The Challenge Center could not be read.";
                        MelonLogger.Warning($"[JondoFix] Challenge Center: {ex.Message}");
                    }
                    DrawChallenges();
                });
            });
        }

        /// <summary>What an answer has that is another each time without anything having happened.</summary>
        private static readonly Regex PassMoving = new Regex("\"(resetIn|endsIn|left|part|revision)\":[0-9.]+|\"said\":\"(\\\\.|[^\"\\\\])*\"", RegexOptions.Compiled);

        private static void TickChallenges()
        {
            TickNews();
            if (!Windows[Challenges].IsOpen) return;
            bool over = false;
            float since = Time.realtimeSinceStartup - _passAt;
            foreach (var clock in PassClocks)
            {
                if (clock.Label.panel == null) continue;
                double left = clock.Left - since;
                over |= left <= 0;
                string now = clock.Before + Lasting(left);
                if (clock.Label.text != now) clock.Label.text = now;
            }
            if (Time.realtimeSinceStartup - _passAskedAt > (over ? 5f : 1.5f) && (over || _state != null && _state.PassOn && _passRevision >= 0 && _state.PassRevision != _passRevision)) AskPass("");
            // Opened at the account's own tier, once the cards have their places.
            if (!_passToTier || _passScroll?.panel == null || _passToScrollTo == null || !(_passScroll.contentViewport.layout.width > 0f) || !(_passToScrollTo.layout.width > 0f)) return;
            _passToTier = false;
            PassScrollTo(_passToScrollTo);
        }

        private static void PassScrollTo(VisualElement column)
            => _passScroll.scrollOffset = new Vector2(Math.Max(0f, column.layout.x - (_passScroll.contentViewport.layout.width - column.layout.width) / 2f), 0f);

        private static string Lasting(double seconds)
        {
            long s = Math.Max(0, (long)Math.Ceiling(seconds));
            return s >= 86400 ? $"{s / 86400}d {s % 86400 / 3600}h" : s >= 3600 ? $"{s / 3600}h {s % 3600 / 60:00}m" : $"{s / 60}m {s % 60:00}s";
        }

        // ─── The window ─────────────────────────────────────────────────────────────────

        private static void DrawChallenges()
        {
            var window = Windows[Challenges];
            if (!window.IsOpen) return;
            string now = string.Join("|", AscendiaArt.Version, _passTab, _passText);
            if (now == _passDrawn && _pass != null)
            {
                DrawPassChosen();
                DrawPassFoot();
                return;
            }
            _passDrawn = now;
            var at = _passScroll?.panel != null ? _passScroll.scrollOffset : Vector2.zero;
            var body = window.Body;
            body.Clear();
            PassClocks.Clear();
            PassEdges.Clear();
            _passScroll = null;
            _passChosen = _passToScrollTo = _passPreview = _passFoot = null;
            if (_pass is not { } all)
            {
                Centred(body, _passSaid.Length > 0 ? _passSaid : "One moment...", 16f, Faint);
                return;
            }
            bool on = all.GetProperty("on").GetBoolean(), any = all.TryGetProperty("season", out var season);
            _passAccent = any ? Parsed(season.GetProperty("accent").GetString()) : Ice;
            DrawPassTabs(body, all, any);
            DrawPassEarlier(body, all);
            if (!any) PassNothing(body, "No season is running", "The next season of the Ascension Pass will be announced. What you earned in the seasons before stays yours to claim.");
            else if (_passTab == "pass") DrawPass(body, all, season, on);
            else if (!on) PassNothing(body, "This season has ended", "New challenges come with the next season. The rewards you earned can still be claimed.");
            else if (_passTab == "daily") DrawDaily(body, all.GetProperty("daily"));
            else if (_passTab == "weekly") DrawWeekly(body, all.GetProperty("weekly"));
            else DrawFeatured(body, all.GetProperty("featured"));

            _passFoot = new VisualElement();
            _passFoot.style.height = new StyleLength(24f);
            _passFoot.style.flexShrink = new StyleFloat(0f);
            _passFoot.style.justifyContent = new StyleEnum<Justify>(Justify.FlexEnd);
            body.Add(_passFoot);
            DrawPassFoot();
            if (_passScroll != null && !_passToTier)
            {
                // The offset is only kept once the cards have their places.
                var scroll = _passScroll;
                scroll.schedule.Execute(AdminItemsUi.Do(() => scroll.scrollOffset = at)).StartingIn(30);
            }
        }

        private static VisualElement _passFoot;

        private static void DrawPassFoot()
        {
            if (_passFoot == null) return;
            _passFoot.Clear();
            Cut(Centred(_passFoot, _passDoing ? "One moment..." : _passSaid, 14f, Gold));
        }

        private static void DrawPassTabs(VisualElement into, JsonElement all, bool any)
        {
            var row = AdminItemsUi.Row();
            row.style.height = new StyleLength(40f);
            row.style.flexShrink = new StyleFloat(0f);
            row.style.marginBottom = new StyleLength(10f);
            into.Add(row);
            foreach (var (id, name, picture) in PassTabs)
            {
                bool chosen = id == _passTab;
                var tab = AdminItemsUi.Row();
                tab.style.height = new StyleLength(40f);
                tab.style.flexShrink = new StyleFloat(0f);
                tab.style.alignItems = new StyleEnum<Align>(Align.Center);
                tab.style.paddingLeft = tab.style.paddingRight = new StyleLength(14f);
                tab.style.marginRight = new StyleLength(6f);
                Round(tab, 7f);
                if (chosen) Light(tab, "pass_tab_on", AchievementTile, "pass_tab_on", AchievementTile);
                else Light(tab, "pass_tab_off", Deep, "pass_card_hover", AchievementTile);
                DungeonIcon(tab, picture, 22f, 8f);
                Line(tab, name, 15f, chosen ? Color.white : Faint, true);
                int waiting = any && id == "pass" ? all.GetProperty("waiting").GetInt32() : 0;
                if (waiting > 0) Pill(tab, waiting.ToString(CultureInfo.InvariantCulture), Ready, new Color(0.02f, 0.13f, 0.09f)).style.marginLeft = new StyleLength(8f);
                OnPress(tab, () =>
                {
                    if (_passTab == id) return;
                    _passTab = id;
                    _passSaid = "";
                    _passToTier = id == "pass";
                    DrawChallenges();
                });
                row.Add(tab);
            }
            var potions = Grown(row);
            potions.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
            potions.style.justifyContent = new StyleEnum<Justify>(Justify.FlexEnd);
            potions.style.alignItems = new StyleEnum<Align>(Align.Center);
            foreach (var boost in all.GetProperty("boosts").EnumerateArray())
            {
                var one = AdminItemsUi.Row();
                one.style.alignItems = new StyleEnum<Align>(Align.Center);
                one.style.marginLeft = new StyleLength(10f);
                one.style.flexShrink = new StyleFloat(0f);
                potions.Add(one);
                DungeonIcon(one, boost.GetProperty("kind").GetString() == "experience" ? "potion_xp_60" : "potion_drop_60", 26f, 4f);
                Clock(one, "", boost.GetProperty("left").GetDouble(), 14f, Color.white);
            }
        }

        /// <summary>What is still to be claimed of the seasons before this one.</summary>
        private static void DrawPassEarlier(VisualElement into, JsonElement all)
        {
            foreach (var one in all.GetProperty("earlier").EnumerateArray())
            {
                string id = one.GetProperty("id").GetString();
                int count = one.GetProperty("count").GetInt32();
                var line = Box(into, 46f);
                line.style.paddingLeft = new StyleLength(12f);
                line.style.marginBottom = new StyleLength(8f);
                Framed(line, ReadyGround, Ready, 6f);
                DungeonIcon(line, "pass_reward", 24f, 10f);
                Cut(Line(Grown(line), $"{one.GetProperty("name").GetString()} has ended, and {(count == 1 ? "a reward" : $"{count} rewards")} you earned in it {(count == 1 ? "is" : "are")} kept for you.", 15f, Color.white));
                line.Add(Press("Claim", true, () => PassDo("claimall", id)));
            }
        }

        private static void PassDo(string what, string season, int tier = 0, string track = "")
        {
            AskPass(what, season, tier, track);
            DrawPassFoot();
        }

        private static void PassNothing(VisualElement into, string title, string text)
        {
            var box = Grown(into);
            box.style.justifyContent = new StyleEnum<Justify>(Justify.Center);
            box.style.alignItems = new StyleEnum<Align>(Align.Center);
            Framed(box, Deep, Edge, 8f);
            DungeonIcon(box, "pass_crystal", 120f, 0f);
            Centred(box, title, 24f, Color.white, true).style.marginTop = new StyleLength(10f);
            foreach (string words in Broken(text, 15f, 620f, false)) Centred(box, words, 15f, Faint);
        }

        // ─── The pass ───────────────────────────────────────────────────────────────────

        private static void DrawPass(VisualElement into, JsonElement all, JsonElement season, bool on)
        {
            int tier = all.GetProperty("tier").GetInt32();
            var tiers = all.GetProperty("tiers").EnumerateArray().ToList();
            string id = season.GetProperty("id").GetString();
            DrawPassHead(into, all, season, tier, tiers.Count, on);

            var track = AdminItemsUi.Row();
            track.style.flexShrink = new StyleFloat(0f);
            track.style.height = new StyleLength(PassBand + 2f * RewardHigh + 2f * PassGap + 18f);
            into.Add(track);
            DrawPassLabels(track, all, id);
            _passScroll = new ScrollView(ScrollViewMode.Horizontal);
            _passScroll.style.flexGrow = new StyleFloat(1f);
            _passScroll.style.flexBasis = new StyleLength(0f);
            _passScroll.style.minWidth = new StyleLength(0f);
            _passScroll.verticalScrollerVisibility = ScrollerVisibility.Hidden;
            _passScroll.contentContainer.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
            track.Add(_passScroll);

            float into1 = all.GetProperty("into").GetSingle(), need = all.GetProperty("need").GetSingle();
            foreach (var one in tiers)
            {
                int number = one.GetProperty("tier").GetInt32();
                var column = PassColumn(one, number, tier, need > 0f ? into1 / need : 0f, id);
                _passScroll.Add(column);
                if (number == Math.Min(tiers.Count, Math.Max(1, _passToTier ? tier + 1 : tier))) _passToScrollTo = column;
            }
            if (_passTier < 1 || _passTier > tiers.Count)
            {
                // The first that waits, or else what the next tier gives.
                var open = tiers.FirstOrDefault(t => t.GetProperty("freeState").GetString() == "open" || t.GetProperty("premiumState").GetString() == "open");
                _passTier = open.ValueKind == JsonValueKind.Object ? open.GetProperty("tier").GetInt32() : Math.Min(tiers.Count, tier + 1);
                _passTrack = open.ValueKind == JsonValueKind.Object && open.GetProperty("freeState").GetString() != "open" ? "premium" : "free";
            }
            _passChosen = Grown(into);
            _passChosen.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
            _passChosen.style.marginTop = new StyleLength(8f);
            _passChosen.style.paddingLeft = _passChosen.style.paddingRight = new StyleLength(12f);
            _passChosen.style.alignItems = new StyleEnum<Align>(Align.Center);
            Framed(_passChosen, Raised, Edge, 8f);
            _passChosenDrawn = "";
            DrawPassChosen();
        }

        private const float PassBand = 42f, PassGap = 6f;

        /// <summary>The season's picture, with its name, how far the account is, and how long it still lasts.</summary>
        private static void DrawPassHead(VisualElement into, JsonElement all, JsonElement season, int tier, int last, bool on)
        {
            var hall = new VisualElement();
            hall.style.height = new StyleLength(184f);
            hall.style.flexShrink = new StyleFloat(0f);
            hall.style.marginBottom = new StyleLength(8f);
            hall.style.alignItems = new StyleEnum<Align>(Align.Center);
            hall.style.justifyContent = new StyleEnum<Justify>(Justify.Center);
            Framed(hall, Deep, Edge, 8f);
            AscendiaArt.Back(hall, season.GetProperty("artwork").GetString(), Deep);
            into.Add(hall);

            var middle = new VisualElement();
            middle.pickingMode = PickingMode.Ignore;
            middle.style.width = new StyleLength(600f);
            hall.Add(middle);
            Centred(middle, season.GetProperty("name").GetString(), 28f, Color.white, true);
            Centred(middle, season.GetProperty("tagline").GetString(), 14f, Faint);

            long xp = all.GetProperty("xp").GetInt64(), done = all.GetProperty("into").GetInt64(), need = all.GetProperty("need").GetInt64(), total = all.GetProperty("total").GetInt64();
            var climb = AdminItemsUi.Row();
            climb.style.alignItems = new StyleEnum<Align>(Align.Center);
            climb.style.marginTop = new StyleLength(6f);
            climb.style.height = new StyleLength(54f);
            middle.Add(climb);
            PassMark(climb, tier, 52f, true, false);
            var bars = Grown(climb);
            bars.style.marginLeft = bars.style.marginRight = new StyleLength(12f);
            bars.style.flexGrow = new StyleFloat(1f);
            var words = AdminItemsUi.Row();
            words.style.justifyContent = new StyleEnum<Justify>(Justify.SpaceBetween);
            bars.Add(words);
            Line(words, need > 0 ? $"Tier {tier}" : "Every tier reached", 15f, Color.white, true);
            Line(words, need > 0 ? string.Format(CultureInfo.InvariantCulture, "{0:N0} / {1:N0} Pass XP", done, need) : string.Format(CultureInfo.InvariantCulture, "{0:N0} Pass XP", xp), 15f, Ice, true);
            PassBar(bars, need > 0 ? done / (float)need : 1f, 14f, _passAccent);
            if (need > 0) PassMark(climb, tier + 1, 42f, false, false);

            var whole = AdminItemsUi.Row();
            whole.style.alignItems = new StyleEnum<Align>(Align.Center);
            whole.style.justifyContent = new StyleEnum<Justify>(Justify.Center);
            whole.style.marginTop = new StyleLength(6f);
            whole.style.height = new StyleLength(26f);
            middle.Add(whole);
            float share = total > 0 ? Mathf.Clamp01(xp / (float)total) : 0f;
            Line(whole, string.Format(CultureInfo.InvariantCulture, "Season {0:0}%  -  tier {1} of {2}", Math.Floor(share * 100f), tier, last), 14f, Faint).style.marginRight = new StyleLength(18f);
            if (on)
            {
                DungeonIcon(whole, "pass_clock", 18f, 6f);
                Clock(whole, "Ends in ", season.GetProperty("endsIn").GetDouble(), 14f, Color.white);
            }
            else Line(whole, "This season has ended", 14f, Gold, true);
        }

        /// <summary>What the two rows are, beside them, and the buttons of the whole track.</summary>
        private static void DrawPassLabels(VisualElement into, JsonElement all, string season)
        {
            bool premium = all.GetProperty("premium").GetBoolean();
            int waiting = all.GetProperty("waiting").GetInt32();
            var labels = new VisualElement();
            labels.style.width = new StyleLength(TrackLabel);
            labels.style.flexShrink = new StyleFloat(0f);
            labels.style.marginRight = new StyleLength(6f);
            into.Add(labels);

            var find = new VisualElement();
            find.style.height = new StyleLength(PassBand - 8f);
            find.style.marginBottom = new StyleLength(8f);
            find.style.justifyContent = new StyleEnum<Justify>(Justify.Center);
            Round(find, 7f);
            Light(find, "pass_tab_off", Deep, "pass_card_hover", AchievementTile);
            Centred(find, "My tier", 14f, Color.white, true);
            OnPress(find, () => { if (_passScroll?.panel != null && _passToScrollTo != null) PassScrollTo(_passToScrollTo); });
            labels.Add(find);

            foreach (bool paid in new[] { false, true })
            {
                var label = new VisualElement();
                label.style.height = new StyleLength(RewardHigh);
                label.style.marginBottom = new StyleLength(PassGap);
                label.style.alignItems = new StyleEnum<Align>(Align.Center);
                label.style.justifyContent = new StyleEnum<Justify>(Justify.Center);
                label.style.flexShrink = new StyleFloat(0f);
                Framed(label, paid ? new Color(0.13f, 0.11f, 0.08f) : Raised, paid ? new Color(0.60f, 0.45f, 0.16f) : Edge, 7f);
                DungeonIcon(label, paid ? "pass_premium" : "pass_reward", 38f, 0f);
                Centred(label, paid ? "Premium" : "Free", 16f, paid ? Gold : Color.white, true).style.marginTop = new StyleLength(4f);
                Centred(label, !paid ? "For everyone" : premium ? "Unlocked" : "Locked", 13f, paid && premium ? Good : Faint);
                labels.Add(label);
            }
        }

        private static VisualElement PassColumn(JsonElement one, int number, int tier, float share, string season)
        {
            bool milestone = one.GetProperty("milestone").GetBoolean(), reached = number <= tier;
            var column = new VisualElement();
            column.style.width = new StyleLength(milestone ? MilestoneWide : CardWide);
            column.style.flexShrink = new StyleFloat(0f);

            var band = new VisualElement();
            band.style.height = new StyleLength(PassBand);
            band.style.alignItems = new StyleEnum<Align>(Align.Center);
            band.style.justifyContent = new StyleEnum<Justify>(Justify.Center);
            column.Add(band);
            // The line is the way from the tier before to this one, so each column has it up to its mark and the next has the rest.
            float wide = milestone ? MilestoneWide : CardWide, middle = PassBand / 2f - 3f;
            Piece(band, 0f, middle, wide, 6f).style.backgroundColor = new StyleColor(new Color(0.05f, 0.20f, 0.29f));
            float filled = reached ? number < tier ? wide : wide / 2f + wide / 2f * Mathf.Min(1f, share * 2f) : number == tier + 1 ? wide / 2f * Mathf.Clamp01(share * 2f - 1f) : 0f;
            if (filled > 0f) Piece(band, 0f, middle, filled, 6f).style.backgroundColor = new StyleColor(_passAccent);
            PassMark(band, number, milestone ? 40f : 32f, reached, milestone);

            foreach (string track in new[] { "free", "premium" }) column.Add(PassCard(one, number, track, milestone, season));
            return column;
        }

        /// <summary>A tier's number in its round mark: full of the season's colour once reached, and golden at a milestone.</summary>
        private static void PassMark(VisualElement into, int number, float size, bool reached, bool milestone)
        {
            var mark = new VisualElement();
            mark.pickingMode = PickingMode.Ignore;
            mark.style.width = mark.style.height = new StyleLength(size);
            mark.style.flexShrink = new StyleFloat(0f);
            mark.style.justifyContent = new StyleEnum<Justify>(Justify.Center);
            var edge = milestone ? Gold : reached ? _passAccent : Edge;
            Framed(mark, reached ? milestone ? new Color(0.36f, 0.26f, 0.08f) : new Color(0.04f, 0.27f, 0.37f) : Deep, edge, size / 2f);
            mark.style.borderLeftWidth = mark.style.borderRightWidth = mark.style.borderTopWidth = mark.style.borderBottomWidth = new StyleFloat(milestone || size > 45f ? 3f : 2f);
            Centred(mark, number.ToString(CultureInfo.InvariantCulture), size * 0.42f, reached ? Color.white : milestone ? Gold : Quiet, true);
            into.Add(mark);
        }

        /// <summary>What a tier gives on one of the tracks. Where it waits, its foot claims it; that stands beside what chooses the card, so a press is only one of the two.</summary>
        private static VisualElement PassCard(JsonElement one, int number, string track, bool milestone, string season)
        {
            var place = new VisualElement();
            place.style.height = new StyleLength(RewardHigh);
            place.style.marginBottom = new StyleLength(PassGap);
            place.style.marginLeft = place.style.marginRight = new StyleLength(3f);
            place.style.flexShrink = new StyleFloat(0f);
            string state = one.GetProperty(track + "State").GetString();
            if (state == "none")
            {
                place.style.justifyContent = new StyleEnum<Justify>(Justify.Center);
                Framed(place, new Color(0f, 0.07f, 0.12f, 0.6f), new Color(0.05f, 0.17f, 0.23f), 7f);
                Centred(place, "-", 16f, new Color(0.2f, 0.34f, 0.42f));
                return place;
            }
            var rewards = one.GetProperty(track).EnumerateArray().ToList();
            bool open = state == "open";
            string art = open ? "pass_card_open" : milestone ? "pass_card_milestone" : state == "claimed" ? "pass_card_off" : "pass_card";
            Round(place, 7f);
            Light(place, art, open ? ReadyGround : Raised, open || milestone ? art : "pass_card_hover", AchievementTile);

            var choose = Grown(place);
            choose.pickingMode = PickingMode.Position;
            choose.style.alignItems = new StyleEnum<Align>(Align.Center);
            choose.style.paddingTop = new StyleLength(9f);
            OnPress(choose, () =>
            {
                _passTier = number;
                _passTrack = track;
                _passSaid = "";
                DrawPassChosen();
                DrawPassFoot();
            });
            var pictures = AdminItemsUi.Row();
            pictures.pickingMode = PickingMode.Ignore;
            pictures.style.justifyContent = new StyleEnum<Justify>(Justify.Center);
            choose.Add(pictures);
            float size = rewards.Count > 1 ? 50f : 56f;
            foreach (var reward in rewards.Take(2))
            {
                var picture = PassPicture(reward, size);
                if (state == "claimed") picture.style.opacity = new StyleFloat(0.45f);
                pictures.Add(picture);
            }
            int count = rewards[0].GetProperty("count").GetInt32();
            string type = rewards[0].GetProperty("type").GetString();
            string name = rewards.Count > 1 ? $"{rewards.Count} rewards" : type == "item" && count > 1 ? $"{count} x {PassName(rewards[0])}" : PassName(rewards[0]);
            float wide = (milestone ? MilestoneWide : CardWide) - 10f;
            var words = new VisualElement();
            words.pickingMode = PickingMode.Ignore;
            words.style.width = new StyleLength(wide);
            words.style.flexGrow = new StyleFloat(1f);
            words.style.justifyContent = new StyleEnum<Justify>(Justify.Center);
            choose.Add(words);
            // Two lines of it, and what is left of a longer one ends in dots.
            var lines = Broken(name, 12f, wide, true);
            if (lines.Count > 2) lines = new List<string> { lines[0], string.Join(" ", lines.Skip(1)) };
            foreach (string part in lines) Cut(Centred(words, part, 12f, state == "claimed" ? Quiet : Color.white, true));

            if (open)
            {
                var claim = new VisualElement();
                claim.style.height = new StyleLength(28f);
                claim.style.flexShrink = new StyleFloat(0f);
                claim.style.marginLeft = claim.style.marginRight = new StyleLength(7f);
                claim.style.marginBottom = new StyleLength(7f);
                claim.style.justifyContent = new StyleEnum<Justify>(Justify.Center);
                Round(claim, 5f);
                Light(claim, "", new Color(0.13f, 0.50f, 0.34f), "", new Color(0.19f, 0.65f, 0.44f));
                Centred(claim, "Claim", 14f, Color.white, true);
                OnPress(claim, () => PassDo("claim", season, number, track));
                place.Add(claim);
            }
            else
            {
                var foot = AdminItemsUi.Row();
                foot.pickingMode = PickingMode.Ignore;
                foot.style.height = new StyleLength(26f);
                foot.style.flexShrink = new StyleFloat(0f);
                foot.style.alignItems = new StyleEnum<Align>(Align.Center);
                foot.style.justifyContent = new StyleEnum<Justify>(Justify.Center);
                foot.style.marginBottom = new StyleLength(5f);
                place.Add(foot);
                DungeonIcon(foot, state == "claimed" ? "dungeon_done" : state == "premium" ? "pass_premium" : "pass_lock", 14f, 4f);
                Line(foot, PassStateName(state), 11f, state == "claimed" ? Good : state == "premium" ? Gold : Quiet);
            }
            var edge = new VisualElement();
            edge.pickingMode = PickingMode.Ignore;
            edge.style.position = new StyleEnum<Position>(Position.Absolute);
            edge.style.left = edge.style.right = edge.style.top = edge.style.bottom = new StyleLength(0f);
            Framed(edge, Color.clear, Ice, 7f);
            edge.style.borderLeftWidth = edge.style.borderRightWidth = edge.style.borderTopWidth = edge.style.borderBottomWidth = new StyleFloat(2f);
            edge.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.None);
            place.Add(edge);
            PassEdges[number + track] = edge;
            return place;
        }

        private static string PassStateName(string state) => state switch { "open" => "Ready to claim", "claimed" => "Claimed", "premium" => "Premium required", _ => "Locked" };

        private static string _passChosenDrawn = "";

        /// <summary>The chosen tier under the track: each thing it gives, which opens larger when pressed, and the buttons.</summary>
        private static void DrawPassChosen()
        {
            if (_passChosen?.panel == null && _passChosen?.hierarchy.parent == null || _pass is not { } all || !all.TryGetProperty("tiers", out var tiers)) return;
            foreach (var edge in PassEdges) edge.Value.style.display = new StyleEnum<DisplayStyle>(edge.Key == _passTier + _passTrack ? DisplayStyle.Flex : DisplayStyle.None);
            string now = _passTier + _passTrack + _passDrawn.GetHashCode();
            if (now == _passChosenDrawn) return;
            _passChosenDrawn = now;
            _passChosen.Clear();
            var one = tiers.EnumerateArray().FirstOrDefault(t => t.GetProperty("tier").GetInt32() == _passTier);
            if (one.ValueKind != JsonValueKind.Object) return;
            string state = one.GetProperty(_passTrack + "State").GetString(), season = all.GetProperty("season").GetProperty("id").GetString(), track = _passTrack;
            int number = _passTier;

            var about = new VisualElement();
            about.pickingMode = PickingMode.Ignore;
            about.style.width = new StyleLength(150f);
            about.style.flexShrink = new StyleFloat(0f);
            _passChosen.Add(about);
            Line(about, $"Tier {number}", 21f, one.GetProperty("milestone").GetBoolean() ? Gold : Color.white, true);
            Line(about, track == "free" ? "Free track" : "Premium track", 14f, track == "free" ? Faint : Gold);
            Line(about, PassStateName(state), 14f, state == "open" ? Ready : state == "claimed" ? Good : state == "premium" ? Gold : Quiet, true);

            var rewards = Grown(_passChosen);
            rewards.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
            rewards.style.height = new StyleLength(74f);
            foreach (var reward in one.GetProperty(track).EnumerateArray())
            {
                var it = reward;
                var card = AdminItemsUi.Row();
                card.style.flexGrow = new StyleFloat(1f);
                card.style.flexBasis = new StyleLength(0f);
                card.style.minWidth = new StyleLength(0f);
                card.style.maxWidth = new StyleLength(330f);
                card.style.alignItems = new StyleEnum<Align>(Align.Center);
                card.style.paddingLeft = new StyleLength(8f);
                card.style.marginRight = new StyleLength(8f);
                Round(card, 7f);
                Light(card, "pass_card", Deep, "pass_card_hover", AchievementTile);
                card.Add(PassPicture(reward, 58f));
                var words = Grown(card);
                words.style.marginLeft = new StyleLength(8f);
                int count = reward.GetProperty("count").GetInt32();
                Cut(Line(words, reward.GetProperty("type").GetString() == "item" && count > 1 ? $"{count} x {PassName(reward)}" : PassName(reward), 15f, Color.white, true));
                Line(words, PassKind(reward), 13f, Faint);
                Line(words, "Look closer", 12.5f, Ice);
                OnPress(card, () => PreviewPass(it));
                rewards.Add(card);
            }

            var buttons = new VisualElement();
            buttons.style.width = new StyleLength(176f);
            buttons.style.flexShrink = new StyleFloat(0f);
            _passChosen.Add(buttons);
            var claim = Press("Claim Reward", state == "open", () => PassDo("claim", season, number, track));
            claim.style.marginBottom = new StyleLength(6f);
            claim.style.marginRight = new StyleLength(0f);
            buttons.Add(claim);
            int waiting = all.GetProperty("waiting").GetInt32();
            var every = Press(waiting > 0 ? $"Claim All ({waiting})" : "Claim All", waiting > 0, () => PassDo("claimall", season));
            every.style.marginRight = new StyleLength(0f);
            buttons.Add(every);
        }

        private static string PassName(JsonElement reward)
        {
            string type = reward.GetProperty("type").GetString(), name = reward.GetProperty("name").GetString() ?? "";
            int id = reward.GetProperty("id").GetInt32();
            if (name.Length > 0) return name;
            if (type is "item" or "cosmetic") name = KeyName(id);
            return name.Length > 0 ? name : $"{Capital(type)} {id}";
        }

        private static string PassKind(JsonElement reward) => reward.GetProperty("type").GetString() switch
        {
            "kamas" => "Kamas",
            "cosmetic" => "Cosmetic, for the whole account",
            "title" => "Title, for the whole account",
            "emote" => "Emote, for the whole account",
            _ => reward.GetProperty("bound").GetBoolean() ? "Item, cannot be traded" : "Item",
        };

        private static VisualElement PassPicture(JsonElement reward, float size)
        {
            string type = reward.GetProperty("type").GetString();
            if (type is "item" or "cosmetic")
            {
                var item = ItemPicture(reward.GetProperty("id").GetInt32(), size);
                item.pickingMode = PickingMode.Ignore;
                return item;
            }
            var picture = new VisualElement();
            picture.pickingMode = PickingMode.Ignore;
            picture.style.width = picture.style.height = new StyleLength(size);
            picture.style.flexShrink = new StyleFloat(0f);
            AscendiaArt.Back(picture, type == "kamas" ? "pass_kamas" : type == "title" ? "pass_title" : "pass_emote", Color.clear);
            return picture;
        }

        /// <summary>A reward large, over the window, with what it is: to look at before it is earned.</summary>
        private static void PreviewPass(JsonElement reward)
        {
            var body = Windows[Challenges].Body;
            if (body == null) return;
            _passPreview?.RemoveFromHierarchy();
            var shade = _passPreview = new VisualElement();
            shade.style.position = new StyleEnum<Position>(Position.Absolute);
            shade.style.left = shade.style.right = shade.style.top = shade.style.bottom = new StyleLength(0f);
            shade.style.alignItems = new StyleEnum<Align>(Align.Center);
            shade.style.justifyContent = new StyleEnum<Justify>(Justify.Center);
            shade.style.backgroundColor = new StyleColor(new Color(0f, 0.03f, 0.06f, 0.82f));
            body.Add(shade);
            var card = new VisualElement();
            card.style.width = new StyleLength(480f);
            card.style.flexShrink = new StyleFloat(0f);
            card.style.alignItems = new StyleEnum<Align>(Align.Center);
            card.style.paddingLeft = card.style.paddingRight = card.style.paddingTop = card.style.paddingBottom = new StyleLength(22f);
            Framed(card, Deep, _passAccent, 10f);
            shade.Add(card);
            var ring = Picture(card, 250f);
            ring.style.alignItems = new StyleEnum<Align>(Align.Center);
            ring.style.justifyContent = new StyleEnum<Justify>(Justify.Center);
            AscendiaArt.Back(ring, "medallion", Color.clear);
            ring.Add(PassPicture(reward, 168f));
            int count = reward.GetProperty("count").GetInt32();
            Centred(card, reward.GetProperty("type").GetString() == "item" && count > 1 ? $"{count} x {PassName(reward)}" : PassName(reward), 22f, Color.white, true).style.marginTop = new StyleLength(8f);
            Centred(card, PassKind(reward), 14f, Ice);
            string about = reward.GetProperty("note").GetString() ?? "", type = reward.GetProperty("type").GetString();
            if (about.Length == 0 && type is "item" or "cosmetic")
                try { about = Regex.Replace(DataOf(reward.GetProperty("id").GetInt32())?.description ?? "", "<[^>]*>", ""); } catch { }
            else if (about.Length == 0 && type == "title") about = "A title to wear under your name.";
            var words = new VisualElement();
            words.pickingMode = PickingMode.Ignore;
            words.style.marginTop = new StyleLength(10f);
            words.style.marginBottom = new StyleLength(14f);
            card.Add(words);
            foreach (string line in Broken(about.Replace("\n", " "), 14f, 420f, false).Take(7)) Centred(words, line, 14f, Faint);
            card.Add(Press("Close", true, () =>
            {
                _passPreview?.RemoveFromHierarchy();
                _passPreview = null;
            }));
        }

        // ─── The challenges ─────────────────────────────────────────────────────────────

        private static void DrawDaily(VisualElement into, JsonElement daily)
        {
            var tasks = daily.GetProperty("tasks").EnumerateArray().ToList();
            int done = tasks.Count(t => t.GetProperty("done").GetBoolean()), xp = daily.GetProperty("xp").GetInt32(), bonus = daily.GetProperty("bonus").GetInt32();
            PassTitle(into, "pass_daily", "Daily Challenges", "Five new ones every midnight. What any of your characters does counts.".Replace("Five", tasks.Count == 5 ? "Five" : tasks.Count.ToString(CultureInfo.InvariantCulture)), "New ones in ", daily.GetProperty("resetIn").GetDouble());
            var list = Grown(into);
            foreach (var task in tasks) PassTask(list, task, xp, 84f);
            PassBonus(list, "All of today's challenges", done, tasks.Count, bonus, 74f);
        }

        private static void DrawWeekly(VisualElement into, JsonElement weekly)
        {
            var weeks = weekly.GetProperty("weeks").EnumerateArray().ToList();
            double reset = weekly.GetProperty("resetIn").GetDouble();
            int xp = weekly.GetProperty("xp").GetInt32(), bonus = weekly.GetProperty("bonus").GetInt32(), now = weeks.Count > 0 ? weeks[0].GetProperty("week").GetInt32() : 0;
            PassTitle(into, "pass_weekly", $"Weekly Challenges - week {now} of {weekly.GetProperty("last").GetInt32()}", "New ones every Monday. Those of earlier weeks stay open until the season ends.", reset > 0 ? "New ones in " : "This is the last week", reset);
            _passScroll = new ScrollView(ScrollViewMode.Vertical);
            _passScroll.style.flexGrow = new StyleFloat(1f);
            _passScroll.style.flexBasis = new StyleLength(0f);
            _passScroll.style.minHeight = new StyleLength(0f);
            into.Add(_passScroll);
            foreach (var week in weeks)
            {
                int number = week.GetProperty("week").GetInt32();
                var tasks = week.GetProperty("tasks").EnumerateArray().ToList();
                int done = tasks.Count(t => t.GetProperty("done").GetBoolean());
                var box = new VisualElement();
                box.style.flexShrink = new StyleFloat(0f);
                box.style.marginBottom = new StyleLength(10f);
                box.style.marginRight = new StyleLength(6f);
                box.style.paddingLeft = box.style.paddingRight = box.style.paddingTop = new StyleLength(10f);
                box.style.paddingBottom = new StyleLength(3f);
                Framed(box, Deep, number == now ? _passAccent : Edge, 8f);
                _passScroll.Add(box);
                var head = AdminItemsUi.Row();
                head.style.alignItems = new StyleEnum<Align>(Align.Center);
                head.style.height = new StyleLength(28f);
                head.style.marginBottom = new StyleLength(6f);
                box.Add(head);
                Line(head, $"Week {number}", 18f, Color.white, true).style.marginRight = new StyleLength(10f);
                if (number == now) Pill(head, "This week", _passAccent, Deep);
                Grown(head);
                Line(head, done == tasks.Count ? "Completed" : $"{done} of {tasks.Count} done", 14f, done == tasks.Count ? Good : Faint, true);
                foreach (var task in tasks) PassTask(box, task, xp, 66f);
                PassBonus(box, $"All of week {number}", done, tasks.Count, bonus, 48f);
            }
        }

        private static void PassTitle(VisualElement into, string picture, string title, string text, string before, double left)
        {
            var head = Box(into, 72f);
            head.style.paddingLeft = head.style.paddingRight = new StyleLength(16f);
            head.style.marginBottom = new StyleLength(10f);
            Framed(head, Raised, Edge, 8f);
            DungeonIcon(head, picture, 38f, 14f);
            var words = Grown(head);
            Line(words, title, 20f, Color.white, true);
            Cut(Line(words, text, 14f, Faint));
            DungeonIcon(head, "pass_clock", 20f, 7f);
            if (left > 0) Clock(head, before, left, 16f, Color.white);
            else Line(head, before, 16f, Color.white, true);
        }

        private static void PassTask(VisualElement into, JsonElement task, int xp, float high)
        {
            bool done = task.GetProperty("done").GetBoolean();
            long progress = task.GetProperty("progress").GetInt64(), goal = task.GetProperty("goal").GetInt64();
            var line = Box(into, high);
            line.style.paddingLeft = new StyleLength(14f);
            line.style.paddingRight = new StyleLength(16f);
            line.style.marginBottom = new StyleLength(7f);
            Round(line, 7f);
            AscendiaArt.Back(line, done ? "pass_card_off" : "pass_card", Raised);
            string own = "task_" + task.GetProperty("type").GetString();
            DungeonIcon(line, AscendiaArt.Picture(own) != null ? own : "task_fights", high * 0.52f, 14f).style.opacity = new StyleFloat(done ? 0.5f : 1f);
            var words = Grown(line);
            Cut(Line(words, task.GetProperty("text").GetString(), 16f, done ? Quiet : Color.white, true));
            var row = AdminItemsUi.Row();
            row.style.alignItems = new StyleEnum<Align>(Align.Center);
            row.style.marginTop = new StyleLength(5f);
            words.Add(row);
            PassBar(Grown(row), goal > 0 ? progress / (float)goal : 0f, 10f, done ? Ready : _passAccent);
            var figures = new VisualElement();
            figures.pickingMode = PickingMode.Ignore;
            figures.style.width = new StyleLength(96f);
            row.Add(figures);
            Centred(figures, string.Format(CultureInfo.InvariantCulture, "{0:N0} / {1:N0}", progress, goal), 14f, done ? Good : Faint, true);
            PassXp(line, xp, done);
        }

        private static void PassBonus(VisualElement into, string text, int done, int all, int bonus, float high)
        {
            if (bonus <= 0 || all == 0) return;
            bool had = done >= all;
            var line = Box(into, high);
            line.style.paddingLeft = new StyleLength(14f);
            line.style.paddingRight = new StyleLength(16f);
            line.style.marginBottom = new StyleLength(7f);
            Round(line, 7f);
            AscendiaArt.Back(line, had ? "pass_card_off" : "pass_card_milestone", Raised);
            DungeonIcon(line, "pass_reward", high * 0.52f, 14f);
            Cut(Line(Grown(line), $"{text}: {done} of {all}", 16f, had ? Quiet : Color.white, true));
            PassXp(line, bonus, had);
        }

        private static void PassXp(VisualElement into, int xp, bool done)
        {
            var side = AdminItemsUi.Row();
            side.style.width = new StyleLength(132f);
            side.style.flexShrink = new StyleFloat(0f);
            side.style.alignItems = new StyleEnum<Align>(Align.Center);
            side.style.justifyContent = new StyleEnum<Justify>(Justify.FlexEnd);
            into.Add(side);
            DungeonIcon(side, done ? "dungeon_done" : "pass_tab", 22f, 7f);
            Line(side, string.Format(CultureInfo.InvariantCulture, "+{0:N0} XP", xp), 17f, done ? Good : Ice, true);
        }

        // ─── The dungeon of the day ─────────────────────────────────────────────────────

        private static void DrawFeatured(VisualElement into, JsonElement it)
        {
            if (it.ValueKind != JsonValueKind.Object)
            {
                PassNothing(into, "No dungeon is featured today", "Come back after midnight.");
                return;
            }
            bool done = it.GetProperty("done").GetBoolean();
            int xp = it.GetProperty("xp").GetInt32();
            PassTitle(into, "dungeons", "Featured Dungeon", $"Win its last fight today with any of your characters for {xp} Pass XP, once a day.", "Next one in ", it.GetProperty("resetIn").GetDouble());

            var card = Grown(into);
            card.style.overflow = new StyleEnum<Overflow>(Overflow.Hidden);
            Framed(card, Deep, Edge, 8f);
            var hall = new VisualElement();
            // As high as the picture is for its width, or its ring would not be round.
            hall.style.height = new StyleLength(328f);
            hall.style.flexShrink = new StyleFloat(0f);
            AscendiaArt.Back(hall, "dungeon_hall", Raised);
            card.Add(hall);
            BossPicture(Within(hall, 14.7f, 46.9f), it.GetProperty("portrait").GetInt32(), 104f);
            int stars = it.GetProperty("stars").GetInt32();
            if (stars > 0)
            {
                var row = Within(hall, 66f, 9f);
                for (int i = 0; i < 5; i++) DungeonIcon(row, i < stars ? "dungeon_star" : "dungeon_star_none", 22f, i < 4 ? 6f : 0f);
            }
            Centred(Within(hall, 76f, 12f), it.GetProperty("name").GetString(), 27f, Color.white, true);
            Centred(Within(hall, 88f, 9f), it.GetProperty("bosses").GetString(), 15f, Faint);

            var inside = Grown(card);
            inside.style.paddingLeft = inside.style.paddingRight = new StyleLength(18f);
            inside.style.paddingTop = new StyleLength(8f);
            inside.style.paddingBottom = new StyleLength(10f);
            inside.style.justifyContent = new StyleEnum<Justify>(Justify.SpaceBetween);
            var facts = PassFacts(inside);
            Fact(facts, "dungeon_level", "Recommended level", it.GetProperty("level").GetInt32().ToString(CultureInfo.InvariantCulture), 0.7f, false);
            Fact(facts, "dungeon_place", "Entrance", $"{it.GetProperty("area").GetString()} [{it.GetProperty("x").GetInt32()},{it.GetProperty("y").GetInt32()}]", 1.2f, true);
            string keeper = it.GetProperty("keeper").GetString() ?? "";
            if (keeper.Length > 0) Fact(facts, "dungeon_keeper", "Guardian", keeper, 1f, true);
            var more = PassFacts(inside);
            Fact(more, "dungeon_key", "To go in", it.GetProperty("door").GetString(), 1.2f, false);
            Fact(more, "task_fights", "Difficulty", $"Any counts. Yours: {it.GetProperty("difficulty").GetString()}", 1f, true);

            var reward = Box(inside, 52f);
            reward.style.paddingLeft = new StyleLength(14f);
            reward.style.paddingRight = new StyleLength(14f);
            Framed(reward, done ? ReadyGround : new Color(0.16f, 0.13f, 0.06f), done ? Ready : Gold, 7f);
            DungeonIcon(reward, done ? "dungeon_done" : "pass_reward", 30f, 12f);
            var words = Grown(reward);
            Line(words, "Featured reward", 13f, Faint);
            Line(words, done ? "Completed today: the reward is yours" : "Not completed yet today", 16f, done ? Good : Color.white, true);
            PassXp(reward, xp, done);

            var go = new VisualElement();
            go.style.height = new StyleLength(44f);
            go.style.flexShrink = new StyleFloat(0f);
            go.style.justifyContent = new StyleEnum<Justify>(Justify.Center);
            Light(go, "button", new Color(0.42f, 0.33f, 0.14f, 1f), "button_hover", new Color(0.56f, 0.44f, 0.18f, 1f));
            Centred(go, "Travel to the entrance", 18f, Color.white, true);
            OnPress(go, () => PassDo("travel", ""));
            inside.Add(go);
        }

        private static VisualElement PassFacts(VisualElement into)
        {
            var facts = AdminItemsUi.Row();
            facts.style.height = new StyleLength(50f);
            facts.style.flexShrink = new StyleFloat(0f);
            Framed(facts, Raised, Edge, 6f);
            into.Add(facts);
            return facts;
        }

        // ─── Pieces ─────────────────────────────────────────────────────────────────────

        /// <summary>What takes the room that is left.</summary>
        private static VisualElement Grown(VisualElement into)
        {
            var grown = new VisualElement();
            grown.pickingMode = PickingMode.Ignore;
            grown.style.flexGrow = new StyleFloat(1f);
            grown.style.flexBasis = new StyleLength(0f);
            grown.style.minWidth = grown.style.minHeight = new StyleLength(0f);
            into.Add(grown);
            return grown;
        }

        private static VisualElement Pill(VisualElement into, string text, Color ground, Color colour)
        {
            var pill = new VisualElement();
            pill.pickingMode = PickingMode.Ignore;
            pill.style.height = new StyleLength(20f);
            pill.style.minWidth = new StyleLength(20f);
            pill.style.flexShrink = new StyleFloat(0f);
            pill.style.paddingLeft = pill.style.paddingRight = new StyleLength(7f);
            pill.style.justifyContent = new StyleEnum<Justify>(Justify.Center);
            pill.style.backgroundColor = new StyleColor(ground);
            Round(pill, 10f);
            Centred(pill, text, 12.5f, colour, true);
            into.Add(pill);
            return pill;
        }

        private static void PassBar(VisualElement into, float share, float high, Color colour)
        {
            var track = new VisualElement();
            track.pickingMode = PickingMode.Ignore;
            track.style.height = new StyleLength(high);
            track.style.flexShrink = new StyleFloat(0f);
            track.style.overflow = new StyleEnum<Overflow>(Overflow.Hidden);
            Framed(track, new Color(0f, 0.05f, 0.09f), Edge, high / 2f);
            into.Add(track);
            var done = new VisualElement();
            done.style.height = new StyleLength(new Length(100f, LengthUnit.Percent));
            done.style.width = new StyleLength(new Length(Mathf.Clamp01(share) * 100f, LengthUnit.Percent));
            done.style.backgroundColor = new StyleColor(colour);
            Round(done, high / 2f);
            track.Add(done);
        }

        private static void Clock(VisualElement into, string before, double left, float size, Color colour)
        {
            var label = Line(into, before + Lasting(left - (Time.realtimeSinceStartup - _passAt)), size, colour, true).hierarchy[0].TryCast<TextElement>();
            if (label != null) PassClocks.Add(new PassClock { Label = label, Left = left, Before = before });
        }

        // ─── The button's number and the news ───────────────────────────────────────────

        private static VisualElement _passBadge;
        private static string _passBadgeFor = "";

        /// <summary>How many rewards wait, on the corner of the window's button.</summary>
        private static void PassBadge()
        {
            if (!Tiles.TryGetValue(Challenges, out var tile)) return;
            int waiting = _state?.PassWaiting ?? 0;
            string now = waiting > 99 ? "99+" : waiting > 0 ? waiting.ToString(CultureInfo.InvariantCulture) : "";
            if (_passBadge != null && _passBadge.hierarchy.parent?.Pointer == tile.Pointer && _passBadgeFor == now) return;
            _passBadge?.RemoveFromHierarchy();
            _passBadgeFor = now;
            _passBadge = Pill(tile, now, Ready, new Color(0.02f, 0.13f, 0.09f));
            _passBadge.style.position = new StyleEnum<Position>(Position.Absolute);
            _passBadge.style.top = _passBadge.style.right = new StyleLength(-3f);
            _passBadge.style.height = _passBadge.style.minWidth = new StyleLength(17f);
            _passBadge.style.paddingLeft = _passBadge.style.paddingRight = new StyleLength(4f);
            _passBadge.style.display = new StyleEnum<DisplayStyle>(now.Length > 0 ? DisplayStyle.Flex : DisplayStyle.None);
        }

        private const float NewsLasts = 6f, NewsFades = 0.5f;
        private const int NewsAtOnce = 3;
        private static readonly Queue<(string Kind, string Title, string Text)> PassNews = new Queue<(string, string, string)>();
        private static readonly List<(VisualElement Card, float Since)> NewsShown = new List<(VisualElement, float)>();
        private static VisualElement _newsColumn;

        /// <summary>The cards under the top of the screen: a few at a time, gone by themselves, and never in the way of the mouse.</summary>
        private static void TickNews()
        {
            float now = Time.realtimeSinceStartup;
            for (int i = NewsShown.Count - 1; i >= 0; i--)
            {
                var (card, since) = NewsShown[i];
                float age = now - since;
                if (age > NewsLasts || card.panel == null && age > 1f)
                {
                    card.RemoveFromHierarchy();
                    NewsShown.RemoveAt(i);
                }
                else card.style.opacity = new StyleFloat(Mathf.Clamp01(Mathf.Min(age / NewsFades + 0.2f, (NewsLasts - age) / NewsFades)));
            }
            if (NewsShown.Count == 0 && PassNews.Count == 0)
            {
                _newsColumn?.RemoveFromHierarchy();
                _newsColumn = null;
                return;
            }
            if (PassNews.Count == 0 || NewsShown.Count >= NewsAtOnce || !Shown) return;
            if (_newsColumn?.panel == null)
            {
                var layer = AdminItemsUi.FindLayer() ?? Layer();
                _newsColumn = new VisualElement();
                _newsColumn.name = "JondoAscendiaNews";
                _newsColumn.pickingMode = PickingMode.Ignore;
                _newsColumn.style.position = new StyleEnum<Position>(Position.Absolute);
                _newsColumn.style.left = _newsColumn.style.right = new StyleLength(0f);
                _newsColumn.style.top = new StyleLength(64f);
                _newsColumn.style.alignItems = new StyleEnum<Align>(Align.Center);
                layer.Add(_newsColumn);
            }
            _newsColumn.BringToFront();
            var (kind, title, text) = PassNews.Dequeue();
            var one = Box(_newsColumn, 62f);
            one.pickingMode = PickingMode.Ignore;
            one.style.width = new StyleLength(430f);
            one.style.marginBottom = new StyleLength(6f);
            one.style.paddingLeft = one.style.paddingRight = new StyleLength(14f);
            Framed(one, new Color(0.008f, 0.10f, 0.165f, 0.97f), kind is "reward" or "tier" ? Gold : Ice, 8f);
            DungeonIcon(one, kind switch { "daily" => "pass_daily", "weekly" => "pass_weekly", "featured" => "dungeons", "reward" => "pass_reward", _ => "pass_crystal" }, 38f, 12f);
            var words = Grown(one);
            Cut(Line(words, title, 16f, Color.white, true));
            Cut(Line(words, text, 13.5f, Faint));
            NewsShown.Add((one, now));
        }

        /// <summary>The pass in the server's look at the buttons; a server from before it, or one where it is off, has none.</summary>
        private static void ReadPass(JsonElement root, State into)
        {
            if (!root.TryGetProperty("pass", out var pass) || pass.ValueKind != JsonValueKind.Object) return;
            into.PassOn = true;
            into.PassWaiting = pass.GetProperty("waiting").GetInt32();
            into.PassRevision = pass.GetProperty("revision").GetInt32();
            foreach (var one in pass.GetProperty("news").EnumerateArray())
                into.PassNews.Add((one.GetProperty("kind").GetString() ?? "", one.GetProperty("title").GetString() ?? "", one.GetProperty("text").GetString() ?? ""));
        }
    }
}
