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
| `extraShardChance` | Percent, for each Ascended Monster beaten: the chance of one more shard. Each whole 100 is a sure one |

| id | life | damage | experience | extraShardChance |
|---|---|---|---|---|
| `normal` | 1 | 1 | 1 | 0 |
| `awakened` | 1.5 | 1.25 | 1.5 | 25 |
| `exalted` | 2 | 1.5 | 2 | 50 |
| `mythic` | 3 | 2 | 3 | 75 |
| `ascendant` | 4 | 2.5 | 4 | 100 |
| `transcendent` | 5 | 3 | 5 | 150 |

### Dungeons together

`dungeonGroups` is what every fight of a dungeon pays more, by how many players win it together: the last line whose `players`
is reached counts. The list is replaced whole; an empty one turns it off. `experience` multiplies with every other bonus, and
`drops` multiplies each item's chance, up to 100%. Kamas, anomaly fragments and Ascension Shards are not raised.

| name | players | experience | drops |
|---|---|---|---|
| `Solo` | 1 | 0 | 0 |
| `Duo` | 2 | 25 | 25 |
| `Team` | 3 | 50 | 50 |

### Ascended Monsters

Under `ascendedMonsters`. The lists `rarities`, `chances` and `modifiers` are each replaced whole.

| id | life | damage | modifiers | lookScale |
|---|---|---|---|---|
| `common` | 1.25 | 1.1 | 0 | 106 |
| `uncommon` | 1.5 | 1.2 | 1 | 112 |
| `rare` | 2 | 1.35 | 1 | 118 |
| `epic` | 3 | 1.5 | 2 | 124 |
| `legendary` | 4 | 2 | 3 | 130 |

`life` and `damage` multiply with the difficulty's. `colour` is the rarity's in messages and the tooltip. `lookScale` is the
size the monster is drawn at, in percent of its own; it is **not in the design**, and 100 turns it off.

`chances` has one entry per range of monster levels, starting at `fromLevel`, with each rarity's chance in `percent`. They
exclude each other, so they may add up to 100 at most; what is left is an ordinary monster. The shipped ones are the design's.

`shard` is the item a defeated one gives, from [items.json](content/ascendia/items.json), and `shardsForNext` how many of one rarity
make one of the next: 100, the owner's figure after their first play (10 in the first plan). At 0 the server has no shards. The server's drop rate does not multiply them.

**Every figure of the modifiers is provisional, awaiting the owner's approval.** The design names them without figures.

| id | strength | Other figures | What it does |
|---|---|---|---|
| `berserker` | 50 | | Up to 50% more damage, in proportion to the health it lacks |
| `vampiric` | 20 | limit 10 | Heals 20% of the damage it deals, at most 10% of its health between two of its turns |
| `armored` | 8 | duration 1, cooldown 1 | A shield of 8% of its health as its turn starts. A new one replaces the old |
| `regenerator` | 5 | cooldown 1 | Heals 5% of its health as its turn starts |
| `volatile` | 15 | range 2 | When defeated, enemies within 2 cells lose 15% of their own health. The last monster's explosion leaves at least 1 |
| `commander` | 15 | range 3 | Its allies within 3 cells deal 15% more damage. Two Commanders count as one |
| `phantom` | | duration 1, cooldown 3 | Invisible from the end of its turn to its next one, every third turn |

`duration` and `cooldown` count the monster's own turns. `targets` is `self`, `allies` (without itself), `enemies` or `all`, and
those other than itself have to be within `range` cells. A Berserker's only target is itself.

### Spell Ascension

Under `spellAscension`. Costs are shards of each rarity, as in `{ "uncommon": 1000, "common": 500 }`.

| Name | What it does |
|---|---|
| `slots` | What each slot of a spell costs, in order, three at most. An empty list turns Spell Ascension off. The first is the owner's figure, the others **await the owner's word** |
| `unlocks` | What an enhancement of each rarity costs, for one spell. **Awaiting the owner's word** |
| `firstUnlock` | What the tutorial's first enhancement costs in place of that: 2 Common, as the owner asked on 2026-12-24. Every later one has its normal price |
| `enhancements` | The list, replaced whole. `rarity` sets the cost, `family` is what a spell can have one of at a time, `effect` is what it does and `value` how much |

| `effect` | `value` |
|---|---|
| `damage`, `healing` | Percent more, rounded up |
| `range`, `area` | Cells more |
| `strike` | The least a damage line of its own deals; `most` is the most, and `element` one of neutral, earth, fire, water and air |
| `castsPerTarget` | Casts more |
| `cooldown`, `actionPoints` | Turns or AP less, down to 1 |
| `lineOfSight`, `linear` | 1: the restriction is lifted |

An `id` is what is stored for the players who unlocked it. One that is taken out of the list does nothing until it is back.

### The Ascended Forge

Under `forge`. Items are those of [items.json](content/ascendia/items.json).

