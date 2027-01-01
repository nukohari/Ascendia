# The Ascension Pass and the Challenge Center

A season of 60 days with 50 tiers, daily and weekly challenges and a dungeon of the day, for the whole account. Asked for by the
owner on 2027-01-01. The server decides and keeps everything; the client mod (JondoFix) draws what it is sent.

- [What a player sees](#what-a-player-sees)
- [Making a season](#making-a-season)
- [Commands](#commands)
- [What counts](#what-counts)
- [Settings](#settings)
- [The database](#the-database)
- [Where the code is](#where-the-code-is)
- [Testing it](#testing-it)
- [Open points](#open-points)

## What a player sees

The button with the crystal banner, in the menu bar, opens the Challenge Center. A number on it says how many rewards wait.

| Tab | What it has |
|---|---|
| Ascension Pass | The season's picture, name, tier, XP and time left; the track, free above and premium below, opened at the account's own tier; the chosen tier's rewards, each of which opens larger; Claim Reward and Claim All |
| Daily Challenges | Five for the account, 100 Pass XP each and 200 for all. New at midnight, by the server's clock |
| Weekly Challenges | Three new each Monday, 500 each and 500 for a whole week. Every earlier week stays open until the season ends, for late starters too |
| Featured Dungeon | One a day, 250 Pass XP once: its boss, level, entrance, guardian, door, time left, and the trip there |

A reward is locked, ready to claim, claimed, or asks for premium. Cards at the top of the screen say when a challenge, a tier or the
dungeon is done, when a week begins, and when a season begins or is about to end; they go by themselves.

**Double potions** (`content/ascendia/boosts.json`): double experience and double drop, 30 minutes and 1 hour each, on the free track.
They run by the clock, for one character, also while it is offline, and another of the same kind adds its time. Double drop doubles the
chance of each drop, like the other drop bonuses here. Neither touches Pass XP, shards, kamas or the loot of dreams.

## Making a season

A season is a file, `content/ascendia/seasons/<id>.json`, copied into the database when it is made. From then on the copy rules: a
change in the file is taken with `.season reload <id>`, and a command changes the copy only. Nothing of a season is in the code or the
window.

1. Copy `seasons/test-season.json` to `seasons/<id>.json`, and change `id` and the rest. No restart is needed.
2. Put its picture in `content/ascendia/icons/` (2139 x 452, quiet in the middle) and its name in `artwork`.
3. `.season create <id>`, `.season show <id>`, then `.season start <id>` or `.season schedule <id> 2027-03-01`.

| Field | What it is |
|---|---|
| `name`, `tagline`, `artwork`, `accent` | What the window shows; `accent` is the colour of its bars |
| `days` | How long it lasts, 60 |
| `tierXp` | The XP of a tier, 1,000. A tier can have its own `xp` |
| `tiers` | Any number up to 200, each with `free` and `premium` lists of rewards |
| `milestones` | The golden tiers |
| `daily`, `weekly` | `count`, `xp`, `bonus` for all of them, and a `pool` of their own; without one, `challenge_pools.json` |
| `featured` | `xp`, `restDays` before a dungeon comes back, `reach` (the share of players, in percent, whose level must do), and `dungeons` to choose among; empty for all |

A reward is `{"type": ..., "id": ..., "count": ...}`:

| Type | What it gives | Tracks |
|---|---|---|
| `kamas` | To the character that claims | free |
| `item` | To its bag. `"bound": true` for one that cannot be traded. Gear is refused | free |
| `cosmetic` | Into the appearance window of every character of the account | both |
| `title`, `emote` | To every character of the account, those made later too | both |

**The premium track takes cosmetics, titles and emotes only.** A season with anything else on it is refused, whoever writes it.

A challenge is `{"id", "type", "text", "goal"}`. `type` is `monsters`, `bosses`, `ascended`, `dungeons`, `fights`, `pvp`, `crafts` or
`dailies`. It can also have:

| Field | Effect |
|---|---|
| `goals` | The goal from a character level on: `{"50": 25}` |
| `fromLevel`, `toLevel` | For whom it is drawn, by the account's highest character |
| `weight` | How often it is drawn |
| `difficulty` | The lowest world difficulty that counts |
| `region`, `areas` | Only in a region near the account's level, or in these areas |
| `unharmed`, `rounds`, `solo`, `players`, `different`, `bonus` | No character of yours fallen; won within so many rounds; alone; with so many players; each dungeon once; with the fight's own challenge met |

`{goal}`, `{region}`, `{rounds}` and `{difficulty}` are filled into `text`.

**When a season ends**, by its date or by `.season end`, it gives no more XP. Its figures, challenges and claims stay in the database, what
was unlocked stays unlocked, and a reward that was earned and not claimed can still be claimed from the window, with no time limit.
Premium is for one season: the next begins without it.

**Titles.** The game here offers every title to everybody. A title that a season gives is taken out of that list until it is earned, or
it would be worth nothing. Who already wears it keeps it until they change. The test season does this to four: 288, 300, 302 and 329.

## Commands

For administrators, in the chat. The same lines can be sent to `ascendia/pass/admin`. Each is written to the activity journal.

| Command | What it does |
|---|---|
| `.season list`, `.season show <id> [tier]` | The seasons, past ones too; what one holds |
| `.season create <id> [from] [name]` | From its file, or as a copy of another |
| `.season start <id> [days]`, `.season schedule <id> <date> [days]` | Now, or on a day |
| `.season end`, `.season ends <id> <date>` | Now, or moves its end |
| `.season reload <id>` | Takes its file again |
| `.season set <id> <what> <value>` | `name`, `tagline`, `artwork`, `accent`, `days`, `tierXp`, `milestones`, `daily.count`, `daily.xp`, `daily.bonus`, the same of `weekly`, and `featured.xp` and its others |
| `.season tier <id> <tier> xp <value>`, `.season tiers <id> <n>` | A tier's XP; how many tiers |
| `.season tier <id> <tier> free\|premium <rewards>` | `kamas 5000, item 303 10, cosmetic 9418, title 288 Dungeon Runner`, or `none` |
| `.season challenge <id> daily\|weekly list\|add {json}\|remove <challenge>` | The pools |
| `.pass inspect <player> [season]`, `.pass claims <player>` | XP by where it came from, challenges, what waits; every claim with its time |
| `.pass premium grant\|revoke <player> [season]` | The premium track. There is no other way to get it: no shop, price or payment |
| `.pass xp <player> <amount>` | Test Pass XP, marked as an administrator's |
| `.pass featured [dungeon]` | Today's dungeon, or another for today |
| `.pass testing on\|off` | Whether what administrator powers win counts. Off at each start |
| `.pass clock +1d`, `+1w`, `+3h`, `off` | Moves the pass's own clock, to try resets and the end of a season. Needs testing on |

`<player>` is a character's name, or `#` and the account's number.

## What counts

- The end of a fight is counted on the server, once per fight and account, for everybody who won it, in a group too. Two characters of
  one account in a fight count once.
- A dungeon counts at its last fight, and the featured one at any difficulty.
- **Not counted:** fights won with administrator powers, monsters placed by hand, and gear made with the forge's administrator power,
  unless `.pass testing on`.
- Pass XP is its own. No experience rate, difficulty, group bonus or potion changes it, and a test holds that.
- The five of the day are drawn for each account, by its highest level; the three of a week are the same for everybody at the same level.
- A claim is one database transaction: the mark that it was claimed, the kamas, the items and the unlocks, or none of them. Pressing
  twice, or from two characters at once, gives once.
- A full bag refuses items and keeps the reward. Claim All gives what fits.

## Settings

| File | Setting | Now |
|---|---|---|
| `content/ascendia/pass.json` | `enabled`: false hides the window and stops counting | true |
| | `firstSeason`: begins by itself on a server that never had a season | `test-season` |
| | `endingDays`: when to warn of the end | 3 |
| | `pvpPlayers`: accounts that must be connected for a challenge against players to be drawn | 4 |
| `content/ascendia/boosts.json` | `experience`, `drops`: percent more; `potions`: which item, kind and minutes | 100, 100 |
| `content/ascendia/challenge_pools.json` | The pools a season without its own takes | 15 daily, 13 weekly |

## The database

Migrations `20270101-ascension-pass` and `20270101-ascendia-boosts`, in `bases/world.db`. They only add tables:

| Table | What it keeps |
|---|---|
| `AscendiaSeasons` | Each season: its definition, state, start and end. Past ones stay |
| `AscendiaPassAccounts`, `AscendiaPassLedger` | An account's Pass XP and tier, and each gain with where it came from, which is also what stops a second one |
| `AscendiaPassChallenges` | The challenges given, their progress and goal |
| `AscendiaPassClaims` | Each claim: tier, track, what it gave, to whom, when |
| `AscendiaPassPremium` | Who has the premium track, and who granted it |
| `AscendiaAccountUnlocks` | The cosmetics, titles and emotes of an account |
| `AscendiaFeaturedDungeons`, `AscendiaDungeonRuns` | The dungeon of each day, and who fell in a dungeon being run |
| `AscendiaPassTold` | What an account was told already |
| `CharacterBoosts` | The potions at work |

No table that was there is changed. An older server ignores them.

## Where the code is

| Part | File |
|---|---|
| What a season is, and what is refused | `Jondo.Unity.Server/Ascendia/Pass/PassDefinitions.cs` |
| Tables, seasons, resets | `PassStore.cs`, `PassSeasons.cs`, `PassBoard.cs` |
| Counting | `PassTracker.cs`, called from `FightHandler.EndFightAsync` and the workshops |
| Claims | `PassRewards.cs` |
| Dungeon of the day | `FeaturedDungeon.cs`, on `DungeonTravel.cs` |
| Window, notices, commands | `PassWindow.cs`, `PassNotices.cs`, `PassAdmin.cs` |
| Potions | `Ascendia/AscendiaBoosts.cs` |
| Client | `JondoFix/AscendiaChallenges.cs` |

Two addresses of the control API, for this computer only like the others: `ascendia/pass` and `ascendia/pass/admin`.

## Testing it

`Jondo.Unity.Tests/Ascendia/AscensionPassTests.cs` and three steps of `Ascendia.Smoke`. By hand, in the game:

1. `.pass testing on`, then `.pass xp <your character> 10000`: ten tiers, and the button's number.
2. Claim one, then Claim All. `.pass premium grant <your character>` opens the lower track for all ten.
3. `.pass clock +1d` for new daily challenges and another dungeon, `+1w` for a new week. `.pass clock off` at the end.
4. Use a Double XP Potion and win a fight.

The clock moves for everybody, and a season it takes past the end is over for good.

Results on 2027-01-01, Linux, .NET 10:

| Suite | Result |
|---|---|
| `Jondo.Unity.Tests`, the whole of it | 10,155 passed, none failed |
| `AscensionPassTests`, again after the last changes of wording | 35 passed |
| `Jondo.Unity.Server.Tests` | 1,329 passed |
| `Ascendia.Smoke` | 59 steps passed: with real fights, 7 of 8 challenges moved, 10 tiers were claimed once each, premium only after it was granted, and all was there after a restart |
| JondoFix, against client 3.6.10.11 on the owner's PC | Built with no errors. Not installed, not seen in the game |

## Open points

- **The window has not been seen in the game yet.** It compiles against the real client, and its layout was checked as a picture.
- The rewards are the test season's. The owner has to approve those of a real one, and which costume belongs to which season: none of
  Ascendia's own is in a season, and the premium track of the test has only the game's own looks.
- Cosmetics are previewed as their large picture, not worn by the character.
- Premium can only be granted by hand. Selling it waits for the owner's decision.
- How much kamas and how many shards a season pays is a proposal: 495,000 kamas on the free track in 60 days.
- Names of items and dungeons come from the client in the window; the chat commands use the server's, which are Spanish for most items.
