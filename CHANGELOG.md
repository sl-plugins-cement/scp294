# Changelog

## Unreleased

- Crush whoever stands where the machine appears, with the game's own crush death. The game used to push them through the wall behind it, where they stayed stuck. The check runs for ten seconds, so a zombie revived on that spot is crushed too. Players beside it, in front or on its roof live, and spawn protection and god mode still hold. The machine also no longer spawns on top of a player standing at its exact position.
- Warn on Meteor's held bottle, before drinking, that stopping or running out of time is fatal. The held and drinking texts now state the built-in limits instead of a wrong one second.
- Delay Compound V's backlash while spawn protection is active, then run it once in full. Its effects were previously refused by the game and lost.
- Keep drink 67 away from weapons without reserve ammo: the 3-X and its custom variants, such as the GOC one, keep their charges instead of being filled to 67 and cut to five on expiry.
- Collapse the 36 individual keyboard keycap `TextToy` canvases into 4 monospaced row `TextToy`s (`<mspace=22.46>`), cutting total `TextToy` canvases from 41 to 9 (-78%) with unchanged visual alignment.
- Stream the machine's 157 non-structural trim primitives (12 per 0.05 s tick) and 9 `TextToy` labels (1 per 0.05 s tick) after spawning the collision box, core shell panels and interaction target synchronously on frame 0 (~1.15 s total), and delay cabinet music and the spawn broadcast until streaming finishes. Cancels cleanly mid-stream if shattered or disposed. Cuts client `scp294-spawn` peak frame time from 102.5 ms to 50.5 ms and raises 1% low from 17.5 to 32.3 FPS on the full SR1 plugin stack.
- Keep gameplay in code and load only operational overrides from `config.yml`: placement, music, cooldown, automatic spawn, force bans, hint timing and the Jiahao music path. The nine drop chances, two branch chances, speed boosts, damage and slowness percentages and every duration are built in with unchanged values, so a deployed DLL carries each drink and its numbers together. Existing files are read in place and never rewritten; the removed keys are ignored. A missing file gets a blank template, and an unreadable one disables the plugin. `jiahao_abilities_duration` (0 skipped the ability loan) is no longer a setting.
- Add the public `QlzPlugin.ShatterCabinets()`, which ReinforcementsSystem's Strike Group II calls when it lands: the cabinet's music stops, its undrunk bottles are reclaimed from inventories and the floor, and it stays broken (or never spawns) for the rest of the round. Requires ReinforcementsSystem with Strike Group II; without it nothing changes.
- Anchor cabinet music inside the model's front panel with scale and rotation, raise its default volume to 1 and delay distance falloff until 2.5 metres.
- Add looping cabinet music, pre-encoded as 16 kb/s mono Opus, streamed only to listeners within its configurable hearing radius.
- Show the drink timer and 67 magazine as a row of BuffSystem's shared status panel, and send personal notices through its shared notice lane. BuffSystem is now required; `buff_hint_x`, `buff_hint_y` and `message_hint_y` are no longer read.

## 0.8.0

- Bar configured ReinforcementsSystem forces from the machine with a per-force refusal hint; Tau-9 is barred by default. Requires ReinforcementsSystem with `GetReinforcementForceId`; without it nobody is barred.

## 0.7.1

- Update the embedded Vorbis decoder to 0.10.4 and reuse compatible SecretLabNAudio decoders, preventing AutoEvent audio initialization failures when SCP294 loads first.

## 0.7.0

- Expose all eight drop probabilities, conditional branch probabilities and movement, damage and backlash percentages in configuration.
- Increase combined rare drink odds from 10% to 12%, with 78% normal SCP-207 and 10% Ahead.
- Replace ordinary coffee with a native SCP-207 bottle, preserving native use, healing, stacking and health drain; remove `coffee_duration`.
- Give native bottles through `scp294 buff give ... scp207`; retain coffee aliases and reject duration or branch overrides for this result.

## 0.6.0

- Make 90% of draws mild coffee or Ahead, with the strongest and joke drinks occupying the remaining 10%; Jiahao drops at 0.2% and retains its 10% success branch.
- Shorten rare effect durations, soften Ahead's speed and damage bonus, and make its weaker backlash expire after 30 seconds.
- Replace the oversized Surface SCP-207 pickup with a wiki-inspired coffee cabinet built from native static primitives and world text.
- Dispense through native hold-to-search on the front panel, preserving cancellation, inventory checks and one bottle per life.
- Seat the cabinet on the floor below its configured position; retain existing scale 10 as the default 2.2-metre cabinet.

## 0.5.4

- Require native ServerConfigs permission for machine and buff commands, including player senders with Remote Admin access.
- Restore Vodka's captured player scale before an accepted native role transition, including death.
- Correct SR1 installation guidance to use its loaded per-port plugin directory.
