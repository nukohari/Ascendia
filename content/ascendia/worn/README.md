# What Ascendia's own hats and capes look like on a character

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

**Only drawings of our own go here.** This repository is public, and the game's are Ankama's.
