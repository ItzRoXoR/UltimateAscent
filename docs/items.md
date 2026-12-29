# Items

[Ultimate Ascent](../README.md) documentation.

New and changed items, on every ascent unless an ascent is named (the config's *New Items* switch keeps the new
ones out of regular runs, see [configuration](configuration.md)); the food and items the map itself grows or lays out
are here too.

**Climbing Chalk.** The game has an unused Climbing Chalk; on every ascent it is a real item, found
wherever the **Energy Drink** turns up (the same luggage) but as rarely as the **Big Lollipop**. It
has **three uses** (two from ascent 15, which takes two uses per use). Each use takes 1 s while you
rub it into your hands; for **20 s, climbing** (walls, ropes and vines) **costs 60% of its stamina**
(from ascent 15: **75% for 15 s**), and every further use starts that time over. After each use a
cloud of chalk dust bursts from your hands and slowly settles; your hands turn chalk white for
everyone to see (gloves included), and a chalked hand shows above the right end of the stamina bar
while the effect lasts. It has a chalk-bag model (held upright like the Granola Bar), an icon and its own sound; on every ascent it
shows its bag instead of the game's placeholder cube, drawn with the game's own item shader, so it
is lit like the other items (in the shade too) and lights up when you look at it. Cooking darkens
it like any other item but gives it none of the food changes (no extra stamina, no poison), and a
**burned** chalk (cooked three times) can no longer be used. In a **custom run** it has its own
switch on the Custom Run screen; in regular runs the config's *New Items* switch keeps it out.

