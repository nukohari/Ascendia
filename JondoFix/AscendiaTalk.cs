using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Il2CppCore.UILogic.Components;
using Il2CppCore.UILogic.NpcDialog;
using MelonLoader;
using UnityEngine;
using UnityEngine.UIElements;

namespace JondoFix
{
    /// <summary>
    /// What Ascendia's characters say and are answered (AscendiaCharacters), in the client's own talk window. The window
    /// does not ask the texts accessor for the words of a talk, so each is put in where the window shows it.
    /// </summary>
    /// <remarks>By the id of the message or the reply: they are those of templates that stand nowhere else.</remarks>
    internal static class AscendiaTalk
    {
        private static Dictionary<int, string> _lines = new Dictionary<int, string>(), _answers = new Dictionary<int, string>();
        private static NpcDialog _window;
        /// <summary>The client writes its own words as the window builds, a little after the question.</summary>
        private static float _until;
        private static int _errors, _told;
        private static string _shown = "";

        internal static void Use(Dictionary<int, string> lines, Dictionary<int, string> answers)
        {
            _lines = lines;
            _answers = answers;
        }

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

        /// <summary>The answers on their buttons, which the window keeps in the order of their ids.</summary>
        private static void Answer()
        {
            try
            {
                var ids = _window.m_repliesIdFromBtn;
                var buttons = _window.m_repliesButtons;
                if (ids == null || buttons == null) return;
                int put = 0;
                for (int i = 0; i < ids.Count && i < buttons.Count; i++)
                {
                    if (buttons[i] == null || !_answers.TryGetValue(ids[i], out string words)) continue;
                    put++;
                    if (buttons[i].text != words) buttons[i].text = words;
                    var label = UQueryExtensions.Q(buttons[i], "lbl_textReply", (string)null)?.TryCast<TextElement>();
                    if (label != null && label.text != words) label.text = words;
                }
                // For the log: whether the window still holds them as it did when this was written.
                string now = $"{put} of {ids.Count} answer(s) on {buttons.Count} button(s)";
                if (now != _shown && _told++ < 20) MelonLogger.Msg($"[JondoFix] Ascendia talk: {now}.");
                _shown = now;
            }
            catch (Exception ex) { Warn(ex); }
        }

        private static void Warn(Exception ex)
        {
            if (_errors++ < 5) MelonLogger.Warning($"[JondoFix] Ascendia talk: {ex.Message}");
        }

        [HarmonyPatch(typeof(NpcDialog), "DisplayBubbleOnNpc")]
        internal static class LinePatch
        {
            private static void Prefix(int messageId, ref string text)
            {
                if (_lines.TryGetValue(messageId, out string words)) text = words;
            }
        }

        [HarmonyPatch(typeof(NpcDialog), "DisplayReplies")]
        internal static class AnswersPatch
        {
            private static void Postfix(NpcDialog __instance)
            {
                try
                {
                    _window = null;
                    var ids = __instance.m_repliesIdFromBtn;
                    if (ids == null) return;
                    bool ours = false;
                    for (int i = 0; i < ids.Count; i++) ours |= _answers.ContainsKey(ids[i]);
                    if (!ours) return;
                    _window = __instance;
                    _until = Time.realtimeSinceStartup + 3f;
                    Answer();
                }
                catch (Exception ex) { Warn(ex); }
            }
        }
    }
}
