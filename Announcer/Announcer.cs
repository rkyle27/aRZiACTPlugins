// ============================================================================
//  Announcer - ACT plugin
//  Plays Metem's announcer lines (the game's own voice files, extracted by hand into Sounds\en and Sounds\ja)
//  on duty / PvP events, the way the Dalamud plugin NPCAnnouncer does it - but from ACT log lines.
//  - Works everywhere (not only UCoB).
//  - Sounds go through ACT's "play sound" (so Discord Triggers sends them to Discord).
//  - One sound at a time, never while UCoB TTS is speaking.
//  - Which lines each event plays: Announcer_Lines.txt (same folder as this file).
//
//  (12/12) owner: "1B 2B 3A 4A" - a separate new ACT plugin "Announcer"; PvP events + similar PvE events;
//          announcer sounds wait for UCoB TTS speech, never overlap.
//  (12/12) owner: "Have both en and jp and have it as option for what to use "English" or "Japanese"."
//  (12/12) owner: "then make it just like the plug in announce." - same rules as NPCAnnouncer: after a line, ignore
//          events for cooldown + that line's length; 70% chance; skip an event among the last 3 commented on;
//          a line not among the last 3 played; before the duty starts only victory / wipe / recommence.
//  (12/12) owner picks: 1A (PvP = only me, duties = me + party), 2B (party LB by the LB names in the log),
//          5C (lines tagged with pronouns / boss names left out), 6A, 7B (one tick box per event), 8A, 9A.
// ============================================================================
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Advanced_Combat_Tracker;

[assembly: AssemblyTitle("Announcer")]
[assembly: AssemblyDescription("Metem announcer lines on duty and PvP events, one at a time")]
[assembly: AssemblyVersion("1.0.1.0")]

namespace Announcer
{
    public class AnnouncerPlugin : UserControl, IActPluginV1
    {
        // ------------------------------------------------------------------
        //  Version (same rules as UCoB TTS / Party Cooldowns - Claude ACT\RULES.md)
        // ------------------------------------------------------------------
        const string PluginVersion = "1.0.1";      // (12/12 20:20) Volume setting, starts at 50%
        string pluginPath = "";
        string fileVersion = "";
        DateTime fileVersionAt = DateTime.MinValue;

        // ------------------------------------------------------------------
        //  Events: id (as in Announcer_Lines.txt) + name on the tab
        // ------------------------------------------------------------------
        static readonly string[][] EventList = new string[][]
        {
            new string[] { "MatchStartEvent", "Duty start" },
            new string[] { "MatchVictoryEvent", "Duty complete / victory" },
            new string[] { "MatchLossEvent", "Wipe / loss" },
            new string[] { "DutyRecommenceEvent", "Recommence after a wipe" },
            new string[] { "AllyDeathEvent", "Death (me / party)" },
            new string[] { "AllyResurrectEvent", "Raise (me / party)" },
            new string[] { "AllyLimitBreakEvent", "Limit Break (me / party)" },
            new string[] { "AllyBurstedEvent", "Bursted by enemies" },
            new string[] { "AllyHitByLimitBreakEvent", "Hit by a Limit Break" },
            new string[] { "AllyHitEnemyHardEvent", "Hit an enemy hard / burst" },
            new string[] { "AllyHitUnderGuardEvent", "Hit while under Guard (PvP)" },
            new string[] { "AllyMitUsedEvent", "Mitigation used (PvP)" },
            new string[] { "AllyPulledByDrkEvent", "Pulled by Dark Knight (PvP)" },
            new string[] { "EnemyMissedCcEvent", "Cleansing & dodging CC" },
            new string[] { "EnemyHitCcEvent", "Enemy applied CC" },
            new string[] { "VulnStackDDEvent", "Vuln stack / Damage Down" },
            new string[] { "MaxBattleFeverEvent", "Battle High V / Flying High (PvP)" },
            new string[] { "AllyVprLBEvent", "World Swallower (PvP LB)" },
            new string[] { "AllyPldLBEvent", "Phalanx (PvP LB)" },
            new string[] { "AllyMchLBEvent", "Marksman's Spite (PvP LB)" },
            new string[] { "AllyBlmLBEvent", "Soul Resonance (PvP LB)" },
            new string[] { "AllyMnkLbEvent", "Meteodrive (PvP LB)" },
            new string[] { "AllySchLbEvent", "Seraphism (PvP LB)" },
            new string[] { "AllyRprLBEvent", "Tenebrae Lemurum (PvP LB)" },
            new string[] { "AllyDncLBEvent", "Contradance (PvP LB)" },
            new string[] { "AllyAstLbEvent", "Celestial River (PvP LB)" },
            new string[] { "EnemyDncLBEvent", "Enemy Contradance (PvP)" },
            new string[] { "EnemyBiolysisEvent", "Biolysis from enemies (PvP)" },
            new string[] { "AllyFireEvent", "Rising Phoenix / Flare Star / Scorch (PvP)" },
            new string[] { "AllyPullEvent", "Blota (PvP)" },
            new string[] { "AllyCommunioEvent", "Communio (PvP)" },
            new string[] { "AllyFlarethrowerEvent", "Flarethrower (Rival Wings)" },
            new string[] { "EnemyFlarethrowerEvent", "Enemy Flarethrower (Rival Wings)" },
        };

