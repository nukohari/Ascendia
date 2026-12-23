# Notices

**Ascendia** is a customized community server built on **[JondoEmu](https://github.com/Keka-Bron/JondoEmu)**.

- JondoEmu is Copyright (c) 2026 Jondo contributors, under the MIT License in [LICENSE](LICENSE). That licence and
  copyright notice stay with every copy. Ascendia's own changes are offered under the same licence.
- The base is JondoEmu commit `db16970` (tag `v1.0.89`), with its full history kept in this repository.
- The Ascendia name and logo (`launcher_assets/ascendia_logo.png` and the icon cut from it) were supplied by the
  project owner. The Ascendia background is an original gradient. None of it is game art.
- **Dofus** and its assets, names and data belong to **Ankama**. Ascendia and JondoEmu are not affiliated with or
  endorsed by Ankama. No Dofus client is included here, and none may be added.
- JondoEmu's README states that the project is non-commercial and endorses no private server. Ascendia speaks only
  for itself.
- Third-party libraries (Avalonia, Apache Thrift, Google.Protobuf, SQLite and others) come from NuGet under their own
  licences. MelonLoader is downloaded from its own releases and is not redistributed here.

## Inherited files whose rights are not settled

These came with JondoEmu. Ascendia did not add them, and they should be reviewed before any public release:

- `launcher_assets/theme.mp3` and `theme.webm`: music of unverified origin, still played by the launcher.
- `launcher_assets/dofus_art.jpg`, `dofus_banner.png`, `dofus_bg_upscaled.jpg`, `bg.jpg`, `servidor_fondo.jpg`: Dofus
  artwork. The Ascendia launcher and server window no longer use the two backgrounds they used to embed.
- `datos/` and `content/`: world data derived from the game client, which the server needs to run.
