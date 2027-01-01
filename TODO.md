# Ascendia: backlog

In order. A phase is finished and tested before the next one starts. The rules are in
[ASCENDIA_DESIGN.md](ASCENDIA_DESIGN.md); results and the exact stopping point are in
[DEVELOPMENT_PROGRESS.md](DEVELOPMENT_PROGRESS.md).

- [x] **1. Local server baseline**
- [x] **2. One account per address, 3x and 5x experience.** Server side. To check in the real client: the launcher's refusal
- [x] **3. World difficulties.** The owner's game showed three times the life on Mythic
  - [ ] The monster tooltip still shows Normal's experience (`Network/ControlApiMonsterTooltip.cs` and JondoFix)
  - [x] The buttons for difficulty and Ascension (JondoFix/AscendiaHud.cs) and their windows. Working in the owner's game
  - [ ] After "change character" the client's chat stops showing the server's messages, JondoEmu's own too. The server's log of
    2026-12-23 02:06 shows them all sent, in the same order as on an ordinary login, so the client is not showing them. What
    differs: its second channel subscription asks for Promotional and channels 16 to 19 as well. To find in the client itself,
    with the test account. Restarting the game after changing avoids it
- [x] **4. Ascension levels.** Seen in the owner's game: experience on Awakened, none on Normal
  - [ ] Needs the owner: the experience curve and the maximum level. The game's own are in place provisionally
- [x] **5. Ascended Monsters and modifiers.** Server side. To check in the real client: the sizes, the messages, the tooltip
  and each modifier
  - [x] The coloured auras (JondoFix/AscendedAuras.cs): seen in the owner's client under a Common one, too faint
  - [ ] To check in the real client: the emblem over each Ascended Monster of a fight, now that the ring is gone at the owner's request
  - [ ] Needs the owner: how strong the modifiers are. The design gives no figures, so the present ones are provisional
- [x] **6. Ascension Shards.** The owner got shards and combined them in the game
  - [ ] To check in the real client: names, pictures, the end of a fight, the marketplace and a trade
- [x] **7. Spell Ascension, server side.** The owner tried it in the game: "It works"
  - [ ] To check in the real client: that a spell whose cooldown an enhancement shortened is greyed out once cast
  - [ ] Needs the owner: the costs of slots 2 and 3 and of the enhancements, which are proposals
  - [ ] Damage and healing of traps, glyphs and spells set off by another are not enhanced: 20 damaging and 44 healing class spells
- [ ] **8. Spell Ascension interface and damage lines.** Written and tested on the server; the window compiles
  - [ ] To check in the real client: the window, its spell pictures and its button
  - [ ] The client's own damage preview does not count the enhancements of damage, healing and area, nor the damage lines
- [ ] **9. Equipment sources and the Ascended crafting foundation.** Monsters already drop the gear (`Managers/GearDrops.cs`), and
  the forge's recipes, ranks and gifts are data (`forge` in balance.json, `Ascendia/AscendedForge.cs`)
  - [x] Ascended gear, with the owner's figures: forged once from a normal piece (`Ascendia/GearForge.cs`), bought back by Aguria
  - [ ] To check in the real client: both windows, the Forge's window, its button and its list of Dofus, "Recipe" on a right click on one, a worn piece made Ascended there, and its "Rare Ascended" line
- [ ] **10. Ascended Dofus: Infernal and Spark.** The Spark Dofus is made and raised on the server, for the tutorial
  - [ ] To check in the real client: the four items' names and pictures, and the Dofus worn and raised
  - [ ] Raising them in the Forge's window, which shows the ranks already; until then `.dofus upgrade`
  - [x] The Infernal Dofus on the server: the three bosses' cards, its recipe, and five ranks with final damage
  - [ ] To check in the real client: the bosses drawn on their cards, the recipe in the Forge's window, and the Dofus worn
- [ ] **11. Sanctuary of the First Spark**
- [ ] **12. Integration, balance and polish**

- [ ] **Challenge Center and Ascension Pass.** Written and tested on the server; the window compiles
  - [ ] To check in the real client: the window and its four tabs, the button's number, the cards at the top, and the potions' names and pictures
  - [ ] Cosmetics worn by the character in the preview, instead of their picture

## Decisions the owner still has to make

| Decision | Needed for |
|---|---|
| Ascension experience curve and maximum level | Phase 4 |
| Strength, duration and range of the seven monster modifiers | Phase 5 |
| Whether dungeon bosses can be Ascended. They cannot now, because the design says regular monsters | Phase 5 |
| Exclusive crafting materials of the higher difficulties | Phase 6 or 9 |
| Infernal Dofus: whether the upgrade costs as built play well | Phase 10 |
| Spark Dofus: upgrade costs. 200 Common and 200 Uncommon until then | Phase 10 |
| Ascension Pass: the rewards of the first real season, and which costume belongs to which | Before a real season |
| Inherited music and artwork whose rights are not settled | Before anything public |
