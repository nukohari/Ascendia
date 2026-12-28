# Ascendia on Windows

This runs Ascendia on your own computer, for you only. Nothing here opens it to a network.

> Steps 1 to 4 were run on a Windows PC on 2026-12-23. Step 5 works too: login, character
> creation, map changes, fights, experience, equipment, and saving across a server restart. See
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

It plays the server on a temporary copy of the data and should end with `42 passed, 0 failed, 0 not run`. Your own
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

## Rates

| | |
|---|---|
| Experience | 3x from fights, quests, achievements, raids and the Koliseo |
| Additional characters | 5x instead, until they reach the level of the account's highest character |
| Drops | 3x the chance, up to 100% |
| Kamas | 3x from fights, quests, achievements, raids and the Koliseo |
| Professions | All at level 200, for every character |
| Gear | One roll per monster beaten, for a random piece within ten levels of it. Level 1-20: 25%, 21-50: 15%, 51-100: 10%, 101-150: 5%, 151-200: 2%. The 3x does not apply; prospecting, challenges and the Almanax do |
| Zaaps | All known from the start and free, by every character, Frigost's included. The tutorial island still holds a new character until its end |

Change them on the **Settings** page of the server window, then save and restart. Bonuses are percentages on top, so 200%
is 3x. After an update, `Start-Server.ps1` adds the settings that are new to `config\server_settings.json` once and keeps the
old file beside it, with the date in its name.

## World difficulty

Press the shield button in the grey box attached to the game's menu and choose one. In the chat, `.difficulty` shows yours and `.difficulty Mythic`
changes it. The choices are Normal, Awakened,
Exalted, Mythic, Ascendant and Transcendent. It is remembered, and cannot be changed during a fight. In a party the leader's
choice counts. [BALANCE_CONFIG.md](../../BALANCE_CONFIG.md) has the figures and how to change them.

## Ascended Monsters

Some monsters are Ascended: Common, Uncommon, Rare, Epic or Legendary. They stand larger, on a
glowing ring in the colour of their rarity. Hover over their group, or
type `.ascended` in the chat, to see which they are and what their modifiers do. The fight's first messages list them, and
`.ascended` works during it too.

Each one you beat gives everybody who won a shard of its rarity. They are in your bag, and `.shards`
in the chat counts them. A hundred of one are worth one of the next: click Seva by the Astrub zaap, choose to trade or talk to her first, lay your shards on
the table and accept. What is over a whole hundred stays yours.

## Spell Ascension

Shards open up to three slots on a spell and unlock enhancements for it, and both stay for good. Change what is in the slots
whenever you are not in a fight.

Press the button with three crystals in the grey box attached to the game's menu. On the left are your spells, each with its
three slots: dark is closed, an outline is open and empty, a colour is what is in it. Click a spell to see its figures before
and after, open its next slot, and unlock enhancements, put them in and take them out. What costs shards asks "Sure?" first.

The same from the chat:

| Type | To |
|---|---|
| `.spell` | see your spells that have a slot |
| `.spell Pressure` | see what that spell has, what it can take and the costs |
| `.spell Pressure slot` | open its next slot |
| `.spell Pressure unlock ap` | unlock an enhancement for it |
| `.spell Pressure equip ap 1` | put it in slot 1 |
| `.spell Pressure remove 1` | empty slot 1 |

## Ascension levels

Past level 200, fights above Normal difficulty give Ascension experience. The crystal button in the grey box attached to the menu, or
`.ascension` in the chat, shows your level and what is left to the next.

Every picture of Ascendia's (buttons, windows, emblem, rings) can be replaced with a PNG in `content\ascendia\icons`: the
[list there](../../content/ascendia/icons/README.md) has the names and sizes.

## The quick-action bar

Seven buttons in a slim bar, which you can drag anywhere. Hold the mouse over one to read what it does. The first takes you to
your saved zaap and the second opens your bank. The other five stay on until you press them again, and are light blue while they
are on: loot mode, summon control, automatic soul capture, skipping your turns, and automatic ready. Each character has its own.

## One account at a time

Only one account can play from an IP address at once. The launcher says so when a second one tries. If a game has just
crashed, wait up to two minutes. To test two accounts on one computer, set `AccountsPerAddress` to 2 in
`config\server_settings.json` and restart the server.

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
