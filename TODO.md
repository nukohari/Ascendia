# Ascendia: backlog

In order. A phase is finished and tested before the next one starts. The rules are in
[ASCENDIA_DESIGN.md](ASCENDIA_DESIGN.md); results and the exact stopping point are in
[DEVELOPMENT_PROGRESS.md](DEVELOPMENT_PROGRESS.md).

- [x] **1. Local server baseline**
- [x] **2. One account per address, 3x and 5x experience.** Server side. To check in the real client: the launcher's refusal
- [x] **3. World difficulties.** Server side. To check in the real client: the `.difficulty` messages and the life shown
  - [ ] The monster tooltip still shows Normal's experience (`Network/ControlApiMonsterTooltip.cs` and JondoFix)
  - [ ] A window for choosing the difficulty, with the phase 8 interface
- [x] **4. Ascension levels.** Server side. To check in the real client: how it draws them, and its word for them
  - [ ] Needs the owner: the experience curve and the maximum level. The game's own are in place provisionally
- [ ] **5. Ascended Monsters and modifiers.** `Archimonsters.cs` and `MobSpawnManager.cs` are the model for groups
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
| Exclusive crafting materials of the higher difficulties | Phase 6 or 9 |
| Ascended equipment: statistics and recipes | Phase 9 |
| Infernal Dofus: recipe and upgrade costs | Phase 10 |
| Spark Dofus: upgrade costs | Phase 10 |
| Inherited music and artwork whose rights are not settled | Before anything public |
