# i16xaNe.Ninja

An ExileApi plugin that prices items with [poe.ninja](https://poe.ninja) data and shows the prices in the game: on items,
on the ground, in league windows and as drop alerts.

A reworked build of the Get-Chaos-Value (Ninja Price) plugin:
https://www.ownedcore.com/forums/mmo/path-of-exile/poe-bots-programs/635847-poehud-plugin-ninja-pricer.html

## Install

Put this folder into `Plugins/Source` of ExileApi as `i16xaNe.Ninja` and restart ExileApi; it compiles the plugin itself.
The settings live under `config/i16xaNe.Ninja` and `config/global/i16xaNe.Ninja_settings.json`.

## What it shows

- **Items**: a price strip on every item in the stash, the inventory and in league and vendor windows. The text goes
  from parchment to gold as the value grows; extra valuable items get a plate and a golden frame.
- **Panels**: the worth of the open stash tab with its most valuable items, the inventory total, the trade window
  (theirs, yours, profit or loss), league and vendor windows (Ritual, Kingsmarch, Mercenary, trapped stash, vendors)
  and Ultimatum (earned so far, the next wave, the final round). Every panel can be dragged by the dots in its corner.
- **Hovered item**: a tooltip with the price in chaos and divines, the price of one item of a stack, the seven day change;
  for an Inscribed Ultimatum what it takes and what it gives.
- **Ground**: a price plaque next to a ground label (a range when an unidentified unique can be one of several items),
  the names an unidentified unique may be, a pulsing glow around the most valuable drop.
- **Drop alerts**: a banner at the top of the screen with an arrow towards the item; it stays until the item is picked
  up. Four styles, any size.
- **Drop sounds**: one sound for a valuable drop and one for an extra valuable drop, from twelve built-in sounds, the
  old `default.wav`, or your own. A unique can have a sound of its own (`Mageblood.mp3` next to the settings).

Unique variants that poe.ninja prices apart (Mageblood by flasks, Voices by passives) are picked by the item's mods.

## Settings

The menu has sections on the left (Prices, Ground, Alerts, Sound, Panels, Look, League, Other; in Russian Цены,
На земле, Уведомления, Звук, Панели, Оформление, Лига, Прочее). Each shows its main settings as rows, the rest behind
"All settings of the section", and a live preview on the right. Rows that depend on a switch that is off are dimmed.
Its colours come from the ExileApi theme or the built-in dark gold (Look). The language (RU / EN) is at the bottom of
the sidebar; Russian needs the Cyrillic glyph range in the ExileApi font settings.

Where the ground prices, the glow, the alerts and the sound start is picked from presets (everything, 30+, 50+, 500+
chaos) or typed as a value of your own.

## Sounds

Put sound files into the `sounds` folder of the plugin settings (Sound > All settings > Sounds folder > Open) and
press Reload. Any common format works: WAV, MP3, OGG, Opus, FLAC, M4A / AAC, WMA and others Windows can play. Files
that are not 16 bit WAV are converted once, with Windows Media Foundation, into `sounds_converted`; a file longer than
15 seconds is cut with a fade.

## Russian game client

poe.ninja only has English item names. Names read from a Russian client are translated to English with a dictionary
built from the public trade data lists of pathofexile.com. A copy ships with the plugin (`ruNames.default.json`);
League > All settings > Dictionary > Update downloads a fresh one, which is worth doing after a new league adds items
(it now also learns the names of transfigured gems).

Not covered: cluster jewel passives, Forbidden jewel passives, Foulborn modifiers, Sanctum rewards and Expedition
vendor windows, which are matched by English text.

## Cluster jewels

ExileApi 330 cannot write the enchantment of a cluster jewel ("Added Small Passive Skills grant: ..."), only the number of
its kind. The game writes it into the tooltip, so the first time a jewel of a kind is hovered its name is read there and
kept in `clusterNames.json` next to the price data ("cluster jewel learned" on screen). From then on every jewel of that
kind is priced everywhere, hovered or not. Hover each new kind once: in the inventory, the stash, or its label on the
ground (the game's ground tooltip is read too, no need to pick it up). With debug logging on, a jewel that still gets no
price is written to `cluster_debug.txt`.

## Pickup

Ground > Pickup key. With a key set, a press picks up every item on the ground worth at least the chosen price (an
unidentified unique counts with the most it can be), nearest first: the cursor goes to the item's label and clicks once
the game shows it targeted. It stops when nothing worth it is left in the radius, on a second press, on Esc, or when the
mouse is moved by hand; the cursor then goes back where it was. "Hold" picks up only while the key is held.

Items that do not fit into the inventory are left, and so is an item still lying there 5 seconds after the first click
(out of reach, or dropped for someone else). Nothing is clicked while an item hangs on the cursor, or where a label sits
under an open panel or a window of the overlay. All settings of the section: radius, how often a far item is clicked
again, and whether the cursor goes back.

The game's rules apply to it as to any tool that clicks for you.

## Notes

- Items poe.ninja does not list have no price.
- Prices are saved in a `NinjaData` folder inside the plugin's own folder under `Plugins/Temp` and reloaded on a timer
  (League > Reload automatically).
- Other plugins can ask for a price through the plugin bridge: `NinjaPrice.GetValue` (an item entity) and
  `NinjaPrice.GetBaseItemTypeValue` (a base item type), both in chaos.