| Name | What it does |
|---|---|
| `recipes` | What the forge makes: `makes` a Dofus of the list below at its first rank, from `needs`. `bound` ties it to its maker, `once` lets each character make one. Another one added here can be made in the Forge's window without any code; on Dorrin's table, which a client without JondoFix has, of two with the same materials, the dearer one that is paid for is made |
| `cards` | The bosses' cards: `item` drops from any of `bosses`, in the last room of a dungeon only, one at most for each winner. `percent` is the chance before prospecting, challenges and the Duo and Team bonus, which raise it; the server's drop bonus does not. The owner's: 20 for Crocabulia, 5 for Kabaal and 1 for War |
| `dofus` | Each rank `gives` its whole figures (finalDamage in percent, vitality, strength, intelligence, chance, agility, wisdom, prospecting) and `cost`s shards. The Spark Dofus' figures are the design's; 200 Common and 200 Uncommon **await the owner's word**. The Infernal Dofus costs 200 Uncommon, 200 Rare, 100 Epic and 30 Legendary for ranks II to V, as proposed to the owner |
| `gifts` | What the tutorial gives a character once: bound `items`, free first `slots` and `unlocks` at the price of `firstUnlock`. Items lost before the recipe `until` is made are given again, and those `forUnlock` until that first enhancement is unlocked |
| `gear` | Ascended gear, the owner's figures: `percent` more on a normal piece's figures and weapon damage for `cost` shards of its rarity, once. Aguria gives `refund` back, which has to be less. AP, MP, range and summons stay as they are |

An item's rank is the highest whose figures it reaches. When a rank's figures change,
the items players already have take the new ones of their rank at the next start of the server (`Ascendia/DofusRefit.cs`).

## `content/ascendia/dungeons.json`

How long the dungeons are: `rooms` 4 is three fights and then the boss, the owner's figure, and 0 is every dungeon as the game has it.
`keep` lists the rooms of a dungeon not to pass over, and `detours` the quests that need one room more. The file explains both.

## `content/ascendia/key_drops.json`

The dungeon keys that monsters of the open world drop: `percent` is the chance for each monster beaten, 5, and a line can have its own.
Read again when it changes, without a restart.

## `content/ascendia/item_levels.json`

The level that wearing one of the game's own items asks, in place of the game's: the six pieces of the Adventurer's Set, at 1.
It holds for every copy of them. Read when the server and the game start, by both, so both need the same file.

## `content/ascendia/open_dungeons.json`

Where the guardians of the dungeons that needed more than a key also stand: dungeon, guardian, map and cell. Take a line out and that
dungeon is only entered by its original way. The file explains the rest. Read when the server starts.

## `content/ascendia/pass.json`, `seasons/`, `challenge_pools.json` and `boosts.json`

The Ascension Pass: whether it is on, each season's days, tiers, XP and rewards, what the challenges are drawn from, and the potions of
double experience and double drop. All of it is in [docs/ascendia/ASCENSION_PASS.md](docs/ascendia/ASCENSION_PASS.md).

## `config/server_settings.json`

The server's settings, also on the **Settings** page of its window, except `AccountsPerAddress`, `AscensionLevels`, `AscendedMonsters` and `JondoAdditions`, which are only in the file.
Ascendia's values come from `ascendia/server_settings.example.json`. Bonuses are percentages on top: 200 is 3x.

| Name | Now | What it does |
|---|---|---|
| `AccountsPerAddress` | 1 | Accounts connected at once from one IP address. 0 removes the limit |
| `AscensionLevels` | true | Past level 200 only fights above Normal give experience. Off, those levels work as in JondoEmu |
| `AscendedMonsters` | true | The world's monsters can be Ascended. Off, none is |
| `JondoAdditions` | false | What JondoEmu adds to the original game: Jondo Coins from monsters, the vendors and dimension portals of the Amakna village square, the Koliseo's card against a bot, hero mode and the head hunters. Only in the file |
| `SimulatedPlayers`, `EnableLobbyBots`, `RandomLoot`, `Hardcore`, `OpenWorld` | false | JondoEmu's optional extras |
| `HavenBagLottery` | false | JondoEmu's haven bag machine, which gives equipment stronger than any in the game |
| `StartingKamas`, `StartingScrollStats` | 0 | What a new character starts with. JondoEmu gives 1,000,000 kamas and 100 points in each characteristic |
| `StartingAdventurerSet` | true | A new character wears the six pieces of the Adventurer's Set. A piece whose level in `item_levels.json` is above 1, or that is not in it, goes in the bag instead |
| `ExperienceBonusPercent` | 200 | 3x experience |
| `AlternateExperienceBonusPercent` | 400 | 5x, in place of the 3x, for a character below the account's highest |
| `DropBonusPercent`, `KamasBonusPercent` | 200 | 3x drops and kamas |
| `StartingJobLevel` | 200 | The level every profession starts at. A profession earns its level achievements, and their experience, only once worked past it: at 200, never |
| `GearDrops` | true | Monsters drop equipment |
| `GearDropPercentTo20`, `50`, `100`, `150`, `200` | 25, 15, 10, 5, 2 | Chance per monster beaten, by its level |