        // NPCAnnouncer event.json: action events (id, ally/enemy, action ids)
        static readonly object[][] ActionEvents = new object[][]
        {
            new object[] { "AllyVprLBEvent", true, new uint[] { 39190 } },
            new object[] { "AllyPldLBEvent", true, new uint[] { 29069 } },
            new object[] { "AllyMchLBEvent", true, new uint[] { 29415 } },
            new object[] { "AllyBlmLBEvent", true, new uint[] { 29662 } },
            new object[] { "AllyMnkLbEvent", true, new uint[] { 29485 } },
            new object[] { "AllySchLbEvent", true, new uint[] { 41502 } },
            new object[] { "AllyRprLBEvent", true, new uint[] { 29553 } },
            new object[] { "AllyDncLBEvent", true, new uint[] { 29432 } },
            new object[] { "AllyAstLbEvent", true, new uint[] { 29255 } },
            new object[] { "EnemyDncLBEvent", false, new uint[] { 29432 } },
            new object[] { "EnemyBiolysisEvent", false, new uint[] { 29233 } },
            new object[] { "AllyFireEvent", true, new uint[] { 29481, 41480, 41491 } },
            new object[] { "AllyPullEvent", true, new uint[] { 29081 } },
            new object[] { "AllyCommunioEvent", true, new uint[] { 29554 } },
            new object[] { "AllyFlarethrowerEvent", true, new uint[] { 9978 } },
            new object[] { "EnemyFlarethrowerEvent", false, new uint[] { 9978 } },
        };

        // PvE Limit Break names as written in the log (English client) - owner pick 2B
        static readonly string[] LbNames = new string[]
        {
            "Shield Wall", "Stronghold", "Last Bastion", "Land Waker", "Dark Force", "Gunmetal Soul",
            "Healing Wind", "Breath of the Earth", "Pulse of Life", "Angel Feathers", "Astral Stasis", "Techne Makre",
            "Braver", "Bladedance", "Final Heaven", "Chimatsuri", "Dragonsong Dive", "Doom of the Living", "The End",
            "World-swallower",
            "Big Shot", "Desperado", "Sagittarius Arrow", "Satellite Beam", "Crimson Lotus",
            "Skyshard", "Starstorm", "Meteor", "Teraflare", "Vermilion Scourge", "Chromatic Fantasy"
        };
        // PvP Limit Break action ids (NPCAnnouncer event.json LB events)
        static readonly uint[] PvpLbIds = new uint[] { 39190, 29069, 29415, 29662, 29485, 41502, 29553, 29432, 29255 };
        // NPCAnnouncer Data/ActionIds.cs: burst actions (+ its LimitBreaksHitSet and mech actions are not in this list)
        static readonly uint[] BurstIds = new uint[]
        {
            29084, 29094, 29253, 29263, 29392, 29405, 29407, 29408, 29420, 29421, 29478, 29495, 29503, 29506, 29530, 29531,
            29546, 29658, 29671, 29706, 29716, 39187, 39782, 39783, 41430, 41469, 41491, 41495, 41505, 41511, 41964, 42194
        };
        // NPCAnnouncer Data/ActionIds.cs: mitigation actions
        static readonly uint[] MitIds = new uint[] { 29054, 29063, 29066, 29069, 29097, 29236, 29735, 41443, 43244, 43256 };
        const uint SaltedEarth = 29094;
        // status ids (NPCAnnouncer Data/StatusIds.cs)
        const uint StGuard = 3054, StHardenedScales = 4096, StBH5 = 2135, StFlyingHigh = 1730, StTranscendent = 0x1A2;
        // statuses by name (log line 26) - owner pick 6A: approximation of NPCAnnouncer's game-sheet checks
        static readonly string[] VulnNames = new string[] { "Vulnerability Up", "Damage Down" };
        static readonly string[] CcNames = new string[] { "Stun", "Sleep", "Deep Freeze", "Petrification", "Bind", "Heavy", "Slow" };
        // PvP zones by name (log line 01): Crystalline Conflict, Frontline, Rival Wings
        static readonly string[] PvpZones = new string[]
        {
            "Palaistra", "Volcanic Heart", "Cloud Nine", "Clockwork Castletown", "Red Sands", "Bayside Battleground",
            "Borderland Ruins", "Seal Rock", "Fields of Glory", "Onsal Hakair", "Worqor Chirteh",
            "Hidden Gorge", "Astragalos"
        };
        const string WolvesDen = "Wolves' Den Pier";

        // ------------------------------------------------------------------
        //  UI
        // ------------------------------------------------------------------
        Label pluginStatus;
        Label lblVersion;
        Label lblFile;
        Label lblState;
        ComboBox cbTestEvent;
        ListBox lstPlayed;
        System.Windows.Forms.Timer uiTimer;

        // ------------------------------------------------------------------
        //  Settings (remembered - owner pick 9A)
        // ------------------------------------------------------------------
        string folder = "";
        string linesPath = "";
        string settingsPath = "";
        volatile bool enabled = true;
        volatile string language = "en";
        int cooldownSec = 15;     // NPCAnnouncer CooldownSeconds
        int percent = 70;         // NPCAnnouncer Percent
        int repeatEvents = 3;     // NPCAnnouncer RepeatEventCommentaryQueue
        int repeatLines = 3;      // NPCAnnouncer RepeatVoiceLineQueue
        static volatile int volume = 50;   // (12/12 owner "B go") sound volume %, starts at 50
        Dictionary<string, bool> eventOn = new Dictionary<string, bool>();

        // ------------------------------------------------------------------
        //  Lines
        // ------------------------------------------------------------------
        readonly object gate = new object();
        Dictionary<string, List<string>> lines = new Dictionary<string, List<string>>();
        DateTime linesStamp = DateTime.MinValue;
        string linesMessage = "";
        Random rnd = new Random();
        Queue<string> lastEvents = new Queue<string>();
        Queue<string> lastLines = new Queue<string>();
        Dictionary<string, double> wavLength = new Dictionary<string, double>();

