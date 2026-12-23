# Ascendia: balance figures

Two files hold them. Both are read when the server starts, so restart it after a change.

## `content/ascendia/balance.json`

Ascendia's own systems. To change a figure, create `config/ascendia_balance.json` with only what you want different; an
update will not touch it. Named values replace the shipped ones. A list such as `difficulties` replaces the whole list, so
copy all of it. The server refuses to start on a figure that makes no sense, and says which.

```json
{ "maximumRegularLevel": 200 }
```

| Name | Now | What it does |
|---|---|---|
| `maximumRegularLevel` | 200 | The last regular level, 200 at most. The 5x for additional characters never counts past it |
| `ascension.maximumLevel` | 0 | **Provisional, awaiting the owner's approval.** The last Ascension level. 0 is as many as the game's table has, 1,689 |
| `ascension.firstLevelExperience` | 0 | **Provisional, awaiting the owner's approval.** What the first Ascension level takes. 0 is the game's own curve: 50 million for the first, about 134 million for the 100th |
| `ascension.growthPercent` | 0 | **Provisional, awaiting the owner's approval.** How much more each level takes than the one before. Only used with a `firstLevelExperience` |
| `difficulties` | six | Weakest first. The first is where everybody starts |

Each difficulty has:

| Name | What it does |
|---|---|
| `id` | What is stored for each character. Players whose stored id disappears go back to the first difficulty |
| `name` | What players see and type after `.difficulty` |
| `life`, `damage` | What the monsters' life and damage are multiplied by |
| `experience` | Multiplies the fight's experience after every other bonus |
| `extraShardChance` | Percent. **Not used yet**: shards come in phase 6 |

| id | life | damage | experience | extraShardChance |
|---|---|---|---|---|
| `normal` | 1 | 1 | 1 | 0 |
| `awakened` | 1.5 | 1.25 | 1.5 | 25 |
| `exalted` | 2 | 1.5 | 2 | 50 |
| `mythic` | 3 | 2 | 3 | 75 |
| `ascendant` | 4 | 2.5 | 4 | 100 |
| `transcendent` | 5 | 3 | 5 | 150 |

## `config/server_settings.json`

The server's settings, also on the **Settings** page of its window, except `AccountsPerAddress` and `AscensionLevels`, which are only in the file.
Ascendia's values come from `ascendia/server_settings.example.json`. Bonuses are percentages on top: 200 is 3x.

| Name | Now | What it does |
|---|---|---|
| `AccountsPerAddress` | 1 | Accounts connected at once from one IP address. 0 removes the limit |
| `AscensionLevels` | true | Past level 200 only fights above Normal give experience. Off, those levels work as in JondoEmu |
| `ExperienceBonusPercent` | 200 | 3x experience |
| `AlternateExperienceBonusPercent` | 400 | 5x, in place of the 3x, for a character below the account's highest |
| `DropBonusPercent`, `KamasBonusPercent` | 200 | 3x drops and kamas |
| `StartingJobLevel` | 200 | The level every profession starts at |
| `GearDrops` | true | Monsters drop equipment |
| `GearDropPercentTo20`, `50`, `100`, `150`, `200` | 25, 15, 10, 5, 2 | Chance per monster beaten, by its level |
