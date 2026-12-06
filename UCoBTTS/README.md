# UCoB TTS - how to use

Speech-only callouts for The Unending Coil of Bahamut (Ultimate), through ACT's own TTS
(so Discord Triggers reads them, the same way it reads cactbot).

## Install (once)
1. In cactbot, turn its TTS off for UCoB (you said you'd do this) so the two don't both talk.
2. ACT -> Plugins tab -> "Browse..." -> pick `UCoBTTS.cs` in this folder -> "Add/Enable Plugin".
   ACT compiles the file itself. If ACT shows an error instead, send me a screenshot of it.
3. A new tab "UCoBTTS.cs" appears. Press "Test speech": you should hear 3 callouts, one after the other.

## Files in this folder
- `UCoBTTS.cs` - the plugin.
- `UCoB_Callouts.txt` - every callout. Edit it in Notepad (button "Open callout file" in the tab).
  Saving the file reloads it by itself.
- `UCoBTTS_settings.txt` - created by the plugin (speech speed settings).

## Editing callouts
One line = one callout:  `when [options] | what to say`
- turn a callout off: put `#` at the start of the line
- add a callout: write a new line (the top of the file explains every word you can use)
- change how a word is spoken: `say AoE = A-O-E`

## No overlapping
ACT's TTS does not report when speech has finished, so the plugin waits
(letters x "speech length per letter" + "pause after each callout") before the next one.
If Discord Triggers' voice is slower than that and callouts still overlap, raise "speech length per letter".
On a wipe, callouts not yet spoken are dropped.

## Twister before the cast
- 1st Twister: said 6.6 s after the pull (cast starts at about 10.7 s).
- Every later Twister: said when Twintania starts her 2nd Generate (Hatch) since the last Twister,
  about 4 s before the Twister cast. Pushing her below 45% restarts the count.
  If she is pushed below 45% within those 4 s, that Twister never comes (the game cancels it),
  so "Twister" can be said once with no Twister after it.
