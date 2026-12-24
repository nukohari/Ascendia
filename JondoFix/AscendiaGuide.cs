using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using UnityEngine;
using UnityEngine.UIElements;

namespace JondoFix
{
    /// <summary>
    /// The tutorial island's guide: a small box with the lesson the character is at, a marker over whoever is waiting for it
    /// (AscendiaCharacters), and the last screen with its "Enter Ascendia".
    /// </summary>
    /// <remarks>The server says all of it, with the buttons' <c>ascendia/hud</c>; without a lesson there is nothing.</remarks>
    internal static partial class AscendiaHud
    {
        private const float GuideWidth = 330f, GuideLeft = 20f, GuideTop = 150f;

        private sealed class Guide
        {
            public string Title = "", Goal = "";
            public int Part, Parts;
            public long Target;
            public bool Finished;
            public List<string> Lessons = new List<string>(), Rewards = new List<string>();
        }

        private static VisualElement _guide;
        private static string _guideShown = "";
        /// <summary>Whether the last screen has opened by itself, which it does once.</summary>
        private static bool _ended;
        private static readonly AscendiaWindow Ending = new AscendiaWindow("JondoAscendiaEnding", "Your Ascension Begins", 560f, 640f);

        private static Guide GuideOf(JsonElement root)
        {
            if (!root.TryGetProperty("tutorial", out var said) || said.ValueKind != JsonValueKind.Object) return null;
            List<string> All(string name) => said.GetProperty(name).EnumerateArray().Select(one => one.GetString()).ToList();
            return new Guide
            {
                Title = said.GetProperty("title").GetString(),
                Goal = said.GetProperty("goal").GetString(),
                Part = said.GetProperty("part").GetInt32(),
                Parts = said.GetProperty("parts").GetInt32(),
                Target = said.GetProperty("target").GetInt64(),
                Finished = said.GetProperty("finished").GetBoolean(),
                Lessons = All("lessons"),
                Rewards = All("rewards"),
            };
        }

        /// <summary>With each look at the menu: the box is on its layer, and goes with it.</summary>
        private static void TickGuide(bool shown)
        {
            var guide = shown ? _state?.Guide : null;
            AscendiaCharacters.Marked = guide?.Target ?? 0;
            if (guide == null || !guide.Finished)
            {
                _ended = false;
                if (Ending.IsOpen) Ending.Close();
            }
            if (guide == null)
            {
                _guide?.RemoveFromHierarchy();
                _guide = null;
                return;
            }
            if (guide.Finished && !_ended) _ended = OpenEnding(guide);

            var layer = Layer();
            string now = $"{AscendiaArt.Version}|{guide.Title}|{guide.Goal}|{guide.Finished}";
            if (_guide != null && _guide.panel != null && _guide.hierarchy.parent == layer && now == _guideShown) return;
            _guide?.RemoveFromHierarchy();
            _guideShown = now;
            _guide = new VisualElement();
            _guide.name = "JondoAscendiaGuide";
            _guide.style.position = new StyleEnum<Position>(Position.Absolute);
            _guide.style.left = new StyleLength(GuideLeft);
            _guide.style.top = new StyleLength(GuideTop);
            _guide.style.width = new StyleLength(GuideWidth);
            _guide.style.paddingLeft = _guide.style.paddingRight = new StyleLength(16f);
            _guide.style.paddingTop = _guide.style.paddingBottom = new StyleLength(12f);
            Round(_guide, 6f);
            AscendiaArt.Back(_guide, "panel", new Color(Dark.r, Dark.g, Dark.b, 0.9f));
            const float inside = GuideWidth - 32f;
            Words(_guide, guide.Finished ? "Lessons complete" : $"Lesson {guide.Part} of {guide.Parts}", 14f, Faint, inside);
            Words(_guide, guide.Title, 20f, Gold, inside, true);
            Words(_guide, guide.Goal, 16f, Color.white, inside);
            if (guide.Finished)
            {
                var button = Press("Enter Ascendia", true, Enter);
                button.style.marginTop = new StyleLength(8f);
                button.style.marginRight = new StyleLength(0f);
                _guide.Add(button);
            }
            // Without a button it lets the mouse through to the map.
            else
            {
                _guide.pickingMode = PickingMode.Ignore;
                for (int i = 0; i < _guide.hierarchy.childCount; i++) _guide.hierarchy[i].pickingMode = PickingMode.Ignore;
            }
            if (guide.Finished) AdminItemsUi.KeepEvents(_guide);
            layer.hierarchy.Add(_guide);
        }

        private static bool OpenEnding(Guide guide)
        {
            if (!Ending.Open()) return false;
            var into = Ending.Body;
            Ground(into, "ending");
            var middle = new VisualElement();
            middle.style.alignItems = new StyleEnum<Align>(Align.Center);
            middle.style.flexShrink = new StyleFloat(0f);
            into.Add(middle);
            AscendiaArt.Back(Picture(middle, 120f), "spark_dofus", Color.clear);
            Centred(middle, "The First Spark is yours", 26f, Color.white, true);
            Divider(into);
            Centred(into, "Lessons", 18f, Gold, true);
            foreach (string lesson in guide.Lessons) Centred(into, lesson, 16f, Good);
            Divider(into);
            Centred(into, "Rewards", 18f, Gold, true);
            foreach (string reward in guide.Rewards) Centred(into, reward, 16f, Color.white);
            var button = Press("Enter Ascendia", true, Enter);
            button.style.marginTop = new StyleLength(14f);
            button.style.marginRight = new StyleLength(0f);
            button.style.alignSelf = new StyleEnum<Align>(Align.Center);
            into.Add(button);
            return true;
        }

        private static void Enter()
        {
            if (_choosing) return;
            Ask("ascendia/enter", "ending");
            Ending.Close();
        }
    }
}
