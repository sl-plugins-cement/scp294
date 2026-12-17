# SCP-294? drink machine

This standalone LabAPI plugin spawns a custom SCP-294 cabinet on Surface, 60 seconds after round start. Hold the native interaction key on its front panel to receive a random drink; releasing early cancels without dispensing. When Strike Group 2 lands, the cabinet shatters and stops dispensing for the rest of the round. Shattering also removes unconsumed cabinet bottles from player inventories and ground pickups, including ordinary SCP-207 and Sunshine. Bottles retain their origin when transferred. Drinks from other sources and effects already applied by consumed drinks are unaffected. Landing before the scheduled spawn cancels it. The next round follows the normal spawn schedule. See [Model/README.md](Model/README.md) for the wiki-inspired model, attribution and Unity authoring instructions.

The cabinet loops its embedded retro music through a native spatial speaker centered inside its front panel, following the model's scale and rotation. `machine_music_radius` defaults to 10 metres; `machine_music_volume` defaults to 1 (0 disables music). Volume stays full within 2.5 metres, capped by the hearing radius, then falls off. Only ready clients whose listening camera is within that radius receive packets, including spectators watching a nearby living player. Leaving range stops transmission; returning joins the current song position. Replacement, clearing, round reset and unload remove the owned speaker and stream.

The embedded track uses 16 kb/s mono Opus in 60 ms packets (2,000 audio payload bytes per second per listener, plus transport overhead), with no runtime decoding or encoding. To replace the embedded clip, install FFmpeg with libopus, run `python Audio/encode-cabinet.py <source-media> Audio/cabinet.opuspack`, then rebuild.

**Each player can receive one bottle per native life.** Only successful inventory addition consumes the quota. Cancelling the search, a full inventory or a failed dispense leaves it available. Drinking, dropping, transferring, buff expiry, admin clearing and machine replacement do not reset it. Respawning with a new native LifeId allows another bottle. Ordinary pickup and admin grants bypass machine quotas. Round reset and disconnection clear the records.

## Drinks

All nine drop percentages are configurable. Defaults give each drink except Sunshine an equal 12.5%; Sunshine is disabled at 0%.

| Drink | Default chance | Default effect |
| --- | ---: | --- |
| Normal SCP-207 (`scp207`) | 12.5% | A normal native bottle: native drinking animation and cancellation, 30 HP healing, unlimited stamina, speed, stacking up to four and health drain. No plugin duration or buff slot. |
| Sunshine (`sunshine`) | 0% | A tracked ReinforcementsSystem drink, available in ordinary rounds too: 70% grants healing, stamina, AHP and sun resistance; 30% converts the drinker into hungry flesh, subject to the population cap. |
| Ahead (`ahead`) | 12.5% | +20% movement speed and +5% firearm damage for 120 seconds; then 60 seconds of 20% slowness and 80% of original maximum HP. Restores maximum HP without healing. |
| QiaoLeZi (`qlz`) | 12.5% | 50% chance of +100% movement speed for 120 seconds; otherwise native cardiac arrest for 6 seconds. Native supported medicine can treat it. |
| 67 (`67`) | 12.5% | 67 HP and maximum HP, 67 non-decaying AHP, 67 Hume shield and 67-round firearm magazines for 67 seconds. Revolvers use a virtual 67-shot magazine with native six-chamber UI; energy weapons retain native capacity. Reloading refills 67 rounds. |
| Vodka (`vodka`) | 12.5% | Scale `(1.15, 0.8, 1.15)`, 200 HP, 150 non-decaying AHP, 10% slowness and 7.5% damage reduction for 240 seconds. |
| Compound V (`v`) | 12.5% | +255% movement speed for 15 seconds; then 30 seconds of native Burned, 50% slowness and Concussed. |
| Meteor (`meteor`) | 12.5% | Three native SCP-207 stacks and +150% movement speed. Stopping for over 0.1 seconds or reaching 20 seconds triggers a native HE explosion and kills the holder. Blocks item switching, dropping and use. |
| Jiahao (`jiahao`) | 12.5% | 10% success, otherwise immediate death. With the [Jiahao](../jiahao/README.md) plugin installed, success lends a slightly weaker temporary version of its three ability keys and SCP strike passive for 90 seconds and starts its music skill, which spins the drinker for other players; that music replaces the drink's own track. Without Jiahao installed (or with lending disabled), success falls back to 90 seconds of native SCP-1853 intensity 1 and one SCP-207 stack with broadcast and music. Normal firearm, SCP and environmental damage apply. |

With defaults, Jiahao possession occurs on 1.25% of machine draws (one in 80); its failed branch occurs on 11.25%. QiaoLeZi's speed branch occurs on 6.25%. Draws are independent, without a pity counter. Admin grants bypass the lottery.

