// ============================================================================
//  UCoB TTS - ACT plugin
//  Speech-only callouts for The Unending Coil of Bahamut (Ultimate).
//  - Works only inside UCoB, silent everywhere else.
//  - Speaks through ACT's own TTS (so Discord Triggers reads it, like cactbot).
//  - Never says "you": always party members' first names.
//  - Callouts never overlap: each waits until the one before is done.
//  - All callouts come from UCoB_Callouts.txt (same folder as this file).
//
//  (12/06) owner: first version.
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

[assembly: AssemblyTitle("UCoB TTS")]
[assembly: AssemblyDescription("Speech-only UCoB callouts with first names, one at a time")]
[assembly: AssemblyVersion("1.0.3.0")]

namespace UCoBTTS
{
    // One line of UCoB_Callouts.txt
    public class Callout
    {
        public string Kind;        // pull cast hit marker buff yell special
        public string Arg;         // id / seconds / special name
        public bool Gather;
        public double Delay;
        public bool Once;
        public int Nth;            // (12/06) owner: only the Nth time (0 = every time)
        public string Trio;        // (12/06) owner: only during this Bahamut Prime trio ("" = any time)
        public string[] Ids;       // (12/06) owner: one or more ids, written as 195C,195D
        public string Say;
        public int LineNo;
    }

    public class Pending
    {
        public DateTime Due;
        public Action Run;
    }

    public class UCoBTTSPlugin : UserControl, IActPluginV1
    {
        // ------------------------------------------------------------------
        //  UI
        // ------------------------------------------------------------------
        Label pluginStatus;
        Label lblSource;
        Label lblFile;
        Label lblState;
        NumericUpDown nudPerLetter;
        NumericUpDown nudGap;
        ListBox lstSaid;
        System.Windows.Forms.Timer uiTimer;

        // ------------------------------------------------------------------
        //  Files / settings
        // ------------------------------------------------------------------
        string folder = "";
        string calloutPath = "";
        string settingsPath = "";
        DateTime calloutStamp = DateTime.MinValue;
        DateTime lastFileCheck = DateTime.MinValue;
        string fileMessage = "";
        double perLetter = 0.07;   // seconds of speech per letter (estimate)
        double gapAfter = 0.3;     // pause after each callout
        // (12/07) owner: "Can you make it so version updates depends on impact of the change? I wanna see what version actually im using
        // versus latest build." -> "A." (no label).  3rd number = fixes / small adjustments, 2nd = big updates, 1st = only when the owner
        // says (Claude ACT\RULES.md).  The tab shows this running version and the one written in the .cs file in the Plugins folder.
        const string PluginVersion = "1.0.3";      // (12/12) IsSpeaking for the Announcer plugin
        string pluginPath = "";
        string fileVersion = "";
        DateTime fileVersionAt = DateTime.MinValue;
        Label lblVersion;
        bool sayThunder = true;   // (12/06 21:33) owner: "A checkbox to say who got thunder" / "Unticked wont call who got thunder"
        // (12/07) owner: checkboxes in 3 boxes side by side - Nael Phase / Quickmarch trio / Blackfire trio (all ticked = as before)
        bool sayCleanse = true;        // Nael Phase: "Cleanse {num}, {player}" (Doom 1/2/3 still said)
        // (12/07 09:37) owner: "i want it to say when people missed 1st fire right away ... when 3 or more people missed the 1st fire and
        // needs 2nd fire, say "A lot missed 1st fire" & "A lot needs 2nd fire, check Debuff" ... can it call who got the fire tether?" -> "A"
        bool sayMissedFire1 = true;    // Nael Phase: right after Fire 1 lands - "Missed fire: {names}" (3+: "A lot missed 1st fire")
        bool sayNeedFire2 = true;      // Nael Phase: at the Fire 2 call - "{missed1} be in it" (3+: "A lot needs 2nd fire, check Debuff")
        bool sayFireTether = true;     // Nael Phase: "Fire tether on {player}" (Firehorn's tether 0005)
        bool fire1Said;
        bool sayBahaDive = true;       // Quickmarch: "{dir} dive"
        bool sayMegaflare = true;      // Quickmarch: "Megaflare on {names}"
        bool sayTowerDps = true;       // Blackfire: "Tower DPS: {names}" = the DPS without a Megaflare marker (12/07 00:12 owner: Blackfire, not Quickmarch)
        bool sayHealerShaker = true;   // Quickmarch: healers named in "Earthshaker on {names}" (unticked = DPS only)
        bool sayNaelBlackfire = true;  // Blackfire: "Nael is {dir}"
        bool sayMegaBlackfire = true;  // (12/07 00:18) owner: "checkbox for megaflare on blackfire trio" - "Megaflare on {names}" in Blackfire
        Dictionary<string, int> jobByName = new Dictionary<string, int>();   // (12/07) players' jobs (03 AddCombatant), by full name
        bool towerCalled;

        // ------------------------------------------------------------------
        //  Engine
        // ------------------------------------------------------------------
        readonly object gate = new object();
        List<Callout> callouts = new List<Callout>();
        List<KeyValuePair<string, string>> sayAs = new List<KeyValuePair<string, string>>();
        List<Pending> pending = new List<Pending>();
        System.Threading.Timer tick;

        // speech queue
        readonly object speakGate = new object();
        Queue<string> speakQueue = new Queue<string>();
        AutoResetEvent speakSignal = new AutoResetEvent(false);
        Thread speaker;
        volatile bool running;
        // (12/12) owner "4A": the Announcer plugin waits while this is true (a callout is being spoken or waiting to be spoken)
        static volatile bool speakingNow;
        public static bool IsSpeaking { get { return speakingNow; } }
        List<string> saidLog = new List<string>();

        // log sources
        object ffxivSubscription;
        EventInfo ffxivEvent;
        Delegate ffxivHandler;
        bool actHooked;
        Dictionary<string, bool> seenKeys = new Dictionary<string, bool>();
        Queue<string> seenOrder = new Queue<string>();
        long linesFromPlugin, linesFromAct;
        Dictionary<string, long> typeCounts = new Dictionary<string, long>();

        // ------------------------------------------------------------------
        //  Fight state
        // ------------------------------------------------------------------
        bool inZone;
        bool inPull;
        DateTime pullStart;
        Dictionary<Callout, int> fireCount = new Dictionary<Callout, int>();
        Dictionary<Callout, DateTime> lastFire = new Dictionary<Callout, DateTime>();
        Dictionary<Callout, int> seenCount = new Dictionary<Callout, int>();
        Dictionary<Callout, List<string>> gathering = new Dictionary<Callout, List<string>>();
        Dictionary<string, string> nameById = new Dictionary<string, string>();
        List<string> partyIds = new List<string>();

        // twintania
        string twinId = "";
        int generateCount;
        bool below45;
        DateTime lastHatch = DateTime.MinValue;    // (12/06) owner: random Liquid Hell comes ~6.4 s after Hatch markers
        DateTime lastPuddle = DateTime.MinValue;
        string nextHatch = "";    // (12/06) owner: what the next Hatch comes with: "fire" or "twister" (last one said)
        Dictionary<string, bool> neurolinks = new Dictionary<string, bool>();

        // nael
        string[] dooms = new string[3];
        int doomCount;
        DateTime doomCleanup = DateTime.MaxValue;
        bool doomCallPending;
        DateTime lastCleanse = DateTime.MinValue;
        bool fireballsStarted;
        int fireballNo;
        Dictionary<int, List<string>> fireballs = new Dictionary<int, List<string>>();
        Dictionary<string, int> seenDragon = new Dictionary<string, int>();
        Dictionary<string, int> earlyDragon = new Dictionary<string, int>();   // (12/06) owner: dragon spots as soon as they appear
        bool calledEarlyMarks;
        bool[] naelDragons = new bool[8];
        int[] naelMarks;
        bool wideThirdDive;
        bool calledMarks;
        int diveMarkerCount;

