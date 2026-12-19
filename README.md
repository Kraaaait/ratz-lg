# ratz-lg

A lightning gun mode for [RATZ Instagib](https://store.steampowered.com/app/338170/Ratz_Instagib), styled after Quake Live LG servers. Everyone has health. Your beam deals damage in fast ticks, so you have to track your target instead of landing one rail shot. The host can also turn on Vamp, where the damage you deal heals you.

This is an unofficial fan mod. It isn't affiliated with or endorsed by the RATZ developer or id Software.

## Features

- **Lightning gun.** Holding fire deals damage every 50 ms (6 per hit by default, as in QL). The rail is disabled while the mode is on.
- **Health.** Everyone spawns with the same health (100 by default), and it resets on respawn or thaw. Your health appears at the bottom centre of the screen.
- **Beams for everyone.** Each player's and bot's beam is broadcast to the room and drawn from the weapon of their visible model, so you can see who is shooting at whom, even while they strafe.
- **In-game settings.** Every setting can be changed from a panel that appears next to the Esc menu, and changes apply immediately.
- **Bots use the LG too.** Each bot fires cells at its target and hits each one with its normal skill-based chance, so better bots track better.
- **LG accuracy on the scoreboard.** Accuracy is counted the QL way: cells that hit divided by cells fired. It covers players and bots and is synced to everyone.
- **Beam options** based on the plusplus QL client:
  - Style: Off, Wide, Thin, or Custom (a flat beam in your colour)
  - Colour
  - Width (20–300%)
  - Opacity (5–100%)
  - Hide other players' beams
- **Hitsound.** It plays the moment your beam deals damage. A short tone is built in, or you can use your own `.wav` or `.ogg`.
- **Vamp (host option).** Damage you deal heals you, up to max health.
- **Uses the game's own kill system.** Kills go through RATZ's normal pipeline, so scoring, Freeze Tag, teams, shields and bots all work.

## Rules and safety

- The mode can only be turned on in **private rooms** or offline. The mod does nothing in public matchmaking.
- **Every player needs the mod.** Players without it keep their instant rail and can't see beams or health, which isn't fair for anyone.
- Hits are calculated on the shooter's PC, the same way RATZ already handles rail hits. The mod never deals more damage than the room's settings allow.
- Use it at your own risk, and only in rooms where everyone has agreed to play with it.

## Install (Windows or Linux/Proton)

**Easiest:** download `ratz-lg-<version>-with-BepInEx.zip` from the [latest release](https://github.com/Kraaaait/ratz-lg/releases/latest) and extract everything into your RATZ Instagib folder, next to `RatzInstagib.exe`. (In Steam: right-click the game > Manage > Browse local files.)

- **Linux / Steam Deck (Proton) only:** also set the game's Steam launch options to `WINEDLLOVERRIDES="winhttp=n,b" %command%`.

**If you already have BepInEx 5 (x64):** download `ratz-lg.dll` from the release and put it in `BepInEx/plugins/`, replacing any older version.

To uninstall, delete `ratz-lg.dll`. To remove BepInEx too, delete `winhttp.dll`.

## How to play

1. The host creates a private room.
2. The host presses **F9** to turn the LG mode on or off, and **F10** to turn Vamp on or off. Both can also be switched from the settings panel.
3. Hold fire to use the lightning gun.

To change settings, press **Esc**. The ratz-lg panel appears next to the game's menu (and in the main menu). Drag it by its title bar to move it, and press **F8** to collapse or expand it. It contains the beam style, colour, width and opacity; the hitsound (a search box over a 5-row list of the sound files you've added; clicking one selects and plays it); the health display; the host rules; and key bindings. When the host moves a host slider, the new rules are sent to everyone in the room.

The host's settings are saved in the room, so every modded player uses the same rules.

## Settings

Everything below can be changed in game. The settings are saved to `BepInEx/config/ratz.lg.cfg` when you close the Esc menu or quit the game. You can also edit that file while the game is closed.

| Section | Setting | Default | What it does |
|---|---|---|---|
| Host | `ToggleKey` / `VampKey` | F9 / F10 | Host hotkeys |
| Host | `MaxHealth` | 100 | Health everyone spawns with |
| Host | `Damage` | 6 | Damage per beam hit |
| Host | `HitIntervalMs` | 50 | Time between beam hits |
| Host | `Range` | 100 | Beam range in game units (the rail's is 150) |
| Host | `BotAccuracyScale` | 1.0 | Multiplies each bot's chance to hit with every cell (0.1–3) |
| Beam | `Style` | Wide | Off, Wide, Thin or Custom |
| Beam | `Colour` | FFFFFFFF | Tints Wide and Thin; sets the Custom colour |
| Beam | `WidthPercent` | 100 | 20–300 |
| Beam | `OpacityPercent` | 100 | 5–100 |
| Beam | `HideOtherPlayersBeams` | false | Show only your own beam |
| Sound | `HitSound` | true | Turn the hitsound on or off |
| Sound | `HitSoundVolumePercent` | 80 | 0–100 |
| Sound | `HitSoundFile` | *(empty)* | Name of a `.wav` or `.ogg` in `BepInEx/config/ratz-lg/`; empty uses the built-in tone |
| Sound | `HitSoundMinIntervalMs` | 0 | Minimum time between hitsounds (0 plays one on every hit) |
| HUD | `ShowHealth` | true | Health number at the bottom centre |
| Window | `MenuKey` | F8 | Collapse or expand the settings panel |

Host settings are sent to the room when the host changes them in the panel, or presses F9 or F10.

## How it works

- **Fire key.** A Harmony transpiler replaces the single `Input.GetKey(InputFire)` call in `PlayerCam.LateUpdate`. With the mode off, it returns the normal key state, so the game is unchanged. With the mode on, it runs the lightning gun and reports fire as not pressed, so the rail never fires.
- **Bots.** Bot AI runs only on the host, so the mod runs bots there too. It holds each bot's rail on cooldown and fires LG cells at the bot's current target. Each cell uses the same hit roll as the bot's rail (`Hitrate` × its "target standing still" bonus). Bot kills use the game's own `BotKillPlayer` and `BotKillBot` calls.
- **Accuracy.** The scoreboard shows `HitPerc`. The mod overrides it with LG accuracy on each player's own client, and RATZ already syncs that value to everyone. RATZ doesn't sync bot accuracy, so the host sends it once a second. Counters reset when LG mode turns on.
- **Beam placement.** RATZ draws each player's model at a smoothed position that trails the raw network position. Other players' beams start at the weapon of the model you see (the same point the game's own rail effects use). They're positioned each frame just before rendering, after the game has moved the models.
- **Networking.** Damage and beam aim travel as Photon custom events (codes 171 and 172, plus 173 for bot accuracy). RATZ doesn't use custom events, so players without the mod ignore them. Every modded client applies the same damage events to its own copy of the health table.
- **Kills.** When the shooter brings a target to 0 HP, the mod sets `MainNetwork.PlayerHit`. That sends the kill to the host through the game's normal `SendKill` call. If the host rejects a kill, the target's health is restored after 2 seconds, so nobody can get stuck at 0 HP and become unkillable.
- **Room settings.** Host settings are Photon room properties (`lgmod`, `lgvamp`, `lghp`, `lgdmg`, `lgrate`, `lgrange`).
- **No copied assets.** The beam textures and the hitsound are generated in code. No Quake Live assets are included.

## Building

You need the .NET SDK and a RATZ install with BepInEx.

```bash
dotnet build -c Release                                   # Steam's default Linux path
dotnet build -c Release -p:GameDir="C:/.../Ratz Instagib" # anywhere else
dotnet run --project tests                                # health/vamp logic tests
```

The mod targets .NET 3.5 (Unity 2017.4 Mono) and references the game's own assemblies. None of them are included in this repository.

## Credits

- Beam options are based on the [plusplus](https://gitlab.com/jcstani/plusplus) Quake Live client.
- Built with [BepInEx](https://github.com/BepInEx/BepInEx) and [HarmonyX](https://github.com/BepInEx/HarmonyX).
- This mod was made with AI assistance.

## License

MIT. See [LICENSE](LICENSE).