        // ------------------------------------------------------------------
        //  Player: one sound at a time
        // ------------------------------------------------------------------
        string pendingFile;           // chosen, waiting to be played (no backlog: one at most)
        string pendingLabel;
        bool playing;
        DateTime lastStart = DateTime.MinValue;
        double lastLength;
        AutoResetEvent playSignal = new AutoResetEvent(false);
        Thread player;
        volatile bool running;
        List<string> playedLog = new List<string>();

        // ------------------------------------------------------------------
        //  Log sources (same as UCoB TTS)
        // ------------------------------------------------------------------
        object ffxivSubscription;
        EventInfo ffxivEvent;
        Delegate ffxivHandler;
        bool actHooked;
        Dictionary<string, bool> seenKeys = new Dictionary<string, bool>();
        Queue<string> seenOrder = new Queue<string>();

        // ------------------------------------------------------------------
        //  Game state from the log
        // ------------------------------------------------------------------
        string myId = "";
        string zoneName = "";
        bool inPvP;
        bool inWolvesDen;
        bool dutyStarted;              // like Dalamud's DutyState.IsDutyStarted (NPCAnnouncer uses it)
        Dictionary<string, bool> party = new Dictionary<string, bool>();
        Dictionary<string, bool> guarded = new Dictionary<string, bool>();
        string curSeq = "";
        Dictionary<string, bool> seqDone = new Dictionary<string, bool>();
        // AllyBurstedEvent (NPCAnnouncer: 4+ different hitters with burst / crit / LB, each within 3 s of the last)
        DateTime burstLastHit = DateTime.MinValue;
        Dictionary<string, bool> burstHitters = new Dictionary<string, bool>();

        // ==================================================================
        //  ACT plugin start / stop
        // ==================================================================
        public void InitPlugin(TabPage pluginScreenSpace, Label pluginStatusText)
        {
            pluginStatus = pluginStatusText;
            try
            {
                ActPluginData me = ActGlobals.oFormActMain.PluginGetSelfData(this);
                if (me != null && me.pluginFile != null) { folder = me.pluginFile.DirectoryName; pluginPath = me.pluginFile.FullName; }
            }
            catch { }
            if (string.IsNullOrEmpty(folder)) folder = Path.GetDirectoryName(Application.ExecutablePath);
            linesPath = Path.Combine(folder, "Announcer_Lines.txt");
            settingsPath = Path.Combine(folder, "Announcer_settings.txt");

            foreach (string[] ev in EventList) eventOn[ev[0]] = true;
            LoadSettings();
            LoadLines();
            BuildUi(pluginScreenSpace);

            running = true;
            player = new Thread(PlayLoop);
            player.IsBackground = true;
            player.Name = "Announcer player";
            player.Start();

            ActGlobals.oFormActMain.OnLogLineRead += OnActLogLine;
            actHooked = true;
            TryHookFfxivPlugin();

            pluginStatus.Text = "Announcer started";
        }

        public void DeInitPlugin()
        {
            running = false;
            playSignal.Set();
            try { if (uiTimer != null) uiTimer.Stop(); } catch { }
            try { if (actHooked) ActGlobals.oFormActMain.OnLogLineRead -= OnActLogLine; } catch { }
            try { if (ffxivEvent != null && ffxivHandler != null) ffxivEvent.RemoveEventHandler(ffxivSubscription, ffxivHandler); } catch { }
            SaveSettings();
            if (pluginStatus != null) pluginStatus.Text = "Announcer stopped";
        }

