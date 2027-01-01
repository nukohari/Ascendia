# Ascendia: development progress

Last updated 2026-12-23. Resume from this file. **The owner approved Phase 1 on 2026-12-23** (22:57 their time on
2026-12-22). Phase 2 started the same day with faster progression, on `claude/project-thread-0irk7p`. The owner's master
prompt then set twelve phases: [ASCENDIA_DESIGN.md](ASCENDIA_DESIGN.md), [BALANCE_CONFIG.md](BALANCE_CONFIG.md),
[TODO.md](TODO.md).

**Stopping point:** phases 2 to 8 are built and tested on the server side. Phases 2 to 4 are on `claude/project-thread-6jo1n1`,
which stacks on `claude/project-thread-0irk7p`; phases 5 to 8 are on `claude/ascendia-phase-5`, on top of them. Phases 2 to 7 are
installed on the owner's PC and played there, and so is phase 8. Phases 9 to 11 are being built together for the tutorial.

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

## Phases 2 to 4 of the master prompt

Ascendia's own code is in `Jondo.Unity.Server/Ascendia/` and its figures in `content/ascendia/balance.json`.

| What | Where and how |
|---|---|
| One account per address | `MonoAccount.cs`, setting `AccountsPerAddress`. Checked at the launch, when the client picks the server, and when it presents its ticket. The last one decides, under the session registry's lock. There is no stored lock to go stale: the place is the live connection |
| Vanished clients | TCP keep-alive on the game socket, about a minute |
| Lasting catch-up level | `AscendiaStore.cs`. Database triggers keep the highest level each character ever reached |
| Difficulties | `WorldDifficulty.cs`. The fight stores its difficulty and each monster what it was multiplied by, which is what prevents doing it twice |
| Choosing one | `AscendiaCommands.cs`: `.difficulty` |
| Ascension levels | `AscensionLevels.cs`, setting `AscensionLevels`. They are the game's levels past 200, kept in the character's own level and experience columns. The experience a fight above Normal pays is let through; everything else stops at 200. `.ascension` shows them |

**Database change:** migration `20261223-ascendia-progress` adds the tables `CharacterAscendia` and `AscendiaLevelHistory` and two
triggers on `Characters`. It changes no existing row, and the server backs the database up at each start. An older server does
not use them and should run with them in place, which has not been tried. To remove them, with the server stopped:

```sql
DROP TRIGGER AscendiaLevelOnCreation; DROP TRIGGER AscendiaLevelOnChange;
DROP TABLE AscendiaLevelHistory; DROP TABLE CharacterAscendia;
DELETE FROM JondoMigrations WHERE Name = '20261223-ascendia-progress';
```

Automated results on Linux, 2026-12-23. **None of this has been seen in the real client.**

| Suite | Result |
|---|---|
| Solution build | 0 errors |
| `Jondo.Unity.Tests` | 9,718 passed, 54 of them new |
| `Jondo.Unity.Server.Tests` | 1,329 passed |
| Protocol (connection, game) and quest replay | 36, 254 and 3 passed |
| Baseline run, `Ascendia.Smoke` | 31 passed, 6 of them new |

The baseline run saw a second account refused at its launch and again by the server, let in after the first one left, and
a won Exalted fight whose monster had twice its life. A level 200 character earned nothing on
Normal and Ascension experience on Exalted. Its players connect from different local addresses (127.0.0.1 and
127.0.0.2). Unit tests cover simultaneous logins, each difficulty's life, damage and experience, multiplying only once,
summons, the party leader's choice, the refusal during a fight, and the choice surviving a restart.

Found by the baseline run and fixed: JondoEmu checks itself at startup by opening two accounts from one address, so with
the new limit the server refused to start.

Known limits:

- The Ascension curve and maximum are provisional: the game's own, awaiting the owner's approval.
- Characters that already passed 200 keep their level and experience, which now count as Ascension.
- The monster tooltip shows the experience of Normal.
- Somebody who gets past the launcher is refused without an explanation in the game.
- An administrator's `.level` also raises the stored highest level.
- Waves, dungeon regrowth and adventure-mode fights use the same code as the tested cases, but were not played.
- `Start-Server.ps1` now adds new settings to an existing file. That part ran on Linux in PowerShell 7.6 with a stand-in for the
  server; it has not run on Windows.

## Phase 5: Ascended Monsters

| What | Where and how |
|---|---|
| Rarity of each monster | `AscendedMonsters.cs`, setting `AscendedMonsters`. Drawn once, when a group is first seen (`MobSpawnManager.SettleAscended`), and kept on the group's member |
| Until defeated | Looking again, losing or leaving changes nothing. A group the server loads at each start is drawn from its number, a seed kept for this world and how often it was defeated, so a restart gives the same answer. Groups that appear while the server runs disappear with it, as in JondoEmu |
| Strength | In the same step as the difficulty (`WorldDifficulty.cs`), so it cannot happen twice |
| Modifiers | `Handlers/FightAscended.cs`. A heal is not damage, Vampiric has a limit, and a Volatile monster explodes once, so none can feed itself |
| Shown before the fight | A larger size on the map, `.ascended`, and the group's tooltip in JondoFix |
| Shown in the fight | A list as it starts, `.ascended`, and the game's own shield, heal, damage and invisibility effects |

**Database change:** migration `20261224-ascended-monsters` adds the tables `AscendiaWorld` and `AscendedDefeats` and changes nothing
else. To remove them, with the server stopped:

```sql
DROP TABLE AscendiaWorld; DROP TABLE AscendedDefeats;
DELETE FROM JondoMigrations WHERE Name = '20261224-ascended-monsters';
```

Automated results on Linux, 2026-12-23. **None of this has been seen in the real client.**

| Suite | Result |
|---|---|
| Solution build | 0 errors |
| `Jondo.Unity.Tests` | 9,755 passed, 37 of them new |
| `Jondo.Unity.Server.Tests` | 1,329 passed |
| Protocol (connection, game) and quest replay | 36, 254 and 3 passed |
| Baseline run, `Ascendia.Smoke` | 35 passed, 4 of them new |

The unit tests draw a million monsters at each end of every level range and compare each rarity with the design's chance. They
also cover the 1,000 x 5 x 4 example, each modifier, chained explosions, and a rarity surviving a restart and changing after a
defeat. The baseline run gives every monster from level 21 the Legendary rarity in its temporary configuration, reads their size on
the map and the tooltip's answer, wins a Legendary fight on Exalted whose monster had 8 times its life, and finds the same
rarities and modifiers on a map after a restart.

Known limits:

- Phase 5 is installed on the owner's PC since 2026-12-23. In the owner's words on the second version, "The buttons work
  perfectly". The message box at the top of the screen was removed at their request: the chat has the same texts.
  The emblem shows too; it is now a third smaller, at their request, and they will send their own. If only the leader of a group has its aura, look at `ClientNames.Followers`.
