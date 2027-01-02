# Threats at ascent 24

Every value below is from PEAK 3.0.0 (read from the game code and the game data) and from
Ultimate Ascent 1.7.5's rules. Status amounts use the stamina bar's scale: **100 = the whole bar**. A rule
marked *(17)* comes from that ascent; ascent 24 contains every ascent up to 24. Ultimate Ascent's
numbers are what lands on the bar, ascent 14's boost included; below ascent 14 the same rules land
them without that boost, so they are always lower there. Distances are the game's own units,
called metres here as in the mod; the game's altitude display counts one unit as 1.6 m.

## Rules that apply to every threat at 24

| Rule | Game | Ultimate Ascent at 24 |
|---|---|---|
| How a status is added | Amounts collect until they reach a 2.5-point step; whole steps go on the bar, **the rest is dropped** (a single 6 adds 5). | Same. Exact targets that are not whole steps (a spider's 12) carry the rest over to the next bite, so they average out exactly. |
| Passing out | When statuses fill more than 99% of the bar for **5 s** (the faint timer; it runs back at the same speed when the bar drops below 99%). | Same timer, but passing out is **instant death** *(24)*. A checkpoint flag still saves you, for **10 curse** *(15)*; it puts back exactly the statuses you had when you planted it, but leaves you the petrification you have if that is more *(15)* (the game puts back that too). |
| Fall damage | ×2 from ascent 1. | Fall damage also makes you **60 drowsy** *(12)*; with your 15 curse *(24)* that is 75, so a fall that hurts for **25 or more** (less with other statuses on the bar) fills it → **fatal** *(24)* unless you cure it within the faint timer. Fall damage drops all your items, backpack included *(13)*. |
| Status strength | — | Cold and drowsiness ×1.3, heat ×1.5, spores ×1.65, poison ×1.75 *(14)*, on everything. The exact numbers below are tuned so that they land as given, this boost included. |
| Explosions | Knockback, a knock-down and the explosion's own status. | Every explosion: status ×2, knockback ×3–4 (the Gloom ghost's ×1.5), knock-down ×3 *(17)*. Only a cooked Lantern's or Faerie Lantern's burst and the Gloom ghost's burst also bring **drowsiness up to passing out** → at 24 being knocked down by one of them kills. (Mines and the Gloom ghost land exact amounts instead of ×2; a Shroomberry's spore burst and a cooked Toxic Drink's are not treated as explosions.) |
| Cooking | Campfires (the portable stove too), lava and explosions cook items; cooking takes a food's poison away. | Campfires, lava and explosions char what they cook on the first cooking, for good, a backpack with everything in it: things are **ruined**, food and drink fill no hunger and poison **35** *(17; the config's Hot Campfires switch can turn this off)*; cooking no longer removes poison *(15)*. |
| Food and items | As listed per item. | Hunger from food ×0.5 (the bar moves in steps of 2.5: what falls between them is carried to your next food), extra stamina from food ×0.5, what status items cure ×0.6 *(15)*; what they cost you (a Napberry's sleep, a Scorchberry's heat) stays the game's, except the exact amounts in **Food** below *(14)*. |
| Touch hazards (anything that hurts on contact) | Own values. | Damage ×2, at least 2 cold *(17)*; urchins, thorny vines, spiked fences, lava streams, the Kiln's hot rocks and petrifying stones have exact values (below). Climbing ice rock ×2; petrifying stones petrify while you climb them. Status emitters that add a status (spore clouds, a campfire's heat) ×4. |
| Recovery | Statuses heal over time after a short pause. | Heat heals 2.6× slower in the Caldera/Kiln (0.5 a second), drowsiness 2.5× slower in the Gloom/Citadel (1 a second) *(16)*; injuries **worsen** by 2 per minute, drowsiness does not heal at night (there is no night from the Caldera and the Gloom on), poison/spores make you stumble, heat drains stamina, cold slows you *(22)*; poison does not heal for 10 s after a tick bite *(17)*. |
| Revives | Scout statues at the end of each part of the climb revive the dead (or hand out an artifact if nobody died); a revive adds 15 curse *(game ascent 7)* and takes 75 petrification off. | **No revive statues** *(19)*; every other revive (scout effigy, skeleton, the Nadir) adds **15 curse**, also the ones that give the game's no status, and **keeps petrification** *(19)*. |
| Curse | Every scout starts with 10 curse *(game ascent 7)*, so 90 of the bar is left for everything else. | **15 curse** at the start *(24)*, so 85 is left; every death curses all the others, the dead too (7.5 / 5 / 2.5 with ≤2 / ≤4 / more players); eating a scout costs 50 poison and 25 curse *(11)*. |

"Falloff" below is the game's explosion falloff: full strength at the centre, weaker outward, and
nothing below the minimum factor. "Knocked down" is ragdoll time.

## Beach

### Jellyfish
| | Game | Ultimate Ascent at 24 |
|---|---|---|
| Poison per sting | 5 | **20** |
| Knock-down | 2 s, launched (hip 1500 up, feet 200, head −300) | **10 s**, launched **3× higher** (hip 4500) |
| Cooldown | 3 s | 3 s |
| Fall damage after the launch | ×2 | ×2, and 60 drowsiness *(12)*: with the sting's 20 poison and your 15 curse → **fatal** *(24)* |

### Sea urchins
| | Game | Ultimate Ascent at 24 |
|---|---|---|
| Poison per touch | 10 | **40** |
| Repeat | at most once per second while touching | same |
| Knockback | 20 (100 while ragdolled) | **30** (150) |

