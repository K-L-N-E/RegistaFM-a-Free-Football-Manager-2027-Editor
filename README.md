# RegistaFM – free real-time editor for Football Manager 27 (FM27)

**Edit your players, staff, contracts and clubs while Football Manager 27 is running.** RegistaFM by K-L-N is a free, open-source FM27 editor.

[Français](README.fr.md) · [Türkçe](README.tr.md)

[![Download RegistaFM 1.0 beta](https://img.shields.io/badge/Download-1.0%20beta-7C3AED?style=for-the-badge)](https://github.com/K-L-N-E/RegistaFM-a-Free-Football-Manager-2027-Editor/releases/download/v1.0-beta/RegistaFM.exe)

![The "My club" page: tactic, finances, pending transfers, injuries and contracts](docs/images/my-club-en.png)

> **Version 1.0 beta** · Windows · single-player only · checked with Football Manager 27.2.1

## Why use it

- **Live:** change a value in RegistaFM and the game picks it up, without reloading your save.
- **Your whole club on one page:** tactic, finances, transfers, injuries, suspensions and contracts, with buttons to act.
- **Transfers and contracts:** transfer, loan, extend, change the clauses or the price of a transfer already agreed.
- **Season review and history:** league position, trophies and best players, season after season.
- **Similar players:** up to 20 players from other clubs for the same role.
- **Made to protect your save:** undo with Ctrl+Z, a one-click backup, and no writing on a version of the game that was not checked.

## Screenshots

Click a picture to enlarge it.

<table>
<tr>
<td width="50%" align="center"><a href="docs/images/my-club-actions-en.png"><img src="docs/images/my-club-actions-en.png" alt="The cards of &quot;My club&quot;: best players, prospects, injured and banned players"></a><br><sub>Players to watch, injured and suspended</sub></td>
<td width="50%" align="center"><a href="docs/images/season-review-en.png"><img src="docs/images/season-review-en.png" alt="The season review: league position, best players, trophies won and figures per competition"></a><br><sub>Season review</sub></td>
</tr>
<tr>
<td width="50%" align="center"><a href="docs/images/season-review-players-en.png"><img src="docs/images/season-review-players-en.png" alt="The player cards of the season review: rating, matches, minutes, goals and assists"></a><br><sub>Players in the season review</sub></td>
<td width="50%" align="center"><a href="docs/images/season-history-en.png"><img src="docs/images/season-history-en.png" alt="The season history: league position, trophies won and best players of each season"></a><br><sub>Season history</sub></td>
</tr>
<tr>
<td width="50%" align="center"><a href="docs/images/squad-en.png"><img src="docs/images/squad-en.png" alt="A squad with its injured, banned and unhappy players"></a><br><sub>Squad and tags</sub></td>
<td width="50%" align="center"><a href="docs/images/contract-en.png"><img src="docs/images/contract-en.png" alt="A player's contract page, with bonuses and clauses"></a><br><sub>Contract, bonuses and clauses</sub></td>
</tr>
<tr>
<td width="50%" align="center"><a href="docs/images/similar-en.png"><img src="docs/images/similar-en.png" alt="Similar players for the same role"></a><br><sub>Similar players</sub></td>
<td width="50%" align="center"><a href="docs/images/competition-en.png"><img src="docs/images/competition-en.png" alt="A competition page, with its trophy, rules and prize money"></a><br><sub>A competition page</sub></td>
</tr>
</table>

Every page takes the colours of the club:

![The top of seven club pages, each in its club's colours](docs/images/club-colours-en.png)

## Install in 3 steps

1. Download [`RegistaFM.exe`](https://github.com/K-L-N-E/RegistaFM-a-Free-Football-Manager-2027-Editor/releases/download/v1.0-beta/RegistaFM.exe). There is nothing else to install.
2. Start Football Manager 27 and load your save.
3. Open `RegistaFM.exe`. It connects on its own; reading a large save often takes 10 to 20 seconds, longer on a slow computer.

**Windows shows a warning?** The exe is not code-signed, which means it has no paid certificate proving where it comes from. Click **More info → Run anyway**.

### Make a change

1. Find a player, staff member or club with **Ctrl+F**.
2. Change a value and press **Enter**. **Esc** cancels, **Ctrl+Z** undoes.
3. Save the game in Football Manager to keep your changes.

If the game still shows an old value, close the profile and open it again, or press Continue.

## FAQ

**Is it really free?**
Yes. The code is public, under the MIT license.

**Does it work on Mac?**
Not yet. A macOS version is in the works.

**Which version of the game?**
RegistaFM is checked with Football Manager 27.2.1. On any other version it reads your save but changes nothing.

**Is it risky for my save?**
An editor changes your save, so there is always some risk. Make a copy first: the "Backup" button copies your latest save file.

**Can I use it online?**
No, it is made for single-player saves.

**Where do the logos, faces and kits come from?**
From the graphics packs you already use in the game. RegistaFM does not include any.

## Everything it does

<details>
<summary><b>See the full list</b></summary>

**My club**
- Your tactic, finances, pending transfers, promises, injuries, bans and ending contracts on one page, with buttons to act on them.
- Heal players, lift bans, extend contracts, extend a promise or mark it as kept.
- Register players for the league and Europe on any day.
- Season review: league position, results, best players, trophies won, and each player's figures in every competition played.
- Season history: the editor keeps the seasons it has read, even once the game forgets their details.

**Players**
- Attributes (hidden ones too), CA / PA, positions, traits, condition, morale, value and reputation.
- Ready-made presets, on one player or a whole selection.
- Freeze a player so that the game cannot lower the attributes.
- Export a player's profile and import it on another one.
- Similar players: up to 20 players of other clubs for the same role, within a maximum price and age.

**Transfers and contracts**
- Move, loan out or release players, and sign free agents.
- Change the price of a transfer that is agreed but not made yet, and the contract waiting for the player.
- Edit wages, dates, bonuses and release clauses, and add new clauses.
- Give a player the work permit the club's country asks for.

**Staff, clubs and competitions**
- Staff attributes, jobs and contracts, with the attributes that matter for each job highlighted.
- Club budgets, facilities, stadium, reputation and relationships.
- Injuries, bans and unhappiness as coloured labels in the squad list, and a button that lifts all the bans of a squad.
- League prize money and substitution rules.
- A page for each competition and each nation, in its colours. The name of a league or a nation can be clicked from the player and club pages.

**Finding your way**
- Search everything with **Ctrl+F**, accents ignored, and filter by position, age, ability and more.
- 12 languages, dark and light themes, and money in £, €, $ or ₺.
- Logos, faces, shirts and trophy photos come from the graphics packs you already use in the game. Without a trophy photo, the season review and history show the competition's logo.
- Club, player and staff pages take the club's own colours, and its shirts are shown at the top of its page.

</details>

<details>
<summary><b>What's new in December 2026</b></summary>

- **"My club" redrawn:** the overview and the season review take your club's colours, with cards for the players.
- **Season history:** league position, trophies and best players of each season.
- **Similar players:** a new tab on the player page, with every FM27 role.
- **"Injured", "Banned" and "Unhappy" labels** in the player lists.
- **Competition and nation pages:** logo or crest, colours, and a photo of the trophy for competitions.
- **Automatic refresh:** a new injury or ban shows up in the lists without pressing F5.
- **Faster:** the save is read faster, and competition pages open faster.
- **Translations completed** in all 12 languages, positions and role abbreviations included.

</details>

<details>
<summary><b>Made to protect your save</b></summary>

- **Undo:** Ctrl+Z takes back your changes.
- **Backup:** one button copies your latest save file.
- **Version lock:** on a version of the game that was not checked, the editor reads but does not write.
- **Check:** after a game update, one button compares what the editor reads with known values and shows what moved.
- **Another save loaded:** editing stops until the new one is read.

</details>

## Under the hood

<details>
<summary>How it works</summary>

The editor reads and writes the game's memory (`ReadProcessMemory` / `WriteProcessMemory`). It uses no fixed addresses: records are found through the classes the game itself defines (MSVC RTTI, e.g. `db::ACTUAL_PLAYER`). Where each field sits is described in `layouts/fm27.json`, which is built into the exe; a file with the same name in a `layouts` folder next to the exe overrides it.

Reverse-engineering notes: [docs/fm27-notes.md](docs/fm27-notes.md).

</details>

<details>
<summary>Project structure</summary>

| Folder | What is in it |
| --- | --- |
| `src/SquadEditor.App` | The Windows editor (WPF): start here |
| `src/SquadEditor.Core` | Shared code: game memory, field layout, edit history and undo |
| `src/SquadEditor.Avalonia`, `src/SquadEditor.Mac` | The cross-platform interface and the macOS helper |
| `layouts` | Where each field sits in the game's memory (JSON) |
| `tests` | Tests that run without the game |
| `tools/FmProbe` | Read-only memory explorer used to map the layout |
| `docs` | Reverse-engineering notes, Git guide and images |
| `scripts` | Icon conversion and macOS packaging |
| `publish_folder/tools` | One-click build of the Windows exe |

</details>

### Building

Requires the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0).

```
dotnet run -c Release --project tests/SquadEditor.Tests
dotnet publish src/SquadEditor.App/SquadEditor.App.csproj -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -o publish_folder
```

## Contributing

Pull requests are welcome. An updated `layouts/fm27.json` is the easiest way to add a field or fix one after a game update.

## Credits

- Based on [SquadEditor](https://github.com/yunusemreyilmaz93-pixel/SquadEditor), the original open-source project (MIT).
- Some field positions were cross-checked with the research published by [FMLibreEditor](https://github.com/tozmoz/FMLibreEditor) and [fm-editor](https://github.com/barak14/fm-editor); thanks to their authors. No code from those projects is used.

## Disclaimer

RegistaFM is an independent project, not affiliated with or endorsed by Sports Interactive or SEGA. *Football Manager* is a trademark of Sports Interactive / SEGA. Use it on single-player saves, at your own risk, and keep backups.

## License

[MIT](LICENSE)