- Two groups with the same monsters on one map cannot be told apart by the tooltip, which then shows both.
- Rarity and modifier names are in English, and so are the monsters' names, which are read from the installed client (`en.bin`). Without a client
  they are in Spanish, as in the server's data.
- Changing the chances or the modifiers redraws the groups at the next start.
- Dungeon rooms, party fights and doubles use the same code as the tested cases, but were not played.

### What the client mod draws

| What | Where and how |
|---|---|
| Auras | `JondoFix/AscendedAuras.cs` asks `monsters/auras` and floats the rarity's emblem over the head: on the map one for the group, its rarest's; in fights one for each Ascended Monster. The ring on the ground was taken out at the owner's request. The server leaves out a monster that is invisible |
| Difficulty and Ascension buttons | `JondoFix/AscendiaHud.cs`, in a box attached to the game's menu, upright or lying. Each opens a window. They ask `ascendia/hud` and `ascendia/difficulty`; the rules are the chat commands' |
| Windows | `JondoFix/AscendiaWindow.cs`: the client's own window frame, dragged by its title bar. Meant for the Spell Ascension window of phase 8 too |
| Icons | `content/ascendia/icons`, by the owner. Replacing the files is enough |

In the owner's game on 2026-12-23, with phases 2 to 4: on Mythic the monsters had three times the life they had on Normal, and
at level 200 a win on Awakened gave experience and one on Normal gave none. The answers in the chat showed on one login and not on
another, where the character had been changed without restarting the game.

Later results on Linux, with the auras and buttons: `Ascendia.Smoke` 37 passed, `Jondo.Unity.Server.Tests` 1,329 passed,
`Jondo.Unity.Tests` 9,758 passed.

One earlier baseline run failed at the Legendary fight, because the automated player tried to walk further than its movement points
after a monster took one. Another could not win it with starting equipment. The automated player now tries a shorter walk and spends
its characteristic points first; the server was right both times.

## Phase 6: Ascension Shards

| What | Where and how |
|---|---|
| The five items | `content/ascendia/items.json`, read by the server (`AscendiaItems.cs`) and by JondoFix. The client can only show items it has a template for, so they take the place of five markers of a 2019 event (21829 to 21833) that nothing gives or asks for |
| The reward | `AscensionShards.Roll`, with the rest of the loot, for each winner apart: one for each Ascended Monster, and the difficulty's extra |
| Never twice | `AscensionShards.Pay`: one transaction, once per fight and character. If it fails nothing is written and it can be tried again |
| Lost connection | Paid into the bag that is read at the next login |
| Trading, 100 for 1 | With a character of `characters.json` (`"trades": "shards"`, Seva by the Astrub zaap), in the game's own window for bartering with an NPC (`ShardTrade.cs`). One transaction. Refused in a fight, an exchange or a workshop. Until 2026-12-24 it was a button of the Ascension window, which now shows only the Ascension |
| Trade, bank, marketplace | The game's own: they are ordinary resources (type 15) |

A shard with an effect on it, as a bound one will have, is never used for this, nor stacked with the others.

**Database change:** migration `20261225-ascendia-items` adds the table `AscendiaReplacedItems`, which keeps what those five templates
were. They are put back at each start before the file is applied, so a start with `AscendedMonsters` off restores them.
To remove it afterwards, with the server stopped:

```sql
DROP TABLE AscendiaReplacedItems;
DELETE FROM JondoMigrations WHERE Name = '20261225-ascendia-items';
```

Played by the owner on 2026-12-23: Ascended Monsters drop shards and combining them works. They found the costs too low.

Automated results on Linux, 2026-12-23:

| Suite | Result |
|---|---|
| `Jondo.Unity.Tests` | 9,788 passed, 29 of them for the shards |
| `Jondo.Unity.Server.Tests` | 1,329 passed |
| Baseline run, `Ascendia.Smoke` | 39 passed, 2 of them new |

Known limits: a party fight was tested in the unit tests, not played. The pictures are placeholders drawn for Ascendia.

## Phase 7: Spell Ascension, server side

| What | Where and how |
|---|---|
| Costs and enhancements | `spellAscension` in `content/ascendia/balance.json`, checked at startup |
| Slots, unlocking, moving | `Ascendia/SpellAscension.cs`. Shards and what they buy are written in one transaction, both or neither. Refused in a fight (placement too), an exchange or a workshop, and for a spell the character does not have |
| Which spell takes which | `SpellAscension.Refusal`, from the spell's own data. No spell is named. The rules are in [ASCENDIA_DESIGN.md](ASCENDIA_DESIGN.md) |
| In a fight | The fighter gets them with its sheet (`Fighter.SpellEnhancements`) and `SpellModifiers` counts them with every other modifier |
| The client | Told at the start of the fight and on coming back to it, with the message it is told of a dream's bonuses |
| For now | `.spell` in the chat. The window is phase 8 |

Of 836 class spells: 789 take -1 AP, 575 no line of sight, 475 each damage, 281 range, 241 cooldown, 222 a cast per target, 208 area,
159 no linear restriction and 67 healing. Six classes have no spell for healing, two none for range, and 13 spells take nothing.

**Database change:** migration `20261226-spell-ascension` adds `CharacterSpellSlots` and `CharacterSpellEnhancements`. They go with
their character. To remove them, and everything unlocked with them, with the server stopped:

```sql
DROP TABLE CharacterSpellSlots;
DROP TABLE CharacterSpellEnhancements;
DELETE FROM JondoMigrations WHERE Name = '20261226-spell-ascension';
```

Automated results on Linux, 2026-12-23:

| Suite | Result |
|---|---|
| `Jondo.Unity.Tests` | 9,832 passed, 38 of them for Spell Ascension, 11 of those real casts of class spells |
| `Jondo.Unity.Server.Tests` | 1,329 passed |
| Baseline run, `Ascendia.Smoke` | 40 passed, 1 of them new: a slot and -1 AP bought, worn, paid by the casts and there after a restart |

Known limits:

- The owner saw it work in the client on 2026-12-23. A spell with a shortened cooldown stayed lit after its cast: phase 8 tells the
  caster its cooldowns at once.
- The client's own preview does not know of the damage, healing and area.
- Traps, glyphs and spells set off by another are not enhanced.

## Phase 8: the Spell Ascension window and the damage lines

