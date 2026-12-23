# Ascendia: backlog

In order. A phase is finished and tested before the next one starts. The rules are in
[ASCENDIA_DESIGN.md](ASCENDIA_DESIGN.md); results and the exact stopping point are in
[DEVELOPMENT_PROGRESS.md](DEVELOPMENT_PROGRESS.md).

- [x] **1. Local server baseline**
- [x] **2. One account per address, 3x and 5x experience.** Server side. To check in the real client: the launcher's refusal
- [x] **3. World difficulties.** The owner's game showed three times the life on Mythic
  - [ ] The monster tooltip still shows Normal's experience (`Network/ControlApiMonsterTooltip.cs` and JondoFix)
  - [ ] The buttons for difficulty and Ascension (JondoFix/AscendiaHud.cs): the first version showed in the owner's client, apart
    from the menu. To check there: the box attached to the menu, the windows they open, the larger notices
  - [ ] After "change character" the client's chat stops showing the server's messages, JondoEmu's own too. Seen once; the
    likely cause is the change without restarting the game. The buttons' on-screen notices do not depend on the chat
- [x] **4. Ascension levels.** Seen in the owner's game: experience on Awakened, none on Normal
  - [ ] Needs the owner: the experience curve and the maximum level. The game's own are in place provisionally
- [x] **5. Ascended Monsters and modifiers.** Server side. To check in the real client: the sizes, the messages, the tooltip
  and each modifier
  - [x] The coloured auras (JondoFix/AscendedAuras.cs): seen in the owner's client under a Common one, too faint
  - [ ] To check in the real client: the stronger ring, and the emblem over groups with an Ascended Monster
  - [ ] Needs the owner: how strong the modifiers are. The design gives no figures, so the present ones are provisional
- [ ] **6. Ascension Shards.** Payment safe against repetition, conversion, trading, bank
- [ ] **7. Spell Ascension, server side**
- [ ] **8. Spell Ascension interface and damage lines.** First find out what the client can show through JondoFix
- [ ] **9. Equipment sources and the Ascended crafting foundation.** Review where gear comes from now
- [ ] **10. Ascended Dofus: Infernal and Spark**
- [ ] **11. Sanctuary of the First Spark**
- [ ] **12. Integration, balance and polish**

## Decisions the owner still has to make

| Decision | Needed for |
|---|---|
| Ascension experience curve and maximum level | Phase 4 |
| Strength, duration and range of the seven monster modifiers | Phase 5 |
| Whether dungeon bosses can be Ascended. They cannot now, because the design says regular monsters | Phase 5 |
| Exclusive crafting materials of the higher difficulties | Phase 6 or 9 |
| Ascended equipment: statistics and recipes | Phase 9 |
| Infernal Dofus: recipe and upgrade costs | Phase 10 |
| Spark Dofus: upgrade costs | Phase 10 |
| Inherited music and artwork whose rights are not settled | Before anything public |
