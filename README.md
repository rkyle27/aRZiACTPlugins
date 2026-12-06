# aRZi's ACT plugins

Plugins for [ACT (Advanced Combat Tracker)](https://advancedcombattracker.com/) with the FFXIV parsing plugin, for Final Fantasy XIV.

| Plugin | What it does |
|---|---|
| [UCoB TTS](UCoBTTS) | Spoken callouts (text-to-speech only, no text, no timeline) for The Unending Coil of Bahamut (Ultimate). Calls party members by first name, one callout at a time. |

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

## Privacy
UCoB TTS reads ACT's combat log in your own ACT, only while you are in UCoB. It sends nothing anywhere and has no network code.

## License
[AGPL-3.0](LICENSE). Author: aRZi.