| What | Where and how |
|---|---|
| The window | `JondoFix/AscendiaSpells.cs`, opened by a third button. It draws what `ascendia/spells` answers and sends what is pressed |
| What it shows | `Ascendia/SpellAscensionWindow.cs`: every spell with its slots; of one, the figures before and after, costs, shards, enhancements and why one does not fit |
| Damage lines | Five Epic enhancements of the effect `strike`. `FightHandler.StrikesAsync` deals them behind the spell's own lines, once per target and cast (`FightInstance.Strikes`). The rules are in [ASCENDIA_DESIGN.md](ASCENDIA_DESIGN.md) |
| Greyed out after a cast | `CastAsync` tells the caster its cooldowns when an enhancement shortened the spell's |
| Shard pictures | The owner's, cut out of their backgrounds |

Of 836 class spells, 469 can take a damage line. No change to the database.

Automated results on Linux, 2026-12-23. The window itself is only compiled so far:

| Suite | Result |
|---|---|
| `Jondo.Unity.Tests` | 9,844 passed |
| `Jondo.Unity.Server.Tests` | 1,329 passed |
| Baseline run, `Ascendia.Smoke` | 42 passed, 2 of them new: what the window asks for, and a Flame Strike in a played fight |

## Phases 9 and 10, begun for the tutorial: the Ascended Forge

- `Ascendia/AscendedForge.cs`, from the figures of `forge` in balance.json: gifts given once, recipes, and ranks paid in shards.
  Everything is taken and given in one transaction, and a repeated call changes nothing.
- The Spark Dofus and its three materials take the place of four more unused templates (21834 to 21837).
- Bound items carry the game's own mark (effect 981), which trades, the marketplace and the bank already refuse.
- The tutorial pays one first slot, and one Common enhancement for 2 shards, spent in the Spell Ascension window, instead of 1,500 bound shards.
- `CharacterAscendiaMarks` keeps what was given, made and is still free. Rolling back: drop the table and its migration's row.
- Ascended gear (`Ascendia/GearForge.cs`): one piece and one rarity's shards on Dorrin's table become the piece with 5 to 30% more, once. It
  stays the same item, with a line (effect 990) that names its rarity. Aguria, by the Astrub zaap, gives half the shards for it. AP, MP, range
  and summons do not grow. What the characters trade is a `Counter`, all in the game's own barter window. 45 of 45 in the baseline run.
- The forge is one window of JondoFix's (`AscendiaForge.cs`, `Ascendia/ForgeWindow.cs`, `ascendia/forge`; owner, 2026-12-29, in place of the
  anvil that stood beside Dorrin). It opens from the Forge button in Ascendia's menu, anywhere but not to make anything during a fight, and
  when Dorrin calls for it. On the left a button for the Dofus and one for the gear. The first lists every Dofus the forge makes and what it
  takes (owner, 2026-12-29); one of them shows what it takes, what the character has of it and what it
  gives at each rank. For gear, a worn piece is chosen (owner, 2026-12-29: a bag can hold hundreds), then the shards, and its lines are shown as they would be.
  The tutorial's Spark Dofus is made there. The button and window compile against the client's files. **Not seen in the real client yet.**
- The mod says it has the window with `forge: 1` in `ascendia/hud`; the answer counts Dorrin's calls. A client without it gets Dorrin's table in
  the game's barter window, as before, with the materials laid out for the tutorial (`AscendiaTutorial.LayOutAsync`).
- A right click on an Ascended Dofus offers "Recipe", which opens the window on it (`AscendiaItemMenu.cs`, after the client's
  `ItemMenuMaker.CreateMenu`); `makes` in the menu's answer says which items have one. **Not seen in the real client yet.**
- Worn gear is made Ascended where it is, by the same path as raising a Dofus (`AscendedForge.ReplaceAsync`).
- The Infernal Dofus (21840) is made from three bosses' cards (21841 to 21843) and Common Shards, and has five ranks; its final damage is
  effect 1171. `Ascendia/BossCards.cs` gives a card in the last room of the boss's dungeon only, and the drop preview shows it.
- When the figures of an Ascended Dofus change, `Ascendia/DofusRefit.cs` brings those already made to the new ones of their rank, once, at the
  start: in bags, banks, chests and the marketplace. The world keeps the figures they were made with in `AscendiaDofusFigures`.
- The cards share one picture, by the owner. No game art is in the repository: `JondoFix/BossCardArt.cs` takes the boss's own
  picture out of the client's files while it runs, the large one (the client itself mostly gives one of half the size), and `JondoFix/CardPicture.cs` draws it over the card, tilted as the card is. If the client gives none, the
  card stays plain. The drawing is tested; the client gave its small pictures in a real run
  (2026-12-29); **the large ones, and the cards themselves, have not been seen in the real client yet.**

## The tutorial island

| Part | How it works |
| --- | --- |
| Start | A character made in the client wakes up on the island and may not leave before the end, or before it skips. Only an account with another character past the tutorial may skip |
| Progress | `CharacterTutorial`, one step at a time and never back. Each reward goes with its step, so a lost fight, a lost connection or a visit gives nothing twice |
| Fights | Brannik's three, alone, on the game's board 153885958, whose one obstacle is where the fountain stands. The fountain, the zaap and the pillars (`stays` in characters.json) are drawn there too. Losing costs nothing |
| Cells | The client's own map is walkable everywhere, so `JondoFix/AscendiaGrounds.cs` closes the cells off the ground in the client as the map arrives: its grid, its ways and its clicks follow `walk`. Before, a way through the fountain was refused by the server and nobody moved (owner, 2026-12-25). The grid is right in the real client (owner, 2026-12-25) |
| Scenery | The Ascension Altar, the pillars and the dummies (`scenery` in characters.json) have no name and no click (owner, 2026-12-25). They stay actors, so that the client still draws them behind or before who walks by; their templates are ones the game shows no name for, and JondoFix lets the pointer through them. **Not seen in the real client yet** |
| Alone | Each player has the island to themselves (`private` in grounds.json; owner, 2026-12-28): others there are not seen, heard, fought beside, traded with or challenged. It is the haven bags' way of doing it, by the captured map instance (`MapAudienceScope`), so nothing is copied and it costs nothing with many players. Party members do not see each other there either; a player's own heroes do come along. **Not seen with two real clients yet** |
| Zaap | In every character's list, free both ways. `grounds.json` says where it stands |
| Home button | One of Ascendia's menu buttons (`ascendia/home`, `AscendiaGrounds.HomeAsync`): to the island from anywhere, but not out of a fight, an exchange, a conquest war or jail. Back by the island's zaap. **Not seen in the real client yet** |
| Words | The owner's script, `content/ascendia/tutorial.json` (`TutorialWords.cs`). The server sends them as the question's parameters and `AscendiaTalk.cs` puts them in the client's talk window, as the statues' already were |
| In the client | `AscendiaGuide.cs`: the quest's box with the objective, tips in the first fight, a green exclamation point over whoever is next, the menu's button lit up when it is needed, the completion window, and "Skip tutorial", which asks first |

