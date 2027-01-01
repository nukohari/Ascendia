# Ascendia: design

The approved specification, from the owner's master development prompt of 2026-12-23 and their earlier answers. What is
built is in [DEVELOPMENT_PROGRESS.md](DEVELOPMENT_PROGRESS.md), the figures in [BALANCE_CONFIG.md](BALANCE_CONFIG.md), and
the order of work in [TODO.md](TODO.md).

**Power is earned, not artificially gated.** Players who farm, craft and optimize become much stronger, and harder world
difficulties give them something to use it on. Do not restrict player power to fit existing content.

Ground rules: custom content and artwork are original; proprietary game assets are neither recreated nor redistributed;
upstream licences and attribution stay; no credentials or client files in the repository; no public deployment; every
balance figure is configurable; the server validates everything a client asks.

Marks used below: **Not final** needs the owner's decision before it is given a value. **Assumption** is a choice made while
building, which the owner can change.

## 1. One account at a time

- One account logged in per IP address. Several characters per account, one played at a time. No multiboxing and no
  companion accounts.
- Enforced by the server, safe against simultaneous logins, released on logout, disconnection or crash, and explained when
  it refuses. No household exceptions without the owner's approval.
- Assumption: an IPv6 home counts as one address by its /64 network. A client that vanishes without closing its connection
  frees its place in about a minute.
- Assumption: the launcher explains the refusal. The game client has no fitting message of its own, so somebody who gets
  past the launcher only sees the server refuse.

## 2. Experience

- 3x for characters. An additional character earns 5x in total (not 3 x 5) until it reaches the highest regular level another
  character of the account ever reached. That level is stored for good.
- Regular levels end at 200. Difficulty multiplies on top.
- Professions: the prompt leaves their rate open. The owner's earlier answer stands: every profession starts at its maximum.
- Assumption: a deleted character's level still counts, because the rule speaks of the highest level *previously achieved*.
- Assumption: the rate is judged once per payment, so the fight that reaches the level is paid whole at 5x.

## 3. World difficulties

| | Monster life | Monster damage | Experience | Extra shard chance |
|---|---|---|---|---|
| Normal | 1x | 1x | 1x | 0% |
| Awakened | 1.5x | 1.25x | 1.5x | 25% |
| Exalted | 2x | 1.5x | 2x | 50% |
| Mythic | 3x | 2x | 3x | 75% |
| Ascendant | 4x | 2.5x | 4x | 100% |
| Transcendent | 5x | 3x | 5x | 150% |

- All available from the start, in any order. Not changeable in a fight. A fight keeps the one it was opened with.
- One shared world. In a party the leader chooses. Participants are told.
- Never applied to player-controlled entities, and never twice. A shard chance above 100% is a certain shard plus the rest
  as a chance. Higher difficulties may also give exclusive crafting materials (**not final**).
- Assumptions:
  - Whoever opens the fight, the party leader's choice counts. Somebody outside the party who joins fights at the
    difficulty it was opened with.
  - A monster's summons are multiplied like the monster. Its healing is not.
  - Damage that is a share of the *target's* life, or that sends a blow back, is not multiplied.
  - Duels, Koliseo, prisms, tax collectors and training fights have no difficulty.
  - Chosen with the chat command `.difficulty` until there is a window for it.

## 4. Ascension levels

After 200 a character earns Ascension experience and levels. Level, equipment and spells are not reset. Normal gives none;
every other difficulty can; no difficulty caps the level. Stored, and shown beside the regular level. They can qualify a
player for advanced equipment, Ascended Dofus and later content.

**Not final:** the experience curve and the maximum level. Until the owner approves them, the game's own figures past level
200 are used provisionally, and both can be configured. Ascension levels give no characteristics.

Assumptions:

- Ascension levels take the place of the game's Omega levels, which the client already draws past 200. Ascension 5 is stored
  as level 205. The client may still call it Omega.
- Only fights above Normal give Ascension experience. Quests, achievements, scrolls and the Koliseo stop at level 200.
- The 3x and 5x rates and the difficulty's multiplier apply to it.

## 5. Ascended Monsters

