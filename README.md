# aRZi's ACT plugins

Plugins for [ACT (Advanced Combat Tracker)](https://advancedcombattracker.com/) with the FFXIV parsing plugin, for Final Fantasy XIV.

| Plugin | What it does |
|---|---|
| [UCoB TTS](UCoBTTS) | Spoken callouts (text-to-speech only, no text, no timeline) for The Unending Coil of Bahamut (Ultimate). Calls party members by first name, one callout at a time. |
| [Party Cooldowns](PartyCooldowns) | An overlay with your party's job icons and their important cooldowns (party buffs, mitigation, healer cooldowns and more). A Dalamud version is in [aRZiDalamudPlugins](https://github.com/rkyle27/aRZiDalamudPlugins). |
| [Announcer](Announcer) | Plays the game's own PvP announcer (Metem) voice lines on events like duty start, victory, wipe, deaths, raises and Limit Breaks, in English or Japanese, the way the Dalamud plugin NPCAnnouncer does. |

## UCoB TTS - install

1. Download the two files into one folder (right-click → "Save link as…"):
   - [UCoBTTS.cs](https://raw.githubusercontent.com/rkyle27/aRZiACTPlugins/main/UCoBTTS/UCoBTTS.cs)
   - [UCoB_Callouts.txt](https://raw.githubusercontent.com/rkyle27/aRZiACTPlugins/main/UCoBTTS/UCoB_Callouts.txt)
2. In ACT: **Plugins** tab → **Browse…** → pick `UCoBTTS.cs` → **Add/Enable Plugin**. ACT compiles the file itself.
3. A new tab **UCoBTTS.cs** appears. Press **Test speech**: you should hear 3 callouts, one after the other.
4. If another plugin (for example cactbot) also speaks UCoB callouts, turn its text-to-speech off for UCoB so they don't talk over each other.

The speech goes through ACT's own text-to-speech, so tools that read ACT's TTS (for example Discord Triggers) read it too.

### Changing the callouts
Every callout is one line in `UCoB_Callouts.txt` (button **Open callout file** in the tab). Put `#` at the start of a line to turn it off; the top of the file explains everything. Saving the file reloads it by itself.

### Speed
ACT's TTS doesn't report when speech has finished, so the plugin waits (letters × "speech length per letter" + "pause after each callout") before the next callout. If callouts still overlap, raise "speech length per letter" in the tab.

## Party Cooldowns - install

1. Download the two files into one folder (right-click → "Save link as…"):
   - [PartyCooldowns.cs](https://raw.githubusercontent.com/rkyle27/aRZiACTPlugins/main/PartyCooldowns/PartyCooldowns.cs)
   - [PartyCooldowns_Skills.txt](https://raw.githubusercontent.com/rkyle27/aRZiACTPlugins/main/PartyCooldowns/PartyCooldowns_Skills.txt)
2. In ACT: **Plugins** tab → **Browse…** → pick `PartyCooldowns.cs` → **Add/Enable Plugin**.
3. A new tab **PartyCooldowns.cs** appears with all settings, and the overlay appears on screen. Tick **Show a test party** to see it working, then untick it.

The skill list (`PartyCooldowns_Skills.txt`) has one skill per line; the top of the file explains everything. Saving it reloads it by itself. More in the plugin's [README](PartyCooldowns/README.md).

## Announcer - install

1. Download the three files into one folder (right-click → "Save link as…"):
   - [Announcer.cs](https://raw.githubusercontent.com/rkyle27/aRZiACTPlugins/main/Announcer/Announcer.cs)
   - [Announcer_Lines.txt](https://raw.githubusercontent.com/rkyle27/aRZiACTPlugins/main/Announcer/Announcer_Lines.txt)
   - [README.md](https://raw.githubusercontent.com/rkyle27/aRZiACTPlugins/main/Announcer/README.md)
2. The voice files are **not** in this repository (they are Square Enix game audio). Put them in `Sounds\en` and `Sounds\ja` next to `Announcer.cs` as `.wav` files; the file names are listed in `Announcer_Lines.txt`. See the plugin's [README](Announcer/README.md).
3. In ACT: **Plugins** tab → **Browse…** → pick `Announcer.cs` → **Add/Enable Plugin**.

## Privacy
- **UCoB TTS** reads ACT's combat log in your own ACT, only while you are in UCoB. It sends nothing anywhere and has no network code.
- **Party Cooldowns** reads ACT's combat log in your own ACT. Its only network use: the first time, it downloads the skill and job icons from XIVAPI (v2.xivapi.com) into its `Icons` folder and keeps them there. Those requests ask only for the icon; nothing about you or your party is sent.

- **Announcer** reads ACT's combat log in your own ACT and plays sound files from its own folder. It sends nothing anywhere and has no network code.

## License
[AGPL-3.0](LICENSE). Author: aRZi.