`AscendiaTutorialTests` plays all of it against the server code: creation, every line and answer, a lost fight, the three wins, the
enhancement, the craft, staying and leaving, a return, and the enhancement lesson for every class. `Ascendia.Smoke` talks to
Vaelor over the network, from his first line to the end.

**Second visit by the owner, 2026-12-24** (84af3ce): the words show as written, and the client's log agrees. Changed after it: the quest box's lines
overlapped; the shards were given after the fight and not shown on its end screen; the first unlock costs 2 Common shards and
Spell Ascension opens on a spell the gift is for (it opened on one that asked for 1,500 shards); and the screen goes grey but
for the button to click. **None of these four has been seen in the real client yet.**

**First visit by the owner, 2026-12-24** (ec21672): both fights, the shard and the gift worked, but the client showed its own words in
every talk, so nothing could be followed. **Not verified in the real client:** the forge and the completion window.

## A double click on the world map

Asked for by the owner on 2026-12-28: the character runs to the place double-clicked, by the quickest way, zaaps included. It works on
the large map and on the small one. Seen in the owner's game on 2026-12-28: the double click on the large map, the run to a zaap,
the free trip and the run onwards. **Not seen yet:** a journey that reaches its end, and a double click on the small map.
One run of 4 maps ended after 1. The client stops its own run at a click on the ground, on the map's edge or on a thing in the map, and
when a talk begins, and says so only in the chat. The mod's log now names which, and where each run ended; those lines are not seen yet.

| Part | How it works |
| --- | --- |
| The click | `JondoFix/AutoTravel.cs`. The client has its own double click, which asks for level 10, never takes a zaap, and teleports an administrator. This one takes its place. With Shift held it is still the client's |
| The way | `JondoFix/TravelRoute.cs`, over the client's own graph of the world (10,980 maps). The fewest maps wins, a zaap counts as 2, and of two as quick the cheaper is taken. Roads whose condition the character does not meet, and places the client does not run through, are left out |
| On foot | The client's own autopilot runs each leg, so a click elsewhere or a fight stops the journey |
| The zaap | The server gives the zaaps and fares (`ascendia/travel`) and makes the trip once the character is on the zaap's map (`ascendia/travel/zaap`, `Ascendia/AutoTravel.cs`). They are the zaap window's own: the same known zaaps, fare, Frigost level and jail. The window does not open, and the character does not walk up to the zaap |
| Held | Not in a fight, an exchange or jail, nor off the tutorial island before its end. The chat says why |

Not done: leaving a haven bag by itself, zaapis, and more than one zaap in a journey. On 3.8.2.5 nothing changes: that client's autopilot
already takes zaaps. `TravelRouteTests`, `AutoTravelTests` and `AscendiaTutorialTests` cover the choice of the way and the server's part;
370 of 370 passed on 2026-12-28 with
the rest of Ascendia's and the zaaps' tests. They do not cover the click and the runs themselves.

The owner's first try, on 2026-12-28, did nothing: no request reached the server. The click's place was read inside the element pressed,
where the client's own conversion takes the place on the whole interface, so the map's shift and scale
were taken off twice. On the large map, which the owner used, that falls outside the world unless it is zoomed in all the way, and the only
answer was a chat line, which the open map can hide.
Corrected the same day, and the mod's log now has a `Travel:` line for each double click and each reason to stop.
With it, the double click works in the owner's game.

## Players move half as fast again

Asked for by the owner on 2026-12-28: players walk, run and ride 1.5 times as fast on the maps, the double click's journeys included.
**Not seen in the real client yet.**

The server can only send a whole number of times the usual pace, so the half is added by the client mod: `JondoFix/PlayerPace.cs` holds
the figure (`Times`), and `HookPace` in `JondoFix/Clients/3.6.10.11.cs` applies it to every player drawn, and to the pets that follow
them. To change it, rebuild the mod. Movement points, the pace in fights, monsters and NPCs stay as they were, and so does 3.8.2.5.
The client reads the pace as `1 + figure / 10`, checked in its own code. The run's drawing keeps its usual rhythm, so the feet may
seem to slide a little.

## Enemies' turns twice as fast

Asked for by the owner on 2026-12-28. While an enemy's turn is played, the client mod runs the fight at twice the pace
(`JondoFix/EnemyAttackPace.cs`, `Times`). It is back to normal when the next player's turn starts, when the fight is left, and in any case
after 30 seconds. What enemies do, players' turns and their summons' stay as they were, and so does 3.8.2.5. Four things are sped up
(`JondoFix/Clients/3.6.10.11.cs`): every running animation is moved on by one more frame's time on each frame, entities set out at twice
their pace, the waits for a frame of a cast or a projectile are halved, and `DOTween.timeScale` is 2. Sounds, pushes and slides are not
sped up, and neither is anything that waits on Unity's clock by another way.

