# RegistaFM – free real-time editor for Football Manager 27 (FM27)

**RegistaFM by Kelyane is a free, open-source, real-time FM27 editor.** Load your save, open the editor, and change players, staff, contracts and clubs while the game runs.

[Français](README.fr.md) · [Türkçe](README.tr.md)

> RegistaFM used to be called "Fm Editor By Kelyane".

![The "My club" page: tactic, finances, pending transfers, injuries and contracts](docs/images/my-club-en.png)

> **Status: 0.3 (preview).** Windows, single-player only. Checked with Football Manager 27.2.1: on any other version the editor stays read-only. Always back up your save before editing.
>
> **Mac:** a macOS version is in the works. It is not available yet.

## What's new in December 2026

- **"My club" redrawn:** the overview and the season review take your club's colours, with cards for the players.
- **Season history:** league position, trophies and best players of each season.
- **Similar players:** a new tab on the player page, with every FM27 role.
- **"Injured", "Banned" and "Unhappy" labels** in the player lists.
- **Competition and nation pages:** logo or crest, colours, and a photo of the trophy for competitions.
- **Automatic refresh:** a new injury or ban shows up in the lists without pressing F5.
- **Faster:** the save is read faster, and competition pages open faster.
- **Translations completed** in all 12 languages, positions and role abbreviations included.

## What it does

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

![The cards of "My club": best players, prospects, injured and banned players](docs/images/my-club-actions-en.png)

![The top of seven club pages, each in its club's colours](docs/images/club-colours-en.png)

![A player's contract page, with bonuses and clauses](docs/images/contract-en.png)

![The season review: league position, best players, trophies won and figures per competition](docs/images/season-review-en.png)

![The player cards of the season review: rating, matches, minutes, goals and assists](docs/images/season-review-players-en.png)

![The season history: league position, trophies won and best players of each season](docs/images/season-history-en.png)

![A squad with its injured, banned and unhappy players](docs/images/squad-en.png)

![A competition page, with its trophy, rules and prize money](docs/images/competition-en.png)

![Similar players for the same role](docs/images/similar-en.png)

## Made to protect your save

- **Undo:** Ctrl+Z takes back your changes.
- **Backup:** one button copies your latest save file.
- **Version lock:** on a version of the game that was not checked, the editor reads but does not write.
- **Check:** after a game update, one button compares what the editor reads with known values and shows what moved.
- **Another save loaded:** editing stops until the new one is read.

## Getting the editor

There is no ready-made download yet. To build the `.exe` yourself, see [Building](#building).

## How to use it

1. Start Football Manager 27 and load your save.
2. Start `RegistaFM.exe`. It connects on its own; reading a large save often takes 10 to 20 seconds, longer on a slow computer.
3. Find a player, staff member or club, change a value and press **Enter**. **Esc** cancels, **Ctrl+Z** undoes.
4. Save the game in Football Manager to keep your changes.

If the game still shows an old value, close the profile and open it again, or press Continue.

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
| `website`, `functions` | The website and its API |

</details>

### Building

Requires the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0).

```
dotnet run -c Release --project tests/SquadEditor.Tests
dotnet publish src/SquadEditor.App/SquadEditor.App.csproj -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -o publish_folder
```

The exe is not code-signed, so Windows SmartScreen may warn you: **More info → Run anyway**.

## Contributing

Pull requests are welcome. An updated `layouts/fm27.json` is the easiest way to add a field or fix one after a game update.

## Credits

- Based on [SquadEditor](https://github.com/yunusemreyilmaz93-pixel/SquadEditor), the original open-source project (MIT).
- Some field positions were cross-checked with the research published by [FMLibreEditor](https://github.com/tozmoz/FMLibreEditor) and [fm-editor](https://github.com/barak14/fm-editor); thanks to their authors. No code from those projects is used.

## Disclaimer

RegistaFM is an independent project, not affiliated with or endorsed by Sports Interactive or SEGA. *Football Manager* is a trademark of Sports Interactive / SEGA. Use it on single-player saves, at your own risk, and keep backups.

## License

[MIT](LICENSE)
