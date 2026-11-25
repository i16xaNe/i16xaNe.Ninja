# i16xaNe.Ninja

An ExileApi plugin that prices items with [poe.ninja](https://poe.ninja) data and shows the prices in the game: on items,
on the ground, in league windows and as drop alerts.

A reworked build of the Get-Chaos-Value (Ninja Price) plugin:
https://www.ownedcore.com/forums/mmo/path-of-exile/poe-bots-programs/635847-poehud-plugin-ninja-pricer.html

## Install

Put this folder into `Plugins/Source` of ExileApi as `i16xaNe.Ninja` and restart ExileApi; it compiles the plugin itself.
The settings live under `config/i16xaNe.Ninja` and `config/global/i16xaNe.Ninja_settings.json`.

## What it shows

- **Items**: a price strip on items in the stash, backpack, equipped slots, and supported league and vendor windows. Ordinary prices use muted text,
  valuable ones use amber text, and extra valuable ones use gold text and an optional frame. In Ritual the market
  price goes at the top of the reward cell, away from the tribute cost. A Chaos Orb or Divine Orb icon identifies each
  price. Icons line up at the left and numbers line up at the right. Large values use compact
  notation such as 1.2k. Adjust the font size under **Prices → Price text size**.
  Quad tabs use a shorter strip, a common text size and compact values. The hovered tooltip shows the detailed value.
- **Panels**: the worth of the open stash tab with its most valuable items, the inventory total, the trade window
  (theirs, yours, profit or loss), league and vendor windows (Ritual, Kingsmarch, Mercenary, trapped stash, vendors)
  and Ultimatum (earned so far, the next wave, the final round). Every panel can be dragged by the dots in its corner.
- **Hovered item**: a tooltip with the price in chaos and divines, the price of one item of a stack, the seven day change;
  for an Inscribed Ultimatum what it takes and what it gives.
- **Ground**: a price plaque next to a ground label, with the same price colours. An unidentified unique
  shows a price range when it can be one of several items. The most valuable drops get first choice of space.
  Plaques use a free side of the label and stay clear of adjacent labels, the tooltip and side panels.
- **Memory Vaults**: prices on Forbidden Reliquary rewards. When only the tooltip is available, gem and stack prices
  can be matched from the displayed name and item details.
- **Drop alerts**: a banner at the top of the screen with an arrow towards the item; it stays until the item is picked
  up. Four styles, any size.
- **Drop sounds**: one sound for a valuable drop and one for an extra valuable drop, from twelve built-in sounds, the
  old `default.wav`, or your own. A unique can have a sound of its own (`Mageblood.mp3` next to the settings).

Unique variants that poe.ninja prices apart (Mageblood by flasks, Voices by passives) are picked by the item's mods.

## Settings

The sections are in the sidebar on wide windows and in a list at the top on smaller ones. Use **Main settings** or
**All settings** at the top of each section. The menu remembers the choice for each section while the plugin is loaded.
Prices, Ground, Alerts, Game windows and Look show a live preview on the right when there is room. The price preview
can show the backpack, Quad, Ritual or the current stash tab. On smaller windows, open
**Live preview** above the settings. Controls that depend on an inactive switch are dimmed.

**Prices** controls the backpack and equipped-slot strips and the layout for each stash tab type. **Panels** controls
totals and summaries. **Game windows** controls league and vendor overlays, including Voyage, the map device, the
Horticrafting Station and the divination card exchange.

The menu follows the active ExileApi theme. The language selector has Auto, RU and EN.
Russian text needs a font with Cyrillic glyphs in ExileApi. The interface displays English until the font supports Cyrillic.

The league list refreshes in the background. The saved league or the character's league is available as soon as the
plugin starts.

Selecting a league manually turns off automatic selection by character. To use a private league, open
**League → All settings**, enable **League name typed by hand**, enter the name and select **Apply**.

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

Cluster jewel passives, Forbidden jewel passives and Foulborn modifiers still use English matching. Sanctum rewards
use the displayed item when ExileApi exposes it and can also match English and common Russian currency captions.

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
- Changing which item types to price updates the open windows, ground labels and price lookup caches.
- Prices are saved in a `NinjaData` folder inside the plugin's own folder under `Plugins/Temp` and reloaded on a timer
  (League > Reload automatically).
- Other plugins can ask for a price through the plugin bridge: `NinjaPrice.GetValue` (an item entity) and
  `NinjaPrice.GetBaseItemTypeValue` (a base item type), both in chaos.