**Do not use `Time.timeScale` for this.** The client checks it about once a second (`ekv.Run`), puts it back to 1 and logs an error, and its
Sentry reporter, which is on, very likely sends that to Ankama. The second version (PR 12) set the clock again on every frame, was fast in
the real client (enemies' turns of 1.0 to 2.3 s), and set that error off 12 times in one run. The check and the reporter are left alone.

**This third version has not been seen in the real client yet.** The mod's log tells how long each enemy's turn took, to compare.

## Final damage on gear, for the owner's test ring

The owner asked on 2026-12-28 for +500% final damage on their test ring, on top of what it gives. Effect 1171 ("#1% final damage",
characteristic 107) says it, but only counted as a spell's state: worn on a piece it did nothing. Now a fight reads it from the gear,
added to what the states give, and the sheet sent to the client carries it, so its damage preview can count it. The game's own items do
not use the effect, so no other gear changes.

The ring is a row of `CharacterItems`, not something the code makes: template 787, an ordinary ring anybody can own, with its own
`Effects`. The bonus is one more entry there, `[1171,500,0,0]`, put with the server stopped.

A blow of 100 becomes 600 in the tests, and 620 with a state's +20%. **Not seen in the real client**: the line on the ring and the preview.

## Zaaps

Asked for by the owner on 2026-12-28: every zaap known from the start, and free. `RequireZaapDiscovery` is off and `FreeZaaps` on in
`ascendia/server_settings.example.json`, and both are on the server window's Settings page. `Start-Server.ps1` puts them once into a
settings file from before. They hold for the characters there already as well, need no database change, and visits are still recorded.
`FreeZaaps` also opens Frigost's zaaps below level 50, as "all" was asked for; its boat still asks for 50. Zaapis (20 kamas), the boats
and the alliance prisms charge as before. The tutorial island still holds a new character. **Not seen in the real client yet.**

## The pet every character starts with

| Part | How it works |
| --- | --- |
| The pet | The Friendrake (16122), one of the game's own, which Jb chose. It is named in `content/ascendia/starter_pet.json`, which the client draws and moves as any pet. The starter's copy gives 1 AP and nothing else, is bound to its character, and does not eat or grow. The same pet from elsewhere is as the game made it |
| Given | `Ascendia/StarterPet.cs`, once in a character's life (`gift:starter-pet` in `CharacterAscendiaMarks`): at creation, apart from JondoEmu's starting set, and at the server's next start to those from before. Worn at once, or in the bag when another pet or mount is worn |
| Level | The game's pets ask for level 20. That one's is 1, on the server (`DatabaseManager.ItemLevelRequirement`) and in the client (`JondoFix/AscendiaItems.cs`), so that a new character can put it on again. This holds for every Friendrake |
| Tooltip | The client adds a grey line for each effect a pet's template lists and the item lacks (two emotes, AP reduction and lock). `JondoFix/AscendiaItems.cs` empties that list, so only 1 AP and the link to the character are left. Another Friendrake still shows the effects it has itself |
| Before it | Snaggleflame, the owner's own drawing, was taken out on 2026-12-25: its movement was turned down three times. At the next start each one becomes the new pet where it is |

Seen in the real client on 2026-12-25: the pet worn and drawn in the inventory, its 1 AP, and level 1 in its tooltip. **Not verified there:** the tooltip without the grey lines, and the pet following its owner.

## Hats, capes and costumes of our own

The owner asked for gear of Ascendia's own to wear, as a cosmetic set that gives no stats. There are five, each from the
owner's drawings, five views a piece: the Celestial set of 2026-12-30, the Jade Dragon Armor (34536) and Helm (34558) of 2026-12-31, whose helm has the
wearer's own face between the dragon's jaws, and the Tidewarden Armor (21851), Helm (21852) and Cape (21853) of the same day, the first with a cape of its own.
The fourth is the Twilight Monarch Armor (21848), Hood (21849) and Cape (21850), also of 2026-12-31. The Celestial set is the Celestial Armor (34559) and the Celestial Helm (34590), with the wearer's own
face in it. A second helm, dark and empty inside (34561), was there for the owner to try and is gone: `became` in the file makes it the other for
whoever has or wears it, at the next start. They took the place of the Ember Armor and the Ember Helm, which the
owner wore in the real client the same day and then dropped, so whoever had those has these. The Ember Cape (34560) stays
until the owner sends drawings of capes.

The owner wore the Celestial set in the real client on 2026-12-30: mostly good, but the arms were not joined, the belt had two
buckles and a foot stood beside its shin seen from a corner. Those are mended in the drawings. The owner then wore
both sets there the same evening, on a Cra too, and found them good. On an Enutrof and a Xelor, the top of the skull shows a little over the Celestial Helm, and the
fangs of the dragon lie a little over the eyes.

The owner wore the Tidewarden set in the real client on 2026-12-31. Over the other sets a shoulder pad showed through the cape from behind and its
collar stood off the neck, with a strap hanging beside the chest; those are mended in the drawings, seen so far in previews only. Its helm is a mask that hides the head. The coral
on the armor's back hangs where the game hangs wings, so it shows with and without a cape, and swings away from the back for a moment in a few attacks.

The Twilight Monarch set has been seen in previews only, not yet in the real client. Its hood is open on the wearer's face, as the owner asked, where the
drawing is dark. When the wearer runs, the wings show a small step where the game swings the lower half of a cape by itself.

The fifth is the Astral Weaver Robe (21844), Hat (21845), Cape (21846) and Shield (21847), also of 2026-12-31, with the first shield of our own. The robe leaves the neck
and the ankles bare, and that skin takes the character's own colour. It too has been seen in previews only: the shield and the coloured skin follow what the game's own files do, and
neither has been tried in the real client.

| Piece | How it works |
| --- | --- |
| The items | Named in `content/ascendia/items.json`. Five are the game's nameless appearance garments, never released; Tidewarden's three, Twilight Monarch's and Astral Weaver's were markers of the event of 2019, as Ascendia's other items were, because no nameless garment is left. They go into the account's appearance collection and are worn over the real gear. They give nothing. The Celestial Armor's and helm's came as shields and the two of Jade Dragon as pets, and are made costumes and hats in the server and in the client. The nameless costumes and wings (34532 to 34535) are not free: the shop's class packs give them. A vendor sold the Celestial Helm's, and no longer does (`NpcShops`) |
| Their looks | Each has a `skin`, 32002 to 32016, numbers the game does not use. The server sends it as the character's look, and `JondoFix/AscendiaWorn.cs` puts our drawing among the looks the client has loaded, where it searches first |
| The drawings | `content/ascendia/worn`, made from five drawings a piece, the hat and the cape by `AssetImport/worn_drawings.py`. Its [README](content/ascendia/worn/README.md) says how. The server sends a cape of ours after the costume, or the costume would take its clasp away |
| Who has them | Nobody is given them yet. Staff can hand them out. How players get them is the owner's to decide |

A client without this mod has no drawing under those numbers and may fail to draw a character who wears one, so the
server, the mod and `content` are to be installed together. Client 3.8.2.5 cannot show them.

## The game's panels on another screen

The fifth button of the Ascendia menu opens a window of Windows' own, which can stand on any screen. The player picks what goes
in it: the minimap, the chat, the action bar, the other fixed panels and any game window that is open. Each is moved by the
strip over it and sent back with its button; closing the window sends everything back. The choice and the places are kept in
`UserData/AscendiaCapsule.json` in the client folder and taken up again at the next login.

| What | Where and how |
|---|---|
| The panels | `JondoFix/AscendiaCapsule.cs`. The client's own element is moved to a second interface, drawn into a picture. It is not a copy |
| The window | `JondoFix/CapsuleHost.cs`, on a thread of its own. It never takes the keyboard: a press on it brings the game forward |
| The mouse | What it does on the window is told to the second interface directly. The game's own mouse is off meanwhile, so nobody walks |
| Sizes | Any side or corner of a panel, on its rim. The chat, the minimap and game windows by their own frame where the client has one, so they show more; the others are drawn larger. `-` and `+` draw any panel smaller or larger |
| Places | `JondoFix/CapsulePlaces.cs`: where a new panel goes, and which side is taken hold of. Tested without the game |
| When it fails | After five errors it sends the panels back, closes, and writes why to the log |

**Seen in the real client on 2026-12-25:** the window opened on the owner's second screen and the panels were drawn in it, at 0.8 ms
a picture of 560 x 620. Nothing in them could be pressed and the chat could not be typed in, the health and the XP bar had
each other's kind of name, and the owner wanted sizes, minimize and maximize.

The cause was not proved, but fits: the client's event system asks Unity on which display the mouse is, and on a second
screen that is not the display the panels belonged to. Presses, moves, the wheel and the keys no longer go that way.

**The second version was used in the real client on 2026-12-27**, and the owner says it works well, but could not resize the panels in
it. The log has no trace of a panel being resized there: the minimap was sent back, made larger in the game, and moved in again.
What the owner took hold of is not known. The client's own handles, on the sides of its frames, reckon with the edges of the
game's screen, and only the lower right corner had one of this window's. The action bar was also moved in four times in a row: by its
place it had been put below the screen, under the minimap and the chat.

**The third version was used in the real client on 2026-12-28.** Panels are taken by any side or corner, new ones go to a free place,
and the log says what each was pulled from and to: the minimap, the health and the widgets were resized. Three things were wrong, and the
fourth version answers them:

| What the owner saw | Why, as far as known | Now |
|---|---|---|
| The chat snaps back to its size | Seen in the log: it was 769 wide while pulled, and 381 again by the next pull. The minimap lost its size too, later. The client gives them the size it has kept | Both size limits of the frame are set with the size, so another size given by the client changes nothing |
| The action bar has no slots back in the game | Likely: the client's slots leave their grid when it is taken out of an interface (`SlotGrid`, on `DetachFromPanelEvent`) | The grid is made to fill itself again after every move, and the log says how many slots it has |
| On one screen the game goes over the window | A press on a game that already had the keyboard raised it, and nothing raised the window | The window stays over the game while the game is used, and under any other program that is |

The last was repeated and then seen mended under Wine, with stand-ins for the game and another program.

**The fourth version was used in the real client on 2026-12-28.** The chat and the minimap keep their sizes, and the window stays over the
game: both confirmed by the owner. The action bar still came back without slots. The log says why: making its slots again on the way to
the window emptied the client's own list of what is in them ("12 slots for 0"), so on the way back there was nothing to make them from.

The fifth version puts that list back after clearing the grid. It also has what the owner asked for next:

- **A first layout.** The first time the window is opened it fills the other screen, with all seven panels where the owner had them on
  2026-12-28 (`CapsulePlaces.FirstLayout`). With one screen it opens small and empty, as it would cover the game. A file from before
  counts as the player's own layout.
- **Every place saved at once**, when a panel is let go of. One that is sent back returns to its place when it is moved in again.

It compiles against client 3.6.10.11 with no warnings, and the first layout is tested against the owner's places. **It has not been seen
in the real client.** To check there: the slots and what is in them, in the window and back in the game; a panel moved, the game
restarted, and the panel still there; and the first layout, with `UserData/AscendiaCapsule.json` put aside.

Known limit: an item cannot be dragged between the two screens.

## The dungeon window

Asked for by the owner on 2026-12-28: a window with every dungeon of the game, where a click leads straight to the dungeon's
door. It has a button of its own (`content/ascendia/icons/dungeons.png`) in Ascendia's menu, after the spells'.

| What | Where and how |
|---|---|
| The list, the words and the trip | `Jondo.Unity.Server/Ascendia/DungeonTravel.cs`, answered at `ascendia/dungeons` |
| The window | `JondoFix/AscendiaDungeons.cs`: the list on the left with a search, favorites and filters, opened at the character's own level; the chosen dungeon on the right with its key, guardian and achievements, and the button that goes there (the owner's layout, 2026-12-28). The favorites are in `UserData/AscendiaDungeons.json` on the player's computer |
| What is left out, named, seasonal or special | `content/ascendia/dungeon_window.json`, read again when it changes |

