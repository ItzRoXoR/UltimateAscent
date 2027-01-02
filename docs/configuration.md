# Configuration

[Ultimate Ascent](../README.md) documentation.

The settings are in `BepInEx/config/UltimateAscent.cfg`. They can be changed in the main menu and at the airport only;
during a run they are locked (in ModConfig's menu their rows are greyed out then, with a note). Only the Brightness Boost
and the [keys](#keys) can be changed at any time.

| Section | Setting | Default | |
|---|---|---|---|
| Boarding Pass | Default Ascent | 0 | -1 = Tenderfoot, 0 = Peak (vanilla), 1–25 = that ascent (capped at your highest unlocked) |
| Boarding Pass | Wrap Around | true | The arrows wrap around |
| Boarding Pass | Boarding Pass Extras | true | The Blind Mode and Hot Mode boxes and the map picker on the boarding pass. Off: none of them shows, both modes stay off (your ticks are kept) and every climb is on today's map. Each player's own; in multiplayer the host's Blind Mode and Hot Mode count for everyone |
| Boarding Pass | Map Biomes | false | The map picker shows each map's biomes after its number, by their first letters: MAP 90 (STMC) is Shore, Tropics, Mesa and Caldera (R: Roots, A: Alpine, G: the Gloom). With the game in another language their names are written out above the picker instead (all but the Shore, where every map begins). Today's map shows its number only. Each player's own |
| Unlocks | Unlock All Ascents | false | All of 9–25 selectable |
| Unlocks | Highest Unlocked Ascent | 0 | Your progress beyond 8 (kept by the mod) |
| Ascents | Ascent 9 … Ascent 25 | true | Switches that ascent's own rule on or off; the other ascents keep theirs (ascent 25 with *Ascent 20* off plays without Bing Bong's rule). The host's switches apply to everyone |
| Items | New Items | true | The mod's new items spawn in regular runs on every ascent: the Climbing Chalk, the Lightweight Parasol (the Roots parasol), the Auto-Parachute, the Warp Compass, the Toxic Drink, the Vanilla Wafers (half of the Scout Cookies), the Cherry Lollipop (half of the Big Lollipops), the Torch in suitcases (half as often as the Lantern), the wild Wonderberry, Green Clusterberry and Weird Shroom, and the Stones and Sticks on the ground. Off: none of them spawns in regular runs; the regular Parasol spawns wherever the Lightweight Parasol would, the Scout Cookies and the Big Lollipop keep all their spawns, and Torches hang only in the Mesa's Tomb. Custom runs keep their own switches for the items on the Custom Run screen (the Cherry Lollipop and the Vanilla Wafers have their own there); the wild foods, Stones and Sticks (not on that screen) follow this switch there too. The host's switch applies to everyone |
| Items | Six-Slot Backpack | true | Single-player only, on every ascent: the Backpack holds six items, with four pouches on its sides and its own icon. Off: the game's four-slot Backpack, as in multiplayer. |
| Items | Six-Slot Backpack in Multiplayer | false | Multiplayer only, on every ascent: the Backpack by the crashed plane at the start of the beach is a Six-Slot Backpack (six items, four pouches, its own icon); every other backpack stays the game's. Scout's Generosity clones it only for 100 petrification, which is death. The host's switch counts |
| Ascents | Ascent 8 | true | The game's own ascent 8: from it the flares at the peak no longer call the helicopter and a climb is won only in the Nadir. Luggage holds no Flares then. Off: the flares call the helicopter again on every ascent from 8 (the Nadir can still be visited), and luggage holds Flares. The host's switch counts |
| Items | Open Glider by Key | true | The Glider opens only when you press **C** or the [key](#keys) you gave it (in the air, or before you step off): held but not opened it does nothing, you fall as with anything else in your hands. C again folds it, and so does landing. Off: it glides by itself whenever you are in the air, as in the game (it always does on a gamepad, which has no C). Each player's own |
| Items | Open Auto-Parachute by Key | false | The Auto-Parachute on your back opens only when you press **C** or the [key](#keys) you gave it in the air. While both have the same key and the Glider is in your hands, it opens the Glider instead. Off: it opens by itself to save you from a fall (it always does on a gamepad). Each player's own |
| Items | More Wild Food in Multiplayer | false | Only in a run that starts with more than one player in the lobby, on every ascent: every berry bush, palm, vine and mushroom patch grows half as much food again (beside the game's own). Decided as the run starts: players joining later do not bring it, players leaving do not end it; alone in your lobby, or solo, the game's amounts. The host's switch counts |
| Ascents | Hot Campfires | true | From ascent 17 anything cooked on a campfire, over lava or by an explosion is charred to ruin on the first cooking cycle. Off: cooking goes as in the game on every ascent; the rest of ascent 17 stays (lighting a campfire still takes off only 10 petrification). First in the [Ascents] list. The host's switch applies to everyone |
| Ascents | Cold Nights | true | The night's own cold (the game's rule from ascent 5; harsher from 18). Off: the night itself no longer makes you cold, on every ascent; cold from anything else (storms, snow, water, the Alpine) stays. Custom runs keep their own Cold Night setting, unless they pick an ascent. The host's switch applies to everyone |
| Ascents | Fast-Forward at Campfires | true | With everybody near a burning campfire, any player can [fast-forward time](campfires.md) there with **T** or the [key](#keys) they gave it, on every ascent and in custom runs. Off: time only passes by itself. The host's switch applies to everyone |
| Mobs | New Mobs | true | The mod's new creatures live in regular runs on every ascent: crabs on the beach, snakes in the Tropics and mountain goats in the Alps. Below ascent 17 all they do is half as strong (half the injury, poison and knockback, knocked down or paralysed half as long) and snakes chase a third slower. Off: none of them appears. Custom runs have a switch for each among the Custom Run screen's threats instead (on by default), and there they are half as strong unless the run picks ascent 17 or higher. The host's switch applies to everyone |
| Interface | Carry Players with X | true | An unconscious player is picked up onto your back, and put down again, with **X** or the [key](#keys) you gave it instead of E. E then gets at what is stuck in them (needles, ticks) without picking them up. Off: E does both, as in the game (it always does on a gamepad, which has no X). Each player's own |
| Keys | Open Glider | `<Keyboard>/c` | See [below](#keys). Each player's own, like the next three |
| Keys | Open Auto-Parachute | `<Keyboard>/c` | |
| Keys | Pick Up Player | `<Keyboard>/x` | |
| Keys | Fast-Forward Time | `<Keyboard>/t` | |
| Interface | Effect Icons | true | The icons above the stamina bar for the mod's new effects: the Climbing Chalk's chalked hand and a tree snake's paralysis drop (with its time left). Off: neither shows; the effects still work. Each player's own |
| Interface | Brightness Boost | 0 | Makes the dark parts of the picture brighter, for monitors that show the game too dark: 0 is the game's own picture, 100 the brightest. Black stays black and white stays white; the menus and the bars don't change. It is also a slider in the game's own settings, under Graphics, and can be changed during a run too. Each player's own |
| Performance | Smoother Game | true | More frames per second and fewer freezes. Rocks and plants are drawn in groups instead of one by one, sounds and creatures are got ready behind the loading screen, maps load faster, the next part of the mountain appears bit by bit behind the fog after a campfire, the game's memory is cleaned up while you stand still, and whatever nobody sees, hears or touches (a sleeping zombie, a chest far off, an item lying on the ground) takes next to no time. Nothing sounds or plays differently, and it looks the same but for one thing: a rock or plant that turns into a finer model as you come closer does so at once, where the game shows both for half a second. Off: all of it goes as in the game. Each player's own |
| Performance | Faster Loading | true | The game starts faster and its loading screens are shorter. On the PC it was tested on, with a dozen other mods: 25 seconds to the title instead of 41 (34 instead of 61 with True Final Ascent), 3.5 to the airport instead of 11, 10 to the island instead of 22. What comes next is read while the screen still closes, long sounds are unpacked in the background, the game connects while its logos are on, and the pauses in which nothing was loading are gone. It looks and sounds the same, only the plane flies in a little faster. Off: the game loads its own way. A change counts from the next start of the game. Each player's own |
| Performance | Skip Intro | false | The game starts without its opening logos: the title comes about six seconds sooner. (Without this, Space or Esc skips them each time.) Each player's own |
| Debug | Verbose Logging | false | Extra log lines |

## Keys

The mod's own keys are on the game's Controls page (in the pause menu, at the airport and during a climb), below the
game's: **Open Glider** (C), **Open Auto-Parachute** (C), **Pick Up Player** (X) and **Fast-Forward Time** (T, [at a
campfire](campfires.md)). They work like the game's: click one, then press any key or mouse button; the arrow beside it
puts it back, and so does Restore Defaults. The prompts on the screen show the key you chose (M4 and M5 are a mouse's
side buttons, back and forward). A key that another action has too is marked, except the Glider's and the
Auto-Parachute's, which share theirs until you part them. T, the game's key for the mouse's wheel too, isn't marked
either: at a burning campfire it is the one, anywhere else the other. One whose setting is off (*Open Auto-Parachute by
Key* is, by default) says so.

With a key of its own the Auto-Parachute can also be opened while you glide: the Glider folds then.

They can be changed in ModConfig's menu too, under Keys; its Clear button leaves an action without a key. On a gamepad there
are none: there the Glider and the Auto-Parachute open by themselves, and the interact button picks players up, as in the game.
