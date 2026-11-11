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

The menu has sections on the left, the main settings of a section as rows with the rest behind "All settings of the
section", and a live preview on the right. Its colours come from the ExileApi theme or the built-in dark gold
(Look > Menu colours). The language (RU / EN) is at the bottom of the sidebar; Russian needs the Cyrillic glyph range
in the ExileApi font settings.

Where the ground prices, the glow, the alerts and the sound start is picked from presets (everything, 30+, 50+, 500+
chaos) or typed as a value of your own.

## Sounds

Put sound files into the `sounds` folder of the plugin settings (Sound > All settings > Open the sounds folder) and
press Reload. Any common format works: WAV, MP3, OGG, Opus, FLAC, M4A / AAC, WMA and others Windows can play. Files
that are not 16 bit WAV are converted once, with Windows Media Foundation, into `sounds_converted`; a file longer than
15 seconds is cut with a fade.

## Russian game client

poe.ninja only has English item names. Names read from a Russian client are translated to English with a dictionary
built from the public trade data lists of pathofexile.com. A copy ships with the plugin (`ruNames.default.json`);
League > All settings > Update the dictionary downloads a fresh one, which is worth doing after a new league adds items.

Not covered: cluster jewel passives, Forbidden jewel passives, Foulborn modifiers, Sanctum rewards and Expedition
vendor windows, which are matched by English text.

## Notes

- Items poe.ninja does not list have no price.
- Prices are saved in a `NinjaData` folder inside the plugin's own folder under `Plugins/Temp` and reloaded on a timer
  (League > Reload automatically).
- Other plugins can ask for a price through the plugin bridge: `NinjaPrice.GetValue` (an item entity) and
  `NinjaPrice.GetBaseItemTypeValue` (a base item type), both in chaos.