Normal SCP-207 follows the server's native-item policies, including modifications from server-wide plugins that block its health drain.

The native SCP-1853/207 conflict is suppressed only while Jiahao's standalone fallback is active, preserving pre-existing poison. Custom drinks occupy one plugin buff slot; another custom drink replaces it. Normal SCP-207 is owned by the game and can coexist with custom effects. `buff clear` removes custom effects (not the lent Jiahao abilities, which keep their own deadline; `jiahao clear` ends them), preserving the native SCP-207 state captured before a custom effect modified it. Custom modifiers, AHP, music and HUD entries are cleaned up on expiry, replacement, death, role change, disconnect, round reset and unload.

## Configuration

LabAPI stores configuration at `LabAPI/configs/<port>/SCP-294？/config.yml`. The fullwidth question mark avoids an invalid Windows directory character. [config.yml](config.yml) supplies all defaults and matches `Config.cs`. Existing server settings take precedence; add or edit the desired keys and restart to load them.

Placement is configurable:

```yaml
machine_position:
  x: -20.75
  y: 297.3
  z: -29.84
machine_rotation:
  x: 0
  y: 0
  z: 0
machine_scale: 10
spawn_broadcast_duration: 4
```

The default site is the top of the road from the Surface spawn, with its back to the garage pavement kerb beside the Minecraft chest, facing down the road. The opening notice names the spawn only at that site and skips players in a locked camera sequence. Set `spawn_broadcast_duration` to zero to mute it.

The position is projected onto the floor below it; the model front faces local negative Z. Scale 10 produces the authored 2.2-metre cabinet.

ReinforcementsSystem squads can be barred from the machine. Each entry maps a force id to the hint shown when a member tries to use it; the search is cancelled before the progress bar and rechecked before dispensing. Only the machine refuses them: drinks they pick up or are handed work normally. The force id comes from ReinforcementsSystem's public static `ReinforcementsSystemPlugin.GetReinforcementForceId(Player)`, resolved by reflection, so there is no compile-time dependency. Without ReinforcementsSystem loaded, or without that method, nobody is blocked. The default bars Tau-9:

```yaml
blocked_reinforcement_forces:
  tau9: "<color=#2AA6FF><b>认知/现实屏蔽生效</b></color>\n<color=#EAF6FF>你的模因植入与现实锚定装置屏蔽了 SCP-294 的异常效应，饮料机对你毫无反应 嘻嘻~</color>"
```

Drop chances use percentage values, including up to two decimal places. All nine must total **100**. Set a drink to **0** to disable it. Invalid values or totals produce a warning and use the shipped default distribution until the next load; they are not normalized.

```yaml
scp207_chance_percent: 12.5
sunshine_chance_percent: 0
ahead_chance_percent: 12.5
qiao_le_zi_chance_percent: 12.5
sixty_seven_chance_percent: 12.5
vodka_chance_percent: 12.5
compound_v_chance_percent: 12.5
meteor_chance_percent: 12.5
jiahao_chance_percent: 12.5
qiao_le_zi_cardiac_chance_percent: 50
jiahao_success_chance_percent: 10
```

The last two settings are conditional chances **after** selecting that drink. Both are clamped to 0–100%; non-finite values use their defaults. Explicit admin branches override these chances.

Effect percentages are also configurable:

| Keys | Units and limits |
| --- | --- |
| `qiao_le_zi_speed_boost_percent`, `ahead_speed_boost_percent`, `compound_v_speed_boost_percent`, `meteor_speed_boost_percent` | Bonus movement speed; native MovementBoost intensity, integer 0–255. |
| `ahead_firearm_damage_bonus_percent` | Bonus firearm damage; clamped to 0–1000. |
| `ahead_backlash_slowness_percent`, `vodka_slowness_percent` | Slowness; integer, clamped to 0–100. |
| `ahead_backlash_max_health_percent` | Original maximum HP retained during backlash; clamped to 1–100. |
| `vodka_damage_reduction_percent` | Actual damage reduction; clamped to 0–100 and rounded to native 0.5% steps. |
| `compound_v_backlash_slowness` | Native backlash slowness intensity, default 50. |

Non-finite floating effect percentages use their defaults. Durations, personal cooldown, automatic spawn/delay, broadcasts, the held-bottle card position and music settings are in `config.yml`. Native SCP-207 has no plugin duration.

## Commands

All commands require native `ServerConfigs` permission for player and console senders. Remote Admin access alone is insufficient.

```text
scp294 spawn
scp294 clear
scp294 buff list
scp294 buff give <player> <drink> [seconds] [branch]
scp294 buff status <player>
scp294 buff clear <player>
```

