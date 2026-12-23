# Ascendia: development progress

Last updated 2026-12-23. Resume from this file. **The owner approved Phase 1 on 2026-12-23** (22:57 their time on
2026-12-22). Phase 2 has not started: the owner has not chosen what it begins with, and no custom mechanics exist yet.

| | |
|---|---|
| Base | JondoEmu `v1.0.89`, commit `db16970`, unmodified history in `main` |
| Work branch | `ascendia/phase-1` |
| Target client | Dofus Unity 3.6.10.11, the stable version (the experimental 3.8.2.5 and 2.07 modes are not used) |
| Run it | [docs/ascendia/WINDOWS.md](docs/ascendia/WINDOWS.md) |
| Attribution | [NOTICE.md](NOTICE.md) |

## Status

| Goal | State |
|---|---|
| Local server, databases, configuration | Works on Linux and Windows |
| Start and stop | Verified on Linux and Windows: a clean stop, a restart, and a stop with a player online |
| Baseline features | Verified through the server's sockets with an automated player, not with the Dofus client |
| **Real Dofus 3.6.10.11 client** | **Baseline verified** by the owner on Windows: login, creation, maps, fights, experience, equipment and saving |
| Branding | Done in the launcher, server window, database and server list data |
| Public access | None. The server answers this computer only (see the port 8888 fix below) |

## What changed from JondoEmu

- `Jondo.Unity.Contract/Branding.cs`: name, logo, background and attribution line, in one place.
- `ServerName` setting, "Ascendia" by default. Clear it to get JondoEmu's names back.
- Gold and sapphire palette. The colour constants keep JondoEmu's names so its updates still merge.
- The update repository defaults to `nukohari/ascendia`, so an update cannot replace Ascendia with JondoEmu.
- `Ascendia.Smoke`: the automated player. `ascendia/`: the Windows scripts.
- Port 8888 refuses callers that are not on this computer (`ServerBinding.Admits`), unless `JONDO_PUBLIC_BIND` is set.
- Nothing in combat, progression, spells, items or the protocol was changed.

## Test results

Except where noted, these were run on Linux (Ubuntu 24.04, .NET SDK 10.0.116) on 2026-12-23.

| Suite | Unmodified JondoEmu | Ascendia |
|---|---|---|
| Solution build | 0 errors | 0 errors |
| `Jondo.Unity.Tests` (general, launcher) | 9,645 passed | 9,645 passed |
| `Jondo.Unity.Protocol.Connection.Tests` | 36 passed | 36 passed |
| `Jondo.Unity.Protocol.Game.Tests` | 254 passed | 254 passed |
| `Jondo.Unity.Server.Tests` | not run | 1,329 passed |
| `Jondo.Unity.Replay.Tests` | not run | 3 passed |
| `Jondo.Dofus2.Data.Tests` | not run | 6 passed |
| Protocol import test (Python) | not run | 9 passed |
| Windows build on the owner's PC (SDK 10.0.405) | not run | built; the server ran, the launcher was not opened |

One launcher test failed at first, because the new palette made the cards less transparent than the test allows. The
palette was corrected, not the test.

The general suite ran before three small later changes: four card colours in the server window, the port 8888 fix, and a
command that downloads the client. The server suite and the baseline run were repeated after the first two, and the client
download tests (14 passed) after the third.

### Baseline run

`Ascendia.Smoke` starts the built server on a temporary copy of the data and plays it over its real sockets, including the
launcher's login and token steps. On Linux and on the
owner's Windows PC (commit `4a1e557`) it gave **23 passed, 0 failed, 0 not run**.

**Found on Windows and fixed:** port 8888, which carries login and shutdown, was open on every network address. Windows
opens it that way for a `localhost` web listener, and JondoEmu relied on it being local. The server now refuses callers
from elsewhere, and the baseline run has a 23rd check for all five ports. On the Windows PC,
requests to its own network addresses now get a 403. It has not been tried from a second computer. The network check was
later changed to try the addresses at the same time; that version has run on Linux only.