**Glider.** It opens when you press **C** (or [the key you choose](configuration.md#keys)), not by itself. Held but not opened it does nothing: you fall as fast as
with anything else in your hands, and it uses no stamina. Opened, it is the game's Glider. C again folds it, and so do
landing and putting it away, so every flight takes its own press; you can press C in the air or before you step off.
Opened a second time in the same flight, it takes 5 stamina at once (more from the game's ascent 6, like all stamina), as
the game does for one pulled out in the air. The key shows with the held item's other keys at the bottom right. On a
gamepad, which has no C, it opens by itself as in the game; so it does for everyone who switches *Open Glider by Key* off
(see [configuration](configuration.md); each player's own).

**Auto-Parachute.** The game's cut Auto-Parachute is back, as something to **wear in the backpack slot
(slot 4)** instead of a backpack. On every ascent it turns up where the **Jetpack** does, as rarely. Worn,
it opens by itself (the game's own parachute) and saves you from the fall: 1.4 s after you step off, 1.6 s after
a jump, 2.1 s after a bounce, or as soon as you have fallen 20 m, whichever comes first (not while you climb, hold
on or glide). With your *Open Auto-Parachute by Key* setting on (it is off by default) it opens only when you press
**C** in the air; with the Glider in your hands C is the Glider's, unless you give the two
[different keys](configuration.md#keys). It
holds **eight charges**, shown on its slot; from ascent 15 a save takes two, so it saves 8 times below ascent 15
and 4 times from it. With
the last charge it is gone; dropped, it keeps its charges. In a **custom run** it has its own switch
on the Custom Run screen; in regular runs the config's *New Items* switch keeps it out.

**Vanilla Wafers.** The game's unused second look of the Scout Cookies (a box of vanilla wafers),
under a name of their own: on every ascent, half of the Scout Cookies that spawn are these. Each of their
4 bites restores **5 hunger** and gives **20 extra stamina** (the Scout Cookies: 10 and 10); cooked like
the Scout Cookies, a bite is 10 hunger and 30 extra stamina (ascent 15: half the hunger, half the stamina). In a **custom run** they have their own
switch (after the Scout Cookies'): with both on they take half of the Scout Cookies, with the Scout
Cookies' switch off all of them.

**Cherry Lollipop.** On every ascent half of the Big Lollipops that spawn are the Cherry Lollipop instead: the
Big Lollipop in pink and white. Eaten, it gives the Big Lollipop's **infinite stamina and the Energy Drink's
speed boost at once**, for **6 s** (5 s from ascent 15). Like the Big Lollipop's 3 s, its clock first waits
**1 s** while you don't climb (starting to climb starts it at once); then the Big
Lollipop's drowsiness follows and **20 more**, on every ascent, with the ascents' changes on the 20 too (from
ascent 15 the Big Lollipop's of that ascent and 20 more: 85 + 26 over 12 s), not the
Energy Drink's crash. Cooked, like
the Big Lollipop, no drowsiness follows. In a **custom run** it has its own switch on
the Custom Run screen (after the Big Lollipop's): with both on it takes half of the Big Lollipops, with the
Big Lollipop's switch off all of them.

**Toxic Drink.** A new energy drink in a purple can. It turns up only in **Ancient Luggage** and
in the **Ancient Statues** (as rarely as the Faerie Lantern), on every ascent. Drunk, it makes you walk
and climb **4 times as fast for 10 s** (from ascent 15, for 7 s: walk 3 times and climb 3.5 times as fast),
counted from the first sip (the Energy Drink holds its time for 3 s unless you climb); when the boost is over
it poisons you for **4 a second for 5 s** (from ascent 15: 7 a second). It weighs **2.5** on every ascent.
**A second can restarts the boost** (so does a second lollipop or mushroom, see [Fixes to the game](game-fixes.md)):
a Toxic Drink or an Energy Drink drunk while the boost of either one runs ends
that boost and starts its own at full length (in the game a second Energy Drink adds nothing). The ended boost's
after-effect comes at once (the Energy Drink's drowsiness, the Toxic Drink's poison); only of two Energy Drinks the
drowsiness comes once, at the end. The Toxic Drink also cools you by **60 heat** (the Energy Drink: 30; from ascent 15,
as every cure, 60% of it: 36) and wakes you up like the Energy Drink (from ascent 15 by at most 80 drowsiness); it
sounds like the Energy Drink sped up 1.5 times. **Cooked**, it works like a cooked Energy Drink: it bursts when you drink it, and no
poison follows (the burst knocks you down and pushes you, as the cooked Energy Drink's does, but ascent
17 does not take it for an explosion). Its can is tinted the way a cooked Energy Drink's is, so the label
does not glare. Scout's Generosity clones it at a mystical item's cost. In a **custom run** it has its own
switch among the Custom Run screen's mystical items; in regular runs the config's *New Items* switch keeps it out.

**Lanterns.** On every ascent the Lantern turns up in the suitcases of the Shore, the Tropics, the Roots, the
Alpine and the Mesa, and nowhere else (the game: only the Tropics' and the Alpine's), and in the Alpine's Explorer's
Luggage. In the Alpine 1.5 turn up on average (see the Alpine's loot below); in the Shore's, the Tropics' and the
Roots' suitcases half as often as in the game's Alpine (Epic), in the Mesa's a third.
In the Gloom a lit lamp (the Faerie Lantern, the Torch and the Candle too), a burning Portable Stove or a scout glowing
from a Weird Shroom also lets you see farther in its fogs: 4 m instead of 2 m in the white one a small spirit leaves you
in (from ascent 17), and 9 m instead of 4 m in the upper one (from 18).

**The Alpine's loot.** On every ascent the whole Alpine, every suitcase opened, holds on average **3 Portable Stoves,
1.5 Lanterns, 7 Heat Packs, 3 Fortified Milks and 2.25 Torches** (the game: about 1, 1.5, 7, 1.5 and none), whatever
the map: their odds in the Alpine's suitcases are worked out from that map's own suitcases (how many there are, how
many items each holds, ascent 10's lighter ones). A suitcase holds as many items as before, so the Alpine's other
items turn up about a fifth less often. The **Explorer's Luggage** in the Alpine holds these four too, each at its
rarity's weight as the game weighs items (with the Torch, which goes wherever the Lantern does): a Heat Pack is in
about 4 in 10 of them, each of the others in about 1 in 12 to 1 in 16. The **Ancient Luggage** in the Alpine gives the
**Faerie Lantern** and the **Cure-All** twice as often a pick as the game's (the rest keep their odds against each
other). Elsewhere the suitcases are the game's. In a climb of True Final Ascent's Builder each Alpine block holds that
much, and one made larger as many times more as it has more suitcases.

**Torch.** The game's Torch (three hang in the Mesa's Tomb) turns up in suitcases on every ascent wherever
the Lantern does, at the same weight in each of them (half the Lantern's Epic weight), but in the Alpine 2.25 on
average (see the Alpine's loot). It is a weapon too: lit, the second use button (right
mouse) swings it like the Stick (33% stamina) and knocks down every scout and zombie it reaches for **2 s**;
the scouts it hits take **10 heat** (20 from ascent 15), zombies none. A swing burns 4 s of its 40 s of fuel,
so a full Torch gives 10 swings, 40 s of light or a mix; unlit it cannot swing. Lit, it warms like the
Lantern: 2.5 cold a second off the scouts within 4.5 m (2 from ascent 15). Lit in your hands it keeps the
Gloom's ghost away like a lit bell tower: a ghost hunting you or anyone within 4.5 m of it is pushed back out
of blast range and cannot arm (below ascent 17 the push also burns it, as the bell towers do). The Lantern
does not keep ghosts away; the Faerie Lantern and the Candle do, within 7 m (the game's own). The Torch keeps **bees** off
you too, on every ascent: as long as you hold it lit, no bee comes closer to you than **5 m**, whether it's from a hive, an
ambush or the swarms on the peak, and nobody within 4 m of you gets stung. Angry bees still come after you, follow you
and wait at that distance, and they attack once the Torch is out or put away (climbing puts it away as well). Calm ones
notice you with a lit Torch too (from 6 m away on every ascent; the game's from 5 m) and then follow you like that. In a
**custom run** it has its own switch on the Custom Run screen (after the Lantern's) and swings there too; in regular runs
the config's *New Items* switch keeps it out of suitcases.

**Wild foods.** Three of the game's cut foods grow in the wild on every ascent (and in custom runs),
where the game's own foods of their kind grow: the **Wonderberry** (20 hunger and 10 s of infinite
stamina, no crash afterwards) on 0.2% of the berry bushes that grow Crispberries, the **Green
Clusterberry** (10 hunger, removes 30 poison) on thorny vines as often as each of the other
Clusterberries, and the **Weird Shroom** (5 hunger, the game's 10; you glow for 60 s; the game's glow was broken and
works again) in mushroom patches as often as the Cluster Shroom. While you glow, you and everyone near you see farther in
the Gloom's upper fog and in a spirit's white one, as with a lit lamp.

**Stones and sticks.** On every ascent (and in custom runs) up to **20 Stones** and **20 Sticks** lie on
the ground on the beach, and as many again in the Tropics or the Roots, near the spots where mushrooms
and berry bushes grow. In the Roots the sticks are **Spruce Branches**: the Stick in all but its look. A **Stone** **shatters** when it hits anything at more than **18 m/s** (a throw charged
most of the way), with a rock smash and a small gray dust cloud; one that shatters on a scout, a zombie or a snake
knocks them down (a snake: stuns it) for **2 s**, with no coconut bonk, and a scout also takes **10** injury (20
from ascent 17), a moment after the hit so the stone is heard first. A Stone that stays whole knocks down only the
scout who threw it, coming back down on them (thrown straight up) at **10 m/s** or more. Landing on a Stone does
nothing to you. Swinging a **Stick** (the use button: a two-handed
chop over the head) costs **33% stamina** and knocks down for **4 s**, without hurting them, every scout
and zombie a kick would reach in front of you; out of stamina you can't swing.

**Egg nests.** On every ascent (and in custom runs) the Caldera has **2–3 times as many egg nests** as the map gives
it, and the Gloom **14–17 more** (the map's own nests stay where they are). Each new nest is a copy of one of that
biome's own nests that the game has filled with eggs on this climb, and it is **always filled**: as many eggs as its
original may hold, at least one (the Gloom's nests on basalt columns are otherwise filled only half the time). In the **Caldera** they sit near the tops of the rock islands standing out of the lava, at least 18 m
above it (higher than the tide rises) and lower than the tall lava pillars where the condors nest (none on those, nor
within 30 m of a condor's nest); in the **Gloom** on hills rising out of its sleepy fog, at least 2 m above the fog.
None near a campfire, under an overhang, on ruins or beyond the climb's edge walls, and every nest at least 25 m (the
Caldera) or 10 m (the Gloom) from any other. The host picks the places as the biome loads (right after the game has
filled its nests), and every player sees the same nests. A map with fewer such places than nests wanted gets as many
as there is room for.

**Ritual Dagger on zombies.** On every ascent the Ritual Dagger also works on mushroom zombies, the
Roots' and scouts who turned into zombies. As on a teammate, you have to stab them **in the back**
(from any side once they have passed out). A zombie dies after **5 stabs** (**8** from ascent 15) and,
like the game's zombies, is gone 10 s later, leaving a skeleton. Stabbing a zombie gives nobody a
cure or extra stamina, and you keep the dagger; the stab that kills it takes **15 crab** off you (exactly
15, from ascent 15 too, where nothing else but the Cursed Skull cures crab). Every stab that counts is heard
by everyone: the game's sound of a scout taking a hit, at the zombie (the scout who stabs hears it at their own
ears, as loud as their own hits).

**Pandora's Lunchbox.** On every ascent (and in custom runs) one lunchbox gives at most **35 curse**; the game's
could fill the whole bar. The other statuses it rolls are as in the game. From ascent 15 it can give crab too, at most
**20** (see [ascents](ascents.md)).

**Light gems.** On every ascent Scout's Generosity (the green gem) and Scout's Tenacity (the blue one) weigh **2.5**. In
the game a gem weighs 5 from ascent 3 on, and the other two still do. What the gems do and cost is in
[Threats at ascent 24](threats-ascent-24.md#scout-statue-gems).

**Warp Compass.** The game's cut Warp Compass is back on every ascent. It turns up only in **Ancient
Luggage** and in the **Ancient Statues** at the end of each part of the climb (where the Ritual Dagger
comes from), as rarely as the dagger, and, as in the game, never in solo, where there is no one to
warp to (from ascent 19 the statues are gone, so only Ancient Luggage has it). It has **one use**: it
warps you to a random teammate more than 12 m away who has stood on solid ground for a second (not
climbing, hanging on a rope or vine, falling, flying or being carried), onto free ground beside them.
If there is no such teammate, or no free ground beside one, nothing happens and you keep the use; a
line in the middle of the screen (in the lettering of the game's "THE LAVA RISES", without its sound or
swing) says why: no one to warp to, everyone too close, no one on solid ground, or no room to land. Scout's
Generosity clones it at a mystical item's cost. In a **custom run** it has its own switch among the Custom Run screen's mystical items; in regular runs the
config's *New Items* switch keeps it out.

The wild foods, the Stones and the Sticks never spawn in suitcases, so the Custom Run screen has no
switch for them: in custom runs too only the config's *New Items* switch keeps them out.