| Rarity | Colour | Life | Damage | Modifiers |
|---|---|---|---|---|
| Common | White/gray | +25% | +10% | 0 |
| Uncommon | Green | +50% | +20% | 1 |
| Rare | Blue | +100% | +35% | 1 |
| Epic | Purple | +200% | +50% | 2 |
| Legendary | Gold | +300% | +100% | 3 |

They multiply with the difficulty: 1,000 life, Transcendent, Legendary is 1,000 x 5 x 4 = 20,000.

Chance per monster, mutually exclusive, the rest being ordinary:

| Monster level | Common | Uncommon | Rare | Epic | Legendary |
|---|---|---|---|---|---|
| 1-49 | 10% | 1% | 0.25% | 0.05% | 0.01% |
| 50-99 | 10% | 2% | 0.5% | 0.1% | 0.025% |
| 100-149 | 10% | 3% | 1% | 0.2% | 0.05% |
| 150-199 | 10% | 4% | 1.5% | 0.35% | 0.075% |
| 200+ | 10% | 5% | 2% | 0.5% | 0.1% |

Original coloured auras over the monster's own appearance, the rarity visible before the fight, several per group possible,
and a rarity that stays until the monster is defeated.

Modifiers, with configurable strength, duration, cooldown and targets, no endless loops, and shown to the player:
**Berserker** (more damage as it loses life), **Vampiric** (heals when dealing damage), **Armored** (a shield each turn),
**Regenerator** (heals each turn), **Volatile** (explodes when defeated), **Commander** (strengthens nearby allies),
**Phantom** (invisible from time to time).

Readings made while building it, for the owner to correct: a dungeon's bosses are not regular monsters, so they are never
Ascended, and neither are the groups that a quest or a person placed; what an Ascended Monster summons has the difficulty and
not the rarity; in a dungeon fought in waves, only the first wave has them.

## 6. Ascension Shards

Common, Uncommon, Rare, Epic and Legendary, as original items in distinct colours.

- Each Ascended Monster defeated gives every eligible player at least one shard of its rarity, without competition, and the
  difficulty may add more. All rarities are within reach of low levels. A reward is never paid twice.
