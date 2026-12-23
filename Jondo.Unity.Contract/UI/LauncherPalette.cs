namespace Jondo.Unity.Launcher.UI
{
    /// <summary>
    /// The launcher's palette, in numbers and without a toolkit.
    /// </summary>
    /// <remarks>
    /// Ascendia's gold and sapphire. The names are upstream's, from when the surfaces were brown, the
    /// play button green and the create button purple: kept so that upstream changes still merge.
    /// They are shared as <c>uint</c> in 0xAARRGGBB format;
    /// Avalonia converts them with <c>Color.FromUInt32(value)</c>. The desktop applications
    /// keep the same colours without copying values or coupling this contract to a UI toolkit.
    /// </remarks>
    public static class LauncherPalette
    {
        public const uint Background = 0xFF050A1C;

        public const uint CardFill = 0x850A1530;

        public const uint ConsoleFill = 0xA6060D22;

        public const uint BarFill = 0xBF0E1C40;

        /// <summary>#e6b800</summary>
        public const uint GoldBorder = 0xFFE6B800;

        /// <summary>#ffcc00</summary>
        public const uint LightGold = 0xFFFFCC00;

        /// <summary>#d4af37</summary>
        public const uint Gold = 0xFFD4AF37;

        /// <summary>#e6c280</summary>
        public const uint SoftGold = 0xFFE6C280;

        /// <summary>#b89865</summary>
        public const uint MutedGold = 0xFFB89865;

        public const uint LightBrown = 0xFF1D3A78;

        public const uint LightBrownText = 0xFF8A9CC6;

        public const uint BorderBrown = 0xFF2F5AA8;

        /// <summary>#fff3d6</summary>
        public const uint BaseText = 0xFFFFF3D6;

        /// <summary>#fff3cc</summary>
        public const uint CardText = 0xFFFFF3CC;

        /// <summary>#ffe680</summary>
        public const uint HighlightText = 0xFFFFE680;

        /// <summary>#fff8e7</summary>
        public const uint FieldText = 0xFFFFF8E7;

        public const uint FieldBackground = 0xD9050B1E;

        public const uint DisabledFieldBackground = 0x800A1430;

        public const uint DisabledFieldBorder = 0xFF1E325F;

        public const uint DisabledFieldText = 0xFF6C7DA3;

        public const uint GreenTop = 0xFFD9AE3A;

        public const uint GreenBottom = 0xFF8E6414;

        public const uint GreenBorder = 0xFFF2D47A;

        public const uint GreenTopHover = 0xFFEBC255;

        public const uint GreenBottomHover = 0xFFA8791C;

        public const uint PurpleTop = 0xFF2F6BE0;

        public const uint PurpleBottom = 0xFF173C94;

        public const uint PurpleBorder = 0xFF7FB0FF;

        /// <summary>#ff4d4d</summary>
        public const uint Red = 0xFFFF4D4D;

        /// <summary>#92d050</summary>
        public const uint OnlineGreen = 0xFF92D050;

        /// <summary>#50ff50</summary>
        public const uint DotGreen = 0xFF50FF50;

        /// <summary>rgba(140,20,20,0.9)</summary>
        public const uint AlertBackground = 0xE68C1414;

        /// <summary>#ffe6e6</summary>
        public const uint AlertText = 0xFFFFE6E6;

        public const uint LogHaapi = 0xFF00F0FF;

        public const uint LogZaap = 0xFF33CCFF;

        public const uint LogServer = 0xFFFFCC00;

        public const uint LogSuccess = 0xFF50FF50;

        public const uint LogError = 0xFFFF4D4D;

        public const uint LogNormal = 0xFFC6D0E8;

        public const uint LogTime = 0xFF7486B0;

        // ─── The launcher's surfaces (the 2026 redesign) ─────────────────────
        //
        // The art stays the ground; what is read sits on panels dark enough to read on, and
        // the cards inside a panel are a step lighter than it. Hairlines are the gold at a fifth.

        /// <summary>The panels over the art: the top bar, the team, the settings.</summary>
        public const uint SurfaceFill = 0xEE081127;

        /// <summary>A card inside a panel: a settings section, the step in hand.</summary>
        public const uint SurfaceRaised = 0xFF0E1B3C;

        /// <summary>A card under the pointer.</summary>
        public const uint SurfaceHover = 0xFF152753;

        /// <summary>Wells: fields, grooves, the inside of a segmented control.</summary>
        public const uint SurfaceSunken = 0xB3030816;

        /// <summary>The thin lines that separate, and the edge of a card.</summary>
        public const uint Hairline = 0x33E6C280;

        /// <summary>The edge of what is chosen or under the pointer.</summary>
        public const uint HairlineStrong = 0x99D4AF37;

        /// <summary>Text that explains: under a title, beside a value.</summary>
        public const uint TextSecondary = 0xFFB4C2E0;

        /// <summary>Text that only situates: captions, units, the time a step took.</summary>
        public const uint TextTertiary = 0xFF8595BC;

        /// <summary>What deletes or stopped.</summary>
        public const uint Danger = 0xFFE5604D;

        /// <summary>What needs a look but did not fail.</summary>
        public const uint Warning = 0xFFE6A23C;
    }
}