- The trip is free, from anywhere, and ends beside the guardian, at the open place where he has one (`open_dungeons.json`).
  The window and the chat say whom to talk to, and the chat says when he stands away from the dungeon's own door. The key and the level are still asked at the door; a green
  dot says that the character could go in now.
- It is refused in a fight or while watching one, in the tutorial, in jail, and wherever Ascendia holds a character in place.
  Frigost follows the zaaps' own rule.
- Left out: the guild's expeditions, which begin in its hall, three fights that belong to quests (9001, 9002 and 9014), and the
  bosses chosen at the end of another dungeon, which are named on that one's line.
- Each line shows the picture of the dungeon's first boss, drawn by the client from its own files; nothing of it is copied here.
- Playing together pays (owner, 2026-12-28): a dungeon fight won by two players gives each +25% experience and drops, and by three
  or more +50% (`dungeonGroups` in `balance.json`, `Ascendia/DungeonGroups.cs`). Nobody chooses it: players are counted when the fight
  is won, without those who left it, and a player's own extra characters count as one. The window shows the three with the present
  party's lit, and the winners read the bonus in the chat. The client's own estimate over a monster group does not include it.
- The English names come from the client's own texts. Without them the names stay in Spanish.
- Nothing changes in the database or the settings. **The window itself has not been seen in the real client yet.**

## The quick-action bar

Seven flat symbols on dark tiles in a slim bar of their own (`JondoFix/AscendiaQuickBar.cs`), light blue while what they switch
is on. It is dragged by any part of it and stays where it is put (`AscendiaQuickBar.json` in UserData). Asked for by the owner on
2026-12-28. The server does the work (`Ascendia/QuickActions.cs`, `Handlers/FightQuickActions.cs`, `ascendia/quick`), and each
character's switches are kept among its marks (`CharacterAscendiaMarks`, `quick:...`), so they outlast a restart.

| Button | What it does |
|---|---|
| Saved zaap | To the zaap the character saved, or the starting one without any. Free. Not in a fight, an exchange, a conquest war, jail or the tutorial |
| Bank | Opens the bank anywhere outside a fight, on the banker's terms (level 10, a kama a stack). Pressed again, it closes |
| Loot mode | Dropped gear has its lowest stats and goes onto the bag's stack of the same. Pets and the random loot's perfect pieces stay as they are |
| Summon control | On at first. Off, the character's summons play by themselves, those already in the fight too |
| Soul capture | Souls are captured on a win without the cast. The spell has to be known and an empty stone equipped, and what can be captured is as usual |
| Skip turns | The character's own turns end after 0.6 seconds. Not those of its summons |
| Auto ready | Ready after 1.2 seconds, or 8 while somebody of the party on the same map could still join |

**Not seen in the real client yet.**

## Dungeons of four rooms

The owner asked on 2026-12-28 for every dungeon to be four rooms long: three fights, then the boss. `Ascendia/ShortDungeons.cs` does
it when the server starts, from `content/ascendia/dungeons.json`; `"rooms": 0` there gives the original lengths back. 104 dungeons are
shorter. Those that had four rooms or fewer are as they were.