- A hundred of one make one of the next, always (the owner's figure of 2026-12-23; ten in the first plan), traded with an NPC in the game's own trade window (the owner's wish of 2026-12-24). Freely tradable, sold, given and banked. Tutorial shards are bound.
- Assumed: eligible is whoever wins the fight, fallen or disconnected too, but not whoever left it. The 3x drop rate and
  prospecting do not multiply shards. They are made only outside fights and exchanges.
- Used for spell slots and enhancements, Ascended equipment, and crafting and upgrading Ascended Dofus.

## 7. Spell Ascension

Up to three slots per spell, unlocked for good. A slot opens **on one spell only**: the owner's word on 2026-12-23, with the
first slot's cost and 100 shards of one rarity for 1 of the next. The other costs were proposed to the owner the same day and
stand until they say otherwise. All of them are in [BALANCE_CONFIG.md](BALANCE_CONFIG.md).

| Slot of a spell | Cost |
|---|---|
| First | 1,000 Uncommon and 500 Common (the owner's) |
| Second | 1,000 Uncommon and 500 Rare |
| Third | 1,000 Rare and 200 Epic |

Enhancements are unlocked per spell and character for good:

| Rarity | Cost | Options |
|---|---|---|
| Common | 500 Common | +5% base damage; +5% healing |
| Uncommon | 500 Uncommon | +10% base damage |
| Rare | 300 Rare | +1 range; +1 cast per target |
| Epic | 100 Epic | +1 area; -1 turn of cooldown; an elemental damage line |
| Legendary | 30 Legendary | no line of sight; -1 AP; no linear restriction |

- No level requirements. Changed freely outside a fight, never in one. No identical enhancements, and no two ranks of one
  family. Different Legendary ones may share a spell. AP never reaches zero. Compatibility comes from validated data.
- Which spells take which (`Ascendia/SpellAscension.cs`), read from the spell's own data at the character's level:

  | Enhancement | The spell must |
  |---|---|
  | Base damage | deal damage that grows with the caster. A fixed amount or a share of a life does not count and does not grow |
  | Healing | heal by itself. Life stolen by a blow is not healing |
  | Range | be aimed at others and have a range the game lets change |
  | Cast per target | have a limit per target, no cooldown, and more casts per turn than that limit |
  | Area | have a circle, cross, square, line, cone or half circle. Single cells, rings and the whole map do not grow |
  | Cooldown | have one of 2 turns or more. It never goes below a cast every turn |
  | -1 AP | cost 2 AP or more |
  | No line of sight | need it, with a range of 2 or more |
  | No linear restriction | be cast in line or in diagonal |
  | A damage line | deal damage of its own, that grows with the caster, at the moment it is cast |

- Only the character's own cast is enhanced. What a trap, a glyph, a summon or a spell set off by another does is another
  spell's, and stays as it is. Percentages are rounded up, so that they always add at least 1.
- Damage lines: Earthen, Flame, Tidal, Wind and Neutral Strike, each 5-8 damage of its element. Each uses the characteristic
  and flat damage of its element, strikes once per valid target per cast, and triggers no other line. In detail:

  | With | An added line |
  |---|---|
  | Targets | falls right after the spell's own lines on everybody one of them hit, allies included where the spell hits them. Its die is thrown once per cast and per line, and it loses with distance from the centre what the spell loses |
  | Other bonuses | is a blow of the spell like any other for characteristics, power, flat damage, % of spell, melee, ranged and final damage, and for the target's resistances and shields. "+5%" and "+10% base damage" and the game's own "+X base damage to this spell" stay with the spell's lines |
  | Critical hits | is critical when the cast is: its die stays 5-8, critical damage is added and the target's critical reduction taken off |
  | Summons | can hit a summon. A summon never deals one, even casting the same spell |
  | Indirect effects | is not dealt by poisons, blows that wait, traps, glyphs, bombs, pushes, nor by spells that another sets off |
  | What a blow sets off | sets off what any blow does on its target (a counter, a shield, a heal on being hit). Whatever that answers with adds no line, and a spell that comes back on the same target within the cast does not strike it twice, so nothing can loop |
- The interface shows spells, base and modified figures, slots, enhancements, costs, shards and restrictions, and asks again
  before it spends shards. It is a window of the client's own, drawn by JondoFix, and the server decides everything in it. The
  damage the client itself previews over a target does not count the enhancements of damage, healing and area.

## 8. Equipment

Ordinary gear drops from monsters and boss gear from its bosses; none of it depends on crafting. Ascended equipment is
crafted, from original equipment, shards, rare resources, boss materials and profession levels. Its statistics and recipes
are **not final**; the crafting foundation comes first. Nothing essential is removed without a documented replacement.

Gear chances are the owner's earlier answer: 25% at levels 1-20, 15% to 50, 10% to 100, 5% to 150, 2% to 200. One roll per
monster, without the 3x.

## 9. Ascended Dofus

Crafted, never dropped, from several bosses' resources, monster resources and shards. Shards raise their rank, always
successfully, without destroying or recrafting the item and with no level requirement to upgrade. Tradable at any rank. No
limit on how many are worn beyond the slots and an item's own rules.

- **Infernal Dofus**, level 200, ranks I-V, the last twice the first (owner, 2026-12-29). Rank I: 10% final damage, 500 vitality, 100
  strength, intelligence, chance, agility, prospecting and wisdom; rank V: 20%, 1,000 and 200. Between them, in even steps: 12%, 625
  and 125; 15%, 750 and 150; 17%, 875 and 175. Made from the cards of three bosses of fire (owner, 2026-12-29): Crocabulia, War and Kabaal.
  A card drops from its boss, in the boss's own dungeon, and the cards of one set share a colour, crimson for this one.
  Chances and recipe are the owner's (2026-12-29): Crocabulia's card 20%, Kabaal's 5%, War's 1%, in both of War's dungeons; one
  card of each and 200 Common Shards. Ranks II to V cost 200 Uncommon, 200 Rare, 100 Epic and 30 Legendary, as proposed to the
  owner. All of it can still change in `balance.json`.
- **Spark Dofus**, level 1, ranks I-III, bound to the character. Per rank: +25 vitality, +5 strength, intelligence, chance,
  agility, wisdom and prospecting. A small pale sapphire egg with a golden spark: "Every great ascension begins with a single
  spark." Recipe: 3 Spark Fragments, 1 Awakened Core, 1 Dormant Egg, 1 tutorial Common Shard. **Not final:** upgrade costs.
- Later ideas, **not final** in any respect: Verdant, Aether, Glacial, Celestial, Eternal and Transcendent.

## 10. Tutorial: Sanctuary of the First Spark

A floating island of ancient ruins, grassy paths and sapphire crystals, with training grounds, an Ascension Altar, a forge
and a portal. 10 to 15 minutes, taught by doing.

Ascended Dofus and Ascended gear are made in one window, the Forge, which opens from its own button in Ascendia's menu or from
Dorrin; there is no anvil on the island any more (owner, 2026-12-29). A home button in the menu leads to the island from anywhere
but a fight, and its zaap leads out again.

People: **Vaelor**, Keeper of Ascension and guide; **Brannik**, combat; **Lysera**, spell enhancement; **Dorrin**, Master of
the Ascended Forge.

The owner's script, **The First Ascension** (2026-12-24, `content/ascendia/tutorial.json`), in six chapters:

1. Welcome to Ascendia: Vaelor, and what Ascension is.
2. A Lesson in Survival: Brannik, a first fight and an Ascended Monster, with its certain shard.
3. Beyond Ordinary Magic: Lysera, a first enhancement unlocked and equipped.
4. Awakening the Challenge: Brannik, the difficulty changed to Awakened, and a harder fight that gives the materials.
5. A Spark of Power: Dorrin, the Spark Dofus crafted and equipped.
6. Your Story Begins: Vaelor. The player leaves, or stays on the island for as long as it likes. The completion window has the
   button "Begin Your Adventure", and nobody is sent into the world without pressing it.

Left out of the script by the owner's choice of the same day: Lysera's lines about trading enhancements, which cannot be traded.

Required the first time, skippable for additional characters. Progress is saved and survives reconnection. Its materials
are bound, enough for both the enhancement and the Spark Dofus, and cannot be farmed. An Ascension Guide stays available.

How it is built (`AscendiaTutorial.cs`; what they say is in `content/ascendia/tutorial.json`):

- The first spell slot is a gift, and the first Common enhancement costs 2 of the 3 shards its Ascended Monster leaves (the owner's wish of 2026-12-24), because their price (500 Common
  and 1,000 Uncommon for the slot) is out of a beginner's reach. The third is for the Spark Dofus.
- A Rogue has no spell at level 1 that can hold an enhancement. It keeps the gift for later and goes on.
- The island's zaap is in every character's list, free both ways (the owner's wish of 2026-12-24). It opens for a new
  character once the lessons are over or skipped. Skipping is a button of the quest's box, which asks first; no character offers it. A later visit repeats no reward; Vaelor repeats the lessons in words.
- The quest is shown in Ascendia's own box: the client's journal only has quests that are in its data.
- Characters from before it stay where they are and may take the lessons if they visit.

## 11. Trading and binding

Tradable: shards, ordinary and Ascended equipment, Ascended Dofus of any rank. Not tradable: enhancement unlocks, the Spark
Dofus, tutorial materials and tutorial shards. No other binding.

Shard conversion, enhancement purchases, crafting, upgrades, trades and marketplace sales each happen whole or not at all.

## 12. Ascension Pass

Seasonal and for the whole account. Pass XP is its own: no experience rate, difficulty, group or potion changes it. The premium track
never gives power, only looks; it is granted by an administrator, and nothing sells it. What was earned and not claimed is never lost.
Weekly challenges stay until the season ends. No costume of Ascendia's goes into a season without the owner's approval. Rules and
figures: [docs/ascendia/ASCENSION_PASS.md](docs/ascendia/ASCENSION_PASS.md).

## 13. Branding

The supplied Ascendia logo, gold lettering, sapphire crystals and an arcane look, in the launcher and the custom
interfaces, with third-party attribution kept.
