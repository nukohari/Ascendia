# What Ascendia's own hats, capes and costumes look like on a character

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

A costume (32003) is not made by that script. Its five drawings were cut by hand-marked outlines into the pieces of the body the
game moves by themselves: chest, belly, belt, skirt, shoulders, sleeves, thighs, shins and feet, some of them again for poses that
have a piece of their own. The hands stay the wearer's. The upper arms, which the drawings do not have, are plain dark sleeves.

`Thorax` is a group in the game's poses: the chest (`Torse`) and the neck (`Cou`). A look that has a `Thorax` draws it in place of
both, and one that lists it under `empty` hides both. So a costume needs a `Thorax` of its own as well as a `Torse`.

**Only drawings of our own go here.** This repository is public, and the game's are Ankama's.