- The rooms passed over stay rooms of their dungeon. A character saved in one goes on from it, and it only shows if a door leads there.
- The three fights are the rooms that a quest, a character or a monster needs (`keep`), then the first ones. The monsters' grades rise
  over the four rooms as they did over the whole dungeon.
- Quests 597, 1443, 1861, 1866 and 2014 need a room more than fits. While someone in the winning team has one, the run passes by it.
- Blop Fields, the Snowfoux Den and the Jellith Dimension choose their boss after the last fight, so they have three rooms and the boss
  chosen. In the Jellith Dimension three different colours now open the four royal jellies together, where it took four.
- The keys, the entrances and the way out are unchanged. Whether the client's own dungeon window still shows the old number of rooms
  was not checked, and no dungeon has been played in the real client since.

`ShortDungeonsTests` walks every dungeon from its door to its boss, looks for every room a quest names, and checks that no monster
lives only in a room passed over. Nine inherited tests describe the original walk and still run on it.

Results on Linux: `Jondo.Unity.Tests` 9,969 passed and 2 failed. One described the Crackler's Rocky Peaks as they were and passes now;
the other, `GroupDreamTests`, only fails on a test database that a whole run has filled, with this change or without it.
`Jondo.Unity.Server.Tests` 1,329 passed. In `Jondo.Unity.Replay.Tests` 1 passed and 2 failed, the same two as before this change: the
giver of quest 2085 is hidden on the map of the tutorial island.

## Dungeons entered with nothing but their key

The owner asked on 2026-12-28 to enter the dungeons that needed something else first, like the Minotoror and the Minotot, and fight their
bosses without that work. 43 dungeons had such a way in, or a door nobody could walk to: a labyrinth, another boss, a quest, a hunt.
Their own guardian now also stands on a map anybody gets to, mostly a zaap's, and lets in for the dungeon's key or the keyring.
`content/ascendia/open_dungeons.json` lists the dungeons and the places, and `Ascendia/OpenDungeons.cs` reads it.

- Lorkos keeps both the Minotoror's and the Minotot's outside the labyrinth, at [-42,-17], where the game
  already has him (the owner's choice, 2026-12-29, in place of a second Lorkos at [-34,-8]). He asks which one
  the player wants, in words of ours (`talks` in the same file), and each still needs its own key or the keyring.
  The keyring is offered only while it still opens that one this week. He no longer offers to enter the labyrinth,
  whose way in is the cave beside him.
- Captain Flams keeps the Hold of Otomai's Ark only at its own door, inside the ark at [-55,-4] (the owner's choice, 2026-12-29): the ark
  is walked into from the map outside, so he needs no second place.
- The original doors stay, so the quests that go through them still work. Lorkos no longer takes the two relics for the Minotot, Virgil no
  longer asks for the three feathers, and the doors of Vulkania no longer ask for a quest. Vulkania and the Kwismas and Al Howin dungeons
  still open only in their season.
- Leaving one of the 44, or losing in it, leads back to that guardian. The Skeletons', the Royal Rainbow Blop's and Blatarat's keep their
  own way out, and whoever wins with a quest that needs the room past the boss still goes there.
- The levels, the keys and the bosses' own fights are unchanged. The Giant Kralove and Cire Momore's Cavern have no key.
- The Crackler's Rocky Peaks had a guardian who took the keyring but not the key. He takes both now.

`OpenDungeonsTests` walks a character with only the key into each of the 44, checks that nobody gets in without it, and tries the key at the
door of every other dungeon that has one, except the Gelexta's (entered by using a Multijely) and the Trankitronko's (whose keeper only
speaks to whoever stands in front of him). **It has not been tried in the real client yet.**

## Dungeon keys that drop

The owner asked on 2026-12-28 to keep the keys and have them drop. Before, no whole dungeon key dropped in the open. Now every dungeon
that asks for one has monsters in the open world that drop it, 5% for each monster beaten; prospecting, challenges and the Almanax raise
that, and the server's drop bonus does not. Every winner rolls his own. `content/ascendia/key_drops.json` has the rate and the monsters,
and `Ascendia/KeyDrops.cs` reads it again when it changes. The window of a group of monsters shows the key with its chance.

- The monsters are the dungeon's own, but its boss, where they also walk about outside. Where those live only past a quest or a labyrinth,
  or hardly anywhere, monsters of about the same level that anybody gets to drop it as well.
- No key drops inside a dungeon. The keys can still be made and bought.
- The keys of the Kwismas and Al Howin dungeons drop from monsters that are only out in their season.
- 5% and the choice of the extra monsters are Claude's, not the owner's.

`KeyDropsTests` checks that every key has monsters in the open, and the rate over 6,000 monsters. **Not tried in the real client yet.**

## Revoke, who sells soul stones

The owner asked on 2026-12-29 for an NPC in every dungeon's boss room who sells every size of soul stone for kamas, drew him and named
him Revoke. He has one line in `content/ascendia/characters.json` with `"rooms": "bosses"`: `Ascendia/BossRooms.cs` finds the rooms and a
free cell in each that closes nobody's way, and `"cells": { "map": cell }` there puts him elsewhere on a map. Talking to him gives his
greeting, and buying opens the game's own shop at once.

| Soul stone (item) | Captures up to level | Kamas |
|---|---|---|
| Small (9686) | 50 | 5,000 |
| Medium (9687) | 100 | 7,500 |
| Large (9688) | 150 | 10,000 |
| Huge (9689) | 190 | 15,000 |
| Gigantic (9690) | any | 25,000 |

- The owner wants the perfect stones only, and no splinters in his shop. These five are Otomai's stones without a defect, which
  capture every time (effect 705 at 100 %). The game's data has no lesser ones; its other stones belong to quests or one boss.
- The prices are the owner's and his words Claude's. The prices are in `content/npcs/shops.json` (NPC 5231), read when the server starts.
- The stones still ask for the Soul Capture spell to be worn, which the Volatile Spirit teaches after the Kwakwa's Nest.

**Soul splinters no longer drop**, by the owner's wish of the same day: `"enabled": false` in `content/fights/level_drops.json`. 84 recipes
use them and cannot be made once a player has none left, the splinters' own four among them: the soul stones Revoke sells, the
recall and city potions, the uchronic elixirs, the perceptor potions, the prismaradites, the impregnated kibbles, the heroic soul stone and
the archmonster-seeking fairy. The level 180 quest that needs 25 Majestic splinters (1782, objective 11498) cannot be finished either.