        // bahamut prime
        string trio = "";
        List<string> shakers = new List<string>();
        List<string> megaStack = new List<string>();
        Dictionary<string, double[]> trioPos = new Dictionary<string, double[]>();
        string naelId = "", bahaId = "", twinTrioId = "";
        bool blackfireCalled;
        List<string> octetMarker = new List<string>();
        string lastOctetMarker;
        int octetTwinDir = -1;
        DateTime lastOctetMega = DateTime.MinValue;
        DateTime lastExaflare = DateTime.MinValue;

        static readonly string[] Dir8 = { "North", "Northeast", "East", "Southeast", "South", "Southwest", "West", "Northwest" };
        static readonly string[] Dir8Short = { "N", "NE", "E", "SE", "S", "SW", "W", "NW" };
        // (12/06) owner: words for Nael's dive spots only (marks + dive), set with "naeldir" in the callout file
        Dictionary<string, string> naelDir = new Dictionary<string, string>();

        string NaelDir(int dir)
        {
            string w;
            if (naelDir.TryGetValue(Dir8Short[dir], out w)) return w;
            return Dir8[dir];
        }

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
            calloutPath = Path.Combine(folder, "UCoB_Callouts.txt");
            settingsPath = Path.Combine(folder, "UCoBTTS_settings.txt");

            LoadSettings();
            BuildUi(pluginScreenSpace);
            LoadCallouts();

            running = true;
            speaker = new Thread(SpeakLoop);
            speaker.IsBackground = true;
            speaker.Name = "UCoB TTS speaker";
            speaker.Start();

            tick = new System.Threading.Timer(OnTick, null, 50, 50);

            ActGlobals.oFormActMain.OnLogLineRead += OnActLogLine;
            actHooked = true;
            TryHookFfxivPlugin();

            pluginStatus.Text = "UCoB TTS started";
        }

        public void DeInitPlugin()
        {
            running = false;
            speakSignal.Set();
            try { if (tick != null) tick.Dispose(); } catch { }
            try { if (uiTimer != null) uiTimer.Stop(); } catch { }
            try { if (actHooked) ActGlobals.oFormActMain.OnLogLineRead -= OnActLogLine; } catch { }
            try { if (ffxivEvent != null && ffxivHandler != null) ffxivEvent.RemoveEventHandler(ffxivSubscription, ffxivHandler); } catch { }
            SaveSettings();
            if (pluginStatus != null) pluginStatus.Text = "UCoB TTS stopped";
        }

        // ==================================================================
        //  UI
        // ==================================================================
        void BuildUi(TabPage page)
        {
            this.Dock = DockStyle.Fill;
            int y = 10;

            Label title = new Label();
            title.Text = "UCoB TTS - speech only, first names, one callout at a time (only inside UCoB)";
            title.AutoSize = true; title.Location = new Point(10, y); title.Font = new Font(this.Font, FontStyle.Bold);
            this.Controls.Add(title); y += 28;

            lblSource = new Label(); lblSource.AutoSize = true; lblSource.Location = new Point(10, y);
            this.Controls.Add(lblSource); y += 22;

            lblFile = new Label(); lblFile.AutoSize = true; lblFile.Location = new Point(10, y);
            this.Controls.Add(lblFile); y += 22;

            lblVersion = new Label(); lblVersion.AutoSize = true; lblVersion.Location = new Point(10, y);      // (12/07) running vs latest
            lblVersion.Text = "Version: " + PluginVersion;
            this.Controls.Add(lblVersion); y += 22;

            lblState = new Label(); lblState.AutoSize = true; lblState.Location = new Point(10, y);
            this.Controls.Add(lblState); y += 30;

            Button btnOpen = new Button(); btnOpen.Text = "Open callout file"; btnOpen.Width = 140; btnOpen.Location = new Point(10, y);
            btnOpen.Click += delegate { try { System.Diagnostics.Process.Start("notepad.exe", "\"" + calloutPath + "\""); } catch { } };
            this.Controls.Add(btnOpen);

            Button btnReload = new Button(); btnReload.Text = "Reload now"; btnReload.Width = 100; btnReload.Location = new Point(160, y);
            btnReload.Click += delegate { LoadCallouts(); };
            this.Controls.Add(btnReload);

            Button btnTest = new Button(); btnTest.Text = "Test speech"; btnTest.Width = 100; btnTest.Location = new Point(270, y);
            btnTest.Click += delegate
            {
                Speak("Twister");
                Speak("Hatch on River, Kai and Mina");
                Speak("Tank buster on River");
            };
            this.Controls.Add(btnTest);
            y += 36;

            Label l1 = new Label(); l1.Text = "Speech length per letter (seconds):"; l1.AutoSize = true; l1.Location = new Point(10, y + 3);
            this.Controls.Add(l1);
            nudPerLetter = new NumericUpDown(); nudPerLetter.DecimalPlaces = 3; nudPerLetter.Increment = 0.005M;
            nudPerLetter.Minimum = 0.010M; nudPerLetter.Maximum = 0.500M; nudPerLetter.Width = 70; nudPerLetter.Location = new Point(250, y);
            nudPerLetter.Value = (decimal)perLetter;
            nudPerLetter.ValueChanged += delegate { perLetter = (double)nudPerLetter.Value; SaveSettings(); };
            this.Controls.Add(nudPerLetter);
            y += 28;

            Label l2 = new Label(); l2.Text = "Pause after each callout (seconds):"; l2.AutoSize = true; l2.Location = new Point(10, y + 3);
            this.Controls.Add(l2);
            nudGap = new NumericUpDown(); nudGap.DecimalPlaces = 2; nudGap.Increment = 0.05M;
            nudGap.Minimum = 0M; nudGap.Maximum = 5M; nudGap.Width = 70; nudGap.Location = new Point(250, y);
            nudGap.Value = (decimal)gapAfter;
            nudGap.ValueChanged += delegate { gapAfter = (double)nudGap.Value; SaveSettings(); };
            this.Controls.Add(nudGap);
            y += 28;

            // (12/07) owner: "Quickmarch trio section ... Add blackfire trio section. Thunder and cleanse to "Nael Phase" section. Make the
            // sections boxes line up next to each other" - 3 boxes side by side; every box ticked = as before
            GroupBox gNael = Box("Nael Phase", 10, y);
            AddChk(gNael, 0, "Say who got thunder", sayThunder, delegate(bool v) { sayThunder = v; });
            AddChk(gNael, 1, "Say cleanses (Doom 1/2/3 always)", sayCleanse, delegate(bool v) { sayCleanse = v; });
            AddChk(gNael, 2, "Say who missed Fire 1", sayMissedFire1, delegate(bool v) { sayMissedFire1 = v; });      // (12/07 09:37)
            AddChk(gNael, 3, "Say who needs Fire 2", sayNeedFire2, delegate(bool v) { sayNeedFire2 = v; });
            AddChk(gNael, 4, "Say fire tether", sayFireTether, delegate(bool v) { sayFireTether = v; });
            GroupBox gQuick = Box("Quickmarch trio", 260, y);
            AddChk(gQuick, 0, "Say Bahamut's dive", sayBahaDive, delegate(bool v) { sayBahaDive = v; });
            AddChk(gQuick, 1, "Say Megaflares", sayMegaflare, delegate(bool v) { sayMegaflare = v; });
            AddChk(gQuick, 2, "Say healers with Earthshaker", sayHealerShaker, delegate(bool v) { sayHealerShaker = v; });
            GroupBox gBlack = Box("Blackfire trio", 510, y);
            AddChk(gBlack, 0, "Say where Nael is", sayNaelBlackfire, delegate(bool v) { sayNaelBlackfire = v; });
            // (12/07 00:12) owner: "where is the check box for dps who didnt have megaflares ... for blackfire trio?" - moved here
            AddChk(gBlack, 1, "Say tower DPS (no Megaflare)", sayTowerDps, delegate(bool v) { sayTowerDps = v; });
            AddChk(gBlack, 2, "Say Megaflares", sayMegaBlackfire, delegate(bool v) { sayMegaBlackfire = v; });      // (12/07 00:18)
            y += 152;

            Label l3 = new Label();
            l3.Text = "The next callout starts after: letters x length per letter + pause.  If callouts still overlap, raise the length per letter.";
            l3.AutoSize = true; l3.Location = new Point(10, y + 3);
            this.Controls.Add(l3);
            y += 30;

            Label l4 = new Label(); l4.Text = "Last callouts:"; l4.AutoSize = true; l4.Location = new Point(10, y);
            this.Controls.Add(l4); y += 20;

            lstSaid = new ListBox(); lstSaid.Location = new Point(10, y); lstSaid.Size = new Size(700, 300);
            lstSaid.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Bottom | AnchorStyles.Right;
            this.Controls.Add(lstSaid);

            page.Controls.Add(this);

            uiTimer = new System.Windows.Forms.Timer();
            uiTimer.Interval = 1000;
            uiTimer.Tick += delegate { RefreshUi(); };
            uiTimer.Start();
            RefreshUi();
        }

