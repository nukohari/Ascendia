using System;
using System.Linq;
using Jondo.Unity.Server.Ascendia;

namespace Jondo.Unity.Server.Network
{
    /// <summary>JondoFix's quick-action bar (AscendiaQuickBar.cs): what is switched on, and what its buttons do (QuickActions).</summary>
    public static partial class ControlApi
    {
        /// <summary>{ do, on }: "zaap", "bank", or a switch and what to turn it to. Without "do" it only tells. The words go to the chat.</summary>
        private static Respuesta QuickAction(string cuerpo, long account)
        {
            if (InTheWorld(account) is not { } me) return Mal(409, "world");
            string what = Texto(cuerpo, "do") ?? "";
            if (what.Length > 0)
            {
                if (what is not ("zaap" or "bank") && !QuickActions.Switches.Contains(what)) return Mal(400, "do");
                bool on = Numero(cuerpo, "on") != 0;
                if (!me.UnoCadaVez.Wait(PlazoDelTurno)) return Mal(409, "personaje-ocupado");
                try
                {
                    (what switch
                    {
                        "zaap" => QuickActions.ToSavedZaapAsync(me),
                        "bank" => QuickActions.BankAsync(me),
                        _ => QuickActions.SwitchAsync(me, what, on),
                    }).GetAwaiter().GetResult();
                }
                finally { me.UnoCadaVez.Release(); }
            }
            long id = me.State.CharacterId;
            return Bien(new { character = id, on = QuickActions.Switches.Where(s => QuickActions.IsOn(id, s)) });
        }
    }
}
