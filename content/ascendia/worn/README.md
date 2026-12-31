# What Ascendia's own hats, capes, costumes and shields look like on a character

One `.png` and one `.json` for each item of `../items.json` that has a `skin`, named after it. The client mod reads them
when the game starts (`JondoFix/AscendiaWorn.cs`). They are made from the drawings, not by hand:

```
pip install numpy Pillow
python AssetImport/worn_drawings.py hat  <folder> 32001 --whole-head
python AssetImport/worn_drawings.py cape <folder> 32002
```

The folder has five drawings of the piece, `hat-1.png` to `hat-5.png` or `cape-1.png` to `cape-5.png`: side, front corner, front,
back corner and back. Each is a PNG of 832 x 1216 with a see-through background. A hat leaves a hole for the face, and
`--hide-hair` takes away the hair that would stick out of a closed one. A mask has a face of its own: `--whole-head` hides all of
the wearer's head, and its item needs `"wholeHead": true` in `../items.json`. A cape is drawn
whole, and cut in two here because the game swings its lower half by itself. Anything on one side only changes sides as the
character turns, because the game mirrors the drawings.

The Celestial Helm (32004) is open on the wearer's face. The inside of the helm was cut out and is a part of its own, `ChapeauB`, which the game draws behind the face. It
hides the hair and the ears. It was not made by that script as it stands, for that reason. The Jade Dragon Helm (32006) is open in the same way, between the
dragon's jaws, with its fangs before the face. The Tidewarden Helm (32008) is a mask, with eyes of its own. The Twilight Monarch Hood (32011) is open on the
wearer's face too, with the shade of the hood drawn over the forehead, where the hidden hair would leave it bald.
The Astral Weaver Hat (32014) is a hat with a brim: the crown and the front of the brim before the face, and the whole hat again behind it, for the underside of
the brim. It hides only the hair on top of the head, so that locks, beards and ears still show under the brim.

The Tidewarden Cape (32009) has a third part besides its two halves: the wrap over the shoulders and its clasp, `Cole`, which the game draws
before the chest and under the shoulder pads. A costume has no collar and lists `Cole` under `empty`, and the last look wins, so the server
sends a cape of ours after the costume (`CharacterLookBuilder`). The loose end of the cloth goes whole with the upper half.
Under the wrap goes the scarf of the Tidewarden Armor, so that it closes round the neck over any other set. From a back corner the game draws the near
shoulder pad over any cape, so the cape has an `EpauletteG_5` of its own: a piece of its cloth, cut where it hangs at rest, that covers the pad.

The Twilight Monarch Cape (32012) has a mantle over the shoulders. Its `Cole` is the front of the mantle with the fur and the clasp, and a dark neck inside the
fur. Some poses draw the arm and the shoulder pad over the mantle, so the cape has the mantle again in the pads' own slots (`EpauletteD`, `EpauletteG`) and
lists the pads it does not draw under `empty`: whatever pads are worn, none shows through.

The Astral Weaver Cape (32015) is cut the same way, but the inside of its collar stays with the back, behind the wearer: the neck or the collar of whatever is worn shows in it.

The Astral Weaver Shield (32016) is the first shield: one drawing a view, `Bouclier`, which the game hangs on the right arm. From the front and the back it is the
front corner's drawing made narrower, and it is as big as the game's own shields.

A costume (32003, the Celestial Armor, 32005, the Jade Dragon Armor, 32007, the Tidewarden Armor, 32010, the Twilight Monarch Armor, and 32013, the Astral Weaver Robe) is not made by that script. Its five drawings were cut by hand-marked outlines into the pieces of the body the
game moves by themselves: chest, belly, belt, skirt, shoulders, sleeves, thighs, shins and feet, some of them again for poses that
have a piece of their own. The hands stay the wearer's. The upper arms and the thighs are plain cloth, round at the joints so that they bend.
The coral on the back of the Tidewarden Armor stands where the game hangs wings (`AileG`, `AileD`): behind a cape seen from the front and over it from
behind. It moves as wings do, so in a few attacks it swings away from the back for a moment.

`Thorax` is a group in the game's poses: the chest (`Torse`) and the neck (`Cou`). A look that has a `Thorax` draws it in place of
both, and one that lists it under `empty` hides both. So a costume needs a `Thorax` of its own as well as a `Torse`.

Bare skin takes the wearer's own colour. A part with a `skin` has a second rectangle under its own, drawn in greys with 125 for the skin in the light, which the game
colours with the first of the character's colours, as it does with its own drawings named `ColorGray_1_`. The Astral Weaver Robe has it at the neck and the ankles.

**Only drawings of our own go here.** This repository is public, and the game's are Ankama's.
