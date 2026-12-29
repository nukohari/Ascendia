namespace JondoFix
{
    /// <summary>
    /// What a key does to the admin window (F10). Kept apart from the Unity code so the server's
    /// tests can check it: F10 opens and closes it, and Escape closes it like the client's own
    /// windows (their closeWithEscape), without opening it.
    /// </summary>
    public static class AdminWindowKeys
    {
        /// <summary>Whether F10 opens it. Not in Ascendia: the window is JondoEmu's, and the owner does without it.</summary>
        public static readonly bool Offered = false;

        public enum Action { None, Open, Close }

        public static Action For(bool f10, bool escape, bool open)
        {
            if (f10) return open ? Action.Close : Action.Open;
            return escape && open ? Action.Close : Action.None;
        }
    }
}