        // ==================================================================
        //  UI
        // ==================================================================
        void BuildUi(TabPage page)
        {
            this.Dock = DockStyle.Fill;
            this.AutoScroll = true;
            int y = 10;

            Label title = new Label();
            title.Text = "Announcer - Metem's lines on duty / PvP events, one at a time (waits for UCoB TTS)";
            title.AutoSize = true; title.Location = new Point(10, y); title.Font = new Font(this.Font, FontStyle.Bold);
            this.Controls.Add(title); y += 28;

            lblVersion = new Label(); lblVersion.AutoSize = true; lblVersion.Location = new Point(10, y);
            lblVersion.Text = "Version: " + PluginVersion;
            this.Controls.Add(lblVersion); y += 22;

            lblFile = new Label(); lblFile.AutoSize = true; lblFile.Location = new Point(10, y);
            this.Controls.Add(lblFile); y += 22;

            lblState = new Label(); lblState.AutoSize = true; lblState.Location = new Point(10, y);
            this.Controls.Add(lblState); y += 28;

            CheckBox chkOn = new CheckBox(); chkOn.Text = "Announcer on"; chkOn.AutoSize = true; chkOn.Location = new Point(10, y + 2);
            chkOn.Checked = enabled;
            chkOn.CheckedChanged += delegate { enabled = chkOn.Checked; SaveSettings(); };
            this.Controls.Add(chkOn);

            Label lLang = new Label(); lLang.Text = "Language:"; lLang.AutoSize = true; lLang.Location = new Point(160, y + 4);
            this.Controls.Add(lLang);
            ComboBox cbLang = new ComboBox(); cbLang.DropDownStyle = ComboBoxStyle.DropDownList; cbLang.Width = 100;
            cbLang.Location = new Point(230, y);
            cbLang.Items.Add("English"); cbLang.Items.Add("Japanese");
            cbLang.SelectedIndex = language == "ja" ? 1 : 0;
            cbLang.SelectedIndexChanged += delegate { language = cbLang.SelectedIndex == 1 ? "ja" : "en"; SaveSettings(); };
            this.Controls.Add(cbLang);
            y += 34;

            AddNum("Volume (%):", 0, 100, volume, y, delegate(int v) { volume = v; }); y += 28;
            AddNum("Cooldown after a line (seconds, + the line's length):", 0, 600, cooldownSec, y, delegate(int v) { cooldownSec = v; }); y += 28;
            AddNum("Chance to comment on an event (%):", 0, 100, percent, y, delegate(int v) { percent = v; }); y += 28;
            AddNum("Skip an event if it is among the last ... events commented on:", 0, 50, repeatEvents, y, delegate(int v) { repeatEvents = v; }); y += 28;
            AddNum("Never pick a line among the last ... lines played:", 0, 50, repeatLines, y, delegate(int v) { repeatLines = v; }); y += 34;

            Label lTest = new Label(); lTest.Text = "Test:"; lTest.AutoSize = true; lTest.Location = new Point(10, y + 4);
            this.Controls.Add(lTest);
            cbTestEvent = new ComboBox(); cbTestEvent.DropDownStyle = ComboBoxStyle.DropDownList; cbTestEvent.Width = 300;
            cbTestEvent.Location = new Point(50, y);
            foreach (string[] ev in EventList) cbTestEvent.Items.Add(ev[1]);
            cbTestEvent.SelectedIndex = 0;
            this.Controls.Add(cbTestEvent);
            Button btnTest = new Button(); btnTest.Text = "Test"; btnTest.Width = 80; btnTest.Location = new Point(360, y - 1);
            btnTest.Click += delegate
            {
                int i = cbTestEvent.SelectedIndex;
                if (i >= 0) TestEvent(EventList[i][0], EventList[i][1]);
            };
            this.Controls.Add(btnTest);
            y += 34;

            GroupBox gEvents = new GroupBox(); gEvents.Text = "Events"; gEvents.Location = new Point(10, y);
            int rows = (EventList.Length + 2) / 3;
            gEvents.Size = new Size(930, 26 + rows * 24);
            for (int i = 0; i < EventList.Length; i++)
            {
                string id = EventList[i][0];
                CheckBox c = new CheckBox(); c.Text = EventList[i][1]; c.AutoSize = true;
                c.Location = new Point(10 + (i / rows) * 305, 20 + (i % rows) * 24);
                c.Checked = eventOn[id];
                c.CheckedChanged += delegate { lock (gate) { eventOn[id] = c.Checked; } SaveSettings(); };
                gEvents.Controls.Add(c);
            }
            this.Controls.Add(gEvents);
            y += gEvents.Height + 10;

            Label lPlayed = new Label(); lPlayed.Text = "Last lines:"; lPlayed.AutoSize = true; lPlayed.Location = new Point(10, y);
            this.Controls.Add(lPlayed); y += 20;
            lstPlayed = new ListBox(); lstPlayed.Location = new Point(10, y); lstPlayed.Size = new Size(930, 200);
            this.Controls.Add(lstPlayed);

            page.Controls.Add(this);

            uiTimer = new System.Windows.Forms.Timer();
            uiTimer.Interval = 1000;
            uiTimer.Tick += delegate { RefreshUi(); };
            uiTimer.Start();
            RefreshUi();
        }

        delegate void IntSet(int v);
        void AddNum(string text, int min, int max, int value, int y, IntSet set)
        {
            Label l = new Label(); l.Text = text; l.AutoSize = true; l.Location = new Point(10, y + 3);
            this.Controls.Add(l);
            NumericUpDown n = new NumericUpDown(); n.Minimum = min; n.Maximum = max; n.Width = 70; n.Location = new Point(400, y);
            n.Value = Math.Max(min, Math.Min(max, value));
            n.ValueChanged += delegate { set((int)n.Value); SaveSettings(); };
            this.Controls.Add(n);
        }

        // the PluginVersion written in the plugin's .cs file on disk ("" = not found)
        string ReadFileVersion()
        {
            try
            {
                if (pluginPath.Length == 0 || !File.Exists(pluginPath)) return "";
                foreach (string line in File.ReadAllLines(pluginPath))
                {
                    int i = line.IndexOf("const string PluginVersion = \"");
                    if (i < 0) continue;
                    int a = i + "const string PluginVersion = \"".Length;
                    int b = line.IndexOf('"', a);
                    if (b > a) return line.Substring(a, b - a);
                }
            }
            catch { }
            return "";
        }