The client's talk window has no portrait, so `JondoFix/AscendiaTalkFaces.cs` puts his on its top edge, or beside it near the top of the
screen: `"talkFace"` in `characters.json`. Only he has one. His shop (the client's `NpcStoreUi`) has a portrait
of its own, where `AscendiaFaces.cs` puts his `"face"`.

`SoulStoneSellerTests` looks at every boss room and buys a stone, and `Ascendia.Smoke` buys one over the real sockets. **Not tried in the
real client yet.**

## Jitsuma, and the row by the Astrub zaap

The owner drew Jitsuma on 2026-12-29, a salesman whose goods are still to be chosen, and wanted Aguria, Jitsuma and Seva in a row by the
Astrub zaap. They stand in that order on cells 283, 256 and 229, along one line of floor tiles with a tile between them. At first they were
on 254, 256 and 258, level on the screen, which cuts across the tiles: the owner chose the line of tiles. What Aguria and Seva trade is unchanged. Jitsuma only greets, and no reply of his opens a shop.

To open his shop: `"trades": "kamas"` and a reply with `"trade": true` in his line of `content/ascendia/characters.json`, and a line for
NPC 5232 in `content/npcs/shops.json`, as Revoke has. His template (5232) only has the talk, so the shop opens from that reply; for a "buy"
in the menu as well, give him a free template with the actions 1 and 3. **Not tried in the real client yet.**

## Earlier answers: rates, professions and gear

Rates chosen by the owner on 2026-12-23. They live in `ascendia/server_settings.example.json`. The server's own defaults are
still JondoEmu's, so the inherited tests keep measuring its behaviour.

| Rate | Where |
|---|---|
| 3x experience, drops, kamas | JondoEmu's own settings. Quest, achievement, raid and Koliseo kamas, and Koliseo experience, now follow them too |
| 5x for additional characters | `Managers/AccountCatchUp.cs`. In place of the 3x, judged when experience is paid, against the highest level another character of the account ever reached |
| Professions at 200 | `StartingJobLevel`, applied when professions are read. Nothing is written, so lowering it gives back what was earned. The achievements for profession levels are not earned by it (they took a new character to level 10 at once) |
| Gear from monsters | `Managers/GearDrops.cs`: 3,442 pieces (equipment, weapons, trophies, dofus, prysmaradites, pets). Not cosmetics, bred mounts or quest tools |
| Client display | The client multiplies its tooltips by a figure the server sends, which now includes the server's rate (315% or 525%) |

Results on Linux, 2026-12-23: general suite 9,664 passed, 19 of them new; quest replay 3 passed; baseline run 25 passed, two
of them new. In the server suite 1,327 passed and 2 failed, because they expected nine settings cards and there are now ten;
with the count corrected, those two pass.

The baseline run reads the 3x and 5x figures sent to a client and the profession levels. It gives the second account's
first character level 5 in the temporary database to have something to catch up with. The 5x payment itself is covered by
the unit tests.

Installed on the owner's Windows PC on 2026-12-23 (commit `63f66fe1`): it built, `Start-Server.ps1` added the rates to the
existing settings file with the other settings unchanged, the server started, and all 5 characters were kept.

Real client, 2026-12-23: the owner was asked to check the professions, 3x experience with gear drops, and 5x on a second
character, and answered "That worked". They did not report the checks one by one, and no figures were recorded.

Not verified in the real client: the tooltip figure, the drop chances as measured rates, and the end of the 5x when a character
catches up. The client works out quest and achievement kamas by itself, so its windows should show them without the 3x.

## JondoEmu's additions, taken out

The owner's wish of 2026-12-24: Ascendia keeps the original game and its own features, not what JondoEmu added.

- `JondoAdditions` (off in `ascendia/server_settings.example.json`) covers the Jondo Coins monsters pay, the vendors and the
  dimension portals of the Amakna village square, the Koliseo's card against a bot, hero mode and the head hunters. The code
  stays, so JondoEmu's updates still merge, and `true` brings them back.
- The starting kit (kamas and scrolled characteristics), the haven bag machine's overpowered equipment, the
  simulated players and the other optional extras are JondoEmu's own settings, now off.
- `Start-Server.ps1` switches all of these off once in a settings file from before.
- The Adventurer's Set was off with them until 2026-12-29, when the owner asked for it: every new character wears its
  six pieces from the start. The game asks for levels 4 to 9; here it is 1 for every copy (`content/ascendia/item_levels.json`), on
  the server (`Ascendia/ItemLevels.cs`) and in the client (`JondoFix/AscendiaItems.cs`). Characters made before get none. A settings file that already has
  `StartingAdventurerSet` keeps its value, so on an installed server it is switched on by hand, in the file or on the Settings page.
- F10 no longer opens the admin window (`JondoFix/AdminWindowKeys.cs`). Staff chat commands still work.
- Not changed: characters made before keep their kamas, points, gear and coins. The game's own shop still takes coins or ogrines.
- What JondoEmu had to fill in for the original game (dialogues, quest objectives, positions, monster groups) stays.

## The Challenge Center and the Ascension Pass

Asked for by the owner on 2027-01-01; on `claude/project-thread-bilec1`. Everything about it, with its settings, commands, tables and
open points, is in [docs/ascendia/ASCENSION_PASS.md](docs/ascendia/ASCENSION_PASS.md).

- A season of 60 days and 50 tiers per account, daily and weekly challenges, a dungeon of the day, a free track and a premium track of
  cosmetics only, granted by an administrator. Seasons are files and commands, not code.
- The Season of Trials, a test season, begins by itself at the first start with this version.
- Four potions of double experience and double drop, 30 minutes and 1 hour (`Ascendia/AscendiaBoosts.cs`).
- What changed in what was there: fights, workshops and item use tell the pass what happened; experience and drops count the potions; the
  appearance window counts what the account unlocked; titles of a season are not offered until earned; monster groups an administrator
  places are marked (`Arranged`), and so are fights won with an administrator's powers.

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
2. Install with the next version: the smaller emblem, the English monster names and no message box.
3. Find out why the chat stops showing messages after "change character".
4. See phase 8 in the client, then phase 9, in the order of [TODO.md](TODO.md).
5. `ascendia/phase-1` has not been merged into `main`.

## Dofus frozen when it is closed

Reported by the owner on 2026-12-31. Windows recorded a freeze, not a crash. When it is closed the client sends its last error reports
(Sentry 4.13.0) and should wait 2 seconds at most, but it cannot give up on a connection already being made. The mod sent those connections to the
game server, which never answers them and lets go after 15 seconds each. Unsent reports also piled up and were tried again at every start.

`JondoFix/ErrorReports.cs` closes the reporter as the game starts, and its connections go to a port nobody answers. Tried outside the game
with the same version of Sentry and a server that never answers: closing waited 15 seconds in three runs of four, and none with the reporter
closed early. **Not seen in the real client yet.** The log should say "The game's error reporter is closed", and end with "Preferences Saved!".