### Crabs
| | Game | Ultimate Ascent at 24 |
|---|---|---|
| Where | none | the beach, **25** small red crabs (about a scorpion's size) spread along it from where the scouts wake up to its campfire, **seven in ten on the climb itself** (the cliff up to the campfire, spread all the way up it), the rest on the sand; never leaving the beach nor coming within **40 m** of a campfire, lit or not (a scout who is that near to one is left alone; a crab dropped there crawls off), not replaced once taken *(every ascent; below 17 half as strong)* |
| Getting about | — | crawl around the beach at **1 m/s** from spot to spot, resting a moment at each, scuttling sideways; a scout within **2 m** is chased at the same 1 m/s (a scout walks 2.5 m/s and sprints 5.2 m/s), one at random if more are that near, for at least **6 s**, then for as long as they stay within 2 m; a scout who is down (knocked down, out, waking up on the beach) is left alone, and for their first **5 s** back on their feet *(17)* |
| Pinch | — | facing the scout, the big claw rises and opens for 1 s, then snaps shut (the scorpion's glint and sparks), and 0.15 s after the snap, within 1.5 m, it lands: **10 injury**, and whatever you hold falls out of your hands; again after 2 s *(17)* |
| Picked up | — | like a scorpion, into your hands only (put away, it is dropped): held, it pinches you (10 injury) and falls out of your hands *(17)* |
| Kicked | — | with Helping Hand set to Kick: anywhere in front of you within the kick's reach, it flies off **2–9 m**, tumbling, and gets back on its legs **2.5 s** after it lands; a pinch it was winding up is broken off |
| Eating one | — | only once cooked, as a cooked crab leg (darker than the live crab; it goes in a pocket or a backpack, like any food): 10 hunger and 10 extra stamina, 5 and 5 *(15)*; every way to cook it burns it *(17)*, and burnt it can still be eaten: no hunger or stamina, **35 poison** (the game's 20 for burnt food, with ascent 14's boost) |
| Sounds | — | a scuttle while it moves; its claw clicks only when it tries to pinch, once, whether it gets you or misses *(17)* |

## Tropics

### Ticks
| | Game | Ultimate Ascent at 24 |
|---|---|---|
| Where | Tick spots on jungle weeds and monsteras, only in the Tropics (930–1,160 per Tropics map) | Same; tick spots anywhere else are removed |
| Spots with a tick | **1%** (≈10 per map) | **35%** (≈330–400 per map) |
| Ticks at once | 1, always on the right knee | **up to 5**, latching on where they touch you (like cacti), never on top of each other |
| Size | grows from nothing to full size over 5 min | **0.6 at once, 3× full size after 60 s** |
| Bite | every 29 s: 5 poison | **every 0.5 s: 2.5 poison** = 5 poison/s per tick, 25/s with five |
| Stops biting | after 10 bites if your poison is at least 50 | **never**: it bites until you pull it off |
| No poison healing | each bite adds a 30 s "no poison healing" effect that **the game never uses** | your poison does not heal for **10 s** after each bite |
| Removal | press the key on it (it lands in your hand), the crosshair within 2° of its middle (17° alone in the run) | **hold the key for 2 s**, like for a thorn: each time it comes off with a **50%** chance, if not you let go and hold it again; it goes on biting meanwhile *(17)*; the crosshair **within 30 cm** of it (45 cm on yourself; about 50 cm for a fully grown one), or simply looking down for one on yourself *(every ascent)*; eating it restores **no hunger** *(15)*, and eaten raw it poisons for **5** *(15)*; any cooking chars it *(17)*: **35 poison** |

### Bees
| | Game | Ultimate Ascent at 24 |
|---|---|---|
| Swarms | one per beehive | the same, plus **ambushes**: as every day and every night begins, each scout has a **50%** chance of one at a moment of their own within it (at random, at least 30 s from anyone else's, so never two at once), if they are in the Tropics then, and never more than one a day (ambushed in the day's first roll, no second roll that day), and none once the Tropics' campfire is lit (also by that fire; a swarm still out then disperses); the swarm appears 5 m away (where there is no room, 4 m above the scout's head, or under a ceiling lower than that), hovers there for **2 s**, buzzing loudly, then turns angry, chases that scout (see below) and disperses after 30 s in all without anyone to chase; and **20 swarms without hives** hover over the peak's grassy hill (8 m apart), calm until a scout comes near, then angry like an ambush swarm, dispersing once they have lost you *(17)* |
| Poison | calm 3/s, angry 6/s, +5 when you enter the swarm (1 s cooldown) | **calm 8/s, angry 12/s**; +7.5 on entering (the game's 5 × 1.75 *(14)*) |
| Sting radius | 1.3 m; stops once your bar is full | **2 m**; same |
| Aggro / lose interest | attack within 5 m (7 m angry); give up beyond 6 m (7 m angry); never more than 20 m from the hive | calm ones attack within **6 m** and give up beyond **7 m** *(every ascent)*, angry ones as in the game; but a swarm chases up to **120 m** from its hive. An ambush swarm goes for nobody in its first 2 s; after that it loses you only once you are more than **50 m** from where it appeared and more than **12 m** from the bees (8 m once calm; not in the chase's first 12 s), or pass out |
| Anger | 8 s after the hive is grabbed, 12 s after it is destroyed | **50 s** (hive grabbed, hive destroyed, or an ambush swarm setting off) |
| Fending off | — | a **lit Torch in your hands**: no bee comes closer to you than **5 m**, and nobody within 4 m of you is stung; they still notice and follow you, wait at that distance and attack once the Torch is out or put away *(every ascent)* |

## Tropics and Roots

### Snakes (Tropics)
| | Game | Ultimate Ascent at 24 |
|---|---|---|
| Where | none | the Tropics, whatever the map *(every ascent; below 17 half as strong and chasing a third slower)*: **25 ground snakes**, **eight in ten of them on the mountain** (one in each twentieth of its height), the rest on the way to it, 25 m or more apart where there is room, each where a scout can stand, under the open sky, on the ground or a rock of the cliff (never a tree or its crown), by plants (a bush, weed, monstera, ivy, palm or small tree within 6 m) or among the game's grass blades where there are any, and **9 tree snakes** in the giant trees; they never leave the Tropics nor come within **40 m** of a campfire, lit or not (a snake stops at that edge, goes round a campfire on its way, and gives up a scout who goes beyond it) |
| Tree snake (about 3.6 m, 28 cm thick) | — | sleeps curled up in a ball on a branch; when a scout comes within **8 m** it hisses for **2 s** without moving (on its way home too), then uncoils (0.8 s), strikes and chases at **3.2 m/s**; once the scout is **15 m** away it climbs back up its tree, winding round the trunk; a bite: **30 injury**, then for **2 minutes** a **4 s** collapse every **15–30 s** (the first 5–15 s after the bite; another bite starts the 2 minutes over, it does not stack); a poison drop above the stamina bar drains over those 2 minutes, and a First Aid Kit, Cure-All, Blowgun dart, Napberry, Medicinal Root or Remedy Fungus cloud ends it *(17)* |
| Ground snake (about 1.4 m, 11 cm thick) | — | never sleeps, slithers around within **40 m** of its spot (and 10 m above or below it) at **0.5 m/s**, up and down the cliffs too, winding along the rock (at most **1.5 m/s** there; it strikes only once off the rock, and a hit knocks it off); chases a scout it sees within **10 m** at **3.4 m/s**, up to 15 m (a scout walks 2.5 m/s and sprints 5.2 m/s); a bite: **10 injury**, then **40 poison over 10 s**, which a First Aid Kit, Antidote, Cure-All, Medicinal Root, Remedy Fungus cloud or lit Faerie Lantern stops *(17)* |
| Attack | — | once it goes for a scout it keeps after them for at least **10 s**, however far they run (only then does 15 m make it give up; on a way round to them, 15 m from where it set off); a scout it cannot crawl straight at (up a tree, on a vine, on a ledge) it gets to by a way over rock, trunks, branches and vines, across gaps shorter than itself, if there is one within 30 m of them, else it slithers round beneath them; its hunt over, it drops back down; from 2.5 m it rears up (0.3 s) and jumps at the scout's legs, mouth open (bites within 1.5 m); then for **3 s** it slithers round the scout 3.5 m out, then goes for another scout within its noticing range if there is one, or the same scout again *(17)* |
| Fending off | — | cannot be picked up; a Stick (4 s), a Torch (2 s), a Stone thrown at 10 m/s or more (2 s) or a kick (1 s, with Helping Hand set to Kick; anywhere in front of you, right at your feet too) knocks it back 1.5 m, and it curls up for that long; then it goes for the scout who stunned it (the first, if more did), when within its noticing range *(17)* |

### Waterfalls
| | Game | Ultimate Ascent at 24 |
|---|---|---|
| Falling water | hitboxes 6 m across and 9 m long, one after another down each stream; while any part of you is in one: knocked down again every physics tick, each part of you shoved away from the hitbox's anchor (the harder the further) and braked to 80% speed every tick, so you are held fast or flung | knocked down when it hits you (0.5 s), and meanwhile washed out of it at **6 m/s**, sideways where there is room (and down it at 2 m/s), else down the stream, pushed only as hard as that takes; still in it when you get up, knocked down again *(every ascent)* |
| Splash at the foot | about 11 m wide and tall: stepping anywhere into it knocks you down for 0.5 s and throws you 500 sideways (0.7-1.3×) | only within **3 m** of where the water lands, thrown **250** sideways *(every ascent)* |

### Exploding mushrooms (poison mines, bombs, spore mines)
Each mushroom bursts once, when a scout touches it or an item hits it at 5 m/s or more (100%). In the game those
in the Roots' caves never do; here they do too *(every ascent)*. What the wind blows into one (something dropped, a
Spruce Branch lying about) does not set it off *(every ascent)*; what a scout throws does, in the wind too.
The burst weakens with distance and does nothing below 20% strength. Poison and spore mines then
leave a cloud that bursts again every 0.5 s for 11 s, with the same falloff.

| | Game | Ultimate Ascent at 24 |
|---|---|---|
| **Poison mines**: Tropics only (`Jungle_SporeMushroom`, ≈100 per map) | 20 poison × falloff within 9.6 m (half strength at 7.5 m), no knockback; then 2.5 × falloff every 0.5 s for 11 s | **up to 50 poison**; then **up to 5 every 0.5 s** (10/s at the centre) for 11 s |
| **Bombs**: Tropics (≈100 per map) and Roots (≈125–200 per map, caves included) (`Jungle_SporeMushroomExplo`) | no status; knockback 1300 × falloff, knocked down 1 s × falloff, within 4.8 m (strength falls off linearly over 6 m) | knockback ×3–4, knocked down 3 s *(17)* |
| **Spore mines**: Roots only (`Forest_SporeFungus`, ≈220–250 per map, caves included) | 20 spores × falloff within 9.6 m; then 2.5 × falloff every 0.5 s for 11 s | **up to 45 spores**; then **up to 5 every 0.5 s** for 11 s |

## Roots

### Spore clouds
| | Game | Ultimate Ascent at 24 |
|---|---|---|
| Spores | 2.25/s within 11 m (only the nearest cloud counts), with a warning; ≈1.7/s on the bar after the 2.5-point steps | emitters ×4 *(17)*, spores ×1.65 *(14)* → ≈15/s nominal, **≈10/s** on the bar |
| Wind | paused while the Roots wind blows (+2 s) | same |

### Spiders
| | Game | Ultimate Ascent at 24 |
|---|---|---|
| Trigger | drop on you when you pass under them (up to 50 m below, 2 m wide) | same |
| Grab | Web +25 on the bar, knocked down 1 s, pulled up | **Web +40**, knocked down **1.5 s** |
| Poison | 5 every 0.8 s, starting 2 s after the grab | **12 every 0.8 s** (on the bar 10, 12.5, 12.5, 12.5, 12.5, …: 12 on average, 15/s) |
| Escape | each jump −5 web (5 jumps), only while you have stamina (each jump costs 5%, 7% from the game's ascent 6, and it does not come back while you keep jumping); a jump at most every 0.4 s, earlier presses lost; a teammate frees you | 8 jumps, **without stamina**, an early press counts as soon as the next jump can *(9)*; a teammate; or a **rescue grapple** that catches you pulls you out of the web |

### Mushroom zombies
| | Game | Ultimate Ascent at 24 |
|---|---|---|
| Spawn | each zombie spot keeps its zombie with 33%; **1 zombie** awake on the map at a time | **up to 12** at a time |
| Waking / chasing | wakes when you look at it within 20 m; takes 2 s to get up and looks about for 2 s before it chases; sprints after 3 s within 10 m; lunges within 4 m | wakes from **30 m**, chases **as soon as it is up** and **runs** all the way, as when it lunges |
| Climbing | walls only, hand over hand as fast as a scout (1.1 m/s); bites only from the ground | **ropes, vines and chains** too, up and down 10% faster than a scout (not the rescue helicopter's rope), to a scout who hangs there or up to where they stand; **walls at 2.1 m/s**: it lets go 0.2 s after each grab and grabs higher up, and gets over the edge with a hop; **bites while it climbs** (and coming off a climb, before it is on its feet), once within about 2 m: the usual bite, and both let go and fall. (A scout who turned into a zombie climbs the same way) |
| Bite | 10 injury, 10 spores + 0.5/s for 60 s (30), stunned 3 s | spores ×1.65 (bite 15 on the bar, then ≈0.8/s), stunned **4 s** |
| Missed jump | it falls down and lies there for 3 s, then stands about for 5 s | the same, and as it hits the ground it **bursts**, every time *(17)*, just like the Roots' Shroomberry that does: a cloud of spores that hurts nobody, but **throws back and knocks down** every scout within 10 m, for up to 4 s (less the further off). Other zombies stay on their feet. The zombies at the peak don't burst |
| Lifetime | 120 s after it appeared, its next fall or lunge kills it | after **300 s** |
| Ritual Dagger | can't be used on a zombie | stabbed in the back (as a teammate must be), a zombie dies after **8** stabs *(15)* (5 below 15, on every ascent) and leaves a skeleton; nobody gets anything, and the dagger is kept |
| At the peak | none | **15 zombies dressed as scouts**, all on level ground with room round it: seven at the top of the peak, the highest first (within 30 m of the summit with the flares, up to 30 m below it, 4 m apart or closer, not on the flare boxes), **three by the statue the gems go in** (the nearest it, 4 m apart) and **five on the ledges of the rocks around the peak** (off its top, 6 m apart), each appearing asleep as a scout comes near, with the same rules (woken from 30 m, 300 s), but without the burst after a missed jump *(17)*; **a scout within 10 m of the statue the gems go in wakes them all**, and all go for the scouts, whether they see one or not (one already after a scout stays after them); one the game took away with nobody near comes back, a dead one or one that fell off the mountain does not |

### Beetles (root bugs)
| | Game | Ultimate Ascent at 24 |
|---|---|---|
| Where | on the Roots walls | same |
| Attack | notices you within 14 m, bonks within 1.7 m after a 0.75 s wind-up, then rests 6 s; after a bonk every beetle leaves that scout alone for 4–6 s | same |
| Bonk | push 125 forward and 225 up (full strength within 0.4 m of the hit, fading out at 4 m), knocked down 1 s, no damage | push **1,250** forward (225 up), fading out at **6 m**, knocked down **10 s**, **10 injury** *(17)* |
| Fall damage after the throw | ×2 | ×2, and 60 drowsiness *(12)*: with the bonk's 10 injury and your 15 curse, a fall that hurts for 15 or more → **fatal** *(24)* |

### Bouncy mushrooms
| | Game | Ultimate Ascent at 24 |
|---|---|---|
| Where | the flat tops of the Roots' mushroom trees: red ones, and purple (spore) ones | same |
| Bounce | the farther you fall onto one, the higher it throws you (up to 7.5×); a bounce never causes fall damage; an open parasol stops the boost | same |
| Stamina per bounce | +10 | **+5** (red), **+2.5** (purple) *(17)* |
| Purple ones | 5 spores per touch, at most once a second per mushroom | ×2 *(17)*, ×1.65 *(14)* → **15 spores per touch** |

### Shroomberries (the Roots' mushrooms to eat)
Each of the five colours gets one random effect per run (at least one good and one bad colour) and a random
amount of extra stamina; most effects start 3 s after eating.

| | Game | Ultimate Ascent at 24 |
|---|---|---|
| Eating one | 10 hunger, 5 spores, the colour's extra stamina and effect | **5 hunger** *(15)*, **15 spores** *(14)*; the extra stamina and the pick of effects are the game's |
| Good: infinite stamina | 4 s | same |
| Good: faster | walking +50%, climbing +150% for 5 s | walking +50%, climbing **+70%** (ascent 15's energy-drink rule) |
| Good: low gravity | 15 s | **8 s** *(15)* |
| Good: invincible | 10 s | **5 s**, blocking only 75% *(15)* |
| Good: healing | 15 hunger, 15 injury and 15 poison, and poison effects stop | **7.5** each *(15)*; poison effects stop |
| Bad: spores | +25 | **+30** *(15)* |
| Bad: blind | 60 s | **120 s** *(15)* |
| Bad: knocked down | 8 s | **12 s** *(15)* |
| Bad: numb | 60 s | **120 s** *(15)* |
| Bad: spore burst | the other scouts within 4.8 m are thrown back (1,300 × falloff) and knocked down 1 s × falloff; the eater only floats up | within **10 m**, knocked down **4 s** × falloff *(15)*; not an explosion, so no knock-out at 17 |

### Wind debris (the Roots wind)
While a wind storm blows on you, it brings debris at you from 25–35 m upwind: nothing in the gust's first 1.5 s
(the far needles neither), then each kind spread evenly over the rest of it, to its last moment. Each piece flies in along the wind. 65% of the needles (outside the Roots 75%) and half the sticks,
branches and rocks fly past you (2–8 m overhead, or 1.5–8 m off to a side); the rest fly at you, each at its own
point over your silhouette as the wind sees it, where you stand as it sets off (the needles over the whole of you
and a little past your edge, so they stick in all over and a few graze by). You can see it coming and step aside; a
stick, branch or rock whooshes as it comes near. Anything solid stops it (the land, rocks, trees, props), and nothing
sets off from inside a rock or a hill or comes at you through a wall, however far upwind; an item you hold shields you (the needles stick in it, sticks, branches and
rocks bounce off it and fall; a worn backpack is no shield); shelter from the wind (a roof, or a hill, rock or wall upwind) keeps all of it
off. What lands lies a moment and fades. Each player's game makes the debris round its own scout, within 35 m;
farther out only flying needles show. Watching another scout (as a ghost or knocked out) you see the debris round them. A scout who stands still in the open through a whole gust takes needle after
needle and is knocked down again and again. The needles are 24 cm long and 1.5 cm thick, thick as a cactus needle.

| | Game | Ultimate Ascent at 24 |
|---|---|---|
| Spruce needles (**200–250** a gust, 35% at you) | — | stick in like a cactus needle (a thorn, with its sound), only by the tip *(18)* |
| Sticks (**7–10** a gust) and Spruce Branches (**13–17** a gust), half at you | — | knock you down for **4 s**, as a stick's swing does, no injury *(18)* |
| Rocks (**4–6** a gust), half at you | — | hit like a thrown Stone that shatters on you: down **2 s**, **20 injury**, the rock smash *(18)* |
| Outside the Roots | — | ascent 25's wind storms carry needles only, **25%** of them at you *(18, 25)* |

## Alpine

### Mountain goats
| | Game | Ultimate Ascent at 24 |
|---|---|---|
| Where | none | the Alps, up to **15**, alone or in pairs, along the whole way up (from where the Alps begin to the top of their climb), **seven in ten on the mountain itself**, spread evenly from its foot to its top, under the open sky, the rest on the snowfield *(every ascent; below 17 half as strong)* |
| Getting about | — | graze, look about and roam within **150 m** of their spot, on the move most of the time (**2–5 s** of grazing where they stop, and half the time they walk straight on), keeping about the way they go from one walk to the next (within **40°** of it; turning aside at a wall, a drop they cannot take or a scout in their way), up and down the cliffs (a ledge above or below, the foot of the cliff), never leaving the Alps nor coming within **40 m** of a campfire, lit or not (a goat stops at that edge, and does not charge a scout beyond it); walk slopes up to **80°** (climbing, the whole body along the cliff, the hooves on the rock) and leap from foothold to foothold, up to **3.5 m** up, **6 m** down and **8 m** forward, across gaps (the Roots' beetles crawl on surfaces up to 70°, but never leap); solid: scouts bump into them *(17)* |
| Charge | — | a scout within **20 m** and in sight: the goat decides at once, then every **20 s** while one is; three times in four it goes on grazing, the fourth it bleats, lowers its head and paws the ground for **1 s**, then charges at **7 m/s** (a scout walks 2.5 m/s and sprints 5.2 m/s), turning after the scout, but straight on in its last **5 m**: step aside then and it misses, skids on and shakes its head; it never runs off an edge, and gives up after 4 s or 30 m *(17)* |
| Ram | — | knocked down **2 s**, thrown **6–8 m** along the charge, **20 injury** *(17)* |
| Sounds | — | a bleat every 25–70 s (while a scout is within 60 m) and always right before a charge; hooves while they move; a ram lands with the Roots' beetles' hit, heavier and louder *(17)* |

### Geysers
| | Game | Ultimate Ascent at 24 |
|---|---|---|
| Trigger | **33%** chance each time someone steps on it | **80%** |
| Burst (within 4 m) | heat 30 × falloff (at least 30% strength), knockback 1500 × falloff, knocked down 1 s × falloff | heat ×2 ×1.5 → **up to 90**, knockback ×3–4, knocked down 3 s *(17)* |
| Warm spot | −5 cold/s within 3 m | −5 cold/s within **2 m** *(17)* |

### Ice rocks
| | Game | Ultimate Ascent at 24 |
|---|---|---|
| Touching (standing on one, bumping into one) | 1 cold per touch, at most once every 0.7 s; on the bar that is 2.5 every third touch (≈1.2/s) | 2 *(17)* × 1.3 *(14)* → **2.5 per touch** (≈3.6/s) |
| Climbing one | 1 cold every 0.3 s; on the bar 2.5 every 0.9 s (≈2.8/s) | 2 *(17)* × 1.3 *(14)* → **2.5 every 0.3 s** (≈8.3/s) |
| Time to a full bar | from the starting 10 curse: ≈32 s of climbing, ≈75 s standing on one | from the starting 15 curse: **≈10 s of climbing**, ≈24 s standing on one; 5 s later you pass out, which is **death** *(24)* |
| What cold does | fills the bar like any status | also slows walking and climbing, up to 35% slower at a full cold bar *(22)* |

### Napberry bushes (sleepy berries)
| | Game | Ultimate Ascent at 24 |
|---|---|---|
| Where | ≈6 bushes per Alpine map | same |
| Hypnosis | while the berry on the bush is on your screen within 12 m and you are awake, it pulses twice every 3 s: 5 drowsiness per pulse at 12 m, up to 10 from 2 m or closer when you look straight at it | pulses **once a second**; 5 at 12 m, **12.5** up close (×1.3 *(14)*, which the 2.5-point steps drop at range) |
| Time to a full bar | from the starting 10 curse: ≈13 s up close, ≈26 s at 12 m; after the 5 s faint timer you fall asleep | from the starting 15 curse: **≈7 s up close**, ≈17 s at 12 m; 5 s later you pass out, which is **death** *(24)* |
| Stopping it | pick the berry, look away or move beyond 12 m | same |
| The berry as an item | can only be fed to another scout: clears all their statuses except curse, weight and crab, then +100 drowsiness, so they sleep it off | clears at most 50 of each status *(15)*, then **+200 drowsiness** *(14)*: that fills the bar on its own, so they pass out, which is **death** *(24)* |

### Flash plants (blue flowers)
| | Game | Ultimate Ascent at 24 |
|---|---|---|
| Where | ≈60 per Alpine map | same |
| Trigger | bursts once when a scout walks into it (100%); blinds everyone in range, not only the one who touched it | same |
| Flash (within 3.9 m) | blind for 45 s × falloff: 45 s up close, ≈37 s at 2 m, ≈30 s at 3 m, 13.5 s at the edge; no damage, knockback or knock-down; a second flash restarts the timer | blind for **180 s** × falloff: 180 s up close, ≈146 s at 2 m, ≈119 s at 3 m, 54 s at the edge |

## Mesa

### Cacti
| | Game | Ultimate Ascent at 24 |
|---|---|---|
| Cactus | sticks an arm or leg (not head/torso) for up to 4 s, **1 thorn** = 5 on the bar | sticks **any body part**, **2 thorns** = 10 |
| Thorns | pop out after 30 s solo / 120 s in multiplayer, or pull them out | thorns **in the face** pop out as in the game; thorns **on the body never pop out**, solo too: pull them out *(17)* |
| Cactus ball | +20 on the bar while one is stuck to you or in your hand | **+40**, held too; thrown **1.5× weaker** *(15)* |

### Scorpions
| | Game | Ultimate Ascent at 24 |
|---|---|---|
| Speed | 0.8 m/s, looking around and after you | **2.5 m/s**, as fast as you walk *(17)* |
| At an edge | runs over it | stops and turns back while it is only looking around *(17)*; after you it runs over it, as in the game |
| Goes for you | within 7 m, if nothing hides you | within **10 m**, if nothing hides you *(17)* |
| Gives up | as it looks again, at the earliest after 5 s: you are more than 7 m away or out of its sight | once you are more than **15 m** away, seen or not, at the earliest after **10 s** *(17)*. As in the game it leaves you alone while a sting's poison is at work, and a teammate closer to it draws it away |
| Sting | within 1.5 m, every 3 s (a 2 s rest, then a 1 s wind-up), knockback 500 | within **1.7 m**, **every second** (the wind-up only) |
| Poison | 2.5, then poison over **15 s** adding enough to fill your bar (at least 50) | over **7.5 s** *(17)*, ×1.75 *(14)* → **bar full ≈4 s after a sting** → dead ≈9 s after it unless cured; more stings stack |
| Eating one | only once cooked: 20 hunger and 10 extra stamina, no poison | 10 hunger and 5 stamina *(15)*, **15 poison** *(15)*; but every way to cook it (campfire, portable stove, lava, explosion) chars it *(17)*, so at 24 eating a scorpion only poisons: **50** |

### Dynamite
| | Game | Ultimate Ascent at 24 |
|---|---|---|
| Where | Mesa mineshafts; also an item (Legendary rarity) | same |
| Fuse | lights when you come within 5 m; 5 s | lights within **6 m**; **3 s** |
| In your hand when it blows | +25 injury | **+100** |
| Explosion (within 12 m, line of sight) | injury 30 × falloff, knockback 1600 × falloff, knocked down 1 s × falloff | injury ×2 (**up to 60**), knockback ×3–4, knocked down 3 s *(17)* |

### Tumbleweeds
| | Game | Ultimate Ascent at 24 |
|---|---|---|
| Where | spawners across the Mesa each send one every 5–30 s (mostly 20–30 s); a tumbleweed is about 2.7 m across and shrinks away after 15 s | same |
| Rolling | toward the nearest scout inside its cone (50–180° around one fixed direction, mostly about 50°), otherwise straight on; rolling force 5–10, random per tumbleweed | rolling force **×1.15**; the cone **10–240°** (mostly about 10°; from 180° every direction) *(17)* |
| Hit | power = speed × 0.05 (less while it shrinks), at most 1; from 0.2 power (4 m/s): knocked down 2 s × power, pushed 1000 × power, **1 thorn** (5 on the bar), 2 above 0.6 power; each scout at most once a second per tumbleweed | power **×1.5** (from 2.7 m/s, full power at 13.3 m/s, 3 thorns from 8 m/s) *(17)*: knocked down up to 2 s, **2 thorns**, 3 above 0.6 power; thorns on the body never pop out by themselves (in the face: the game's times) *(17)*; a push into a fall → fall damage → 60 drowsiness *(12)*: with 2 thorns (10) and your 15 curse, a fall that hurts for 15 or more → **fatal** *(24)* |

## Caldera

### Burning rocks (eruptions)
| | Game | Ultimate Ascent at 24 |
|---|---|---|
| Frequency | while a scout is in the Caldera: every −5 to 15 s (a negative roll erupts again at once), anywhere ±155 × ±140 m | every −5 to 12 s, on the ground or the lava's surface where they land *(17)* (the game puts them all at 780 m, the lava's lowest level, so their heat never reached the ground around them) |
| The last stretch (the Caldera's statue → the campfire that opens the Kiln) | only the Caldera's eruptions above | **every 2–6 s** while a scout is on it, landing all over it, each away from the last few *(17)*; none within **20 m** of that campfire or the statue (the Caldera's other eruptions keep off too) |
| Each eruption | burns 35 s; heat zones on the column at 0, 15 and 27 m up, each a pair: a mild one (1/s) that grows to 15 m over the first 7 s and stays, and a strong one (15/s) that only grows to 15 m from about 20 s, holds 23–28 s and shrinks away by 31 s | each zone ×4 *(17)*, ×1.5 *(14)*, measured 4 m from the column: nothing for the first 3 s, then **6 heat/s** for each mild zone reaching you (usually 1–2) until about 21 s, then at its height (the strong zones: the ground one within 15 m, the one 15 m up within about 5 m of the column) **20 heat/s** however many reach you *(17)*, from about 21 to 30 s |

At ascent 25 these eruptions break out everywhere else too (but for the Kiln and the Nadir), inside the Citadel's tower as
well, one to six at a time and three quarters as hard, with cold instead of heat at night; see [the ascents](ascents.md).

### Condors
| | Game | Ultimate Ascent at 24 |
|---|---|---|
| Speed | circle their nest, dive at a scout below and carry them off towards the nest for up to 5 s | **1.35× as fast**: circling, diving, carrying and flying back *(17)* |

### Lava (the lava river) and lava flows
| | Game | Ultimate Ascent at 24 |
|---|---|---|
| Heat above the river | up to 1.2 every 0.1 s at the surface, fading over 10 m (≈8/s on the bar), through any rock and however high above it you hang | ×1.5 *(14)* (≈12/s); rock below you keeps it off once you are off that rock: less when your chest is **2 m** above it, none from **3 m** on *(every ascent)*. On the rock, climbing it and over open lava as in the game |
| Touching the river | 25 injury + 25 heat (at most 1/s), pushed up | **100 injury and 200 heat** → bar full at once → **fatal** *(24)* |
| River height | rises and falls 6.3 m (779 → 785.3) every 72 s: low for about 30 s, rising for about 20 s, about 10 s at the top, falling for about 13 s | **rises and falls 14 m (779 → 793) every 61 s** *(18)*: low for about 21 s, rising for about 16 s, about 16 s near the top, falling for about 9 s; above the game's highest level for 28 s of each cycle; the same for everyone |
| Lava flows (streams) | 20 injury + 50 heat per touch (1/s), knockback 1000 | **50 injury + 100 heat** → bar full → **fatal** |
| Lava pillars | knockback 1000 + 10 heat (cliffs 5) | heat ×1.5 |

## Kiln

| | Game | Ultimate Ascent at 24 |
|---|---|---|
| Rising lava | starts after 180 s, reaches the top in 1,200 s | starts after **40 s**, rises in **600 s** *(9)* |
| Heat above the rising lava | up to 1.5 every 0.25 s, fading over 10 m (≈5/s on the bar) | ×1.5 *(14)*, lost to the 2.5-point steps (still ≈5/s); none high above a rock, as over the Caldera's river *(every ascent)* |
| Touching the lava | 25 injury + 25 heat (at most 1/s), pushed up | **100 injury and 200 heat** → **fatal** *(24)* |
| Hot rocks (25 magma rocks and 5 hot bridges, only here) | 2.5 heat per touch (every 0.75 s); 1/s within 11 m of a magma rock's middle, about 5 m from its face (the bridges have no heat round them); climbing them does nothing extra | **2.5/s** within that reach, **5/s** standing on one, **7.5/s** climbing one *(17)*: that is all, not on top of each other; two rocks close together heat twice, as in the game |
| Heat recovery | 1.3 a second, after 8 s | **0.5 a second** *(16)* |
| Hot ash | — | once a minute once the lava rises: 5 s of rumbling as the air thickens (you see clearly for 10 m, and nothing but the lava's glow from 20 m on), then **3 heat a second** for 10 s (**30** in all) *(18)*, everywhere in the Kiln below its top (where the lava stops rising: it shows there but does not burn); within **4 m of a petrifying stone** it neither shows nor burns |
| Eruptions | none | **once a minute** a column of fire (the Caldera's eruption: heat ×4 ×1.5, the bar fills on the first tick) breaks out 18–32 m from one of the scouts *(17)*, taking turns with the hot ash, never with it, at most 10 s apart: 5.5–9.5 s after the ash has burned out, burning 30 s |

### Petrifying stones (crystals and petrified rock, in the Kiln and elsewhere)
| | Game | Ultimate Ascent at 24 |
|---|---|---|
| Touching | +2 petrify points (of 100) per second | **+4** per second |
| Climbing | nothing extra: the stones' climbing effect is switched off in the game data, only touching counts | **+8** per second while you climb one |
| At 100 | you turn to stone (after the 5 s faint timer) | same; a revive no longer cures it, and there are no revive statues *(19)* |
| Healing | lighting a campfire removes 20; a revive removes 75 | lighting a campfire removes **10** *(16)*; revives remove **nothing** *(19)* |

## Gloom

### The big ghost
| | Game | Ultimate Ascent at 24 |
|---|---|---|
| Spawn | every 60–180 s (counted while no ghost is out) near a scout who is alone (nobody within 15 m), 30 m ahead (±10) | **45 s** after the last one has gone, for the leading scout **alone or in a group** |
| Attack | rolls toward the nearest scout; arms within 7 m of its middle (about 3.5 m from its body), then stops chasing and explodes 2.1 s later (everyone over 9.1 m away within 1.5 s stops it, and the countdown starts over); lives 30 s | explodes **1.5 s** after arming (no way back after **0.9 s**); lives **50 s** |
| Defence | lit bell towers (11 m) repel it and burn it (3 s); a lit Faerie Lantern or Candle (7 m) the same; the Lantern and the Torch do nothing | lit bell towers, Faerie Lanterns, Candles and burning Portable Stoves (7 m) push it back until it is out of blast range of the scouts they protect (their reach + 10 m), and **do not burn it**; it cannot arm while pushed. A **burning Torch** in a scout's hands does the same within 4.5 m of it *(9)* |
| Explosion | within 10 m: **blind 20 s**, cold 35, knockback 1600 (tilted up), knocked down 4 s, landing damage capped at 7.5 for 8 s | within **9 m** (below 17: **8 m**): **blind 50 s**, **60 cold**, knockback **×1.5**, knocked down 12 s **and drowsiness up to passing out** → **fatal** *(24)* |

### Small spirits
| | Game | Ultimate Ascent at 24 |
|---|---|---|
| What they do | decoration: they drift through the sleep fog | each scout has a **65%** chance every **25–30 s** *(17)* that one comes for them, but not while the big ghost is about, nor in the first **10 s** after it has gone; after a spirit the time starts anew once it has disappeared. For the first time at a random moment of their first **30 s** in the fog, from then on above the fog too, anywhere in the Gloom; pink, yellow, green, blue or violet, seen by everyone and heard up to 80 m off |
| Cold | — | it circles the scout for 3–4 s: **2.5 cold** a second |
| Dizziness | — | meanwhile it spins the scout round the way it flies, by 275–415° a second: **2–4½ full turns**, any angle between (your mouse still works) |
| Flight | — | and flings them about: a couple of metres up, from side to side as fast as it flies itself (11–17 m/s), never more than **10 m** from where they were, and down again somewhere else, 5 m or more away wherever there is a place for that. No fall damage, also if it has to let go of them on the way (passed out, knocked down by something else, or torn away by firing their own Rescue Claw). They can use what they hold meanwhile; only the rope cannons and the Chain Launcher want firm ground. Only circles and spins where there is no room, or while a fly trap, a web or the Scoutmaster has hold of them |
| White fog | — | closes in from halfway through its circles and is gone **1.5 s** after you are back on your feet (3 to 3.5 s in all): you see only **2 m**, or **4 m** within 7.5 m of a lit lamp, a burning Portable Stove, a campfire or a scout glowing from a Weird Shroom (less and less up to 12.5 m), in dense white fog that nobody else sees, not even someone watching you. A **Cure-All** you drink or are fed while the spirit circles you, or one that breaks within 3 m of you, keeps it away. A First Aid Kit does nothing against it |
| Defence | — | where a lit bell tower (11 m), a lit Faerie Lantern or Candle or a burning Portable Stove (7 m each) protects you, none come (one that is already there stays with you to its end); nor once you have reached the stairs up to the Citadel, until you go into the fog again. In a custom run the **Small Spirits** switch keeps them away |

### Carnivorous plants (Venus fly traps)
| | Game | Ultimate Ascent at 24 |
|---|---|---|
| Bite | catches an arm or leg: FlyTrap +30 on the bar, knocked down 0.5 s, pulled in | catches **any body part**: **+45**, knocked down **0.75 s** |
| Poison while held | 5 every second | **10 every second** |
| Escape | each jump −2.5 (12 jumps), only while you have stamina (as for webs); a teammate frees you | **18 jumps**, **without stamina**, early presses kept *(9)* (about 7 s of pressing) |
| Reach | none: caught, you can climb a rope beside it, and it goes on chewing and poisoning, 10 m up and more (a game bug) | lets go once your chest is more than **2.5 m** above its mouth, about 3 m off the ground, on every ascent |
| Trap cooldown | 2 s | same |

### Sleep fog
| | Game | Ultimate Ascent at 24 |
|---|---|---|
| Gloom fog | 0.9 drowsiness/s (lit bell towers protect, and so does a lit Portable Stove within 7 m — but because of a game bug, for the scouts present when it was placed only after it burned out, and then for good) | **2.5 drowsiness/s** *(18)* (×1.3 *(14)* below 18); drowsiness heals at 1 a second in the Gloom (game: 2.5) *(16)*, at night too (there is no night here); the stove bug is fixed, on every ascent: a stove protects while it burns, **30 s** *(15)*, and not after, nor does the fog stay clear round it |
| Upper fog | — | once a minute for **25 s** a light-blue fog too dense to see through fills everything above the sleep fog *(18)*, with the sound the game's fog clears with once a campfire is lit: no damage, but you see only **4 m**, or **9 m** within 7.5 m of a lit lamp, a burning Portable Stove, a campfire or a scout glowing from a Weird Shroom (less and less up to 12.5 m); watching another scout (as a ghost or knocked out) you see as far past them as they do themselves; gone for a scout who has reached the stairs up to the Citadel, until they go into the sleep fog again (at ascent 25 the fog takes turns with the storms instead, and on those stairs it comes too, for 15 s) |
| Shooting your way out | the Rescue Claw, the rope cannons and the Chain Launcher reach out of the fog from inside it | nothing you shoot in the fog gets past its surface *(15)*: the Rescue Claw can't be fired at anything above it and its pull can't swing you out, ropes and chains end at least 1 m below it, the Anti-Zooka's bubble and the Blowgun's dart stay in the fog; a teammate above the fog can still pull you out with the claw |
| Early Worm (eaten) | removes 100 drowsiness, 5 hunger | removes **50** *(15)*, 2.5 hunger *(15)* |
| Early Worm (lying about) | stays where it lies | seen lying close by (within 15 m, in view), it brings a **raven** three times in four: it flies in, lands beside it and eats it *(17)* |

### Frogs
| | Game | Ultimate Ascent at 24 |
|---|---|---|
| Tongue | licks a scout in front of it (within 18 m, a 14° cone, line of sight; closer than 10 m it hops away instead), knocks them down 1 s and pulls them toward it for up to 1 s (until 5 m away); a frog licks at most every 12 s, and a scout is licked at most every 12 s | same, and when it lets go the pulled scout gets **10 poison** *(17)* |

## Citadel

### Arrow traps (also in the Gloom temple)
| | Game | Ultimate Ascent at 24 |
|---|---|---|
| Shot | fires along its line up to 80 m at the first scout in it; 3 shots, 8 s apart, then empty for good; a swinging spike ball crossing its line sets it off too; a loose thing in its line (a dropped backpack) takes the shot instead of the scout behind it | **never runs out**, fires every **0.5 s**; spike balls no longer set it off *(9)*; a loose thing still shields the scout behind it |
| In the narrow corridor from the last campfire into the Citadel | none (one on a single map) | **30 in 15 pairs**: one pair in every 2.5 m of its 38 m, the two facing each other from wall to wall. They share one line and shoot at the same moment, so a line costs **two arrows, 30** on the bar, and doesn't push you (the two pushes cancel out); a loose thing in it shields you from one of the two only. Eight or nine of the 15 lines are at the height of a standing scout (0.95–1.95 m over the ground you walk on, slabs included; crouching takes you under those from 1.65 m), six or seven over their head, up to 5.7 m (a little over half the corridor's height). They keep clear of the bricks and slabs lying about; the places are picked anew each climb and are the same for everyone *(17)* |
| Warning line | green dust from the opening to where the arrow would land | only **3 m** out of the opening, but all the way for **3 s in every 20** (the same moment for everyone) |
| A trap inside a platform | shoots straight through the platform it is set in (a look along its line starts inside it and does not see it) | holds its fire and shows no line, on every ascent |
| Hit | 1 arrow = **7.5** on the bar (Arrow), knockback 30 | 1 arrow = **15**, knockback **60** |
| Pulling an arrow out | 12.5 injury | **25 injury** |

### Rain of arrows
| | Game | Ultimate Ascent at 24 |
|---|---|---|
| When | — | announced **30–45 s** after the gloom starts to rise, and every **55 s** from then on, as the rising gloom is, with a fanfare instead of its sound and the words in the arrows' colour; **3 s** later arrows fall for **8 s** *(18)*, the same moment for everyone. Over for good once every living scout is in the round room on top of the tower (the one with the stairs to the peak) or higher |
| Where | — | outside only: in the ring round the tower and past the outer walls, never inside the tower or in the narrow corridor into the Citadel (the announcement shows there too) |
| Arrows | — | 14 waves, each out of sections of the sky (3 × 3 m) the last one left alone. They come from **50 m** over your head, fall at **20 m/s** and stick in the first thing they meet |
| Hit | — | as a trap's arrow: **15** on the bar, **25 injury** to pull it out. Whoever stands in the open takes about **three** in one rain (one to four), and next to nobody none |
| Shelter | — | anything solid over you, however high up: a rock, a beam, a floor |
| Afterwards | — | the arrows that hit nobody are gone within 1.5 s |

### Traps
| | Game | Ultimate Ascent at 24 |
|---|---|---|
| Spiked fences (Gloom days) | 2.5 injury per touch (at most 1/s) | **15** |
| Lava sphere (one per Gloom-day map) | heat up to 7.5 every 0.5 s within 3.9 m; touch 25 injury + 25 heat | heat ×1.5; touch **100 injury + 200 heat** → **fatal** |
| Floor spike traps (about 270 per map) | step on → spikes ready after 0.3 s → hit 0.8 s after the step, within 1.2 m: **15 injury**, knockback 300, knocked down 0.2 s | the game builds this hit as an explosion: **30 injury**, knockback ×3–4, knocked down 0.6 s, the hit **0.53 s after the step** *(17)* |
| Wall saws (about 17) | run back and forth along their wall; first touch 15 injury (after 2 s without a hit), then 2.5 every 0.25 s while touching (10/s) | run **1.5× as fast**; first touch **30**, then the same |
| Central Tower saw | nothing: its damage is left empty in the game data | **7.5 per second** |
| Spike rollers (2–3) | sweep round at 15, 30 or 35° a second, their rollers turning on their axles; 5 injury per contact (up to 4/s), pushed away | sweep round **1.5× as fast** (the rollers keep the game's pace); **10** per contact |
| Ladders (about 66) | 3× as fast as climbing rock, 25% of its stamina | **1.5×** as fast, **75%** of its stamina |
| Swinging spike balls (12–16) | swing back and forth every 4.2 s; up to 25 injury (by swing speed), knockback up to 500, knocked down up to 0.2 s, 1 s cooldown | swing **1.5× as fast**; up to **60** |

### Mimic chests (trick luggage)
| | Game | Ultimate Ascent at 24 |
|---|---|---|
| Where | about one per Citadel map (Central Tower), with a chest of its own (it shows) | the same, looking like an **ordinary chest**, plus **35% of the ordinary chests in the Citadel**, picked anew each climb (they keep their loot, like the game's mimics) |
| Opening | releases sleeping gas for 10 s within 10 m: 5 drowsiness every 0.5 s (10/s) → 100 in 10 s | gas with **5 drowsiness + 2.5 poison + 2.5 spores every 0.5 s** (20/s in all) for 10 s; opening any suitcase also hurts for **10 injury** *(21)*; staying in the gas = passing out = **death** *(24)* |
| Rising gloom | 0.9 drowsiness/s with your head in it (lit bell towers, campfires, stoves, candles and Faerie Lanterns keep it off); starts after 150 s, rises in 1,200 s; because of a game bug you see through it as if the last campfire were beside you | **5 drowsiness/s** *(18)* (×1.3 *(14)* below 18); starts after **40 s**, reaches the top in **600 s**, as the Kiln's lava *(9)*; as thick as the Gloom's fog, and near a light you see farther, on every ascent |

## Nadir

| | Game | Ultimate Ascent at 24 |
|---|---|---|
| Healing | drowsiness, poison, heat and spores heal at their usual rates; blindness and numbness wear off as usual | all of them **half as fast** *(17)* |
| Gravity | as anywhere | **twice as strong** for the scouts, in the air and lying limp *(18)* |
| Rising ghosts | rise once the soul is freed, in 620 s; with your head in them 5 petrification a second (a tick a second), and full petrification turns you to stone (death); touching the kill plane inside them kills at once | rise **2.5× as fast** (248 s) *(9)*; **10 petrification a second** *(18)* |

## Anywhere

### The Scoutmaster
| | Game | Ultimate Ascent at 24 |
|---|---|---|
| Needs | at least 2 scouts | same; a Looker can send him after anyone, solo too |
| Picking a target | every 30 s a 10% chance: the highest scout, if more than 100 m above the next one and below 825 m | **also**: he hunts a scout who has been 150 m ahead of someone with nobody within **35 m** for **5 s**, for **70 s** (not within 10 s of anyone spawning, being revived or being warped) *(11, 17)* |
| Giving up | when another scout is within 15 m of his target, or the target is no longer the highest by 80 m | another scout within **35 m**, on every ascent; ascent 11's hunt ends at once when that happens, and when nobody else is left up. A hunt called by the **Scoutmaster's Bugle** (180 s; game: 120) or by a **Looker** (70 s) goes on for its whole time whoever is near; only the scout's death ends it (the game: not even that) |
| Chase | teleports to 50–70 m from the target when farther than 80 m (unseen, every 5 s+); grabs within 3 m; walks only straight at the scout, pushing at whatever is in between; under a scout he cannot reach straight he turns round until, out of sight for 30 s, he teleports | same, but held up for 1.3 s by something in between he finds a **path round it** (steps, drops and walls he can climb included); stuck below the scout (no nearer for 6 s, or right under them for 1.5 s) he finds a **way up**: a rope (the map's or a scout's), a vine or a chain whose top comes near them (he climbs it hand over hand), higher ground nearby to drop down to them from, or the side of what they stand on (a small tree, a rock). He **jumps** like a scout over what is in his way, up at a scout just out of reach and across gaps, and grabs in the air too *(17)* |
| Grab | a scout on a piton, a rope or a vine stays on it: he shakes them for good, with no throw and no harm | his grab takes them off it and they cannot take hold again while he holds them (on every ascent) |
| Throw | holds you 3.2 s, throws you toward the biggest drop (force 1500 × 0.7–1.0), knocked down 1 s, **30 injury** | same, plus **4 curse** per throw *(11)*; the fall damage after the throw makes you 60 drowsy *(12)*: with the throw's 30 injury and your 15 curse → **fatal** *(24)*; a death curses all the others, the dead too *(11)*: **7.5 / 5 / 2.5** with ≤2 / ≤4 / more players |

### The Looker
| | Game | Ultimate Ascent at 24 |
|---|---|---|
| Where | 20 hiding spots per map; in 5% of runs one of them shows a Looker | **every spot** shows one with **70%** (≈14 per map) |
| Watching it | it peeks out now and then and ducks away 6× sooner while watched; harmless | **looking into its eyes** while it peeks out (your line of sight within 0.5 m of them, within 40 m, nothing in between, not even its rock): **2.5 curse a second**, and once it lands on your bar a lollipop's **sugar rush** (infinite stamina) for 5 s, then not again for 10 s; looking at its rock or anywhere else costs nothing |
| Leaving | for good, once the host has watched it for 3 s or anyone comes within 5 m | once the Lookers have given you **12.5 curse** together (5 s of eye contact, one Looker or several; other curse does not count), the one you are looking at leaves and **sends the Scoutmaster after you for 70 s**, and your count starts over; within 5 m a Looker just leaves |

### Clown chests
| | Game | Ultimate Ascent at 24 |
|---|---|---|
| Opening | clown loot | a trick instead of the 10 injury other suitcases deal *(21)*: **45 drowsiness, poison, spores or web, a fly trap, or 20 petrification** (each 2 in 13), or **100 s of blindness** (1 in 13). The fly trap: on maps with the Gloom, the Gloom's plant springs up under you and holds you in its jaws with a **grip of 45** (no poison), then sinks away once you are free; on other maps a **12 s paralysis** instead. Web and grip come off by jumping or a friend's help, as in the game |

### Bing Bong's evil force
| | Game | Ultimate Ascent at 24 |
|---|---|---|
| Warning | — | 10 s without anyone holding Bing Bong: he talks, line after line, in the voice he has once burned, heard by every scout; silent as soon as someone holds him, or when the crab comes *(20)* |
| Neglect | — | 15 s without anyone holding Bing Bong: 5 crab a second *(20)*, and every scout's screen turns red, from a faint tint to dark red over nearly all of it in 10 s (from the crab's first step on the bar; it clears within a second once he is held). Only the **Cursed Skull** cures the crab *(15)*; it leaves 10%, like everything else it clears. Cure-alls don't touch crab, and Pandora's Lunchbox can even add some *(15)* |
| Mini Run | — | A custom run's Mini Run that starts past the beach (where the game's Bing Bong lies) hands the host a Bing Bong to hold, 3 s after they are up on the ground *(20)* |

### Banana peels
| | Game | Ultimate Ascent at 24 |
|---|---|---|
| Slip | 2 s | **10 s**, launched 3× higher (like jellyfish); 3 s later your screen **darkens like the Scoutmaster's** and every sound is **muffled** (as in TFA's Ice Fog: sound effects dull and quieter, no music, voices duller) for 20 s, or until you die (no Scoutmaster) |

## Food

### Poisonous food
The poisonous Button, Cluster and Bugle Shrooms look like the safe ones of the same name.

| Food | Game | Ultimate Ascent at 24 |
|---|---|---|
| Button Shroom (poisonous) | 10 hunger; after 10 s, 30 poison over 12 s | 5 hunger *(15)*; after 10 s, **150 poison** over 12 s *(14)* |
| Cluster Shroom (poisonous) | 5 hunger; after 10 s, 40 poison over 16 s | 2.5 hunger; after 10 s, **75** over 16 s |
| Bugle Shroom (poisonous) | 15 hunger; after 10 s, 20 poison over 8 s | 7.5 hunger; after 10 s, **120** over 8 s |
| Green Crispberry | 5 hunger; after 2 s, 10 poison over 4 s | 2.5 hunger; after 2 s, **40** over 4 s |
| Yellow Kingberry | 30 hunger; after 3 s, 25 poison over 10 s | 15 hunger; after 3 s, **150** over 10 s |
| Pink Berrynana | 15 hunger; after 2 s, 15 poison over 6 s | 7.5 hunger; after 2 s, **100** over 6 s |
| Green Kingberry | 30 hunger, 5 poison at once | 15 hunger, **35 poison at once** *(14)* |
| Scorchberry | 10 hunger, 25 heat at once | 5 hunger, **80 heat at once** *(14)* |
| Egg (Caldera, from a Big Egg in a nest) | 15 hunger raw, 30 cooked; no poison | 7.5 hunger *(15)*; eaten raw **5 poison** at once *(15)*; any cooking chars it *(17)*: no hunger, **35 poison**, so at 24 it is best eaten raw |
| Egg (Gloom, from a raven's Small Egg) | 7.5 hunger raw, 15 cooked; no poison | 3.75 hunger *(15)*; raw **5 poison** *(15)*; same cooking as above |
| Several meals | one poison effect at a time: a second meal only adds time at the first one's rate; natural poison or spore recovery also cancels it | every meal runs on its own and lands its whole total *(14)*; only a cure (an antidote, the healing Shroomberry, a small poison or spore cure) or death stops it |
| Result | — | with 85 of the bar left after the starting curse, the four with 100 or more fill it alone → pass out → **death** *(24)* unless cured in time |

## Scout statue gems
The four gems from the scout statues can be used again and again while your petrification is under 100.
Scout's Tenacity and Scout's Generosity weigh **2.5** (any ascent), the other two 5 as in the game.
Petrification heals only 10 per campfire lighting *(17)*, and revives keep it *(19)*, a checkpoint flag's save too *(15)*.
A custom run's Mini Run that starts past the beach gives the host the gems of the parts it skips, the ones that stand on
this map's statues there (any ascent). From the last campfire (**BIOME 5**) those are all four, more than the slots hold:
the host wears a Backpack with the gems in it, and the slots and the hand stay free. The gems also come in a Backpack
where Bing Bong *(20)* and Grapple Mode's claw together with three gems would be one thing too many.

| Gem | Game | Ultimate Ascent at 24 |
|---|---|---|
| Scout's Initiative (red) | you and every scout within 8 m make a super jump, then 3 s of low gravity; **7** petrification per use | within **6 m**, **2 s** of low gravity; **15** petrification *(15)* |
| Scout's Ambition (yellow) | infinite stamina for 8 s for every scout within 6 m; **30** petrification | **6 s**; **35** petrification *(15)* |
| Scout's Tenacity (blue) | heals up to 60 (injury, spores, poison, cold, heat, drowsiness, in that order) and 10 s of invincibility; costs half the healing in petrification, 10 to 30; works on a teammate (the user pays) | heals up to **40**, invincible **8 s** (blocking only 75%); costs **20 to 50** by what it heals: 1 petrification for every 2 drowsiness, 1.5 cold or heat, 1 poison or spores, 0.5 injury *(15)* |
| Scout's Generosity (green) | clones the item you aim at within 8 m; **25** petrification, **45** for a mystical item | **35**, **60** for a mystical item *(15)*; the Warp Compass and the Toxic Drink cost a mystical item's price (from ascent 9 on) |

## Not on the list, but deadly at 24
| Threat | Game | Ultimate Ascent at 24 |
|---|---|---|
| Thorny vines (Tropics) | 10 poison per touch (at most 1/s), knockback 1000 that can cause fall damage | **60 poison per touch**, knockback **1500**; a fall from the knockback → fatal *(12, 24)* |
| Poison ivy (Tropics) | 3.5 poison per touch (2.5 on the bar), at most 1/s | at least 15 *(17)* × 1.75 → **25 per touch** |
| Mandrake (pulled out of the ground) | while anyone awake is within 10 m it screams for 3 s at a time, first 2 s after it is pulled out, then again after 0.75–2 s of quiet: 5 drowsiness × falloff 8 times per scream (40 up close), only for players whose own sound is on; eaten raw: 10 hunger, numb 60 s; cooked: no scream, −25 curse | the first scream **at once** as it is pulled out, the next ones after **1 s** of quiet at most *(17)*; up to **75 per scream** *(17)* (the game's 40 at 14–16); players whose own sound is off get half, up to **37.5** *(17)* (none at 14–16, as in the game); eaten raw: 5 hunger, numb 60 s and **30 spores** *(15)*; cooked: −15 curse, but every way to cook it chars it *(17)*: also no hunger and **35 poison** |
| Snowballs (Alpine) | holding one does nothing; thrown (or rolled) into a scout fast enough, it bonks them: knocked down 1 s and pushed | holding one chills **2.5/s** and it melts after **20 s** in the hands *(15)*; a bonk gives **30 cold** and knocks down **2 s** *(15)* |
| A teammate's Stone (beach, Tropics, Roots) | cut from the game | lies on the ground from ascent 9; flying into a scout at **10 m/s** or more of its own speed (a throw charged a third of the way, or a fall from 5 m) knocks them down **2 s**; it shatters when it hits anything at more than **18 m/s** (a throw charged most of the way), and only one that shatters on a scout injures them, **20** *(17)*, 0.25 s after the hit; landing on one does nothing |
| A teammate's Stick (beach, Tropics, Roots) | cut from the game | lies on the ground from ascent 9; a swing (33% of the swinger's stamina) knocks down every scout and zombie a kick would reach (**2.5 m**, 55° ahead) for **4 s**, without injury |
| A teammate's Torch (the Mesa's Tomb; suitcases wherever the Lantern is) | a light: 2.5 cold a second off the scouts within 4.5 m while lit, no attack | lit, a swing (right mouse, 33% of the swinger's stamina, 4 s of the Torch's fuel) knocks down every scout and zombie a kick would reach (**2.5 m**, 55° ahead) for **2 s** and burns the scouts for **20** *(15)*; it warms **2 cold a second** *(15)* |
| A teammate's Blowgun | the dart clears your statuses (except curse), then +120 drowsiness: with the starting 10 curse you fall asleep | the clear keeps 25% of each status ("Nerfed Revives"; not a revive statue's) *(15)*, then **155 drowsiness** (120 × 1.3 *(14)*): with 15 curse that is 170 → pass out → **death** *(24)* |
| The sun | only the Mesa's sun is hot; sunscreen, an open parasol or a glider held overhead keep it off | hot everywhere except the Alpine, up to the Caldera and the Gloom *(23)*: outside the Mesa **2.5 heat every 1.5 s** in direct sunlight (any shadow you can stand in keeps it off, that of leaves too, and one that only reaches your legs; ascent 14's boost leaves the sun alone), the Mesa's midday sun burns **5 heat/s** *(18)* (below 18 it is the game's own, about 2 heat/s); whatever you shield yourself with roasts: clean for 5 s, heavy smoke for 15 s, then burned (a backpack with everything in it), and a burned item crumbles away after 5 s more (parasols 1.5× as long, the Mesa's sun twice as fast) — in the Mesa's midday sun from *(18)*, everywhere *(23)*; **sunscreen lets a quarter of the heat through** *(15)* |
