using System;
using System.Collections.Generic;
using System.Globalization;
using HarmonyLib;
using Il2CppCore.UILogic.NpcDialog;
using Il2CppInterop.Runtime;
using MelonLoader;
using UnityEngine;
using UnityEngine.UIElements;

namespace JondoFix
{
    /// <summary>
    /// What Ascendia's characters say and can be answered, in the client's own talk window. The server sends the words as the
    /// question's parameters: what is said, and "id=words" for each reply (the server's AscendiaCharacters.Question).
    /// </summary>
    /// <remarks>
    /// The window does not ask the texts accessor for a talk's words, and what it has are the template's. So they are put in
    /// where the window shows them, as the contributors' statues do (ContributorStatues).
    /// </remarks>
    internal static class AscendiaTalk
    {
        /// <summary>What is said in the question being shown; null when it is not one of Ascendia's.</summary>
        private static string _line;
        private static readonly Dictionary<int, string> Answers = new Dictionary<int, string>();
        private static NpcDialog _window;
        /// <summary>The client writes its own words as the window builds, a little after the question.</summary>
        private static float _until;
        private static int _errors, _told;
        private static string _shown = "";

        /// <summary>Each frame, while a question of theirs is new.</summary>
        internal static void Tick()
        {
            if (_window == null) return;
            if (Time.realtimeSinceStartup > _until)
            {
                _window = null;
                return;
            }
            Answer();
        }

        /// <summary>The words of a question, when it brings any of Ascendia's.</summary>
        private static void Read(NpcQuestion question)
        {
            _line = null;
            _window = null;
            Answers.Clear();
            var words = question?.Words();
            if (words == null || words.Count < 2) return;
            for (int i = 1; i < words.Count; i++)
            {
                string word = words[i] ?? "";
                int cut = word.IndexOf('=');
                if (cut < 1 || !int.TryParse(word.Substring(0, cut), NumberStyles.None, CultureInfo.InvariantCulture, out int id))
                {
                    // Somebody else's parameters.
                    Answers.Clear();
                    return;
                }
                Answers[id] = word.Substring(cut + 1);
            }
            _line = words[0];
        }

        /// <summary>The answers on their buttons, which the window keeps in the order of their ids.</summary>
        private static void Answer()
        {
            try
            {
                var ids = _window.m_repliesIdFromBtn;
                var buttons = _window.m_repliesButtons;
                int put = 0;
                for (int i = 0; ids != null && buttons != null && i < ids.Count && i < buttons.Count; i++)
                {
                    if (buttons[i] == null || !Answers.TryGetValue(ids[i], out string words)) continue;
                    put++;
                    if (buttons[i].text != words) buttons[i].text = words;
                    var label = UQueryExtensions.Q(buttons[i], "lbl_textReply", (string)null)?.TryCast<TextElement>();
                    if (label != null && label.text != words) label.text = words;
                }
                string how = "buttons";
                if (put == 0 && ids != null)
                {
                    how = "labels";
                    put = Label(ids);
                }
                // For the log: whether the window still holds them as it did when this was written.
                string now = $"{put} of {Answers.Count} answer(s) put on their {how}";
                if (now != _shown && _told++ < 20) MelonLogger.Msg($"[JondoFix] Ascendia talk: {now}.");
                _shown = now;
            }
            catch (Exception ex) { Warn(ex); }
        }

        /// <summary>The same by the labels on the screen, from top to bottom, should the window not hold its buttons.</summary>
        private static int Label(Il2CppSystem.Collections.Generic.List<int> ids)
        {
            var labels = new List<TextElement>();
            var documents = UnityEngine.Object.FindObjectsOfType(Il2CppType.Of<UIDocument>());
            for (int i = 0; i < documents.Length; i++)
            {
                var root = documents[i]?.TryCast<UIDocument>()?.rootVisualElement;
                if (root != null) Collect(root, labels);
            }
            if (labels.Count != ids.Count) return 0;
            int put = 0;
            for (int i = 0; i < labels.Count; i++)
            {
                if (!Answers.TryGetValue(ids[i], out string words)) continue;
                put++;
                if (labels[i].text != words) labels[i].text = words;
            }
            return put;
        }

        private static void Collect(VisualElement element, List<TextElement> into)
        {
            if (element.name == "lbl_textReply" && element.TryCast<TextElement>() is { } label) into.Add(label);
            for (int i = 0; i < element.hierarchy.childCount; i++) Collect(element.hierarchy[i], into);
        }

        private static void Warn(Exception ex)
        {
            if (_errors++ < 5) MelonLogger.Warning($"[JondoFix] Ascendia talk: {ex.Message}");
        }

        [HarmonyPatch(typeof(NpcDialog), "OnNpcDialogQuestion")]
        internal static class QuestionPatch
        {
            private static void Prefix(NpcQuestion param)
            {
                try { Read(param); }
                catch (Exception ex) { Warn(ex); }
            }
        }

        [HarmonyPatch(typeof(NpcDialog), "DisplayBubbleOnNpc")]
        internal static class LinePatch
        {
            private static void Prefix(ref string text)
            {
                if (_line == null) return;
                text = _line;
                if (_told++ < 20) MelonLogger.Msg($"[JondoFix] Ascendia talk: \"{(_line.Length > 40 ? _line.Substring(0, 40) + "..." : _line)}\"");
            }
        }

        [HarmonyPatch(typeof(NpcDialog), "DisplayReplies")]
        internal static class AnswersPatch
        {
            private static void Postfix(NpcDialog __instance)
            {
                if (Answers.Count == 0) return;
                _window = __instance;
                _until = Time.realtimeSinceStartup + 3f;
                Answer();
            }
        }
    }
}