        void RefreshUi()
        {
            try
            {
                if (ffxivEvent == null) TryHookFfxivPlugin();
                // the lines file reloads by itself when it is saved
                try
                {
                    if (File.Exists(linesPath) && File.GetLastWriteTime(linesPath) != linesStamp) LoadLines();
                }
                catch { }
                if ((DateTime.Now - fileVersionAt).TotalSeconds >= 10)
                {
                    fileVersionAt = DateTime.Now;
                    fileVersion = ReadFileVersion();
                }
                if (fileVersion.Length == 0 || fileVersion == PluginVersion)
                    lblVersion.Text = "Version: " + PluginVersion + (fileVersion.Length > 0 ? " (latest)" : "");
                else
                    lblVersion.Text = "Version: " + PluginVersion + " (running) - latest build: " + fileVersion + " - untick and re-tick Announcer.cs to update";
                lblFile.Text = "Lines file: " + linesPath + "   (" + linesMessage + ")   |   Sounds: " + Path.Combine(folder, "Sounds");
                string zn, st;
                bool pvp, started;
                lock (gate) { zn = zoneName; pvp = inPvP; started = dutyStarted; st = playing ? "playing" : (pendingFile != null ? "waiting for UCoB TTS" : "idle"); }
                lblState.Text = "FFXIV plugin: " + (ffxivEvent != null ? "connected" : "waiting for it to load") +
                                "   |   Zone: " + (zn.Length > 0 ? zn : "?") + (pvp ? " (PvP)" : "") +
                                "   |   Duty started: " + (started ? "yes" : "no") +
                                "   |   UCoB TTS speaking: " + (UcobSpeaking() ? "yes" : "no") +
                                "   |   Player: " + st;
                List<string> copy;
                lock (gate) { copy = new List<string>(playedLog); }
                if (lstPlayed.Items.Count != copy.Count || (copy.Count > 0 && (string)lstPlayed.Items[0] != copy[0]))
                {
                    lstPlayed.BeginUpdate();
                    lstPlayed.Items.Clear();
                    foreach (string s in copy) lstPlayed.Items.Add(s);
                    lstPlayed.EndUpdate();
                }
            }
            catch { }
        }

        // ==================================================================
        //  Settings
        // ==================================================================
        void LoadSettings()
        {
            try
            {
                if (!File.Exists(settingsPath)) return;
                foreach (string raw in File.ReadAllLines(settingsPath))
                {
                    int eq = raw.IndexOf('=');
                    if (eq < 1) continue;
                    string k = raw.Substring(0, eq).Trim();
                    string v = raw.Substring(eq + 1).Trim();
                    int n;
                    bool isNum = int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out n);
                    if (k == "enabled" && isNum) enabled = n != 0;
                    else if (k == "language") language = v == "ja" ? "ja" : "en";
                    else if (k == "cooldown" && isNum) cooldownSec = Math.Max(0, Math.Min(600, n));
                    else if (k == "volume" && isNum) volume = Math.Max(0, Math.Min(100, n));
                    else if (k == "percent" && isNum) percent = Math.Max(0, Math.Min(100, n));
                    else if (k == "repeatevents" && isNum) repeatEvents = Math.Max(0, Math.Min(50, n));
                    else if (k == "repeatlines" && isNum) repeatLines = Math.Max(0, Math.Min(50, n));
                    else if (k.StartsWith("ev.") && isNum && eventOn.ContainsKey(k.Substring(3))) eventOn[k.Substring(3)] = n != 0;
                }
            }
            catch { }
        }

        void SaveSettings()
        {
            try
            {
                StringBuilder sb = new StringBuilder();
                sb.Append("enabled=" + (enabled ? "1" : "0") + "\r\n");
                sb.Append("language=" + language + "\r\n");
                sb.Append("volume=" + volume.ToString(CultureInfo.InvariantCulture) + "\r\n");
                sb.Append("cooldown=" + cooldownSec.ToString(CultureInfo.InvariantCulture) + "\r\n");
                sb.Append("percent=" + percent.ToString(CultureInfo.InvariantCulture) + "\r\n");
                sb.Append("repeatevents=" + repeatEvents.ToString(CultureInfo.InvariantCulture) + "\r\n");
                sb.Append("repeatlines=" + repeatLines.ToString(CultureInfo.InvariantCulture) + "\r\n");
                lock (gate)
                {
                    foreach (string[] ev in EventList) sb.Append("ev." + ev[0] + "=" + (eventOn[ev[0]] ? "1" : "0") + "\r\n");
                }
                File.WriteAllText(settingsPath, sb.ToString());
            }
            catch { }
        }

        // ==================================================================
        //  Announcer_Lines.txt
        // ==================================================================
        void LoadLines()
        {
            Dictionary<string, List<string>> map = new Dictionary<string, List<string>>();
            try
            {
                if (!File.Exists(linesPath))
                {
                    linesMessage = "not found";
                    linesStamp = DateTime.MinValue;
                    lock (gate) { lines = map; }
                    return;
                }
                linesStamp = File.GetLastWriteTime(linesPath);
                string cur = null;
                int count = 0;
                foreach (string raw in File.ReadAllLines(linesPath))
                {
                    string s = raw;
                    int hash = s.IndexOf('#');
                    if (hash >= 0) s = s.Substring(0, hash);
                    s = s.Trim();
                    if (s.Length == 0) continue;
                    if (s.StartsWith("[") && s.EndsWith("]"))
                    {
                        cur = s.Substring(1, s.Length - 2).Trim();
                        if (!map.ContainsKey(cur)) map[cur] = new List<string>();
                        continue;
                    }
                    if (cur == null) continue;
                    if (s.EndsWith(".wav", StringComparison.OrdinalIgnoreCase)) s = s.Substring(0, s.Length - 4);
                    if (!map[cur].Contains(s)) { map[cur].Add(s); count++; }
                }
                linesMessage = count + " lines for " + map.Count + " events, loaded " + DateTime.Now.ToString("HH:mm:ss");
            }
            catch (Exception ex)
            {
                linesMessage = "error: " + ex.Message;
            }
            lock (gate) { lines = map; }
        }