| Feature | What was observed |
|---|---|
| Accounts | Two created. A duplicate name and a wrong password were refused. Login reached the character list |
| Character creation | One Iop on each account |
| Movement | A walk that the other player saw, and a crossing to the next map |
| Inventory and equipment | Starting items present. A ring was put on, taken off and put on again. A level 5 amulet was refused at level 1 |
| Combat and spells | Level 1 fights won with Iop spell 13110, with damage reported by the server |
| Experience and leveling | 104 experience from the first win, then level 2 with 5 points to spend |
| Persistence | Level, experience, kamas, position, items and spell bar identical after a full restart |
| Multiplayer | Two players saw each other and one read the other's chat line, both on one computer |

Its limits: one class, one spell, level 1 monsters and two players. An administrator command moves the character to the
monsters and hands out the ring. It cannot see what the game draws.

### Real client

Played by the owner on their Windows PC on 2026-12-23, with the separate 3.6.10.11 client:

| Feature | Result |
|---|---|
| Launcher, JondoFix and connection | The game opened and reached the server choice screen |
| Login and character creation | Confirmed by the owner |
| Map changes | 8 completed: 6 walked, 1 through an NPC and 1 through a passage (server log) |
| Combat and spells | 3 fights won, 8 spells cast, 212 damage dealt (server log) |
| Leveling | Level 1 to 3 with 989 experience, from 6 achievements and a quest step (server log) |
| Equipment | 6 items put on and stored (server log and database). Taking one off was not tried |
| Saving across a server restart | Confirmed by the owner: level, equipment and position were as they left them |
| Experience from fights | Confirmed by the owner with a normal monster. The three tutorial fights gave 0, because those monsters are worth 0 in JondoEmu's data. Whether the official game does the same was not checked |

The log showed no error that affected play. The client's one unrecognized request (`knc`) is on JondoEmu's ignored list.

### Not verified

- In the real client: two players together, taking equipment off, animations, and spell previews.
- On Windows: the installer. The owner used the server window and the launcher; their pages were not checked one by one.
- Players on different computers, more than two players, long sessions, and load.
- Other classes, high-level fights, dungeons, quests, professions, guilds and trading, beyond JondoEmu's own tests.
- The server module tests, and the Heroes and Headhunters packages.

## Known issues

1. **The game shows "Tal Kasha", not "Ascendia".** The client draws its own name for server 290, and the name is never sent
   to it. The server choice screen also opens on official servers such as Rafal, which are closed here, so a player has to
   look for Tal Kasha. Changing either needs a client mod, which is outside Phase 1.
2. **Published administrator password.** JondoEmu creates `keka` / `test` as an administrator. It must be changed before
   anybody else can connect.
3. **Files whose rights are not settled.** The launcher still plays inherited music of unverified origin, and the
   repository, which is public, holds Dofus artwork and data derived from the client. See [NOTICE.md](NOTICE.md).
4. **The JondoEmu README links a client on a file-sharing site.** Do not use it. The Windows guide says where to get one.
5. **No Ascendia releases.** The one-click installer and updates have nothing to download yet.
6. **Heroes and Headhunters are off.** Their client DLLs are not in the repository. The server logs this and starts.
7. **JondoEmu names remain** in the installer texts, install folder and program file names.
8. **The launcher advertises experimental 3.8.2.5** with a "NEW" badge. Stay on Stable.
9. **Vulnerable dependency.** `System.Net.Http.WinHttpHandler` 10.0.0 has a moderate advisory,
   [GHSA-8965-ccpx-x224](https://github.com/advisories/GHSA-8965-ccpx-x224). Inherited, not updated.
10. **Monster 2785 has no spells** in the inherited data; the server logs a warning.
11. **MelonLoader installs the .NET 6 runtime**, which Microsoft no longer updates.
12. JondoEmu lists its own incomplete features in the [README](README.md).

## Next steps

1. The owner decides about the music and artwork in issue 3.
2. The owner chooses what Phase 2 starts with: progression, spell customization or endgame rewards. Start it from
   `ascendia/phase-1`, which has not been merged into `main`.
