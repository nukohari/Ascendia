using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;

namespace Jondo.Unity.Server.Network
{
    /// <summary>
    /// JondoFix's monster group tooltip (MonsterGroupTooltip.cs): what a group on the map drops,
    /// which achievements beating it would earn, for the account's character in the world, and which
    /// of its monsters are Ascended.
    /// </summary>
    /// <remarks>
    /// The client's tooltip does not know the group's id, only what is in it, so the mod sends
    /// the monsters -- <c>{"monsters": [[template, grade], ...]}</c> -- and two groups alike get
    /// the same answer, as they would the same loot. Every rule is <see cref="GroupPreview"/>'s.
    /// </remarks>
    public static partial class ControlApi
    {
        /// <summary>A group bigger than this is no group of the map's.</summary>
        private const int MostMonstersAsked = 16;

        private static Respuesta MonsterTooltip(string cuerpo, long account)
        {
            var me = InTheWorld(account);
            if (me == null) return Mal(409, "world");

            var group = new List<GroupPreview.Member>();
            using (var doc = JsonDocument.Parse(cuerpo))
            {
                if (doc.RootElement.TryGetProperty("monsters", out var monsters) && monsters.ValueKind == JsonValueKind.Array)
                {
                    foreach (var one in monsters.EnumerateArray())
                    {
                        if (one.ValueKind != JsonValueKind.Array || one.GetArrayLength() < 2) continue;
                        if (!one[0].TryGetInt32(out int monster) || !one[1].TryGetInt32(out int grade)) continue;
                        group.Add(new GroupPreview.Member(monster, Math.Clamp(grade, 1, 5)));
                        if (group.Count == MostMonstersAsked) break;
                    }
                }
            }
            if (group.Count == 0) return Mal(400, "monsters");

            using (SessionContext.Push(me))
            {
                int prospecting = FightHandler.ProspectingOf(me);
                var drops = GroupPreview.Drops(group, prospecting, me.State.MapId);
                var unlocks = GroupPreview.Unlocks(group, Achievements.Book, me.State.Achievements);
                return Bien(new
                {
                    prospecting,
                    achievements = unlocks.Select(u => new { id = u.Achievement, points = u.Points, monster = u.Monster }),
                    drops = drops.Select(d => new { item = d.Item, percent = Math.Round(d.Percent, 3) }),
                    ascended = AscendedLike(me.State.MapId, group).Select(one => one.Select(m => new
                    {
                        monster = m.Monster.Id, name = Ascendia.AscendedMonsters.NameOf(m.Monster.Id), level = MonsterMessages.LevelOf(m), rarity = m.Ascended!.Rarity.Name, colour = m.Ascended.Rarity.Colour,
                        modifiers = m.Ascended.Modifiers.Select(x => new { name = x.Name, text = x.Explained }),
                    })),
                });
            }
        }

        /// <summary>
        /// The Ascended Monsters of every group on the map made up as the one asked for: usually a single group.
        /// Two alike cannot be told apart, so both are answered when either has one.
        /// </summary>
        internal static List<List<MobSpawnManager.MobMember>> AscendedLike(long mapId, IReadOnlyList<GroupPreview.Member> asked)
        {
            static string Key(IEnumerable<(int Monster, int Grade)> members)
                => string.Join(';', members.OrderBy(m => m).Select(m => $"{m.Monster},{m.Grade}"));
            static (int, int) Seen(MobSpawnManager.MobMember m) => (m.Monster.Id, Math.Clamp(MonsterMessages.GradeOf(m), 1, 5));

            if (!Ascendia.AscendedMonsters.Enabled) return [];
            string wanted = Key(asked.Select(m => (m.Monster, m.Grade)));
            var alike = MobSpawnManager.GetMobsForMap(mapId)
                .Select(group => (group.Modular
                        ? Enumerable.Range(1, MobSpawnManager.DungeonGroupSize).Select(fighters => MobSpawnManager.MembersFor(group, fighters)).Append(group.Members)
                        : [group.Members])
                    .FirstOrDefault(members => Key(members.Select(Seen)) == wanted))
                .OfType<List<MobSpawnManager.MobMember>>()
                .Select(members => members.Where(m => m.Ascended != null).ToList()).ToList();
            return alike.Any(members => members.Count > 0) ? alike : [];
        }
    }
}
