# i16xaNe.Ninja
ExileAPI Plugin for instant price data comparison.

A reworked build of the Get-Chaos-Value (Ninja Price) plugin:
https://www.ownedcore.com/forums/mmo/path-of-exile/poe-bots-programs/635847-poehud-plugin-ninja-pricer.html

What does it do?
This plugin download poe.ninja API as a local structured data file onto your PC.
The plugin can then use this data to compare with the data from ExileAPI and your client to give the user instant price check on item such as:
- Currency
- Divination Card
- Essence
- Fragment
- Incubator
- Oil
- Prophecy
- Resonator
- Fossil
- Scarab
- Vial
- Delirium Orb
- Map
- Unique

The plugin can also show the overall worth of a stash tab or inventory.

## Price display

Prices in the stash, the inventory, league/vendor windows and on the ground are drawn in one style that follows the look of the game UI:
- a strip at the edge of the item cell with a currency mark (disc = chaos, diamond = divine); the text goes from parchment to gold as the value grows, extra valuable items get a plate and a golden frame
- a tooltip-like panel with the stash tab total and its most valuable items
- a one-line total above the inventory grid and under the item grid of ritual/vendor windows
- a plaque docked to the right of a ground label, a range when an unidentified unique can be one of several items
- the hovered item tooltip and the trade window summary (theirs, yours, profit or loss) use the same panel look
- league and vendor windows (Ritual, Kingsmarch, Mercenary, trapped stash, vendors) get one summary panel beside the window: its name, the worth of the offered items in chaos and divines, the three most valuable
- Ultimatum: from the first beaten wave on, a panel beside the window shows what is earned, the next wave and final round rewards and what you hold if you beat the next wave

All panels share one component (`Main/Panels.cs`) and show the Chaos Orb / Divine Orb icons instead of letters.

## Drops

- the most valuable item on the ground gets a pulsing golden glow and a marker
- a valuable drop shows a banner at the top centre of the screen with an arrow towards it; it stays until the item is picked up (it dims when you walk out of range, and is cleared on area change or by a hotkey)
- drop sounds: one sound for a valuable drop and one for an extra valuable drop, picked from twelve built-in sounds (`sounds/`, synthesized for the plugin: Chime, Arpeggio, Bell, Crystal, Harp, Marimba, Coins, Fanfare, Magic, Pluck, Gong, Music box), the old `default.wav` ("Classic"), or your own: any .wav put into the `sounds` folder of the plugin settings appears in the lists

A price in divines ends with `D`, a price in chaos with `C`. The mark can be switched to a symbol (diamond / disc) or to both.

The settings menu is split into tabs and is available in English and Russian (General > Language). Russian needs the Cyrillic glyph range in the ExileApi font settings.

To install, put the `i16xaNe.Ninja` folder into `Plugins/Source` of ExileApi. When updating from the old `Ninja Price` folder, delete that folder first. The settings start fresh under `config/i16xaNe.Ninja`; the old `config/Ninja_Price.Main` folder and `config/global/Ninja_Price.Main_settings.json` are no longer used and can be deleted.

## Russian game client

poe.ninja only has English item names, and its API does not translate them. Names read from a Russian client are therefore translated to English first, with a dictionary built from the public trade data lists of pathofexile.com (`/api/trade/data/static` and `/api/trade/data/items`, English and Russian). A copy of the dictionary ships with the plugin (`ruNames.default.json`); General > Update the dictionary downloads a fresh one into the plugin's config folder, which is worth doing after a new league adds items.

Not covered: cluster jewel passives, Forbidden jewel passives, Foulborn modifiers, Sanctum rewards and Expedition vendor windows, which are matched by English text.

Item that aren't available on poe.ninja show 0c as price.
Item that have multiple variant (ex: Vessel of Vinktar) show a range between the lowest and highest cost. The plugin can't differentiate between them.