        // (12/07) the checkbox boxes
        delegate void BoolSet(bool v);
        GroupBox Box(string text, int x, int y)
        {
            GroupBox g = new GroupBox(); g.Text = text; g.Location = new Point(x, y); g.Size = new Size(240, 146);
            this.Controls.Add(g);
            return g;
        }
        void AddChk(GroupBox g, int row, string text, bool on, BoolSet set)
        {
            CheckBox c = new CheckBox(); c.Text = text; c.AutoSize = true; c.Location = new Point(10, 20 + row * 24); c.Checked = on;
            c.CheckedChanged += delegate { set(c.Checked); SaveSettings(); };
            g.Controls.Add(c);
        }

        // (12/07) the PluginVersion written in the plugin's .cs file on disk ("" = not found)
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
                string src = ffxivEvent != null ? "FFXIV plugin: connected" : "FFXIV plugin: waiting for it to load";
                long c266 = 0, c261 = 0, c271 = 0;
                lock (gate)
                {
                    typeCounts.TryGetValue("266", out c266);
                    typeCounts.TryGetValue("261", out c261);
                    typeCounts.TryGetValue("271", out c271);
                }
                lblSource.Text = src + "   |   lines from FFXIV plugin: " + linesFromPlugin + ", from ACT: " + linesFromAct +
                                 "   |   Nael quote lines: " + c266 + ", spawn lines: " + c261 + ", position lines: " + c271;
                lblFile.Text = "Callout file: " + calloutPath + "   (" + fileMessage + ")";
                // (12/07) the version written in the .cs in the Plugins folder (read every 10 s)
                if ((DateTime.Now - fileVersionAt).TotalSeconds >= 10)
                {
                    fileVersionAt = DateTime.Now;
                    fileVersion = ReadFileVersion();
                }
                if (fileVersion.Length == 0 || fileVersion == PluginVersion)
                    lblVersion.Text = "Version: " + PluginVersion + (fileVersion.Length > 0 ? " (latest)" : "");
                else
                    lblVersion.Text = "Version: " + PluginVersion + " (running) - latest build: " + fileVersion + " - untick and re-tick UCoBTTS.cs to update";
                lblState.Text = "In UCoB: " + (inZone ? "yes" : "no") + "   |   Pull running: " + (inPull ? "yes" : "no") +
                                "   |   Waiting to be spoken: " + QueueLength();
                List<string> copy;
                lock (speakGate) { copy = new List<string>(saidLog); }
                if (lstSaid.Items.Count != copy.Count || (copy.Count > 0 && (string)lstSaid.Items[0] != copy[0]))
                {
                    lstSaid.BeginUpdate();
                    lstSaid.Items.Clear();
                    foreach (string s in copy) lstSaid.Items.Add(s);
                    lstSaid.EndUpdate();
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
                    string[] kv = raw.Split('=');
                    if (kv.Length != 2) continue;
                    double v;
                    if (!double.TryParse(kv[1].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out v)) continue;
                    if (kv[0].Trim() == "perLetter") perLetter = Math.Max(0.01, Math.Min(0.5, v));
                    if (kv[0].Trim() == "gap") gapAfter = Math.Max(0, Math.Min(5, v));
                    if (kv[0].Trim() == "thunder") sayThunder = v != 0;
                    if (kv[0].Trim() == "cleanse") sayCleanse = v != 0;
                    if (kv[0].Trim() == "missedfire1") sayMissedFire1 = v != 0;
                    if (kv[0].Trim() == "needfire2") sayNeedFire2 = v != 0;
                    if (kv[0].Trim() == "firetether") sayFireTether = v != 0;
                    if (kv[0].Trim() == "bahadive") sayBahaDive = v != 0;
                    if (kv[0].Trim() == "megaflare") sayMegaflare = v != 0;
                    if (kv[0].Trim() == "towerdps") sayTowerDps = v != 0;
                    if (kv[0].Trim() == "healershaker") sayHealerShaker = v != 0;
                    if (kv[0].Trim() == "blackfirenael") sayNaelBlackfire = v != 0;
                    if (kv[0].Trim() == "blackfiremega") sayMegaBlackfire = v != 0;
                }
            }
            catch { }
        }

        void SaveSettings()
        {
            try
            {
                File.WriteAllText(settingsPath,
                    "perLetter=" + perLetter.ToString(CultureInfo.InvariantCulture) + "\r\n" +
                    "gap=" + gapAfter.ToString(CultureInfo.InvariantCulture) + "\r\n" +
                    "thunder=" + (sayThunder ? "1" : "0") + "\r\n" +
                    "cleanse=" + (sayCleanse ? "1" : "0") + "\r\n" +
                    "missedfire1=" + (sayMissedFire1 ? "1" : "0") + "\r\n" +
                    "needfire2=" + (sayNeedFire2 ? "1" : "0") + "\r\n" +
                    "firetether=" + (sayFireTether ? "1" : "0") + "\r\n" +
                    "bahadive=" + (sayBahaDive ? "1" : "0") + "\r\n" +
                    "megaflare=" + (sayMegaflare ? "1" : "0") + "\r\n" +
                    "towerdps=" + (sayTowerDps ? "1" : "0") + "\r\n" +
                    "healershaker=" + (sayHealerShaker ? "1" : "0") + "\r\n" +
                    "blackfirenael=" + (sayNaelBlackfire ? "1" : "0") + "\r\n" +
                    "blackfiremega=" + (sayMegaBlackfire ? "1" : "0") + "\r\n");
            }
            catch { }
        }

        // ==================================================================
        //  Callout file
        // ==================================================================
        void LoadCallouts()
        {
            List<Callout> list = new List<Callout>();
            List<KeyValuePair<string, string>> say = new List<KeyValuePair<string, string>>();
            Dictionary<string, string> nd = new Dictionary<string, string>();
            List<string> problems = new List<string>();
            try
            {
                if (!File.Exists(calloutPath))
                {
                    lock (gate) { callouts = list; sayAs = say; naelDir = nd; }
                    fileMessage = "file not found";
                    return;
                }
                calloutStamp = File.GetLastWriteTime(calloutPath);
                string[] lines = File.ReadAllLines(calloutPath);
                for (int i = 0; i < lines.Length; i++)
                {
                    string line = lines[i].Trim();
                    if (line.Length == 0 || line.StartsWith("#")) continue;

                    if (line.StartsWith("naeldir ", StringComparison.OrdinalIgnoreCase))
                    {
                        // naeldir N=12 NE=B ...
                        foreach (string part in line.Substring(8).Split(new char[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries))
                        {
                            int eq = part.IndexOf('=');
                            if (eq > 0 && eq < part.Length - 1) nd[part.Substring(0, eq).ToUpperInvariant()] = part.Substring(eq + 1);
                            else problems.Add("line " + (i + 1));
                        }
                        continue;
                    }

                    if (line.StartsWith("say ", StringComparison.OrdinalIgnoreCase))
                    {
                        int eq = line.IndexOf('=');
                        if (eq > 4)
                        {
                            string word = line.Substring(4, eq - 4).Trim();
                            string how = line.Substring(eq + 1).Trim();
                            if (word.Length > 0) say.Add(new KeyValuePair<string, string>(word, how));
                        }
                        else problems.Add("line " + (i + 1));
                        continue;
                    }

                    int bar = line.IndexOf('|');
                    if (bar < 0) { problems.Add("line " + (i + 1)); continue; }
                    string when = line.Substring(0, bar).Trim();
                    string text = line.Substring(bar + 1).Trim();
                    string[] w = when.Split(new char[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                    if (w.Length < 2) { problems.Add("line " + (i + 1)); continue; }

                    Callout c = new Callout();
                    c.Kind = w[0].ToLowerInvariant();
                    c.Arg = w[1];
                    c.Say = text;
                    c.LineNo = i + 1;
                    if (c.Kind != "special" && c.Kind != "pull") c.Arg = c.Arg.ToUpperInvariant();
                    if (c.Kind == "special") c.Arg = c.Arg.ToLowerInvariant();
                    c.Ids = c.Arg.Split(new char[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
                    c.Trio = "";
                    bool ok = c.Kind == "pull" || c.Kind == "cast" || c.Kind == "hit" || c.Kind == "marker" ||
                              c.Kind == "buff" || c.Kind == "yell" || c.Kind == "special";
                    for (int k = 2; k < w.Length && ok; k++)
                    {
                        string o = w[k].ToLowerInvariant();
                        if (o == "gather") c.Gather = true;
                        else if (o == "once") c.Once = true;
                        else if (o == "nth" && k + 1 < w.Length)
                        {
                            int nth;
                            if (int.TryParse(w[k + 1], out nth) && nth > 0) c.Nth = nth; else ok = false;
                            k++;
                        }
                        else if (o == "trio" && k + 1 < w.Length)
                        {
                            c.Trio = w[k + 1].ToLowerInvariant();
                            k++;
                        }
                        else if (o == "delay" && k + 1 < w.Length)
                        {
                            double d;
                            if (double.TryParse(w[k + 1], NumberStyles.Float, CultureInfo.InvariantCulture, out d)) c.Delay = d; else ok = false;
                            k++;
                        }
                        else ok = false;
                    }
                    if (c.Kind == "pull")
                    {
                        double d;
                        if (!double.TryParse(c.Arg, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) ok = false;
                    }
                    if (!ok) { problems.Add("line " + (i + 1)); continue; }
                    list.Add(c);
                }
                lock (gate) { callouts = list; sayAs = say; naelDir = nd; }
                fileMessage = list.Count + " callouts loaded " + DateTime.Now.ToString("HH:mm:ss") +
                              (problems.Count > 0 ? ", could not read: " + string.Join(", ", problems.ToArray()) : "");
            }
            catch (Exception ex)
            {
                fileMessage = "could not read the file: " + ex.Message;
            }
        }

        // ==================================================================
        //  Log line sources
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
                    MethodInfo mi = typeof(UCoBTTSPlugin).GetMethod("OnParsedLogLine", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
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

        // FFXIV plugin: network-format lines ("20|time|...")
        public void OnParsedLogLine(uint sequence, int messagetype, string message)
        {
            if (message == null) return;
            linesFromPlugin++;
            Feed(message);
        }

        // ACT: the same lines; used for any line the FFXIV plugin event does not pass on
        void OnActLogLine(bool isImport, LogLineEventArgs e)
        {
            if (isImport || e == null) return;
            string raw = e.originalLogLine;
            if (string.IsNullOrEmpty(raw) || raw.Length < 4) return;
            if (!char.IsDigit(raw[0]) || raw.IndexOf('|') < 2 || raw.IndexOf('|') > 3) return;
            linesFromAct++;
            Feed(raw);
        }

        // both sources go through here; a line already seen is skipped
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
        //  Line handling (called with gate held)
        // ==================================================================
        static string F(string[] p, int i) { return i < p.Length ? p[i] : ""; }

        static double D(string s)
        {
            double v;
            if (double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v)) return v;
            return double.NaN;
        }

        void ProcessLine(string[] p)
        {
            if (p.Length < 2) return;
            string type = p[0];
            long n; typeCounts.TryGetValue(type, out n); typeCounts[type] = n + 1;

            if (type == "01")
            {
                bool now = F(p, 2).ToUpperInvariant() == "2DD";
                if (inZone && !now) EndPull();
                inZone = now;
                return;
            }
            if (type == "03")  // add combatant: remember names
            {
                string id = F(p, 2); string name = F(p, 3);
                if (id.Length > 0 && name.Length > 0) nameById[id] = name;
                // (12/07) a player's job (hex) - for "Tower DPS" and the healer Earthshaker checkbox
                if (id.StartsWith("10") && name.Length > 0)
                {
                    int job;
                    if (int.TryParse(F(p, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out job) && job > 0) jobByName[name] = job;
                }
                if (inZone && inPull) OnDragonAdded(F(p, 9), D(F(p, 17)), D(F(p, 18)));
                return;
            }
            if (type == "11")  // party list
            {
                int cnt; if (!int.TryParse(F(p, 2), out cnt)) return;
                partyIds = new List<string>();
                for (int i = 0; i < cnt; i++) partyIds.Add(F(p, 3 + i));
                return;
            }
            if (!inZone)
            {
                // ACT started while already inside UCoB: use ACT's zone name
                try
                {
                    string z = ActGlobals.oFormActMain.CurrentZone;
                    if (z != null && z.IndexOf("Unending Coil", StringComparison.OrdinalIgnoreCase) >= 0) inZone = true;
                }
                catch { }
                if (!inZone) return;
            }

            if (type == "260")
            {
                bool inGame = F(p, 3) == "1";
                if (inGame && !inPull) StartPull();
                else if (!inGame && inPull) EndPull();
                return;
            }
            if (!inPull) return;

            switch (type)
            {
                case "20": OnCast(p); break;
                case "21":
                case "22": OnHit(p); break;
                case "26": OnBuff(p); break;
                case "27": OnMarker(p); break;
                case "266": OnYell(p); break;
                case "261": OnMemory(p); break;
                case "271": OnSetPos(p); break;
                case "263": OnCastExtra(p); break;
                case "39": OnHp(F(p, 2), D(F(p, 4)), D(F(p, 5))); break;
                case "35": OnTether(p); break;      // (12/07 09:37) owner: "who got the fire tether"
            }
        }

        // ---------- pull start / end ----------
        void StartPull()
        {
            ResetFight();
            inPull = true;
            pullStart = DateTime.Now;
            foreach (Callout c in callouts)
            {
                if (c.Kind != "pull") continue;
                Callout cc = c;
                double sec = D(c.Arg) + c.Delay;
                Later(sec, delegate { Fire(cc, null, null); });
            }
        }

        void EndPull()
        {
            inPull = false;
            ResetFight();
            lock (speakGate) { speakQueue.Clear(); }
        }

        void ResetFight()
        {
            pending.Clear();
            fireCount.Clear(); lastFire.Clear(); gathering.Clear(); seenCount.Clear();
            twinId = ""; generateCount = 0; below45 = false; neurolinks.Clear();
            lastHatch = DateTime.MinValue; lastPuddle = DateTime.MinValue; nextHatch = "";
            dooms = new string[3]; doomCount = 0; doomCleanup = DateTime.MaxValue; doomCallPending = false;
            lastCleanse = DateTime.MinValue;
            fireballsStarted = false; fireballNo = 0; fireballs.Clear(); fire1Said = false;
            earlyDragon.Clear(); calledEarlyMarks = false;
            seenDragon.Clear(); naelDragons = new bool[8]; naelMarks = null; wideThirdDive = false; calledMarks = false; diveMarkerCount = 0;
            trio = ""; shakers.Clear(); megaStack.Clear(); trioPos.Clear(); towerCalled = false;
            naelId = ""; bahaId = ""; twinTrioId = ""; blackfireCalled = false;
            octetMarker.Clear(); lastOctetMarker = null; octetTwinDir = -1; lastOctetMega = DateTime.MinValue;
            lastExaflare = DateTime.MinValue;
        }

        // ---------- 20: starts casting ----------
        void OnCast(string[] p)
        {
            string srcId = F(p, 2); string id = F(p, 4).ToUpperInvariant(); string target = F(p, 7);
            double x = D(F(p, 9)), y = D(F(p, 10));

            // Twintania
            if (id == "26AA" || id == "26A9" || id == "26AE") twinId = srcId;
            if (id == "26AE")
            {
                generateCount++;
                if (generateCount == 2) Special("twister", null);
            }
            // (12/06 21:26) owner: "Its calling out Next hatch + random fire before even phase 3" - Twister is cast in phases 1-2 too;
            // the random Liquid Hell with Hatch is phase 3 only (below 45%), so after a Twister only once below 45%
            if (id == "26AA") { generateCount = 0; if (below45) NextHatch("fire"); }

            // Bahamut Prime trios
            string newTrio = null;
            if (id == "26E2") newTrio = "quickmarch";
            else if (id == "26E3") newTrio = "blackfire";
            else if (id == "26E4") newTrio = "fellruin";
            else if (id == "26E5") newTrio = "heavensfall";
            else if (id == "26E6") newTrio = "tenstrike";
            else if (id == "26E7") newTrio = "octet";
            if (newTrio != null)
            {
                string t = newTrio;
                Later(1.0, delegate { trio = t; shakers.Clear(); megaStack.Clear(); trioPos.Clear(); blackfireCalled = false; });
            }
            if (trio == "quickmarch")
            {
                if (id == "26C3") naelId = srcId;
                if (id == "26E1") bahaId = srcId;
                if (id == "26B2") twinTrioId = srcId;
            }
            if (id == "26E1" && trio == "quickmarch" && !double.IsNaN(x) && !double.IsNaN(y))
            {
                Dictionary<string, string> v = new Dictionary<string, string>();
                v["dir"] = Dir8[XyTo8(x, y)];
                Special("bahadive", v);
            }

            MatchSimple("cast", id, target);
        }

        // ---------- 21 / 22: ability ----------
        void OnHit(string[] p)
        {
            string id = F(p, 4).ToUpperInvariant();
            string targetId = F(p, 6); string target = F(p, 7);
            double x = D(F(p, 40)), y = D(F(p, 41));

            // Twintania HP (from hits on her)
            if (twinId.Length > 0 && targetId == twinId) OnHp(targetId, D(F(p, 24)), D(F(p, 25)));

            // (12/06) owner: random Liquid Hell (not the baited one): first puddle within 10 s after Hatch markers
            if (id == "26AD")
            {
                bool newSeries = (DateTime.Now - lastPuddle).TotalSeconds > 6;
                lastPuddle = DateTime.Now;
                // (12/07 09:26) owner: "There is no random fire/ liquid hell during twintania phase 2, only baited liquid hell. And at start of
                // phase 3 is baited then hatch then random liquid hell to fireball stack" - so only below 45% (phase 3)
                if (below45 && newSeries && (DateTime.Now - lastHatch).TotalSeconds < 10 && target.Length > 0)
                {
                    Dictionary<string, string> pv = new Dictionary<string, string>();
                    pv["target"] = First(target);
                    Special("puddles", pv);
                    NextHatch("twister");
                }
            }

            // Nael: fireballs (Ragnarok raidwide starts the clock)
            if (id == "26B8" && !fireballsStarted)
            {
                fireballsStarted = true;
                Later(35, delegate { fireballNo = 1; FireCall(1); });
                Later(51, delegate { fireballNo = 2; FireCall(2); });
                Later(77, delegate { fireballNo = 3; FireCall(3); });
                Later(98, delegate { fireballNo = 4; FireCall(4); });
            }
            if (id == "26C5" && target.Length > 0)
            {
                if (!fireballs.ContainsKey(fireballNo)) fireballs[fireballNo] = new List<string>();
                if (!fireballs[fireballNo].Contains(target)) fireballs[fireballNo].Add(target);
                // (12/07 09:37) owner: "say when people missed 1st fire right away" - 0.5 s after the first Fire 1 hit (all hits in)
                if (fireballNo == 1 && !fire1Said)
                {
                    fire1Said = true;
                    Later(0.5, delegate
                    {
                        if (!sayMissedFire1) return;
                        List<string> t1 = Took(1);
                        List<string> miss = new List<string>();
                        foreach (string pm in PartyNames()) if (!t1.Contains(pm)) miss.Add(pm);
                        if (miss.Count >= 3) Special("missedfire1many", new Dictionary<string, string>());
                        else if (miss.Count > 0) { Dictionary<string, string> mv = new Dictionary<string, string>(); mv["names"] = Names(miss); Special("missedfire1", mv); }
                    });
                }
            }

            // Nael: dragon positions (first action of each dragon)
            if ((id == "26C6" || id == "26C7" || id == "26CA" || id == "26C9" || id == "26C5") && !seenDragon.ContainsKey(id)
                && !double.IsNaN(x) && !double.IsNaN(y))
            {
                int dir = XyTo8(x, y);
                seenDragon[id] = dir;
                naelDragons[dir] = true;
                if (seenDragon.Count == 5) FindDragonMarks();
            }

            // Nael: after the 1st Ravensbeak, say the dive marks
            if (id == "26B6" && naelMarks != null && !calledMarks)
            {
                calledMarks = true;
                Dictionary<string, string> v = new Dictionary<string, string>();
                v["dir1"] = NaelDir(naelMarks[0]); v["dir2"] = NaelDir(naelMarks[1]); v["dir3"] = NaelDir(naelMarks[2]);
                v["wide"] = wideThirdDive ? "wide" : "";
                Special("marks", v);
            }

            // Nael: cleanse calls (each Wings of Salvation)
            if (id == "26CA" && (DateTime.Now - lastCleanse).TotalSeconds > 1)
            {
                lastCleanse = DateTime.Now;
                doomCount++;
                string who = doomCount <= 3 ? dooms[doomCount - 1] : null;
                Dictionary<string, string> v = new Dictionary<string, string>();
                v["num"] = doomCount.ToString();
                v["player"] = First(who);
                if (who != null) Special("cleanse", v);
            }

            MatchSimple("hit", id, target);
        }

        // ---------- 26: gains effect ----------
        void OnBuff(string[] p)
        {
            string id = F(p, 2).ToUpperInvariant(); double dur = D(F(p, 4)); string target = F(p, 8);

            if (id == "D2" && target.Length > 0)
            {
                int order = dur < 9 ? 0 : (dur < 14 ? 1 : 2);
                if (dooms[order] == null) dooms[order] = target;
                doomCleanup = DateTime.Now.AddSeconds(20);
                if (!doomCallPending)
                {
                    doomCallPending = true;
                    Later(0.5, delegate
                    {
                        doomCallPending = false;
                        List<string> parts = new List<string>();
                        for (int i = 0; i < 3; i++) if (dooms[i] != null) parts.Add((i + 1) + " " + First(dooms[i]));
                        Dictionary<string, string> v = new Dictionary<string, string>();
                        v["list"] = string.Join(", ", parts.ToArray());
                        Special("doom", v);
                    });
                }
            }

            MatchSimple("buff", id, target);
        }

        // ---------- 27: head marker ----------
        void OnMarker(string[] p)
        {
            string target = F(p, 3); string id = F(p, 6).ToUpperInvariant();

            if (id == "0076") lastHatch = DateTime.Now;

            if (id == "0014" && trio.Length == 0)
            {
                int i = diveMarkerCount;
                diveMarkerCount++;
                Dictionary<string, string> v = new Dictionary<string, string>();
                v["num"] = (i + 1).ToString();
                v["player"] = First(target);
                v["dir"] = (naelMarks != null && i < 3) ? NaelDir(naelMarks[i]) : "";
                Special("dive", v);
            }

            if (trio == "octet" && (id == "0077" || id == "0014" || id == "0029"))
            {
                octetMarker.Add(target);
                if (octetMarker.Count == 7) FindLastOctet();
                Dictionary<string, string> v = new Dictionary<string, string>();
                v["num"] = octetMarker.Count.ToString();
                v["player"] = First(target);
                v["who"] = id == "0077" ? "Nael" : (id == "0029" ? "Bahamut" : "dragon");
                Special("octet", v);
                if (id == "0029")
                {
                    Later(0.5, delegate
                    {
                        Dictionary<string, string> tv = new Dictionary<string, string>();
                        tv["player"] = First(lastOctetMarker);
                        tv["dir"] = octetTwinDir >= 0 ? Dir8[octetTwinDir] : "";
                        Special("twinbait", tv);
                    });
                }
            }

            if (id == "0027")
            {
                megaStack.Add(target);
                // (12/07) owner: "dps who didnt have megaflares will be called as "Tower DPS:" then names" - Blackfire trio (12/07 00:12:
                // "for blackfire trio"; the first build had it on Quickmarch by mistake).  The markers come together; 0.6 s to collect them
                if (trio == "blackfire" && !towerCalled)
                {
                    towerCalled = true;
                    Later(0.6, delegate
                    {
                        List<string> tw = new List<string>();
                        foreach (KeyValuePair<string, int> kv in jobByName)
                            if (IsDpsJob(kv.Value) && !megaStack.Contains(kv.Key) && InParty(kv.Key)) tw.Add(kv.Key);
                        Dictionary<string, string> v = new Dictionary<string, string>();
                        v["names"] = Names(tw);
                        Special("towerdps", v);
                    });
                }
                if ((trio == "blackfire" || trio == "octet") && megaStack.Count == 4 && lastOctetMarker != null
                    && (DateTime.Now - lastOctetMega).TotalSeconds > 1)
                {
                    lastOctetMega = DateTime.Now;
                    string twin = lastOctetMarker;
                    Later(0.5, delegate
                    {
                        Dictionary<string, string> v = new Dictionary<string, string>();
                        v["player"] = First(twin);
                        v["what"] = megaStack.Contains(twin) ? "has megaflare" : "needs tower";
                        Special("octetmega", v);
                    });
                }
            }
            if (id == "0028") shakers.Add(target);

            MatchSimple("marker", id, target);
        }

        // ---------- 266: NPC yell (Nael quotes) ----------
        void OnYell(string[] p)
        {
            MatchSimple("yell", F(p, 4).ToUpperInvariant(), "");
        }

        // ---------- 261: combatant memory (Neurolink spawn = Twintania phase change) ----------
        void OnMemory(string[] p)
        {
            if (F(p, 2) != "Add") return;
            string id = F(p, 3);
            bool neuro = false;
            for (int i = 4; i + 1 < p.Length; i += 2)
                if (p[i] == "BNpcID" && p[i + 1].ToUpperInvariant() == "1E88FF") { neuro = true; break; }
            if (!neuro || neurolinks.ContainsKey(id)) return;
            neurolinks[id] = true;
            if (neurolinks.Count <= 2)
            {
                Dictionary<string, string> v = new Dictionary<string, string>();
                v["num"] = (neurolinks.Count + 1).ToString();
                Special("phase", v);
            }
        }

        // ---------- 271: actor set position (trio positions) ----------
        void OnSetPos(string[] p)
        {
            string id = F(p, 2); double x = D(F(p, 6)), y = D(F(p, 7));
            if (double.IsNaN(x) || double.IsNaN(y)) return;

            if (trio == "blackfire" && id == naelId && !blackfireCalled)
            {
                blackfireCalled = true;
                Dictionary<string, string> v = new Dictionary<string, string>();
                v["dir"] = Dir8[XyTo8(x, y)];
                Special("blackfire", v);
            }

            if ((trio == "heavensfall" || trio == "octet") && (id == naelId || id == bahaId || id == twinTrioId) && id.Length > 0)
            {
                if (trioPos.Count >= 3 || trioPos.ContainsKey(id)) return;
                trioPos[id] = new double[] { x, y };
                if (trioPos.Count < 3) return;
                if (trio == "heavensfall") HeavensfallSide();
                else GrandOctetRun();
            }
        }

        // ---------- 263: starts casting extra (Exaflare heading) ----------
        void OnCastExtra(string[] p)
        {
            string id = F(p, 3).ToUpperInvariant();
            if (id != "26F0") return;
            if ((DateTime.Now - lastExaflare).TotalSeconds < 20) return;
            double h = D(F(p, 7));
            if (double.IsNaN(h)) return;
            lastExaflare = DateTime.Now;
            int towards = HdgTo8(h);
            Dictionary<string, string> v = new Dictionary<string, string>();
            v["dir1"] = Dir8[(towards + 4) % 8];
            v["dir2"] = Dir8[towards];
            Special("exaflare", v);
        }

        // (12/06) owner: odd Hatches (1st, 3rd...) come with random Liquid Hell, even ones with Twisters
        // (count restarts at the pull, after each Twister and at 45%). Said once each time it changes.
        void NextHatch(string kind)
        {
            if (nextHatch == kind) return;
            nextHatch = kind;
            Special(kind == "fire" ? "nexthatchfire" : "nexthatchtwister", null);
        }

        // (12/06) owner: Nael's 5 dragons appear (add combatant) at their real spots ~20 s before their first action.
        // Name ids: Firehorn 2630, Iceclaw 2631, Thunderwing 2632, Fang of Light 6957, Tail of Darkness 6958.
        // The early placeholders sit 15 from the center, the real ones ~24, so only spots 20+ out count.
        void OnDragonAdded(string nameId, double x, double y)
        {
            if (nameId != "2630" && nameId != "2631" && nameId != "2632" && nameId != "6957" && nameId != "6958") return;
            if (double.IsNaN(x) || double.IsNaN(y) || Math.Sqrt(x * x + y * y) < 20) return;
            if (earlyDragon.ContainsKey(nameId) || calledEarlyMarks) return;
            earlyDragon[nameId] = XyTo8(x, y);
            if (earlyDragon.Count < 5) return;
            calledEarlyMarks = true;
            foreach (int d in earlyDragon.Values) naelDragons[d] = true;
            FindDragonMarks();
            if (naelMarks == null) return;
            Dictionary<string, string> v = new Dictionary<string, string>();
            v["dir1"] = NaelDir(naelMarks[0]); v["dir2"] = NaelDir(naelMarks[1]); v["dir3"] = NaelDir(naelMarks[2]);
            v["wide"] = wideThirdDive ? "wide" : "";
            Special("marksearly", v);
        }

        // ---------- Twintania HP: below 45% restarts the Generate count ----------
        void OnHp(string id, double hp, double max)
        {
            if (twinId.Length == 0 || id != twinId || double.IsNaN(hp) || double.IsNaN(max) || max <= 0) return;
            if (!below45 && hp / max <= 0.45)
            {
                below45 = true;
                NextHatch("fire");
                generateCount = 0;
            }
        }

        // ==================================================================
        //  Nael helpers
        // ==================================================================
        void FireCall(int no)
        {
            List<string> took1 = Took(1);
            List<string> took2 = Both(took1, Took(2));
            List<string> took3 = Both(took2, Took(3));
            Dictionary<string, string> v = new Dictionary<string, string>();
            v["took1"] = Names(took1);
            List<string> missed1 = new List<string>();
            foreach (string pm in PartyNames()) if (!took1.Contains(pm)) missed1.Add(pm);
            v["missed1"] = took1.Count > 0 ? Names(missed1) : "";
            // (12/07 09:37) owner: the "Say who needs Fire 2" checkbox; 3 or more = "A lot needs 2nd fire, check Debuff" instead of names
            bool fire2Many = no == 2 && took1.Count > 0 && missed1.Count >= 3;
            if (!sayNeedFire2 || fire2Many) v["missed1"] = "";
            v["took2"] = Names(took2);
            v["took3"] = Names(took3);
            Special("fire" + no, v);
            if (fire2Many && sayNeedFire2) Special("fire2many", new Dictionary<string, string>());
        }

        // (12/07 09:37) owner: "can it call who got the fire tether?" - Firehorn's tether (type 0005) on a player
        void OnTether(string[] p)
        {
            if (!sayFireTether) return;
            string srcName = F(p, 3), target = F(p, 5), tid = F(p, 8).ToUpperInvariant();
            if (srcName != "Firehorn" || tid != "0005" || target.Length == 0) return;
            Dictionary<string, string> v = new Dictionary<string, string>();
            v["player"] = First(target);
            Special("firetether", v);
        }

        List<string> Took(int no)
        {
            List<string> l;
            if (fireballs.TryGetValue(no, out l)) return l;
            return new List<string>();
        }

        static List<string> Both(List<string> a, List<string> b)
        {
            List<string> r = new List<string>();
            foreach (string s in a) if (b.Contains(s)) r.Add(s);
            return r;
        }

        static int Mod8(int v) { return ((v % 8) + 8) % 8; }

        void FindDragonMarks()
        {
            List<int> d = new List<int>();
            for (int i = 0; i < 8; i++) if (naelDragons[i]) d.Add(i);
            if (d.Count != 5) return;
            int d0 = d[0], d1 = d[1], d2 = d[2], d3 = d[3], d4 = d[4];
            int[] marks = new int[] { -1, -1, -1 };
            bool wide = false;

            if (d0 + 1 == d1) marks[0] = Mod8(d0 - 1);
            else marks[0] = (int)Math.Floor((d0 + d1) / 2.0);

            if (d1 == d2 - 1) marks[1] = d2 + 1;
            else marks[1] = d2 - 1;

            if (d3 + 1 == d4)
            {
                marks[2] = Mod8(d4 + 1);
                int distance = marks[1] == d2 - 1 ? 2 : 4;
                if (d3 >= d2 + distance) marks[2] = d3 - 1;
            }
            else
            {
                marks[2] = (int)Math.Ceiling((d3 + d4) / 2.0);
                if (marks[1] == d3 && marks[2] == marks[1] + 1)
                {
                    marks[2] = Mod8(d4 + 1);
                    wide = true;
                }
            }
            naelMarks = new int[] { Mod8(marks[0]), Mod8(marks[1]), Mod8(marks[2]) };
            wideThirdDive = wide;
        }

        // ==================================================================
        //  Bahamut Prime helpers
        // ==================================================================
        List<string> PartyNames()
        {
            List<string> party = new List<string>();
            foreach (string id in partyIds)
            {
                string nm;
                if (nameById.TryGetValue(id, out nm)) party.Add(nm);
            }
            return party;
        }

        void FindLastOctet()
        {
            List<string> party = PartyNames();
            if (party.Count != 8) return;
            Dictionary<string, bool> uniq = new Dictionary<string, bool>();
            foreach (string m in octetMarker)
            {
                if (!party.Contains(m)) return;
                uniq[m] = true;
            }
            if (uniq.Count != 7) return;
            List<string> rest = new List<string>();
            foreach (string pm in party) if (!octetMarker.Contains(pm)) rest.Add(pm);
            if (rest.Count == 1) lastOctetMarker = rest[0];
        }

        void HeavensfallSide()
        {
            double[] nael, baha, twin;
            if (!trioPos.TryGetValue(naelId, out nael) || !trioPos.TryGetValue(bahaId, out baha) || !trioPos.TryGetValue(twinTrioId, out twin)) return;
            int na = XyToAngle(nael[0], nael[1]), ba = XyToAngle(baha[0], baha[1]), ta = XyToAngle(twin[0], twin[1]);
            string side;
            if (IsClockwise(na, ba)) side = IsClockwise(na, ta) ? "Left" : "Middle";
            else side = IsClockwise(na, ta) ? "Middle" : "Right";
            Dictionary<string, string> v = new Dictionary<string, string>();
            v["side"] = side;
            Special("heavensfall", v);
        }

        void GrandOctetRun()
        {
            double[] nael, baha, twin;
            if (!trioPos.TryGetValue(naelId, out nael) || !trioPos.TryGetValue(bahaId, out baha)) return;
            if (trioPos.TryGetValue(twinTrioId, out twin)) octetTwinDir = XyTo8(twin[0], twin[1]);
            int naelDir = XyTo8(nael[0], nael[1]);
            int bahaDir = XyTo8(baha[0], baha[1]);
            bool cardinal = bahaDir % 2 == 0;
            int modifier = cardinal ? -1 : 1;
            string path = cardinal ? "counterclockwise" : "clockwise";
            int start = bahaDir >= 4 ? bahaDir - 4 : bahaDir + 4;
            if (naelDir == start) start = Mod8(start + modifier);
            Dictionary<string, string> v = new Dictionary<string, string>();
            v["dir"] = Dir8[start];
            v["path"] = path;
            Special("octetrun", v);
        }

        // ==================================================================
        //  Directions (arena center 0,0; north = -y)
        // ==================================================================
        static int Round(double v) { return (int)Math.Floor(v + 0.5); }

        static int XyTo8(double x, double y)
        {
            return Mod8(Round(4 - 4 * Math.Atan2(x, y) / Math.PI));
        }

        static int HdgTo8(double heading)
        {
            return Mod8(Round(4 - 4 * heading / Math.PI));
        }

        static int XyToAngle(double x, double y)
        {
            return ((Round(180 - 180 * Math.Atan2(x, y) / Math.PI) % 360) + 360) % 360;
        }

        static bool IsClockwise(int start, int compare)
        {
            if (compare > start) return compare - start <= 180;
            if (compare < start) return start - compare >= 180;
            return false;
        }

        // ==================================================================
        //  Matching callout lines
        // ==================================================================
        void MatchSimple(string kind, string id, string target)
        {
            // (12/07) owner: "checkbox to call healers with earthshaker (will make it so it only call dps earthshaker)" - Quickmarch only
            if (!sayHealerShaker && kind == "marker" && id == "0028" && trio == "quickmarch" && IsHealer(target)) target = "";
            foreach (Callout c in callouts)
            {
                if (c.Kind != kind || Array.IndexOf(c.Ids, id) < 0) continue;
                if (c.Trio.Length > 0 && c.Trio != trio) continue;
                if (!sayThunder && kind == "hit" && id == "26C7") continue;      // (12/06 21:33) owner: the "Say who got thunder" checkbox
                if (!sayMegaflare && kind == "marker" && id == "0027" && trio == "quickmarch") continue;      // (12/07) "Say Megaflares"
                if (!sayMegaBlackfire && kind == "marker" && id == "0027" && trio == "blackfire") continue;   // (12/07 00:18) Blackfire's "Say Megaflares"
                if (c.Gather)
                {
                    List<string> g;
                    if (gathering.TryGetValue(c, out g))
                    {
                        if (target.Length > 0 && !g.Contains(target)) g.Add(target);
                        continue;
                    }
                    if (!NthOk(c)) continue;
                    g = new List<string>();
                    if (target.Length > 0) g.Add(target);
                    gathering[c] = g;
                    Callout cc = c;
                    Later(0.5 + c.Delay, delegate
                    {
                        List<string> names;
                        if (!gathering.TryGetValue(cc, out names)) return;
                        gathering.Remove(cc);
                        Fire(cc, target, names);
                    });
                }
                else
                {
                    DateTime last;
                    if (lastFire.TryGetValue(c, out last) && (DateTime.Now - last).TotalSeconds < 1) continue;
                    lastFire[c] = DateTime.Now;
                    if (!NthOk(c)) continue;
                    Callout cc = c;
                    string t = target;
                    if (c.Delay > 0) Later(c.Delay, delegate { Fire(cc, t, null); });
                    else Fire(cc, t, null);
                }
            }
        }

        // counts each time a line's event happens; with "nth N" only the Nth one goes on
        bool NthOk(Callout c)
        {
            int seen;
            seenCount.TryGetValue(c, out seen);
            seen++;
            seenCount[c] = seen;
            return c.Nth == 0 || seen == c.Nth;
        }

        void Special(string name, Dictionary<string, string> vars)
        {
            // (12/07) owner's checkboxes
            if (name == "cleanse" && !sayCleanse) return;
            if (name == "bahadive" && !sayBahaDive) return;
            if (name == "blackfire" && !sayNaelBlackfire) return;
            if (name == "towerdps" && !sayTowerDps) return;
            foreach (Callout c in callouts)
            {
                if (c.Kind != "special" || c.Arg != name) continue;
                Callout cc = c;
                Dictionary<string, string> v = vars;
                if (c.Delay > 0) Later(c.Delay, delegate { FireVars(cc, v); });
                else FireVars(cc, v);
            }
        }

        void Fire(Callout c, string target, List<string> names)
        {
            Dictionary<string, string> v = new Dictionary<string, string>();
            v["target"] = First(target);
            if (names != null) v["names"] = Names(names);
            FireVars(c, v);
        }

        void FireVars(Callout c, Dictionary<string, string> vars)
        {
            if (!inPull) return;
            int count;
            fireCount.TryGetValue(c, out count);
            if (c.Once && count > 0) return;
            count++;
            fireCount[c] = count;

            Dictionary<string, string> v = vars != null ? new Dictionary<string, string>(vars) : new Dictionary<string, string>();
            v["count"] = count.ToString();

            // fill in {words}; skip the line if every word in it is empty
            StringBuilder sb = new StringBuilder();
            string s = c.Say;
            int words = 0, filled = 0;
            int i = 0;
            while (i < s.Length)
            {
                int open = s.IndexOf('{', i);
                if (open < 0) { sb.Append(s.Substring(i)); break; }
                int close = s.IndexOf('}', open);
                if (close < 0) { sb.Append(s.Substring(i)); break; }
                sb.Append(s.Substring(i, open - i));
                string key = s.Substring(open + 1, close - open - 1).Trim().ToLowerInvariant();
                string val;
                if (!v.TryGetValue(key, out val)) val = "";
                words++;
                if (val.Length > 0) filled++;
                sb.Append(val);
                i = close + 1;
            }
            if (words > 0 && filled == 0) return;
            Speak(Tidy(sb.ToString()));
        }

        // remove leftovers of empty words: double spaces, ", ," and trailing commas
        static string Tidy(string s)
        {
            string r = s;
            for (int k = 0; k < 5; k++)
            {
                r = r.Replace("  ", " ").Replace(" ,", ",").Replace(",,", ",");
            }
            r = r.Trim();
            while (r.EndsWith(",")) r = r.Substring(0, r.Length - 1).Trim();
            while (r.StartsWith(",")) r = r.Substring(1).Trim();
            return r;
        }

        // (12/07) jobs: tanks GLA 1, MRD 3, PLD 19, WAR 21, DRK 32, GNB 37; healers CNJ 6, WHM 24, SCH 28, AST 33, SGE 40
        static bool IsHealerJob(int j) { return j == 6 || j == 24 || j == 28 || j == 33 || j == 40; }
        static bool IsTankJob(int j) { return j == 1 || j == 3 || j == 19 || j == 21 || j == 32 || j == 37; }
        static bool IsDpsJob(int j) { return j > 0 && !IsHealerJob(j) && !IsTankJob(j); }
        bool IsHealer(string name) { int j; return name != null && jobByName.TryGetValue(name, out j) && IsHealerJob(j); }
        bool InParty(string name)
        {
            if (partyIds.Count == 0) return true;
            foreach (string pid in partyIds) { string n; if (nameById.TryGetValue(pid, out n) && n == name) return true; }
            return false;
        }

        static string First(string name)
        {
            if (string.IsNullOrEmpty(name)) return "";
            int sp = name.IndexOf(' ');
            return sp > 0 ? name.Substring(0, sp) : name;
        }

        static string Names(List<string> list)
        {
            List<string> f = new List<string>();
            foreach (string n in list) { string x = First(n); if (x.Length > 0) f.Add(x); }
            if (f.Count == 0) return "";
            if (f.Count == 1) return f[0];
            return string.Join(", ", f.GetRange(0, f.Count - 1).ToArray()) + " and " + f[f.Count - 1];
        }

        // ==================================================================
        //  Timers
        // ==================================================================
        void Later(double seconds, Action run)
        {
            Pending pd = new Pending();
            pd.Due = DateTime.Now.AddSeconds(Math.Max(0, seconds));
            pd.Run = run;
            pending.Add(pd);
        }

        void OnTick(object state)
        {
            try
            {
                // reload the callout file when it was saved (checked once a second)
                if ((DateTime.Now - lastFileCheck).TotalSeconds >= 1)
                {
                    lastFileCheck = DateTime.Now;
                    try
                    {
                        if (File.Exists(calloutPath) && File.GetLastWriteTime(calloutPath) != calloutStamp) LoadCallouts();
                    }
                    catch { }
                }

                lock (gate)
                {
                    DateTime now = DateTime.Now;
                    if (doomCleanup != DateTime.MaxValue && now >= doomCleanup)
                    {
                        dooms = new string[3]; doomCount = 0; doomCleanup = DateTime.MaxValue;
                    }
                    if (pending.Count == 0) return;
                    List<Pending> due = new List<Pending>();
                    for (int i = pending.Count - 1; i >= 0; i--)
                    {
                        if (pending[i].Due <= now) { due.Add(pending[i]); pending.RemoveAt(i); }
                    }
                    due.Sort(delegate(Pending a, Pending b) { return a.Due.CompareTo(b.Due); });
                    foreach (Pending pd in due)
                    {
                        try { pd.Run(); } catch { }
                    }
                }
            }
            catch { }
        }

        // ==================================================================
        //  Speech: one at a time through ACT's TTS
        // ==================================================================
        void Speak(string text)
        {
            if (string.IsNullOrEmpty(text)) return;
            string spoken = text;
            List<KeyValuePair<string, string>> rules = sayAs;
            foreach (KeyValuePair<string, string> r in rules) spoken = ReplaceWord(spoken, r.Key, r.Value);
            lock (speakGate)
            {
                speakQueue.Enqueue(spoken);
                speakingNow = true;
                saidLog.Insert(0, DateTime.Now.ToString("HH:mm:ss") + "  " + spoken);
                if (saidLog.Count > 200) saidLog.RemoveAt(saidLog.Count - 1);
            }
            speakSignal.Set();
        }

        // replace a whole word only (AoE, not "AoEs" inside another word)
        static string ReplaceWord(string s, string word, string with)
        {
            StringBuilder sb = new StringBuilder();
            int i = 0;
            while (i < s.Length)
            {
                int at = s.IndexOf(word, i, StringComparison.OrdinalIgnoreCase);
                if (at < 0) { sb.Append(s.Substring(i)); break; }
                bool startOk = at == 0 || !char.IsLetterOrDigit(s[at - 1]);
                int end = at + word.Length;
                bool endOk = end >= s.Length || !char.IsLetterOrDigit(s[end]);
                sb.Append(s.Substring(i, at - i));
                sb.Append(startOk && endOk ? with : s.Substring(at, word.Length));
                i = end;
            }
            return sb.ToString();
        }

        int QueueLength()
        {
            lock (speakGate) { return speakQueue.Count; }
        }

        void SpeakLoop()
        {
            while (running)
            {
                string text = null;
                lock (speakGate) { if (speakQueue.Count > 0) text = speakQueue.Dequeue(); else speakingNow = false; }
                if (text == null) { speakSignal.WaitOne(500); continue; }
                DateTime start = DateTime.Now;
                try { ActGlobals.oFormActMain.TTS(text); } catch { }
                double need = Letters(text) * perLetter + gapAfter;
                double used = (DateTime.Now - start).TotalSeconds;
                double wait = need - used;
                if (wait > 0) Thread.Sleep((int)(wait * 1000));
            }
            speakingNow = false;
        }

        static int Letters(string s)
        {
            int n = 0;
            foreach (char ch in s) if (!char.IsWhiteSpace(ch)) n++;
            return n;
        }
    }
}