        // ==================================================================
        //  Log line sources (same way as UCoB TTS)
        // ==================================================================
        void TryHookFfxivPlugin()
        {
            if (ffxivEvent != null) return;
            try
            {
                foreach (ActPluginData d in ActGlobals.oFormActMain.ActPlugins)
                {
                    if (d.pluginObj == null || d.pluginFile == null) continue;
                    if (!d.pluginFile.Name.Equals("FFXIV_ACT_Plugin.dll", StringComparison.OrdinalIgnoreCase)) continue;
                    PropertyInfo pi = d.pluginObj.GetType().GetProperty("DataSubscription");
                    if (pi == null) continue;
                    object sub = pi.GetValue(d.pluginObj, null);
                    if (sub == null) continue;
                    EventInfo ev = FindEvent(sub.GetType(), "ParsedLogLine");
                    if (ev == null) continue;
                    MethodInfo mi = typeof(AnnouncerPlugin).GetMethod("OnParsedLogLine", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                    Delegate h = Delegate.CreateDelegate(ev.EventHandlerType, this, mi);
                    ev.AddEventHandler(sub, h);
                    ffxivSubscription = sub; ffxivEvent = ev; ffxivHandler = h;
                    return;
                }
            }
            catch { }
        }

        static EventInfo FindEvent(Type t, string name)
        {
            EventInfo ev = t.GetEvent(name);
            if (ev != null) return ev;
            foreach (Type it in t.GetInterfaces())
            {
                ev = it.GetEvent(name);
                if (ev != null) return ev;
            }
            return null;
        }

        // FFXIV plugin: network-format lines ("21|time|...")
        public void OnParsedLogLine(uint sequence, int messagetype, string message)
        {
            if (message == null) return;
            Feed(message);
        }

        // ACT: the same lines; used for any line the FFXIV plugin event does not pass on
        void OnActLogLine(bool isImport, LogLineEventArgs e)
        {
            if (isImport || e == null) return;
            string raw = e.originalLogLine;
            if (string.IsNullOrEmpty(raw) || raw.Length < 4) return;
            if (!char.IsDigit(raw[0]) || raw.IndexOf('|') < 2 || raw.IndexOf('|') > 3) return;
            Feed(raw);
        }

        // both sources go through here; a line already seen is skipped. Only light work here (never blocks: no sound, no waiting).
        void Feed(string line)
        {
            try
            {
                lock (gate)
                {
                    string key = line;
                    int last = line.LastIndexOf('|');
                    if (last > 0 && line.Length - last - 1 == 16) key = line.Substring(0, last);
                    if (seenKeys.ContainsKey(key)) return;
                    seenKeys[key] = true;
                    seenOrder.Enqueue(key);
                    while (seenOrder.Count > 4000) seenKeys.Remove(seenOrder.Dequeue());
                    ProcessLine(line.Split('|'));
                }
            }
            catch { }
        }

        // ==================================================================
        //  Line handling -> events (called with gate held)
        // ==================================================================
        static string F(string[] p, int i) { return i < p.Length ? p[i] : ""; }

        static uint Hex(string s)
        {
            uint v;
            if (uint.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out v)) return v;
            return 0;
        }

