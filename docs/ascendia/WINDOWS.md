# Ascendia on Windows

This runs Ascendia on your own computer, for you only. Nothing here opens it to a network.

> Steps 1 to 4 were run on a Windows PC on 2026-12-23. Step 5 works too: login, character
> creation, map changes, fights, leveling and equipment. Loading a character after a server restart is still to be confirmed. See
> [DEVELOPMENT_PROGRESS.md](../../DEVELOPMENT_PROGRESS.md).

## What you need

- Windows 10 or 11, 64-bit, with about 5 GB free, plus about 13 GB for a Dofus client.
- [Git](https://git-scm.com/download/win).
- The [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) (the SDK, not only the runtime).
- Your own **Dofus Unity 3.6.10.11** client. Keep it in a folder of its own, because Ankama's launcher updates its copy
  to a version Ascendia does not support. The Ascendia launcher can also fetch 3.6.10.11 from Ankama's own servers
  (**Download 3.6.10.11** on the Play page). Do not use copies from file-sharing sites, including the link in the
  JondoEmu README.

## 1. Install

In PowerShell:

```powershell
git clone --branch ascendia/phase-1 https://github.com/nukohari/ascendia.git C:\Ascendia
cd C:\Ascendia
Set-ExecutionPolicy -Scope Process Bypass   # this window only
.\ascendia\Build.ps1
```

This puts `Jondo Server.exe` and `Jondo Emulator Launcher.exe` in `C:\Ascendia`. The file names are still JondoEmu's so
that its tools and updates keep working. The windows say Ascendia.

## 2. Start and stop the server

```powershell
.\ascendia\Start-Server.ps1             # with the server window
.\ascendia\Start-Server.ps1 -Headless   # in this terminal; Ctrl+C stops it
```

The first start unpacks the world database, about 240 MB, and creates `config\server_settings.json`. If the Windows
firewall asks, you can refuse: the server only answers this computer.

To stop it, press **Stop the server** in its window, or run this and give an administrator account:

```powershell
.\ascendia\Stop-Server.ps1
```

Characters are saved when they leave and when the server stops. Do not end it from Task Manager.

## 3. Check it without the game

With the server stopped:

```powershell
.\ascendia\Test-Baseline.ps1
```

It plays the server on a temporary copy of the data and should end with `23 passed, 0 failed, 0 not run`. Your own
accounts and characters are not touched.

## 4. Prepare the game client

If you do not have 3.6.10.11, this downloads it from Ankama's servers (about 12 GB) into a folder of its own. Run it again
after an interruption and it carries on:

```powershell
.\ascendia\Get-Client.ps1 -ClientDir "D:\Games\Dofus-3.6.10.11"
```

Then prepare it:

```powershell
.\ascendia\Prepare-Client.ps1 -ClientDir "D:\Games\Dofus-3.6.10.11"
```

It installs MelonLoader 0.7.3 into that folder, lets it read the game once (about 3 minutes on the PC it was tried on; allow up to half an hour) and builds
JondoFix, the mod that sends the client to your server. The launcher copies the mod into the client when you play.

MelonLoader also installs Microsoft's **.NET 6 runtime** on the computer, outside the client folder, because it needs it to
run. Microsoft stopped updating .NET 6 in November 2024. If you stop using Ascendia, you can remove it in Windows Settings,
under Installed apps.

## 5. Play

1. Start the server, then open `Jondo Emulator Launcher.exe`.
2. In **Settings**, under the Dofus client, choose the folder of your prepared client.
3. In **Accounts**, create an account.
4. In **Play**, keep the version on **Stable 3.6.10.11** and start the game.

On the in-game server list the server appears as **Tal Kasha**. The screen may open on other servers, such as Rafal, which
are closed: use the arrows or tabs to find Tal Kasha. The client draws its own name for that server number, and
the server cannot change it. Everything outside the game says Ascendia.

## If something goes wrong

| What you see | What to do |
|---|---|
| "The .NET 10 SDK is missing" | Install the SDK and open a new PowerShell window. |
| A port is in use | Close any other copy of the server. It needs 5555, 5556, 6337, 8888 and 15881. |
| The client opens but never reaches the server | Look in `MelonLoader\Latest.log` in the client folder, and check that `Mods\JondoFix.dll` is there. |
| The server closes at once | Read the newest file in `logs`. |
| Antivirus warning on the launcher | See [antivirus.md](../antivirus.md). |

## Your data

- `bases\auth.db` holds accounts and `bases\world.db` holds the world and the characters. The server keeps copies in
  `bases\backups`.
- To start again from nothing, stop the server and move the `bases` folder away.
- `bases`, `config` and `logs` are never committed.

## Before anybody else can connect

The database is created with an administrator, `keka`, whose password `test` is published in JondoEmu's README. That is
harmless while only this computer can connect. **Change it before the server is ever opened to others**, and do not set
`JONDO_PUBLIC_BIND`.
