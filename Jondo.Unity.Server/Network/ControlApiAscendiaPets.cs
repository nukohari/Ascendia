using System.Linq;
using Jondo.Unity.Server.Ascendia;

namespace Jondo.Unity.Server.Network
{
    /// <summary>JondoFix's AscendiaPets.cs: who, on the map of the account's character, walks with a pet of Ascendia's own, and which.</summary>
    public static partial class ControlApi
    {
        private static Respuesta AscendiaPets(long account)
        {
            var me = InTheWorld(account);
            if (me == null) return Mal(409, "world");
            var pet = StarterPet.Item;
            var owners = pet == null || me.State.IsInFight ? [] : SessionRegistry.OnMap(me.State.MapId).Append(me).Where(StarterPet.ShownBy).Select(s => s.CharacterId).Distinct().ToList();
            return Bien(new { on = pet != null, pets = owners.Select(o => new { actor = o, item = pet!.Id }) });
        }
    }
}