        static DateTime Time(string s)
        {
            DateTime t;
            if (DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.None, out t)) return t;
            return DateTime.Now;
        }

        static bool InList(uint[] list, uint v)
        {
            foreach (uint x in list) if (x == v) return true;
            return false;
        }

        static bool InNames(string[] list, string v)
        {
            foreach (string x in list) if (string.Equals(x, v, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        // me always; party members too, but in PvP only me (owner pick 1A = NPCAnnouncer defaults)
        bool Monitored(string id)
        {
            if (id.Length == 0) return false;
            if (myId.Length > 0 && string.Equals(id, myId, StringComparison.OrdinalIgnoreCase)) return true;
            if (inPvP) return false;
            return party.ContainsKey(id.ToUpperInvariant());
        }

        static bool IsLb(uint actionId, string actionName)
        {
            return InNames(LbNames, actionName) || InList(PvpLbIds, actionId);
        }

        void ProcessLine(string[] p)
        {
            if (p.Length < 3) return;
            string type = p[0];

            if (type == "01")       // zone change
            {
                zoneName = F(p, 3);
                inWolvesDen = zoneName.IndexOf(WolvesDen, StringComparison.OrdinalIgnoreCase) >= 0;
                inPvP = false;
                foreach (string z in PvpZones) if (zoneName.IndexOf(z, StringComparison.OrdinalIgnoreCase) >= 0) inPvP = true;
                dutyStarted = false;
                guarded.Clear();
                burstHitters.Clear();
                return;
            }
            if (type == "02") { myId = F(p, 2).ToUpperInvariant(); return; }
            if (type == "11")       // party list
            {
                int cnt; if (!int.TryParse(F(p, 2), out cnt)) return;
                party.Clear();
                for (int i = 0; i < cnt; i++) { string id = F(p, 3 + i); if (id.Length > 0) party[id.ToUpperInvariant()] = true; }
                return;
            }
            if (type == "33")       // director: duty start / complete / wipe / recommence
            {
                string cmd = F(p, 3).ToUpperInvariant();
                if (cmd == "40000001") { dutyStarted = true; OnEvent("MatchStartEvent"); }
                else if (cmd == "40000003") { dutyStarted = false; OnEvent("MatchVictoryEvent"); }
                else if (cmd == "40000005") { dutyStarted = false; OnEvent("MatchLossEvent"); }
                else if (cmd == "40000006") { dutyStarted = true; OnEvent("DutyRecommenceEvent"); }
                return;
            }
            if (type == "25")       // death
            {
                if (Monitored(F(p, 2))) OnEvent("AllyDeathEvent");
                return;
            }
            if (type == "26")       // status gained
            {
                uint st = Hex(F(p, 2));
                string stName = F(p, 3);
                string target = F(p, 7);
                if (st == StGuard || st == StHardenedScales) guarded[target.ToUpperInvariant()] = true;
                if (!Monitored(target)) return;
                if (st == StTranscendent) OnEvent("AllyResurrectEvent");
                else if (st == StBH5 || st == StFlyingHigh) OnEvent("MaxBattleFeverEvent");
                else if (InNames(VulnNames, stName)) OnEvent("VulnStackDDEvent");
                else if (InNames(CcNames, stName)) OnEvent("EnemyHitCcEvent");
                return;
            }
            if (type == "30")       // status lost
            {
                uint st = Hex(F(p, 2));
                if (st == StGuard || st == StHardenedScales) guarded.Remove(F(p, 7).ToUpperInvariant());
                return;
            }
            if (type == "21" || type == "22")
            {
                ActionLine(p);
                return;
            }
        }

        // once per action (one sequence number) per event, even when line 22 lists many targets
        bool FirstForSeq(string evId)
        {
            if (seqDone.ContainsKey(evId)) return false;
            seqDone[evId] = true;
            return true;
        }

        void Fire(string evId)
        {
            if (FirstForSeq(evId)) OnEvent(evId);
        }

        void ActionLine(string[] p)
        {
            string src = F(p, 2).ToUpperInvariant();
            uint act = Hex(F(p, 4));
            string actName = F(p, 5);
            string tgt = F(p, 6).ToUpperInvariant();
            string seq = F(p, 44);
            if (seq != curSeq) { curSeq = seq; seqDone.Clear(); }

            bool selfHit = src == tgt;
            bool srcMine = Monitored(src);
            bool tgtMine = Monitored(tgt);
            bool lb = IsLb(act, actName);
            bool burst = InList(BurstIds, act);

            // effect pairs: flags (low byte = effect type, 0x2000 crit, 0x4000 direct hit) + value
            bool crit = false, pulled = false, noEffect = false;
            for (int i = 8; i + 1 <= 23; i += 2)
            {
                uint fl = Hex(F(p, i));
                if (fl == 0) continue;
                if (((fl >> 8) & 0x60) != 0) crit = true;
                uint et = fl & 0xFF;
                if (et == 32) pulled = true;      // KbAndDrawIn
                if (et == 20) noEffect = true;    // StatusNoEffect
            }

            // NPCAnnouncer action events (event.json)
            foreach (object[] ae in ActionEvents)
            {
                uint[] ids = (uint[])ae[2];
                if (!InList(ids, act)) continue;
                bool ally = (bool)ae[1];
                if (ally ? srcMine : tgtMine) Fire((string)ae[0]);
            }

            if (srcMine && lb) Fire("AllyLimitBreakEvent");
            if (!selfHit && tgtMine && lb) Fire("AllyHitByLimitBreakEvent");
            if (!selfHit && srcMine && ((crit && inPvP) || lb || burst)) Fire("AllyHitEnemyHardEvent");
            if (!selfHit && tgtMine && guarded.ContainsKey(tgt)) Fire("AllyHitUnderGuardEvent");
            if (srcMine && InList(MitIds, act)) Fire("AllyMitUsedEvent");
            if (act == SaltedEarth && tgtMine && pulled) Fire("AllyPulledByDrkEvent");
            if (tgtMine && noEffect) Fire("EnemyMissedCcEvent");

            // AllyBurstedEvent - NPCAnnouncer's rule, checked once per action
            if (!selfHit && tgtMine && FirstForSeq("#burstcheck"))
            {
                DateTime now = Time(F(p, 1));
                if ((now - burstLastHit).TotalSeconds > 3) burstHitters.Clear();
                if (!burstHitters.ContainsKey(src) && (burst || crit || lb))
                {
                    if (burstHitters.Count > 3)
                    {
                        burstHitters.Clear();
                        Fire("AllyBurstedEvent");
                    }
                    else
                    {
                        burstHitters[src] = true;
                        burstLastHit = now;
                    }
                }
            }
        }

        // ==================================================================
        //  Deciding to comment (NPCAnnouncer's rules) - called with gate held, never waits
        // ==================================================================
        void OnEvent(string evId)
        {
            if (!enabled) return;
            bool on;
            if (!eventOn.TryGetValue(evId, out on) || !on) return;
            if (inWolvesDen) return;
            // cooldown: nothing while a line waits / plays, then cooldown + that line's length
            if (pendingFile != null || playing) return;
            if ((DateTime.Now - lastStart).TotalSeconds < cooldownSec + lastLength) return;
            // before the duty has started only victory / wipe / recommence
            if (!dutyStarted && evId != "MatchVictoryEvent" && evId != "MatchLossEvent" && evId != "DutyRecommenceEvent") return;
            // chance
            if (rnd.Next(100) < 100 - percent) return;
            // not an event among the last ones commented on
            if (lastEvents.Contains(evId)) return;
            ChooseAndQueue(evId, evId, false);
        }

        // Test button: plays a random line of the event, skipping the chance / cooldown / repeat-event rules
        void TestEvent(string evId, string name)
        {
            lock (gate)
            {
                if (pendingFile != null || playing) { AddPlayed("TEST " + name + ": busy - a line is playing or waiting"); return; }
                ChooseAndQueue(evId, "TEST " + name, true);
            }
        }

        // called with gate held
        void ChooseAndQueue(string evId, string label, bool test)
        {
            List<string> list;
            if (!lines.TryGetValue(evId, out list) || list.Count == 0)
            {
                if (test) AddPlayed(label + ": no lines in Announcer_Lines.txt");
                return;
            }
            string dir = Path.Combine(Path.Combine(folder, "Sounds"), language);
            List<string> cands = new List<string>();
            foreach (string n in list)
            {
                if (!test && lastLines.Contains(n)) continue;      // the Test button skips this rule too (NPCAnnouncer's "bypass")
                if (!File.Exists(Path.Combine(dir, n + ".wav"))) continue;
                cands.Add(n);
            }
            if (cands.Count == 0)
            {
                if (test) AddPlayed(label + ": no sound file found (or all played just now) in " + dir);
                return;
            }
            string pick = cands[rnd.Next(cands.Count)];
            lastEvents.Enqueue(evId);
            while (lastEvents.Count > repeatEvents) lastEvents.Dequeue();
            lastLines.Enqueue(pick);
            while (lastLines.Count > repeatLines) lastLines.Dequeue();
            pendingFile = Path.Combine(dir, pick + ".wav");
            pendingLabel = label + ": " + pick + (language == "ja" ? " (ja)" : " (en)");
            playSignal.Set();
        }

        void AddPlayed(string s)
        {
            playedLog.Insert(0, DateTime.Now.ToString("HH:mm:ss") + "  " + s);
            if (playedLog.Count > 200) playedLog.RemoveAt(playedLog.Count - 1);
        }

        // ==================================================================
        //  Player thread: one sound at a time, never while UCoB TTS speaks
        // ==================================================================
        void PlayLoop()
        {
            while (running)
            {
                string file, label;
                lock (gate) { file = pendingFile; label = pendingLabel; }
                if (file == null) { playSignal.WaitOne(500); continue; }
                if (UcobSpeaking()) { Thread.Sleep(100); continue; }
                double len = WavSeconds(file);
                lock (gate)
                {
                    playing = true;
                    lastStart = DateTime.Now;
                    lastLength = len;
                    AddPlayed(label + "  (" + len.ToString("0.0", CultureInfo.InvariantCulture) + " s)");
                }
                PlayWav(file);
                if (len > 0) Thread.Sleep((int)(len * 1000));
                lock (gate) { playing = false; pendingFile = null; pendingLabel = null; }
            }
        }

        // ACT's own "play sound" (Discord Triggers replaces what it does, so the sound goes to Discord when that is on)
        // (12/12 1.0.1) the ways that take a volume are tried first, so the Volume setting is used;
        // PlaySound(file) without a volume is only the last fallback
        static void PlayWav(string file)
        {
            try
            {
                object main = ActGlobals.oFormActMain;
                Type t = main.GetType();
                int vol = volume;
                object del = null;
                FieldInfo fi = t.GetField("PlaySoundMethod");
                if (fi != null) del = fi.GetValue(main);
                if (del == null)
                {
                    PropertyInfo pi = t.GetProperty("PlaySoundMethod");
                    if (pi != null) del = pi.GetValue(main, null);
                }
                Delegate d = del as Delegate;
                if (d != null)
                {
                    ParameterInfo[] ps = d.GetType().GetMethod("Invoke").GetParameters();
                    if (ps.Length == 2 && ps[0].ParameterType == typeof(string) && ps[1].ParameterType == typeof(int))
                    {
                        d.DynamicInvoke(new object[] { file, vol });
                        return;
                    }
                }
                MethodInfo m = t.GetMethod("PlaySound", new Type[] { typeof(string), typeof(int) });
                if (m != null) { m.Invoke(main, new object[] { file, vol }); return; }
                m = t.GetMethod("PlaySound", new Type[] { typeof(string) });
                if (m != null) m.Invoke(main, new object[] { file });
            }
            catch { }
        }

        // length of a .wav from its header (data size / bytes per second); remembered per file
        double WavSeconds(string file)
        {
            lock (gate)
            {
                double known;
                if (wavLength.TryGetValue(file, out known)) return known;
            }
            double sec = 0;
            try
            {
                using (FileStream fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (BinaryReader br = new BinaryReader(fs))
                {
                    if (Encoding.ASCII.GetString(br.ReadBytes(4)) == "RIFF")
                    {
                        br.ReadUInt32();
                        br.ReadBytes(4);   // WAVE
                        uint byteRate = 0;
                        while (fs.Position + 8 <= fs.Length)
                        {
                            string id = Encoding.ASCII.GetString(br.ReadBytes(4));
                            uint size = br.ReadUInt32();
                            if (id == "fmt ")
                            {
                                long start = fs.Position;
                                br.ReadUInt16(); br.ReadUInt16(); br.ReadUInt32();
                                byteRate = br.ReadUInt32();
                                fs.Position = start + size + (size & 1);
                            }
                            else if (id == "data")
                            {
                                if (byteRate > 0) sec = (double)size / byteRate;
                                break;
                            }
                            else fs.Position += size + (size & 1);
                        }
                    }
                }
            }
            catch { }
            lock (gate) { wavLength[file] = sec; }
            return sec;
        }

        // UCoB TTS 1.0.3+: public static bool IsSpeaking (not loaded = not speaking)
        static bool UcobSpeaking()
        {
            try
            {
                foreach (ActPluginData d in ActGlobals.oFormActMain.ActPlugins)
                {
                    if (d.pluginObj == null) continue;
                    Type t = d.pluginObj.GetType();
                    if (t.Name != "UCoBTTSPlugin") continue;
                    PropertyInfo pi = t.GetProperty("IsSpeaking", BindingFlags.Public | BindingFlags.Static);
                    if (pi == null) return false;
                    object v = pi.GetValue(null, null);
                    return v is bool && (bool)v;
                }
            }
            catch { }
            return false;
        }
    }
}