Targets accept player ID, `me`, `all`/`*`, full UserId, exact nickname or a unique nickname fragment. Ambiguous names list player IDs. Grants require alive humans; `all` skips SCPs and spectators. Clearing supports all roles.

```text
scp294 buff give 2 scp207               Give a native bottle, subject to inventory space
scp294 buff give me 67
scp294 buff give 2 qlz cardiac 45
scp294 buff give me jiahao              Explicit success branch
scp294 buff give 2 jiahao random        Configured success chance
scp294 buff give all vodka 60
scp294 buff give 2 meteor 30
scp294 buff status 2
scp294 buff clear all
```

Normal SCP-207 accepts `scp207`, `207`, `正常207`, `普通207`, `普通scp-207`, `普通咖啡`, `咖啡` and `coffee`; it gives a bottle and rejects duration/branch overrides. Custom drinks accept their table identifiers and Chinese in-game names. QiaoLeZi defaults to `speed`, also accepting `cardiac` and `random`; Jiahao defaults to `success`, also accepting `fail` and `random`.

Custom duration overrides accept 0.1–3600 seconds once, in either option order. Omitted durations use config. Compound V and Ahead overrides affect their positive phases; backlash uses its separate duration. Admin clearing or replacement of Meteor cancels its explosion and item lock. `qlz` remains a parent-command alias.

## Installation and build

```powershell
dotnet build SCP294.csproj -c Release `
  -p:DeployToLocalServer=false `
  -p:SCP_SL_MANAGED="D:\path\to\SCPSL_Data\Managed" `
  -p:HINT_SERVICE_MEOW="D:\path\to\HintServiceMeow.dll" `
  -p:BuffSystemProject="D:\path\to\BuffSystem\BuffSystem.csproj"
```

In the metarepo, `SCPSL_METAREPO` supplies all three paths.

Install `bin/Release/net48/SCP294.dll` in a plugin directory listed by `LabAPI/LabApi-<port>.yml`. On SR1 use `LabAPI/plugins/7777`; its loader excludes `plugins/global`. Remove another loaded `Qlz.dll` to avoid duplicate instances. A compatible HintServiceMeow is required. `BuffSystem.dll` is required once per server: drink timers and notices are drawn in its shared status panel. Restart the server process after replacing the DLL.

NVorbis and `jh.ogg` are embedded. A sibling `jh.ogg` or a configured absolute OGG Vorbis path overrides the default music. Jiahao uses native SpeakerToy/AudioTransmitter, follows its holder and attenuates over the configured radius. Decoding/caching runs in the background; native speaker operations run on the Unity thread. Each session destroys only its own source, and cancellation prevents delayed playback. See `lib/NVorbis.LICENSE.txt` for the decoder license.

## HUD and verification

The active custom drink is one row of [BuffSystem](../BuffSystem/README.md)'s right-side status panel, beside buffs, events and other sources: `巧乐兹（加速） [00:05]`, including backlash and explosion deadlines. A virtual 67 magazine adds a readout line under that row. Personal notices use BuffSystem's shared notice lane directly under the panel, so a newer notice from any source replaces the previous one. Custom held bottles show the Chinese name and joke at `item_hint_y` (790); switching, dropping and use clear it. Jiahao uses a separate global two-line notice, including spectators.

Existing local checks:

```powershell
dotnet run --project tests/LifeBottleQuota/LifeBottleQuota.csproj -c Release
dotnet run --project tests/BuffCommands/BuffCommands.csproj -c Release
dotnet run --project tests/HintLifecycle.csproj -c Release
dotnet run --project tests/WeaponAmmo67/WeaponAmmo67.csproj -c Release
dotnet run --project tests/AudioFollow/AudioFollow.csproj -c Release
```

The quota check compares every config default to YAML and enumerates the lottery, including disabled and invalid odds. Command checks cover permissions, targeting, native bottle aliases and rejection before mutation. Other checks use native interface contracts for HUD, ammunition/timelines and audio. Real input, networking, rendering and sound require the isolated offline client runner: `tests/balance-and-presentation.ps1` covers configurable placement/odds/strengths and native SCP-207 use; `tests/custom-model.ps1` covers the model, quota and cleanup.


Sunshine is the ninth member of the regular lottery, not an event-only pre-roll.
It uses optional reflection seams `TryGrantSunshine(Player)` and `IsDaybreakActive()`;
there is no ReinforcementsSystem compile-time dependency. With that plugin missing
or `daybreak.enabled: false`, a Sunshine selection gives a native SCP-207 bottle.
The existing force refusal, personal cooldown and one-bottle-per-life quota apply
before every selection and are recorded only after a successful grant. Sunshine's
use and BuffSystem timers are owned by ReinforcementsSystem, including after dusk.
