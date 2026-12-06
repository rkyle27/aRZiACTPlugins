# aRZi's ACT plugins

Plugins for [ACT (Advanced Combat Tracker)](https://advancedcombattracker.com/) with the FFXIV parsing plugin, for Final Fantasy XIV.

| Plugin | What it does |
|---|---|
| [UCoB TTS](UCoBTTS) | Spoken callouts (text-to-speech only, no text, no timeline) for The Unending Coil of Bahamut (Ultimate). Calls party members by first name, one callout at a time. |
| [Party Cooldowns](PartyCooldowns) | An overlay with your party's job icons and their important cooldowns (party buffs, mitigation, healer cooldowns and more). A Dalamud version is in [aRZiDalamudPlugins](https://github.com/rkyle27/aRZiDalamudPlugins). |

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

## Privacy
- **UCoB TTS** reads ACT's combat log in your own ACT, only while you are in UCoB. It sends nothing anywhere and has no network code.
- **Party Cooldowns** reads ACT's combat log in your own ACT. Its only network use: the first time, it downloads the skill and job icons from XIVAPI (v2.xivapi.com) into its `Icons` folder and keeps them there. Those requests ask only for the icon; nothing about you or your party is sent.

## License
[AGPL-3.0](LICENSE). Author: aRZi.
