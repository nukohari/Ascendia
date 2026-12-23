# Ascendia: development progress

Last updated 2026-12-23. Resume from this file. **Phase 1 is awaiting the owner's approval. No custom progression, spell
or endgame mechanics may be added before it.**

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
| Local server, databases, configuration | Works on Linux. Built for Windows, not yet run there |
| Start and stop | Verified on Linux: a clean stop, a restart, and a stop with a player online |
| Baseline features | Verified through the server's sockets with an automated player, not with the Dofus client |
| **Real Dofus 3.6.10.11 client** | **Not verified** |
| Branding | Done in the launcher, server window, database and server list data |
| Public access | None. The server listens to this computer only |

## What changed from JondoEmu

- `Jondo.Unity.Contract/Branding.cs`: name, logo, background and attribution line, in one place.
- `ServerName` setting, "Ascendia" by default. Clear it to get JondoEmu's names back.
- Gold and sapphire palette. The colour constants keep JondoEmu's names so its updates still merge.
- The update repository defaults to `nukohari/ascendia`, so an update cannot replace Ascendia with JondoEmu.
- `Ascendia.Smoke`: the automated player. `ascendia/`: the Windows scripts.
- Nothing in combat, progression, spells, items or the protocol was changed.

## Test results

All of these were run on Linux (Ubuntu 24.04, .NET SDK 10.0.116) on 2026-12-23.

| Suite | Unmodified JondoEmu | Ascendia |
|---|---|---|
| Solution build | 0 errors | 0 errors |
| `Jondo.Unity.Tests` (general, launcher) | 9,645 passed | 9,645 passed |
| `Jondo.Unity.Protocol.Connection.Tests` | 36 passed | 36 passed |
| `Jondo.Unity.Protocol.Game.Tests` | 254 passed | 254 passed |
| `Jondo.Unity.Server.Tests` | not run | 1,322 passed |
| `Jondo.Unity.Replay.Tests` | not run | 3 passed |
| `Jondo.Dofus2.Data.Tests` | not run | 6 passed |
| Protocol import test (Python) | not run | 9 passed |
| Windows server and launcher (`win-x64` publish) | not run | built, **not run** |

One launcher test failed at first, because the new palette made the cards less transparent than the test allows. The
palette was corrected, not the test.

After the general suite and the baseline run, four card colours in the server window were changed. The server suite was run
again after that; the other two were not.

### Baseline run

`Ascendia.Smoke` starts the built server on a temporary copy of the data and plays it over its real sockets, including the
launcher's login and token steps. The final run gave **22 passed, 0 failed, 0 not run**.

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

### Not verified

- Anything in the real Dofus client: opening it, connecting, the interface, animations, and spell previews.
- Any of this on Windows, including the scripts, the windows themselves and the installer.
- `Prepare-Client.ps1` and the client mods, which need Windows and the client.
- Players on different computers, more than two players, long sessions, and load.
- Other classes, high-level fights, dungeons, quests, professions, guilds and trading, beyond JondoEmu's own tests.
- The server module tests, and the Heroes and Headhunters packages.

## Known issues

1. **The game shows "Tal Kasha", not "Ascendia".** The client draws its own name for server 290, and the name is never sent
   to it. Changing it needs a client mod, which is outside Phase 1.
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
10. JondoEmu lists its own incomplete features in the [README](README.md).

## Next steps

1. Run the Windows guide on a Windows computer: build, start, stop and `Test-Baseline.ps1`.
2. Connect the real 3.6.10.11 client and repeat the baseline by hand.
3. The owner decides about the music and artwork in issue 3.
4. The owner approves Phase 1. Only then is Phase 2 (progression, spells, endgame) designed.
