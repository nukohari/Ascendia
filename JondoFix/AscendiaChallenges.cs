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
        private const float ChallengesWide = 1180f, ChallengesHigh = 846f, TrackLabel = 112f, CardWide = 122f, MilestoneWide = 144f, RewardHigh = 142f;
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
            _passTier = _passWeek = 0;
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
            string now = string.Join("|", AscendiaArt.Version, _passTab, _passWeek, _passText);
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
            _passFoot.style.height = new StyleLength(22f);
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
            var row = Lying(into);
            row.style.height = new StyleLength(46f);
            row.style.flexShrink = new StyleFloat(0f);
            row.style.marginBottom = new StyleLength(10f);
            foreach (var (id, name, picture) in PassTabs)
            {
                bool chosen = id == _passTab;
                var tab = Lying(row);
                tab.pickingMode = PickingMode.Position;
                tab.style.height = new StyleLength(46f);
                tab.style.flexShrink = new StyleFloat(0f);
                tab.style.paddingLeft = new StyleLength(14f);
                tab.style.paddingRight = new StyleLength(18f);
                tab.style.marginRight = new StyleLength(6f);
                Light(tab, chosen ? "pass_tab_on" : "pass_tab_off", chosen ? AchievementTile : Deep, chosen ? "pass_tab_on" : "pass_row", AchievementTile);
                DungeonIcon(tab, picture, 28f, 9f);
                Lifted(Line(tab, name, 15.5f, chosen ? Color.white : Faint, true));
                int waiting = any && id == "pass" ? all.GetProperty("waiting").GetInt32() : 0;
                if (waiting > 0) Pill(tab, waiting.ToString(CultureInfo.InvariantCulture), Ready, new Color(0.02f, 0.13f, 0.09f)).style.marginLeft = new StyleLength(9f);
                OnPress(tab, () =>
                {
                    if (_passTab == id) return;
                    _passTab = id;
                    _passSaid = "";
                    _passToTier = id == "pass";
                    DrawChallenges();
                });
            }
            var potions = Lying(Grown(row), Justify.FlexEnd);
            potions.style.flexGrow = new StyleFloat(1f);
            foreach (var boost in all.GetProperty("boosts").EnumerateArray())
            {
                var one = Lying(potions);
                one.style.marginLeft = new StyleLength(8f);
                one.style.paddingLeft = new StyleLength(8f);
                one.style.paddingRight = new StyleLength(12f);
                one.style.height = new StyleLength(38f);
                one.style.flexShrink = new StyleFloat(0f);
                AscendiaArt.Back(one, "pass_panel", Deep);
                DungeonIcon(one, boost.GetProperty("kind").GetString() == "experience" ? "potion_xp_60" : "potion_drop_60", 30f, 6f);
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
                var line = Box(into, 50f);
                line.style.paddingLeft = new StyleLength(14f);
                line.style.marginBottom = new StyleLength(8f);
                AscendiaArt.Back(line, "pass_row_gold", ReadyGround);
                DungeonIcon(line, "pass_reward", 32f, 10f);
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
            AscendiaArt.Back(box, "pass_panel", Deep);
            DungeonIcon(box, "pass_gem", 130f, 0f);
            Lifted(Centred(box, title, 26f, Color.white, true)).style.marginTop = new StyleLength(6f);
            Flourish(box, 320f);
            foreach (string words in Broken(text, 15f, 620f, false)) Centred(box, words, 15f, Faint);
        }

        // ─── The pass ───────────────────────────────────────────────────────────────────

        private const float PassBand = 44f, PassGap = 8f, ShowWide = 176f;

        private static void DrawPass(VisualElement into, JsonElement all, JsonElement season, bool on)
        {
            int tier = all.GetProperty("tier").GetInt32();
            var tiers = all.GetProperty("tiers").EnumerateArray().ToList();
            string id = season.GetProperty("id").GetString();
            if (_passTier < 1 || _passTier > tiers.Count)
            {
                // The first that waits, or else what the next tier gives.
                var open = tiers.FirstOrDefault(t => t.GetProperty("freeState").GetString() == "open" || t.GetProperty("premiumState").GetString() == "open");
                _passTier = open.ValueKind == JsonValueKind.Object ? open.GetProperty("tier").GetInt32() : Math.Min(tiers.Count, tier + 1);
                _passTrack = open.ValueKind == JsonValueKind.Object && open.GetProperty("freeState").GetString() != "open" ? "premium" : "free";
            }
            DrawPassHead(into, all, season, tier, tiers.Count, on);

            var track = AdminItemsUi.Row();
            track.style.flexShrink = new StyleFloat(0f);
            track.style.height = new StyleLength(PassBand + 2f * RewardHigh + PassGap + 18f);
            into.Add(track);
            DrawPassLabels(track, all);
            var middle = Grown(track);
            // The two lanes the cards stand on, which do not move with them.
            for (int i = 0; i < 2; i++)
            {
                var lane = Piece(middle, 0f, PassBand + i * (RewardHigh + PassGap), 0f, RewardHigh);
                lane.style.width = new StyleLength(new Length(100f, LengthUnit.Percent));
                AscendiaArt.Back(lane, i == 0 ? "pass_lane" : "pass_lane_premium", Raised);
            }
            _passScroll = new ScrollView(ScrollViewMode.Horizontal);
            _passScroll.style.flexGrow = new StyleFloat(1f);
            _passScroll.style.flexBasis = new StyleLength(0f);
            _passScroll.style.minWidth = new StyleLength(0f);
            _passScroll.verticalScrollerVisibility = ScrollerVisibility.Hidden;
            _passScroll.contentContainer.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
            middle.Add(_passScroll);

            float done = all.GetProperty("into").GetSingle(), need = all.GetProperty("need").GetSingle();
            foreach (var one in tiers)
            {
                int number = one.GetProperty("tier").GetInt32();
                var column = PassColumn(one, number, tier, need > 0f ? done / need : 0f, id);
                _passScroll.Add(column);
                if (number == Math.Min(tiers.Count, tier + 1)) _passToScrollTo = column;
            }
            DrawPassShow(track, tiers, tier);

            _passChosen = Lying(into);
            _passChosen.style.flexGrow = new StyleFloat(1f);
            _passChosen.style.flexBasis = new StyleLength(0f);
            _passChosen.style.minHeight = new StyleLength(0f);
            _passChosen.style.marginTop = new StyleLength(8f);
            _passChosen.style.paddingLeft = _passChosen.style.paddingRight = new StyleLength(18f);
            AscendiaArt.Back(_passChosen, "pass_panel", Raised);
            _passChosenDrawn = "";
            DrawPassChosen();
        }

        /// <summary>The season's picture, with its name, how far the account is, and how long it still lasts.</summary>
        private static void DrawPassHead(VisualElement into, JsonElement all, JsonElement season, int tier, int last, bool on)
        {
            var hall = new VisualElement();
            hall.style.height = new StyleLength(196f);
            hall.style.flexShrink = new StyleFloat(0f);
            hall.style.marginBottom = new StyleLength(8f);
            hall.style.alignItems = new StyleEnum<Align>(Align.Center);
            hall.style.justifyContent = new StyleEnum<Justify>(Justify.Center);
            Framed(hall, Deep, new Color(0.25f, 0.58f, 0.67f), 4f);
            AscendiaArt.Back(hall, season.GetProperty("artwork").GetString(), Deep);
            into.Add(hall);

            long xp = all.GetProperty("xp").GetInt64(), done = all.GetProperty("into").GetInt64(), need = all.GetProperty("need").GetInt64(), total = all.GetProperty("total").GetInt64();
            var middle = new VisualElement();
            middle.pickingMode = PickingMode.Ignore;
            middle.style.width = new StyleLength(640f);
            middle.style.alignItems = new StyleEnum<Align>(Align.Center);
            hall.Add(middle);
            Lifted(Centred(middle, season.GetProperty("name").GetString(), 32f, new Color(1f, 0.94f, 0.80f), true));
            Centred(middle, season.GetProperty("tagline").GetString(), 14f, new Color(0.72f, 0.86f, 0.94f));
            Flourish(middle, 320f);

            var climb = Lying(middle);
            climb.style.width = new StyleLength(640f);
            climb.style.height = new StyleLength(72f);
            PassMedal(climb, "pass_medal", 78f, tier.ToString(CultureInfo.InvariantCulture), 28f, Color.white);
            var bars = Grown(climb);
            bars.style.marginLeft = new StyleLength(4f);
            bars.style.marginRight = new StyleLength(4f);
            bars.style.justifyContent = new StyleEnum<Justify>(Justify.Center);
            var words = Lying(bars, Justify.SpaceBetween);
            words.style.marginBottom = new StyleLength(3f);
            Lifted(Line(words, need > 0 ? $"Tier {tier}" : "Every tier reached", 15f, Color.white, true));
            Lifted(Line(words, need > 0 ? string.Format(CultureInfo.InvariantCulture, "{0:N0} / {1:N0} Pass XP", done, need) : string.Format(CultureInfo.InvariantCulture, "{0:N0} Pass XP", xp), 15f, Ice, true));
            PassBar(bars, need > 0 ? done / (float)need : 1f, 24f, _passAccent);
            if (need > 0) PassMedal(climb, "pass_medal_off", 62f, (tier + 1).ToString(CultureInfo.InvariantCulture), 20f, Quiet);

            var facts = Lying(middle, Justify.Center);
            facts.style.height = new StyleLength(28f);
            float share = total > 0 ? Mathf.Clamp01(xp / (float)total) : 0f;
            Chip(facts, "pass_tab", string.Format(CultureInfo.InvariantCulture, "{0:0}% of the season", Math.Floor(share * 100f)));
            Chip(facts, "pass_reward", $"Tier {tier} of {last}");
            if (on) Clock(Chip(facts, "pass_clock", null), "Ends in ", season.GetProperty("endsIn").GetDouble(), 13.5f, Color.white);
            else Chip(facts, "pass_clock", "This season has ended");
        }

        /// <summary>A picture and a few words on a dark strip.</summary>
        private static VisualElement Chip(VisualElement into, string picture, string text)
        {
            var chip = Lying(into);
            chip.style.height = new StyleLength(26f);
            chip.style.flexShrink = new StyleFloat(0f);
            chip.style.paddingLeft = new StyleLength(8f);
            chip.style.paddingRight = new StyleLength(12f);
            chip.style.marginLeft = chip.style.marginRight = new StyleLength(4f);
            Framed(chip, new Color(0f, 0.05f, 0.09f, 0.72f), new Color(0.20f, 0.45f, 0.55f, 0.8f), 13f);
            DungeonIcon(chip, picture, 20f, 6f);
            if (text != null) Line(chip, text, 13.5f, Color.white, true);
            return chip;
        }

        private static void Flourish(VisualElement into, float width)
        {
            var line = new VisualElement();
            line.pickingMode = PickingMode.Ignore;
            line.style.width = new StyleLength(width);
            line.style.height = new StyleLength(width / 16f);
            line.style.flexShrink = new StyleFloat(0f);
            AscendiaArt.Back(line, "pass_flourish", Color.clear);
            into.Add(line);
        }

        /// <summary>A six-sided medallion with a number or a picture in it.</summary>
        private static VisualElement PassMedal(VisualElement into, string art, float size, string text, float letters, Color colour)
        {
            var medal = DungeonIcon(into, art, size, 0f);
            medal.style.justifyContent = new StyleEnum<Justify>(Justify.Center);
            medal.style.alignItems = new StyleEnum<Align>(Align.Center);
            if (text != null) Lifted(Centred(medal, text, letters, colour, true));
            return medal;
        }

        /// <summary>What the two lanes are, beside them, and the way back to the account's own tier.</summary>
        private static void DrawPassLabels(VisualElement into, JsonElement all)
        {
            bool premium = all.GetProperty("premium").GetBoolean();
            var labels = new VisualElement();
            labels.style.width = new StyleLength(TrackLabel);
            labels.style.flexShrink = new StyleFloat(0f);
            labels.style.marginRight = new StyleLength(6f);
            into.Add(labels);

            var find = new VisualElement();
            find.style.height = new StyleLength(PassBand - 8f);
            find.style.marginBottom = new StyleLength(8f);
            find.style.flexShrink = new StyleFloat(0f);
            find.style.justifyContent = new StyleEnum<Justify>(Justify.Center);
            Light(find, "pass_row", Deep, "pass_row_over", AchievementTile);
            Lifted(Centred(find, "My tier", 14f, Color.white, true));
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
                AscendiaArt.Back(label, paid ? "pass_panel_gold" : "pass_panel", Raised);
                DungeonIcon(label, paid ? "pass_premium" : "pass_reward", 54f, 0f);
                Lifted(Centred(label, paid ? "Premium" : "Free", 17f, paid ? Gold : Color.white, true)).style.marginTop = new StyleLength(4f);
                Centred(label, !paid ? "For everyone" : premium ? "Unlocked" : "Locked", 12.5f, paid && premium ? Good : Faint);
                labels.Add(label);
            }
        }

        /// <summary>The next milestone, always in sight at the end of the track: what there is to climb for.</summary>
        private static void DrawPassShow(VisualElement into, List<JsonElement> tiers, int tier)
        {
            var next = tiers.FirstOrDefault(t => t.GetProperty("milestone").GetBoolean() && t.GetProperty("tier").GetInt32() > tier);
            if (next.ValueKind != JsonValueKind.Object) next = tiers.LastOrDefault(t => t.GetProperty("milestone").GetBoolean());
            if (next.ValueKind != JsonValueKind.Object) return;
            int number = next.GetProperty("tier").GetInt32(), left = number - tier;
            var show = new VisualElement();
            show.style.width = new StyleLength(ShowWide);
            show.style.height = new StyleLength(PassBand + 2f * RewardHigh + PassGap);
            show.style.marginLeft = new StyleLength(8f);
            show.style.flexShrink = new StyleFloat(0f);
            show.style.alignItems = new StyleEnum<Align>(Align.Center);
            show.style.justifyContent = new StyleEnum<Justify>(Justify.SpaceBetween);
            show.style.paddingTop = new StyleLength(13f);
            show.style.paddingBottom = new StyleLength(12f);
            Light(show, "pass_panel_gold", Raised, "pass_row_gold", AchievementTile);
            into.Add(show);
            OnPress(show, () => ChoosePass(number, "free"));

            var head = new VisualElement();
            head.pickingMode = PickingMode.Ignore;
            head.style.alignItems = new StyleEnum<Align>(Align.Center);
            show.Add(head);
            Centred(head, left > 0 ? "Next milestone" : "Last milestone", 13f, new Color(1f, 0.89f, 0.64f));
            Lifted(Centred(head, $"Tier {number}", 23f, Color.white, true));
            Flourish(head, 140f);

            var rewards = next.GetProperty("free").EnumerateArray().Concat(next.GetProperty("premium").EnumerateArray()).ToList();
            var best = rewards.FirstOrDefault(r => r.GetProperty("type").GetString() == "cosmetic");
            if (best.ValueKind != JsonValueKind.Object && rewards.Count > 0) best = rewards[0];
            if (best.ValueKind == JsonValueKind.Object)
            {
                var spot = Spotlit(show, best, 86f, 148f);
                spot.style.marginTop = spot.style.marginBottom = new StyleLength(-12f);
                var name = new VisualElement();
                name.pickingMode = PickingMode.Ignore;
                show.Add(name);
                foreach (string part in Broken(PassName(best), 13.5f, ShowWide - 26f, true).Take(2)) Lifted(Centred(name, part, 13.5f, Color.white, true));
            }
            var others = Lying(show, Justify.Center);
            others.style.flexShrink = new StyleFloat(0f);
            foreach (var reward in rewards.Where(r => r.GetRawText() != best.GetRawText()).Take(4))
            {
                var small = Lying(others, Justify.Center);
                small.style.width = small.style.height = new StyleLength(34f);
                small.style.marginLeft = small.style.marginRight = new StyleLength(2f);
                Framed(small, new Color(0f, 0.04f, 0.07f, 0.6f), new Color(0.62f, 0.45f, 0.18f), 4f);
                small.Add(PassPicture(reward, 27f));
            }
            Centred(show, left > 1 ? $"{left} tiers to go" : left == 1 ? "The next tier" : "Reached", 12.5f, left > 0 ? Ice : Good, true);
        }

        private static VisualElement PassColumn(JsonElement one, int number, int tier, float share, string season)
        {
            bool milestone = one.GetProperty("milestone").GetBoolean(), reached = number <= tier;
            var column = new VisualElement();
            float wide = milestone ? MilestoneWide : CardWide, middle = PassBand / 2f - 6f;
            column.style.width = new StyleLength(wide);
            column.style.flexShrink = new StyleFloat(0f);

            var band = new VisualElement();
            band.style.height = new StyleLength(PassBand);
            band.style.alignItems = new StyleEnum<Align>(Align.Center);
            band.style.justifyContent = new StyleEnum<Justify>(Justify.Center);
            column.Add(band);
            // The line is the way from the tier before to this one, so each column has it up to its mark and the next has the rest.
            Piece(band, 0f, middle, wide, 12f).style.backgroundColor = new StyleColor(new Color(0f, 0.04f, 0.07f));
            Piece(band, 0f, middle + 2f, wide, 8f).style.backgroundColor = new StyleColor(new Color(0.05f, 0.20f, 0.29f));
            float filled = reached ? number < tier ? wide : wide / 2f + wide / 2f * Mathf.Min(1f, share * 2f) : number == tier + 1 ? wide / 2f * Mathf.Clamp01(share * 2f - 1f) : 0f;
            if (filled > 0f)
            {
                Piece(band, 0f, middle + 2f, filled, 8f).style.backgroundColor = new StyleColor(_passAccent);
                Piece(band, 0f, middle + 3f, filled, 2f).style.backgroundColor = new StyleColor(new Color(1f, 1f, 1f, 0.55f));
            }
            PassMedal(band, (milestone ? "pass_mark_gold" : "pass_mark") + (reached ? "_on" : ""), milestone ? 46f : 38f, number.ToString(CultureInfo.InvariantCulture), milestone ? 17f : 14f,
                reached ? Color.white : milestone ? new Color(1f, 0.86f, 0.55f) : Quiet);

            foreach (string track in new[] { "free", "premium" }) column.Add(PassCard(one, number, track, milestone, season));
            return column;
        }

        private static void ChoosePass(int tier, string track)
        {
            _passTier = tier;
            _passTrack = track;
            _passSaid = "";
            DrawPassChosen();
            DrawPassFoot();
        }

        /// <summary>What a tier gives on one of the tracks. Where it waits, its foot claims it; that stands beside what chooses the card, so a press is only one of the two.</summary>
        private static VisualElement PassCard(JsonElement one, int number, string track, bool milestone, string season)
        {
            var place = new VisualElement();
            place.style.height = new StyleLength(RewardHigh);
            place.style.marginBottom = new StyleLength(PassGap);
            place.style.marginLeft = place.style.marginRight = new StyleLength(3f);
            place.style.flexShrink = new StyleFloat(0f);
            string state = one.GetProperty(track + "State").GetString(), wider = milestone ? "_wide" : "";
            if (state == "none")
            {
                // Nothing here: the lane goes on, with a small stone in it.
                place.style.justifyContent = new StyleEnum<Justify>(Justify.Center);
                place.style.alignItems = new StyleEnum<Align>(Align.Center);
                DungeonIcon(place, "pass_gem_empty", 30f, 0f).style.opacity = new StyleFloat(0.35f);
                return place;
            }
            var rewards = one.GetProperty(track).EnumerateArray().ToList();
            bool open = state == "open", claimed = state == "claimed";
            AscendiaArt.Back(place, $"pass_card_{(open ? "open" : claimed ? "done" : track)}{wider}", open ? ReadyGround : Raised);

            var choose = Grown(place);
            choose.pickingMode = PickingMode.Position;
            choose.style.alignItems = new StyleEnum<Align>(Align.Center);
            choose.style.paddingTop = new StyleLength(milestone ? 13f : 10f);
            OnPress(choose, () => ChoosePass(number, track));
            var pictures = Lying(choose, Justify.Center);
            pictures.style.height = new StyleLength(60f);
            if (claimed) pictures.style.opacity = new StyleFloat(0.5f);
            float size = rewards.Count > 1 ? 50f : 58f;
            foreach (var reward in rewards.Take(2)) Spotlit(pictures, reward, size, rewards.Count > 1 ? 62f : 92f);
            float wide = (milestone ? MilestoneWide : CardWide) - 16f;
            var words = Grown(choose);
            words.style.width = new StyleLength(wide);
            words.style.justifyContent = new StyleEnum<Justify>(Justify.Center);
            // Two lines of it, and what is left of a longer one ends in dots.
            var lines = Broken(rewards.Count > 1 ? $"{rewards.Count} rewards" : PassName(rewards[0]), 12f, wide, true);
            if (lines.Count > 2) lines = new List<string> { lines[0], string.Join(" ", lines.Skip(1)) };
            foreach (string part in lines) Cut(Lifted(Centred(words, part, 12f, claimed ? Quiet : Color.white, true)));

            var over = Covering(place);
            Light(choose, "", Color.clear, "pass_card_over" + wider, Color.clear, over);
            if (open)
            {
                var claim = new VisualElement();
                claim.style.height = new StyleLength(28f);
                claim.style.flexShrink = new StyleFloat(0f);
                claim.style.marginLeft = claim.style.marginRight = new StyleLength(10f);
                claim.style.marginBottom = new StyleLength(9f);
                claim.style.justifyContent = new StyleEnum<Justify>(Justify.Center);
                Light(claim, "pass_claim", new Color(0.13f, 0.50f, 0.34f), "pass_claim_over", new Color(0.19f, 0.65f, 0.44f));
                Lifted(Centred(claim, "Claim", 14.5f, Color.white, true));
                OnPress(claim, () => PassDo("claim", season, number, track));
                place.Add(claim);
            }
            else
            {
                var foot = Lying(place, Justify.Center);
                foot.style.height = new StyleLength(22f);
                foot.style.flexShrink = new StyleFloat(0f);
                foot.style.marginBottom = new StyleLength(9f);
                DungeonIcon(foot, claimed ? "pass_seal" : "pass_lock", 17f, 5f);
                Line(foot, state == "premium" ? "Premium" : PassStateName(state), 12f, claimed ? Good : state == "premium" ? Gold : Quiet, true);
            }
            var edge = Covering(place);
            AscendiaArt.Back(edge, "pass_card_pick" + wider, Color.clear);
            edge.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.None);
            PassEdges[number + track] = edge;
            return place;
        }

        /// <summary>A layer over all of an element that lets the mouse through.</summary>
        private static VisualElement Covering(VisualElement over)
        {
            var layer = new VisualElement();
            layer.pickingMode = PickingMode.Ignore;
            layer.style.position = new StyleEnum<Position>(Position.Absolute);
            layer.style.left = layer.style.right = layer.style.top = layer.style.bottom = new StyleLength(0f);
            over.Add(layer);
            return layer;
        }

        /// <summary>A reward's picture with the light of its kind behind it, and how many there are on its corner.</summary>
        private static VisualElement Spotlit(VisualElement into, JsonElement reward, float size, float light)
        {
            var spot = new VisualElement();
            spot.pickingMode = PickingMode.Ignore;
            spot.style.width = spot.style.height = new StyleLength(Math.Max(size, light > 120f ? light : size));
            spot.style.flexShrink = new StyleFloat(0f);
            spot.style.alignItems = new StyleEnum<Align>(Align.Center);
            spot.style.justifyContent = new StyleEnum<Justify>(Justify.Center);
            into.Add(spot);
            float held = Math.Max(size, light > 120f ? light : size), edge = (held - light) / 2f;
            AscendiaArt.Back(Piece(spot, edge, edge, light, light), GlowOf(reward), Color.clear);
            spot.Add(PassPicture(reward, size));
            int count = reward.GetProperty("count").GetInt32();
            if (count > 1 && reward.GetProperty("type").GetString() == "item")
            {
                var pill = Pill(spot, "x" + count.ToString(CultureInfo.InvariantCulture), new Color(0.01f, 0.06f, 0.10f, 0.92f), Color.white);
                pill.style.position = new StyleEnum<Position>(Position.Absolute);
                pill.style.right = new StyleLength(light > 120f ? (held - size) / 2f - 8f : -8f);
                pill.style.bottom = new StyleLength(light > 120f ? (held - size) / 2f - 8f : 0f);
                pill.style.height = new StyleLength(18f);
                pill.style.paddingLeft = pill.style.paddingRight = new StyleLength(6f);
            }
            return spot;
        }

        private static string GlowOf(JsonElement reward)
        {
            switch (reward.GetProperty("type").GetString())
            {
                case "kamas": case "title": return "glow_gold";
                case "cosmetic": return "glow_violet";
                case "emote": return "glow_teal";
            }
            // Ascendia's own things have a colour of their own: the shards' rarity, and the potions'.
            string own = AscendiaItems.PictureOf(reward.GetProperty("id").GetInt32()) ?? "";
            return own.Contains("drop") || own.Contains("uncommon") ? "glow_green" : own.Contains("xp") || own.Contains("rare") ? "glow_blue" : own.Contains("epic") ? "glow_violet" : own.Contains("legendary") ? "glow_gold" : "glow_white";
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
            bool milestone = one.GetProperty("milestone").GetBoolean();

            PassMedal(_passChosen, state == "claimed" ? "pass_medal_done" : milestone || state == "open" ? "pass_medal" : "pass_medal_off", 76f, number.ToString(CultureInfo.InvariantCulture), 26f, Color.white).style.marginRight = new StyleLength(12f);
            var about = new VisualElement();
            about.pickingMode = PickingMode.Ignore;
            about.style.width = new StyleLength(132f);
            about.style.flexShrink = new StyleFloat(0f);
            _passChosen.Add(about);
            Lifted(Line(about, milestone ? "Milestone" : $"Tier {number}", 19f, milestone ? Gold : Color.white, true));
            Line(about, track == "free" ? "Free track" : "Premium track", 13.5f, track == "free" ? Faint : Gold);
            Line(about, PassStateName(state), 13.5f, state == "open" ? Ready : state == "claimed" ? Good : state == "premium" ? Gold : Quiet, true);

            var rewards = Lying(_passChosen);
            rewards.style.flexGrow = new StyleFloat(1f);
            rewards.style.flexBasis = new StyleLength(0f);
            rewards.style.minWidth = new StyleLength(0f);
            foreach (var reward in one.GetProperty(track).EnumerateArray())
            {
                var it = reward;
                var card = Lying(rewards);
                card.pickingMode = PickingMode.Position;
                card.style.height = new StyleLength(84f);
                card.style.flexGrow = new StyleFloat(1f);
                card.style.flexBasis = new StyleLength(0f);
                card.style.minWidth = new StyleLength(0f);
                card.style.maxWidth = new StyleLength(330f);
                card.style.paddingLeft = new StyleLength(14f);
                card.style.paddingRight = new StyleLength(8f);
                card.style.marginRight = new StyleLength(8f);
                Light(card, "pass_row", Deep, "pass_row_over", AchievementTile);
                Spotlit(card, reward, 58f, 88f);
                var words = Grown(card);
                words.style.marginLeft = new StyleLength(12f);
                Cut(Lifted(Line(words, PassName(reward), 15f, Color.white, true)));
                Cut(Line(words, PassKind(reward), 12.5f, Faint));
                Line(words, "Look closer", 12.5f, Ice, true);
                OnPress(card, () => PreviewPass(it));
            }

            var buttons = new VisualElement();
            buttons.style.width = new StyleLength(184f);
            buttons.style.flexShrink = new StyleFloat(0f);
            _passChosen.Add(buttons);
            int waiting = all.GetProperty("waiting").GetInt32();
            PassButton(buttons, "Claim Reward", state == "open", () => PassDo("claim", season, number, track)).style.marginBottom = new StyleLength(7f);
            PassButton(buttons, waiting > 0 ? $"Claim All ({waiting})" : "Claim All", waiting > 0, () => PassDo("claimall", season));
        }

        private static VisualElement PassButton(VisualElement into, string text, bool can, Action press)
        {
            var button = new VisualElement();
            button.style.height = new StyleLength(40f);
            button.style.flexShrink = new StyleFloat(0f);
            button.style.justifyContent = new StyleEnum<Justify>(Justify.Center);
            if (can) Light(button, "button", new Color(0.42f, 0.33f, 0.14f, 1f), "button_hover", new Color(0.56f, 0.44f, 0.18f, 1f));
            else AscendiaArt.Back(button, "pass_tab_off", Deep);
            var words = Centred(button, text, 16f, can ? Color.white : new Color(0.42f, 0.55f, 0.63f), true);
            if (can)
            {
                Lifted(words);
                OnPress(button, press);
            }
            into.Add(button);
            return button;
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
            "kamas" => "For your purse",
            "cosmetic" => "Cosmetic for the whole account",
            "title" => "Title for the whole account",
            "emote" => "Emote for the whole account",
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
            var shade = _passPreview = Covering(body);
            shade.pickingMode = PickingMode.Position;
            shade.style.alignItems = new StyleEnum<Align>(Align.Center);
            shade.style.justifyContent = new StyleEnum<Justify>(Justify.Center);
            shade.style.backgroundColor = new StyleColor(new Color(0f, 0.03f, 0.06f, 0.84f));
            var card = new VisualElement();
            card.style.width = new StyleLength(500f);
            card.style.flexShrink = new StyleFloat(0f);
            card.style.alignItems = new StyleEnum<Align>(Align.Center);
            card.style.paddingLeft = card.style.paddingRight = card.style.paddingBottom = new StyleLength(26f);
            card.style.paddingTop = new StyleLength(18f);
            AscendiaArt.Back(card, "pass_panel_gold", Deep);
            shade.Add(card);
            var ring = PassMedal(card, "pass_medal", 268f, null, 0f, Color.white);
            AscendiaArt.Back(Piece(ring, 34f, 34f, 200f, 200f), GlowOf(reward), Color.clear);
            ring.Add(PassPicture(reward, 128f));
            int count = reward.GetProperty("count").GetInt32();
            Lifted(Centred(card, reward.GetProperty("type").GetString() == "item" && count > 1 ? $"{count} x {PassName(reward)}" : PassName(reward), 24f, new Color(1f, 0.94f, 0.80f), true));
            Flourish(card, 260f);
            Centred(card, PassKind(reward), 14f, Ice, true);
            string about = reward.GetProperty("note").GetString() ?? "", type = reward.GetProperty("type").GetString();
            if (about.Length == 0 && type is "item" or "cosmetic")
                try { about = Regex.Replace(DataOf(reward.GetProperty("id").GetInt32())?.description ?? "", "<[^>]*>", ""); } catch { }
            else if (about.Length == 0 && type == "title") about = "A title to wear under your name.";
            var words = new VisualElement();
            words.pickingMode = PickingMode.Ignore;
            words.style.marginTop = new StyleLength(10f);
            words.style.marginBottom = new StyleLength(16f);
            card.Add(words);
            foreach (string line in Broken(about.Replace("\n", " "), 14f, 430f, false).Take(7)) Centred(words, line, 14f, Faint);
            PassButton(card, "Close", true, () =>
            {
                _passPreview?.RemoveFromHierarchy();
                _passPreview = null;
            }).style.width = new StyleLength(180f);
        }

        // ─── The challenges ─────────────────────────────────────────────────────────────

        private const float SideWide = 288f;

        /// <summary>The panel on the left of the challenges: the crystals of its picture, what they are, and how far the set is.</summary>
        private static VisualElement PassSide(VisualElement row, string art, string picture, string title, string text)
        {
            var side = new VisualElement();
            side.style.width = new StyleLength(SideWide);
            side.style.flexShrink = new StyleFloat(0f);
            side.style.marginRight = new StyleLength(12f);
            side.style.paddingTop = new StyleLength(18f);
            side.style.paddingLeft = side.style.paddingRight = new StyleLength(18f);
            side.style.alignItems = new StyleEnum<Align>(Align.Center);
            Framed(side, Deep, new Color(0.25f, 0.58f, 0.67f), 4f);
            AscendiaArt.Back(side, art, Deep);
            row.Add(side);
            var medal = PassMedal(side, "pass_medal", 104f, null, 0f, Color.white);
            DungeonIcon(medal, picture, 56f, 0f);
            Lifted(Centred(side, title, 22f, new Color(1f, 0.94f, 0.80f), true));
            Flourish(side, 220f);
            foreach (string line in Broken(text, 13.5f, SideWide - 40f, false)) Centred(side, line, 13.5f, Faint);
            return side;
        }

        /// <summary>A stone for each of a set, lit once it is done, and what all of them give.</summary>
        private static void PassStones(VisualElement into, int done, int all, int bonus)
        {
            var stones = Lying(into, Justify.Center);
            stones.style.marginTop = new StyleLength(8f);
            for (int i = 0; i < all; i++) DungeonIcon(stones, i < done ? "pass_gem" : "pass_gem_empty", 44f, 0f);
            Lifted(Centred(into, done >= all ? "All completed" : $"{done} of {all} completed", 15f, done >= all ? Good : Color.white, true)).style.marginTop = new StyleLength(2f);
            if (bonus <= 0) return;
            var line = Lying(into, Justify.Center);
            line.style.width = new StyleLength(SideWide - 36f);
            line.style.height = new StyleLength(48f);
            line.style.marginTop = new StyleLength(10f);
            line.style.flexShrink = new StyleFloat(0f);
            AscendiaArt.Back(line, done >= all ? "pass_row_done" : "pass_row_gold", Raised);
            DungeonIcon(line, done >= all ? "pass_seal" : "pass_reward", 32f, 9f);
            Lifted(Line(line, string.Format(CultureInfo.InvariantCulture, "{0}  +{1:N0} XP", done >= all ? "Bonus" : "All of them", bonus), 15f, done >= all ? Good : new Color(1f, 0.89f, 0.64f), true));
        }

        private static void DrawDaily(VisualElement into, JsonElement daily)
        {
            var tasks = daily.GetProperty("tasks").EnumerateArray().ToList();
            int done = tasks.Count(t => t.GetProperty("done").GetBoolean()), xp = daily.GetProperty("xp").GetInt32();
            var row = Standing(into);
            var side = PassSide(row, "pass_side_daily", "pass_daily", "Daily Challenges", "New ones every midnight. What any of your characters does counts.");
            PassStones(side, done, tasks.Count, daily.GetProperty("bonus").GetInt32());
            PassReset(side, "New ones in ", daily.GetProperty("resetIn").GetDouble());
            var list = Grown(row);
            for (int i = 0; i < tasks.Count; i++) PassTask(list, tasks[i], xp, i == tasks.Count - 1);
        }

        private static int _passWeek;

        private static void DrawWeekly(VisualElement into, JsonElement weekly)
        {
            var weeks = weekly.GetProperty("weeks").EnumerateArray().ToList();
            if (weeks.Count == 0) return;
            double reset = weekly.GetProperty("resetIn").GetDouble();
            int xp = weekly.GetProperty("xp").GetInt32(), bonus = weekly.GetProperty("bonus").GetInt32(), now = weeks[0].GetProperty("week").GetInt32();
            var chosen = weeks.FirstOrDefault(w => w.GetProperty("week").GetInt32() == _passWeek);
            if (chosen.ValueKind != JsonValueKind.Object) chosen = weeks[0];
            int shown = chosen.GetProperty("week").GetInt32();
            var row = Standing(into);
            var side = PassSide(row, "pass_side_weekly", "pass_weekly", "Weekly Challenges", "Every week stays open until the season ends.");
            PassReset(side, reset > 0 ? $"Week {now + 1} in " : "This is the last week", reset).style.marginBottom = new StyleLength(10f);
            _passScroll = new ScrollView(ScrollViewMode.Vertical);
            _passScroll.style.flexGrow = new StyleFloat(1f);
            _passScroll.style.flexBasis = new StyleLength(0f);
            _passScroll.style.minHeight = new StyleLength(0f);
            _passScroll.style.width = new StyleLength(SideWide - 30f);
            _passScroll.style.marginBottom = new StyleLength(12f);
            side.Add(_passScroll);
            foreach (var week in weeks)
            {
                int number = week.GetProperty("week").GetInt32(), all = week.GetProperty("tasks").GetArrayLength(), done = week.GetProperty("tasks").EnumerateArray().Count(t => t.GetProperty("done").GetBoolean());
                var line = Lying(_passScroll);
                line.pickingMode = PickingMode.Position;
                line.style.height = new StyleLength(46f);
                line.style.flexShrink = new StyleFloat(0f);
                line.style.marginBottom = new StyleLength(6f);
                line.style.marginRight = new StyleLength(4f);
                line.style.paddingLeft = new StyleLength(15f);
                line.style.paddingRight = new StyleLength(10f);
                if (number == shown) Light(line, "pass_tab_on", AchievementTile, "pass_tab_on", AchievementTile);
                else Light(line, done == all ? "pass_row_done" : "pass_row", Raised, "pass_row_over", AchievementTile);
                Lifted(Line(line, $"Week {number}", 15f, Color.white, true));
                if (number == now) Line(line, "This week", 12.5f, Ice, true).style.marginLeft = new StyleLength(9f);
                Grown(line);
                for (int i = 0; i < all; i++) DungeonIcon(line, i < done ? "pass_gem" : "pass_gem_empty", 24f, 0f);
                OnPress(line, () =>
                {
                    _passWeek = number;
                    DrawChallenges();
                });
            }

            var tasks = chosen.GetProperty("tasks").EnumerateArray().ToList();
            int finished = tasks.Count(t => t.GetProperty("done").GetBoolean());
            var list = Grown(row);
            var head = Lying(list);
            head.style.height = new StyleLength(64f);
            head.style.flexShrink = new StyleFloat(0f);
            head.style.marginBottom = new StyleLength(8f);
            head.style.paddingLeft = head.style.paddingRight = new StyleLength(18f);
            AscendiaArt.Back(head, "pass_panel", Raised);
            Lifted(Line(head, $"Week {shown}", 24f, new Color(1f, 0.94f, 0.80f), true)).style.marginRight = new StyleLength(12f);
            Line(head, shown == now ? $"of {weekly.GetProperty("last").GetInt32()}, this week" : "still open", 14f, Faint);
            Grown(head);
            for (int i = 0; i < tasks.Count; i++) DungeonIcon(head, i < finished ? "pass_gem" : "pass_gem_empty", 42f, 0f);
            for (int i = 0; i < tasks.Count; i++) PassTask(list, tasks[i], xp, false);
            if (bonus <= 0) return;
            bool every = finished == tasks.Count;
            var gift = Lying(list);
            gift.style.height = new StyleLength(92f);
            gift.style.flexShrink = new StyleFloat(0f);
            gift.style.paddingLeft = new StyleLength(18f);
            gift.style.paddingRight = new StyleLength(20f);
            AscendiaArt.Back(gift, every ? "pass_row_done" : "pass_row_gold", Raised);
            var spot = Lying(gift, Justify.Center);
            spot.style.width = spot.style.height = new StyleLength(72f);
            spot.style.marginRight = new StyleLength(16f);
            AscendiaArt.Back(Piece(spot, -8f, -8f, 88f, 88f), "glow_gold", Color.clear);
            DungeonIcon(spot, "pass_reward", 56f, 0f);
            var words = Grown(gift);
            Lifted(Line(words, $"Complete all of week {shown}", 17f, every ? Good : new Color(1f, 0.89f, 0.64f), true));
            Line(words, every ? "The bonus is yours" : $"{finished} of {tasks.Count} done", 13.5f, Faint);
            PassXp(gift, bonus, every);
        }

        private static VisualElement PassReset(VisualElement into, string before, double left)
        {
            var chip = Chip(into, "pass_clock", left > 0 ? null : before);
            chip.style.marginTop = new StyleLength(14f);
            chip.style.height = new StyleLength(30f);
            if (left > 0) Clock(chip, before, left, 14.5f, Color.white);
            return chip;
        }

        /// <summary>A challenge: its picture in a medallion, what it asks, how far it is, and what it gives.</summary>
        private static void PassTask(VisualElement into, JsonElement task, int xp, bool last)
        {
            bool done = task.GetProperty("done").GetBoolean();
            long progress = task.GetProperty("progress").GetInt64(), goal = task.GetProperty("goal").GetInt64();
            var line = Lying(into);
            line.style.flexGrow = new StyleFloat(1f);
            line.style.flexBasis = new StyleLength(0f);
            line.style.minHeight = new StyleLength(0f);
            line.style.paddingLeft = new StyleLength(16f);
            line.style.paddingRight = new StyleLength(20f);
            line.style.marginBottom = new StyleLength(last ? 0f : 8f);
            AscendiaArt.Back(line, done ? "pass_row_done" : "pass_row", Raised);
            string type = task.GetProperty("type").GetString(), own = type == "dungeons" ? "dungeons" : type == "crafts" ? "forge" : "task_" + type;
            var medal = PassMedal(line, done ? "pass_medal_done" : "pass_medal_off", 88f, null, 0f, Color.white);
            medal.style.marginRight = new StyleLength(14f);
            DungeonIcon(medal, AscendiaArt.Picture(own) != null ? own : "task_fights", 46f, 0f);
            var words = Grown(line);
            words.style.flexGrow = new StyleFloat(1f);
            Cut(Lifted(Line(words, task.GetProperty("text").GetString(), 17f, done ? new Color(0.72f, 0.90f, 0.82f) : Color.white, true)));
            var row = Lying(words);
            row.style.marginTop = new StyleLength(7f);
            PassBar(Grown(row), goal > 0 ? progress / (float)goal : 0f, 18f, done ? Ready : _passAccent);
            var figures = new VisualElement();
            figures.pickingMode = PickingMode.Ignore;
            figures.style.width = new StyleLength(92f);
            figures.style.flexShrink = new StyleFloat(0f);
            row.Add(figures);
            Centred(figures, string.Format(CultureInfo.InvariantCulture, "{0:N0} / {1:N0}", progress, goal), 15f, done ? Good : Color.white, true);
            PassXp(line, xp, done);
        }

        private static void PassXp(VisualElement into, int xp, bool done)
        {
            var side = Lying(into, Justify.Center);
            side.style.width = new StyleLength(126f);
            side.style.height = new StyleLength(44f);
            side.style.flexShrink = new StyleFloat(0f);
            Framed(side, new Color(0f, 0.05f, 0.09f, 0.6f), done ? new Color(0.25f, 0.62f, 0.45f) : new Color(0.20f, 0.45f, 0.55f), 22f);
            DungeonIcon(side, done ? "pass_seal" : "pass_tab", 26f, 6f);
            Lifted(Line(side, string.Format(CultureInfo.InvariantCulture, "+{0:N0} XP", xp), 16.5f, done ? Good : Ice, true));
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
            int xp = it.GetProperty("xp").GetInt32(), stars = it.GetProperty("stars").GetInt32();
            var hall = new VisualElement();
            // As high as the picture is for its width, or its ring would not be round.
            hall.style.height = new StyleLength(362f);
            hall.style.flexShrink = new StyleFloat(0f);
            hall.style.marginBottom = new StyleLength(10f);
            Framed(hall, Raised, new Color(0.25f, 0.58f, 0.67f), 4f);
            AscendiaArt.Back(hall, "dungeon_hall", Raised);
            into.Add(hall);
            var ribbon = Piece(hall, 18f, 16f, 220f, 44f);
            AscendiaArt.Back(ribbon, "pass_row_gold", Raised);
            ribbon.style.justifyContent = new StyleEnum<Justify>(Justify.Center);
            Lifted(Centred(ribbon, "Featured today", 16f, new Color(1f, 0.89f, 0.64f), true));
            var clock = Lying(hall);
            clock.style.position = new StyleEnum<Position>(Position.Absolute);
            clock.style.right = new StyleLength(14f);
            clock.style.top = new StyleLength(22f);
            Clock(Chip(clock, "pass_clock", null), "Next one in ", it.GetProperty("resetIn").GetDouble(), 14f, Color.white);

            var boss = Within(hall, 14.7f, 46.9f);
            AscendiaArt.Back(DungeonIcon(boss, null, 164f, -140f), "glow_teal", Color.clear);
            BossPicture(boss, it.GetProperty("portrait").GetInt32(), 116f).style.marginRight = new StyleLength(24f);
            if (stars > 0)
            {
                var row = Within(hall, 64.5f, 9f);
                for (int i = 0; i < 5; i++) DungeonIcon(row, i < stars ? "dungeon_star" : "dungeon_star_none", 25f, i < 4 ? 6f : 0f);
            }
            Lifted(Centred(Within(hall, 74f, 12f), it.GetProperty("name").GetString(), 31f, new Color(1f, 0.94f, 0.80f), true));
            Centred(Within(hall, 86.5f, 8f), it.GetProperty("bosses").GetString(), 15f, new Color(0.72f, 0.86f, 0.94f));

            var facts = Lying(into);
            facts.style.height = new StyleLength(78f);
            facts.style.flexShrink = new StyleFloat(0f);
            facts.style.marginBottom = new StyleLength(10f);
            PassFact(facts, "dungeon_level", "Recommended level", it.GetProperty("level").GetInt32().ToString(CultureInfo.InvariantCulture), 0.9f, false);
            PassFact(facts, "dungeon_key", "To go in", it.GetProperty("door").GetString(), 1.1f, false);
            PassFact(facts, "difficulty", "Any difficulty counts", $"Yours: {it.GetProperty("difficulty").GetString()}", 1.1f, false);
            PassFact(facts, done ? "pass_seal" : "dungeon_trophy", "Once a day", done ? "Completed today" : "Not completed yet", 1.1f, true);

            var halves = Standing(into);
            var reward = FeaturedHalf(halves, done ? "pass_row_done" : "pass_panel_gold");
            reward.style.marginRight = new StyleLength(10f);
            var spot = Lying(reward, Justify.Center);
            spot.style.width = spot.style.height = new StyleLength(150f);
            spot.style.marginRight = new StyleLength(18f);
            spot.style.flexShrink = new StyleFloat(0f);
            AscendiaArt.Back(Piece(spot, -12f, -12f, 174f, 174f), "glow_gold", Color.clear);
            DungeonIcon(spot, "pass_reward", 112f, 0f);
            var words = Grown(reward);
            Lifted(Line(words, done ? "Reward earned" : "Featured reward", 21f, done ? Good : new Color(1f, 0.89f, 0.64f), true));
            foreach (string line in Broken(done ? "Another dungeon comes at midnight." : "Win its last fight with any of your characters.", 14.5f, 290f, false)) Line(words, line, 14.5f, Color.white);
            var chip = Lying(words);
            chip.style.marginTop = new StyleLength(12f);
            PassXp(chip, xp, done);

            var way = FeaturedHalf(halves, "pass_panel");
            var medal = PassMedal(way, "pass_medal_off", 112f, null, 0f, Color.white);
            medal.style.marginRight = new StyleLength(18f);
            DungeonIcon(medal, "dungeon_place", 50f, 0f);
            var there = Grown(way);
            Cut(Lifted(Line(there, $"{it.GetProperty("area").GetString()} [{it.GetProperty("x").GetInt32()},{it.GetProperty("y").GetInt32()}]", 21f, Color.white, true)));
            string keeper = it.GetProperty("keeper").GetString() ?? "";
            foreach (string line in Broken(keeper.Length > 0 ? $"{keeper} waits at the entrance. The trip is free." : "The trip to the entrance is free.", 14.5f, 320f, false)) Line(there, line, 14.5f, Faint);
            var travel = PassButton(there, "Travel", true, () => PassDo("travel", ""));
            travel.style.height = new StyleLength(50f);
            travel.style.marginTop = new StyleLength(14f);
        }

        private static VisualElement FeaturedHalf(VisualElement into, string art)
        {
            var half = Lying(into);
            half.style.flexGrow = new StyleFloat(1f);
            half.style.flexBasis = new StyleLength(0f);
            half.style.minWidth = new StyleLength(0f);
            half.style.paddingLeft = half.style.paddingRight = new StyleLength(22f);
            AscendiaArt.Back(half, art, Raised);
            return half;
        }

        private static void PassFact(VisualElement into, string picture, string title, string text, float share, bool last)
        {
            var fact = Lying(into);
            fact.style.flexGrow = new StyleFloat(share);
            fact.style.flexBasis = new StyleLength(0f);
            fact.style.minWidth = new StyleLength(0f);
            fact.style.height = new StyleLength(78f);
            fact.style.paddingLeft = new StyleLength(16f);
            fact.style.paddingRight = new StyleLength(10f);
            fact.style.marginRight = new StyleLength(last ? 0f : 8f);
            AscendiaArt.Back(fact, "pass_panel", Raised);
            DungeonIcon(fact, picture, 34f, 12f);
            var words = Grown(fact);
            Line(words, title, 12.5f, Faint);
            Cut(Lifted(Line(words, text, 16f, Color.white, true)));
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

        /// <summary>One beside the other, in the middle of its height.</summary>
        private static VisualElement Lying(VisualElement into, Justify along = Justify.FlexStart)
        {
            var row = AdminItemsUi.Row();
            row.pickingMode = PickingMode.Ignore;
            row.style.alignItems = new StyleEnum<Align>(Align.Center);
            row.style.justifyContent = new StyleEnum<Justify>(along);
            into.Add(row);
            return row;
        }

        /// <summary>A row that takes the height that is left, with what is in it as high as itself.</summary>
        private static VisualElement Standing(VisualElement into)
        {
            var row = Grown(into);
            row.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
            row.style.alignItems = new StyleEnum<Align>(Align.Stretch);
            return row;
        }

        /// <summary>A line of text with a dark edge below it, which lifts it off a picture.</summary>
        private static VisualElement Lifted(VisualElement line)
        {
            line.hierarchy[0].style.textShadow = new StyleTextShadow(new TextShadow { offset = new Vector2(0f, 1.5f), blurRadius = 3f, color = new Color(0f, 0.02f, 0.04f, 0.9f) });
            return line;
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
            AscendiaArt.Back(track, "pass_bar", new Color(0f, 0.05f, 0.09f));
            into.Add(track);
            if (share <= 0f) return;
            var done = new VisualElement();
            done.style.height = new StyleLength(new Length(100f, LengthUnit.Percent));
            done.style.width = new StyleLength(new Length(Mathf.Clamp01(share) * 100f, LengthUnit.Percent));
            // Its rounded ends need some room, so the least progress shows as a drop.
            done.style.minWidth = new StyleLength(high);
            AscendiaArt.Back(done, "pass_fill", colour);
            done.style.unityBackgroundImageTintColor = new StyleColor(colour);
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
            var one = Box(_newsColumn, 66f);
            one.pickingMode = PickingMode.Ignore;
            one.style.width = new StyleLength(430f);
            one.style.marginBottom = new StyleLength(6f);
            one.style.paddingLeft = one.style.paddingRight = new StyleLength(14f);
            AscendiaArt.Back(one, kind is "reward" or "tier" ? "pass_panel_gold" : "pass_panel", new Color(0.008f, 0.10f, 0.165f, 0.97f));
            DungeonIcon(one, kind switch { "daily" => "pass_daily", "weekly" => "pass_weekly", "featured" => "dungeons", "reward" => "pass_reward", _ => "pass_gem" }, 44f, 12f);
            var words = Grown(one);
            Cut(Lifted(Line(words, title, 16f, Color.white, true)));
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
