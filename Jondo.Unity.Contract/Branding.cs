namespace Jondo.Unity.Launcher;

/// <summary>
/// What makes this distribution Ascendia instead of plain JondoEmu, in one place: its names, its
/// artwork and the credit it owes. Everything else keeps the upstream names, so that upstream
/// changes still merge.
/// </summary>
public static class Branding
{
    public const string Name = "Ascendia";

    /// <summary>The windows' titles.</summary>
    public const string LauncherTitle = Name;
    public const string ServerTitle = Name + " Server";

    /// <summary>Files of launcher_assets, also embedded in the launcher and the server window.</summary>
    public const string Logo = "ascendia_logo.png";
    public const string Background = "ascendia_bg.jpg";

    /// <summary>Shown in the launcher and the server window. JondoEmu is MIT: see LICENSE and NOTICE.md.</summary>
    public const string Attribution = "Built on JondoEmu (MIT) · Dofus is property of Ankama · Not affiliated with Ankama";
}
