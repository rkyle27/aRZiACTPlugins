// ============================================================================
//  Party Cooldowns - ACT plugin
//  An overlay that shows every party member's job icon followed by their important cooldowns
//  (tank mits, party mits, healer cooldowns, party buffs, personal shields, utility).
//  - Party, order, jobs and levels come from the ACT log (level sync aware).
//  - A used skill turns grey with a clockwise sweep and the seconds left, like in game.
//  - Hover an icon: name + time left.
//  - Skills come from PartyCooldowns_Skills.txt (same folder), editable, reloads itself.
//  - Icons are downloaded once from XIVAPI (v2.xivapi.com) into the Icons folder.
//    The only data sent out: the action id / icon path asked for. Nothing about you or the party.
//
//  (12/06) owner: first version.
//  (12/08) owner: "Only show inside duties" + "Only show during combat" boxes, version number (1.0.1).
// ============================================================================
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Globalization;
using System.IO;
using System.Net;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;
using Advanced_Combat_Tracker;

[assembly: AssemblyTitle("Party Cooldowns")]
[assembly: AssemblyDescription("Party cooldown overlay with icons, sweep and timers")]
[assembly: AssemblyVersion("1.0.1.0")]

namespace PartyCooldowns
{
    // ------------------------------------------------------------------------
    //  Data
    // ------------------------------------------------------------------------
    public class Skill
    {
        public string Job;          // PLD ... or TANK / HEALER / MELEE / RANGED / CASTER
        public string Category;     // tank party heal buff shield utility
        public string Name;
        public List<int> Ids = new List<int>();
        public int Level;
        public double Recast;
        public List<int[]> ChargeSteps = new List<int[]>();     // {level, charges}
        public List<double[]> RecastSteps = new List<double[]>(); // {level, seconds}
        public string Replaces = "";
        public string Group = "";   // name of the first skill in a "replaces" chain
        public int Order;

        public int ChargesAt(int level)
        {
            int c = 1;
            foreach (int[] s in ChargeSteps) if (level >= s[0]) c = s[1];
            return c;
        }

        public double RecastAt(int level)
        {
            double r = Recast;
            foreach (double[] s in RecastSteps) if (level >= s[0]) r = s[1];
            return r;
        }
    }

    public class Member
    {
        public string Id = "";
        public string Name = "";
        public int Job;
        public int Level;
        public int PartySlot = 99;
    }

    public class CdState
    {
        public List<DateTime> Pending = new List<DateTime>();   // when each used charge comes back
        public DateTime LastUse = DateTime.MinValue;
    }

    // what the overlay draws for one icon
    public class DrawIcon
    {
        public Rectangle Rect;
        public string IconKey;      // "a_7531" or "j_19"
        public string Label;        // fallback text when there is no icon picture
        public string Tip;
        public bool IsJob;
        public double Remaining;    // seconds until the next charge
        public double Fraction;     // 0..1 of the recast still to go (only when no charge is left)
        public int Available;
        public int MaxCharges;
    }

    // ------------------------------------------------------------------------
    //  Plugin (settings tab)
    // ------------------------------------------------------------------------
    public class PartyCooldownsPlugin : UserControl, IActPluginV1
    {
        const string PluginVersion = "1.0.1";      // (12/08) only in duties / only in combat boxes, version shown in the tab
        Label lblVersion;                          // (12/08) running vs latest
        string pluginPath = "";                    // (12/08) the .cs ACT loaded
        string fileVersion = "";
        DateTime lastVersionCheck = DateTime.MinValue;
        public static readonly string[] JobAbbr = new string[43];
        public static readonly string[] JobRole = new string[43];
        static PartyCooldownsPlugin()
        {
            string[] map = {
                "19:PLD:TANK","21:WAR:TANK","32:DRK:TANK","37:GNB:TANK",
                "24:WHM:HEALER","28:SCH:HEALER","33:AST:HEALER","40:SGE:HEALER",
                "20:MNK:MELEE","22:DRG:MELEE","30:NIN:MELEE","34:SAM:MELEE","39:RPR:MELEE","41:VPR:MELEE",
                "23:BRD:RANGED","31:MCH:RANGED","38:DNC:RANGED",
                "25:BLM:CASTER","27:SMN:CASTER","35:RDM:CASTER","42:PCT:CASTER",
                "1:GLA:TANK","3:MRD:TANK","6:CNJ:HEALER","2:PGL:MELEE","4:LNC:MELEE","29:ROG:MELEE",
                "5:ARC:RANGED","7:THM:CASTER","26:ACN:CASTER","36:BLU:CASTER" };
            foreach (string m in map)
            {
                string[] p = m.Split(':');
                int id = int.Parse(p[0]);
                JobAbbr[id] = p[1]; JobRole[id] = p[2];
            }
        }

        // UI
        Label pluginStatus;
        Label lblStatus, lblIcons, lblFile;
        CheckBox chkShow, chkLock, chkTest;
        CheckBox[] chkCat;
        TrackBar tbBg, tbIcon;
        NumericUpDown nudSize, nudSpacing, nudRowSpacing;
        RadioButton rbParty, rbRole;
        ListBox lstRoles, lstJobs;
        TextBox txtHkShow, txtHkLock;
        System.Windows.Forms.Timer uiTimer;
        bool loadingUi;

        // overlay + hotkeys
        OverlayForm overlay;
        HotkeyWindow hotkeys;

        // files
        string folder = "", skillPath = "", settingsPath = "", iconDir = "";
        DateTime skillStamp = DateTime.MinValue;
        DateTime lastFileCheck = DateTime.MinValue;
        string skillMessage = "";

        // settings
        public bool ShowOverlay = true;
        public bool Locked = false;
        public int BgOpacity = 45;       // 0..100
        public int IconOpacity = 100;    // 0..100
        public int IconSize = 36;
        public int Spacing = 3;
        public int RowSpacing = 4;
        public bool OrderByRole = false;
        public bool TestParty = false;
        public bool MeFirst = false;              // (12/06) owner: always put me at the top
        public bool OnlyWhenGameFocused = false;  // (12/06) owner: only show while FFXIV is the active window
        public bool OnlyInDuty = false;           // (12/08) owner: only show inside duties
        public bool OnlyInCombat = false;         // (12/08) owner: only show during combat
        public volatile bool InDuty = false;      // (12/08) a duty director line (33, 8003xxxx) seen since the last zone change
        public volatile bool InCombat = false;    // (12/08) game combat flag from line 260
        public int PosX = 100, PosY = 100;
        public static readonly string[] Categories = { "tank", "party", "heal", "buff", "shield", "utility" };
        static readonly string[] CategoryText = { "Tank mitigation", "Party mitigation", "Healer cooldowns", "Party buffs", "Personal shields / mits", "Utility (Arm's Length, Surecast, Swiftcast)" };
        public Dictionary<string, bool> CatOn = new Dictionary<string, bool>();
        public List<string> RoleOrder = new List<string>(new string[] { "TANK", "HEALER", "MELEE", "RANGED", "CASTER" });
        public List<string> JobOrder = new List<string>(new string[] {
            "PLD","WAR","DRK","GNB","WHM","SCH","AST","SGE","MNK","DRG","NIN","SAM","RPR","VPR","BRD","MCH","DNC","BLM","SMN","RDM","PCT" });
        public Keys HkShow = Keys.None, HkLock = Keys.None;

        // state
        public readonly object gate = new object();
        List<Skill> skills = new List<Skill>();
        Dictionary<string, Member> members = new Dictionary<string, Member>();
        List<string> partyIds = new List<string>();
        string myId = "";
        Dictionary<string, CdState> cds = new Dictionary<string, CdState>();   // memberId + "|" + group
        Dictionary<string, DateTime> lastSeen = new Dictionary<string, DateTime>();

        // log sources
        object ffxivSubscription;
        EventInfo ffxivEvent;
        Delegate ffxivHandler;
        bool actHooked;
        Dictionary<string, bool> seenKeys = new Dictionary<string, bool>();
        Queue<string> seenOrder = new Queue<string>();
        long linesSeen;

        // icons
        public Dictionary<string, Bitmap> Icons = new Dictionary<string, Bitmap>();
        Thread iconThread;
        volatile string iconMessage = "";
        volatile bool iconBusy;

        // test party
        List<Member> testMembers;
        DateTime testStart;

        // ==================================================================
        //  Start / stop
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
            skillPath = Path.Combine(folder, "PartyCooldowns_Skills.txt");
            settingsPath = Path.Combine(folder, "PartyCooldowns_settings.txt");
            iconDir = Path.Combine(folder, "Icons");

            foreach (string c in Categories) CatOn[c] = true;
            LoadSettings();
            LoadSkills();
            LoadIconsFromDisk();

            overlay = new OverlayForm(this);
            overlay.Location = new Point(PosX, PosY);
            BuildUi(pluginScreenSpace);

            hotkeys = new HotkeyWindow(this);
            RegisterHotkeys();

            if (ShowOverlay) overlay.Show();

            ActGlobals.oFormActMain.OnLogLineRead += OnActLogLine;
            actHooked = true;
            TryHookFfxivPlugin();

            StartIconDownload(false);
            pluginStatus.Text = "Party Cooldowns started";
        }

        public void DeInitPlugin()
        {
            try { if (uiTimer != null) uiTimer.Stop(); } catch { }
            try { if (actHooked) ActGlobals.oFormActMain.OnLogLineRead -= OnActLogLine; } catch { }
            try { if (ffxivEvent != null && ffxivHandler != null) ffxivEvent.RemoveEventHandler(ffxivSubscription, ffxivHandler); } catch { }
            try { if (hotkeys != null) hotkeys.UnregisterAll(); hotkeys.DestroyHandle(); } catch { }
            try { if (overlay != null) { PosX = overlay.Left; PosY = overlay.Top; overlay.StopTimer(); overlay.Close(); } } catch { }
            SaveSettings();
            if (pluginStatus != null) pluginStatus.Text = "Party Cooldowns stopped";
        }

        // ==================================================================
        //  Settings tab
        // ==================================================================
        void BuildUi(TabPage page)
        {
            loadingUi = true;
            this.Dock = DockStyle.Fill;
            this.AutoScroll = true;
            int x = 10, y = 10;

            Label title = new Label();
            title.Text = "Party Cooldowns - icons with cooldown sweep for every party member";
            title.AutoSize = true; title.Location = new Point(x, y); title.Font = new Font(this.Font, FontStyle.Bold);
            this.Controls.Add(title); y += 26;

            lblStatus = MakeLabel(x, y); y += 20;
            lblFile = MakeLabel(x, y); y += 20;
            lblIcons = MakeLabel(x, y); y += 20;
            lblVersion = MakeLabel(x, y); y += 26;      // (12/08) running vs latest
            lblVersion.Text = "Version: " + PluginVersion;

            // ---- overlay ----
            chkShow = MakeCheck("Show overlay", x, y, ShowOverlay);
            chkShow.CheckedChanged += delegate { if (loadingUi) return; SetShow(chkShow.Checked); };
            chkLock = MakeCheck("Lock overlay (can't be moved; hover still works)", x + 130, y, Locked);
            chkLock.CheckedChanged += delegate { if (loadingUi) return; SetLock(chkLock.Checked); };
            chkTest = MakeCheck("Show a test party (to set up the look)", x + 470, y, TestParty);
            chkTest.CheckedChanged += delegate { if (loadingUi) return; TestParty = chkTest.Checked; if (TestParty) MakeTestParty(); SaveSettings(); };
            y += 24;
            // (12/06) owner: own line under "Show overlay"
            CheckBox chkFocus = MakeCheck("Only show while FFXIV is the active window", x, y, OnlyWhenGameFocused);
            chkFocus.CheckedChanged += delegate { if (loadingUi) return; OnlyWhenGameFocused = chkFocus.Checked; SaveSettings(); };
            y += 24;
            // (12/08) owner: only inside duties / only during combat (both ticked = only in combat inside a duty)
            CheckBox chkDuty = MakeCheck("Only show inside duties", x, y, OnlyInDuty);
            chkDuty.CheckedChanged += delegate { if (loadingUi) return; OnlyInDuty = chkDuty.Checked; SaveSettings(); };
            CheckBox chkCombat = MakeCheck("Only show during combat", x + 230, y, OnlyInCombat);
            chkCombat.CheckedChanged += delegate { if (loadingUi) return; OnlyInCombat = chkCombat.Checked; SaveSettings(); };
            y += 28;

            Button btnReset = MakeButton("Move overlay to top-left", x, y, 170);
            btnReset.Click += delegate { overlay.Location = new Point(50, 50); };
            Button btnFile = MakeButton("Open skill list", x + 180, y, 120);
            btnFile.Click += delegate { try { System.Diagnostics.Process.Start("notepad.exe", "\"" + skillPath + "\""); } catch { } };
            Button btnIcons = MakeButton("Download missing icons", x + 310, y, 170);
            btnIcons.Click += delegate { StartIconDownload(false); };
            Button btnIconsAll = MakeButton("Download all icons again", x + 490, y, 170);
            btnIconsAll.Click += delegate { StartIconDownload(true); };
            y += 36;

            // ---- look ----
            MakeLabel(x, y + 4).Text = "Background transparency:";
            tbBg = MakeTrack(x + 170, y, BgOpacity);
            tbBg.ValueChanged += delegate { if (loadingUi) return; BgOpacity = tbBg.Value; SaveSettings(); };
            MakeLabel(x + 380, y + 4).Text = "Icon transparency:";
            tbIcon = MakeTrack(x + 500, y, IconOpacity);
            tbIcon.Minimum = 10;
            tbIcon.ValueChanged += delegate { if (loadingUi) return; IconOpacity = tbIcon.Value; SaveSettings(); };
            y += 40;
            Label hint = MakeLabel(x, y); hint.Text = "(left = see-through, right = solid)"; y += 22;

            MakeLabel(x, y + 3).Text = "Icon size:";
            nudSize = MakeNum(x + 80, y, 16, 96, IconSize);
            nudSize.ValueChanged += delegate { if (loadingUi) return; IconSize = (int)nudSize.Value; SaveSettings(); };
            MakeLabel(x + 160, y + 3).Text = "Icon spacing:";
            nudSpacing = MakeNum(x + 250, y, 0, 40, Spacing);
            nudSpacing.ValueChanged += delegate { if (loadingUi) return; Spacing = (int)nudSpacing.Value; SaveSettings(); };
            MakeLabel(x + 330, y + 3).Text = "Row spacing:";
            nudRowSpacing = MakeNum(x + 420, y, 0, 40, RowSpacing);
            nudRowSpacing.ValueChanged += delegate { if (loadingUi) return; RowSpacing = (int)nudRowSpacing.Value; SaveSettings(); };
            y += 34;

            // ---- categories ----
            MakeLabel(x, y).Text = "Show these:"; y += 20;
            chkCat = new CheckBox[Categories.Length];
            for (int i = 0; i < Categories.Length; i++)
            {
                string cat = Categories[i];
                bool on; if (!CatOn.TryGetValue(cat, out on)) on = true;
                CheckBox cb = MakeCheck(CategoryText[i], x + (i % 3) * 230, y + (i / 3) * 24, on);
                cb.AutoSize = true;
                cb.CheckedChanged += delegate { if (loadingUi) return; lock (gate) { CatOn[cat] = cb.Checked; } SaveSettings(); };
                chkCat[i] = cb;
            }
            y += 56;

            // ---- order ----
            MakeLabel(x, y).Text = "Order of party members:"; y += 20;
            rbParty = new RadioButton(); rbParty.Text = "Same as the party list"; rbParty.AutoSize = true; rbParty.Location = new Point(x, y);
            rbRole = new RadioButton(); rbRole.Text = "By role, then job (set below)"; rbRole.AutoSize = true; rbRole.Location = new Point(x + 200, y);
            rbParty.Checked = !OrderByRole; rbRole.Checked = OrderByRole;
            rbParty.CheckedChanged += delegate { if (loadingUi) return; OrderByRole = rbRole.Checked; SaveSettings(); };
            rbRole.CheckedChanged += delegate { if (loadingUi) return; OrderByRole = rbRole.Checked; SaveSettings(); };
            this.Controls.Add(rbParty); this.Controls.Add(rbRole);
            CheckBox chkMe = MakeCheck("Always put me at the top", x + 420, y, MeFirst);
            chkMe.CheckedChanged += delegate { if (loadingUi) return; lock (gate) { MeFirst = chkMe.Checked; } SaveSettings(); };
            y += 26;

            MakeLabel(x, y).Text = "Role order:";
            MakeLabel(x + 200, y).Text = "Job order inside the selected role:";
            y += 18;
            lstRoles = new ListBox(); lstRoles.Location = new Point(x, y); lstRoles.Size = new Size(120, 90);
            this.Controls.Add(lstRoles);
            Button rUp = MakeButton("Up", x + 125, y, 60); Button rDown = MakeButton("Down", x + 125, y + 30, 60);
            lstJobs = new ListBox(); lstJobs.Location = new Point(x + 200, y); lstJobs.Size = new Size(120, 90);
            this.Controls.Add(lstJobs);
            Button jUp = MakeButton("Up", x + 325, y, 60); Button jDown = MakeButton("Down", x + 325, y + 30, 60);
            FillRoleList(0);
            lstRoles.SelectedIndexChanged += delegate { FillJobList(-1); };
            rUp.Click += delegate { MoveRole(-1); };
            rDown.Click += delegate { MoveRole(1); };
            jUp.Click += delegate { MoveJob(-1); };
            jDown.Click += delegate { MoveJob(1); };
            y += 100;

            // ---- hotkeys ----
            MakeLabel(x, y).Text = "Keyboard shortcuts (click the box, press the keys; Delete clears):"; y += 22;
            MakeLabel(x, y + 3).Text = "Show / hide overlay:";
            txtHkShow = MakeHotkeyBox(x + 140, y, true);
            MakeLabel(x + 330, y + 3).Text = "Lock / unlock overlay:";
            txtHkLock = MakeHotkeyBox(x + 480, y, false);
            y += 34;

            Label how = MakeLabel(x, y);
            how.Text = "Hover an icon to see its name and time left. Unlocked: drag the overlay with the left mouse button.";
            y += 22;

            page.Controls.Add(this);
            loadingUi = false;

            uiTimer = new System.Windows.Forms.Timer();
            uiTimer.Interval = 1000;
            uiTimer.Tick += delegate { RefreshUi(); };
            uiTimer.Start();
            RefreshUi();
        }

        Label MakeLabel(int x, int y)
        {
            Label l = new Label(); l.AutoSize = true; l.Location = new Point(x, y);
            this.Controls.Add(l); return l;
        }

        CheckBox MakeCheck(string text, int x, int y, bool on)
        {
            CheckBox c = new CheckBox(); c.Text = text; c.AutoSize = true; c.Location = new Point(x, y); c.Checked = on;
            this.Controls.Add(c); return c;
        }

        Button MakeButton(string text, int x, int y, int w)
        {
            Button b = new Button(); b.Text = text; b.Width = w; b.Location = new Point(x, y);
            this.Controls.Add(b); return b;
        }

        TrackBar MakeTrack(int x, int y, int value)
        {
            TrackBar t = new TrackBar(); t.Minimum = 0; t.Maximum = 100; t.TickFrequency = 10; t.SmallChange = 5; t.LargeChange = 10;
            t.Width = 200; t.Location = new Point(x, y);
            t.Value = Math.Max(0, Math.Min(100, value));
            this.Controls.Add(t); return t;
        }

        NumericUpDown MakeNum(int x, int y, int min, int max, int value)
        {
            NumericUpDown n = new NumericUpDown(); n.Minimum = min; n.Maximum = max; n.Width = 60; n.Location = new Point(x, y);
            n.Value = Math.Max(min, Math.Min(max, value));
            this.Controls.Add(n); return n;
        }

        TextBox MakeHotkeyBox(int x, int y, bool isShow)
        {
            TextBox t = new TextBox(); t.ReadOnly = true; t.Width = 170; t.Location = new Point(x, y);
            t.BackColor = SystemColors.Window;
            t.Text = KeyText(isShow ? HkShow : HkLock);
            t.KeyDown += delegate(object s, KeyEventArgs e)
            {
                e.SuppressKeyPress = true;
                Keys code = e.KeyCode;
                if (code == Keys.ControlKey || code == Keys.ShiftKey || code == Keys.Menu || code == Keys.LWin || code == Keys.RWin) return;
                Keys k = (code == Keys.Delete || code == Keys.Back || code == Keys.Escape) ? Keys.None : e.KeyData;
                if (isShow) HkShow = k; else HkLock = k;
                t.Text = KeyText(k);
                RegisterHotkeys();
                SaveSettings();
            };
            this.Controls.Add(t); return t;
        }

        static string KeyText(Keys k)
        {
            if (k == Keys.None) return "(none)";
            List<string> parts = new List<string>();
            if ((k & Keys.Control) != 0) parts.Add("Ctrl");
            if ((k & Keys.Alt) != 0) parts.Add("Alt");
            if ((k & Keys.Shift) != 0) parts.Add("Shift");
            parts.Add((k & Keys.KeyCode).ToString());
            return string.Join(" + ", parts.ToArray());
        }

        void FillRoleList(int select)
        {
            lstRoles.Items.Clear();
            foreach (string r in RoleOrder) lstRoles.Items.Add(r);
            if (select >= 0 && select < lstRoles.Items.Count) lstRoles.SelectedIndex = select;
            FillJobList(-1);
        }

        void FillJobList(int select)
        {
            lstJobs.Items.Clear();
            if (lstRoles.SelectedIndex < 0) return;
            string role = (string)lstRoles.SelectedItem;
            foreach (string j in JobOrder) if (RoleOfAbbr(j) == role) lstJobs.Items.Add(j);
            if (select >= 0 && select < lstJobs.Items.Count) lstJobs.SelectedIndex = select;
        }

        static string RoleOfAbbr(string abbr)
        {
            for (int i = 0; i < JobAbbr.Length; i++) if (JobAbbr[i] == abbr) return JobRole[i];
            return "";
        }

        void MoveRole(int dir)
        {
            int i = lstRoles.SelectedIndex;
            int j = i + dir;
            if (i < 0 || j < 0 || j >= RoleOrder.Count) return;
            lock (gate) { string t = RoleOrder[i]; RoleOrder[i] = RoleOrder[j]; RoleOrder[j] = t; }
            FillRoleList(j);
            SaveSettings();
        }

        void MoveJob(int dir)
        {
            if (lstJobs.SelectedIndex < 0) return;
            string job = (string)lstJobs.SelectedItem;
            int pos = lstJobs.SelectedIndex + dir;
            if (pos < 0 || pos >= lstJobs.Items.Count) return;
            string other = (string)lstJobs.Items[pos];
            lock (gate)
            {
                int a = JobOrder.IndexOf(job), b = JobOrder.IndexOf(other);
                if (a < 0 || b < 0) return;
                JobOrder[a] = other; JobOrder[b] = job;
            }
            FillJobList(pos);
            SaveSettings();
        }

        void SetShow(bool on)
        {
            ShowOverlay = on;
            if (chkShow != null && chkShow.Checked != on) { loadingUi = true; chkShow.Checked = on; loadingUi = false; }
            if (on) overlay.Show(); else overlay.Hide();
            SaveSettings();
        }

        void SetLock(bool on)
        {
            Locked = on;
            if (chkLock != null && chkLock.Checked != on) { loadingUi = true; chkLock.Checked = on; loadingUi = false; }
            SaveSettings();
        }

        public void ToggleShow() { SetShow(!ShowOverlay); }
        public void ToggleLock() { SetLock(!Locked); }

        public void OverlayMoved(Point p)
        {
            PosX = p.X; PosY = p.Y;
            SaveSettings();
        }

        void RefreshUi()
        {
            try
            {
                if (ffxivEvent == null) TryHookFfxivPlugin();
                int n;
                lock (gate) { n = BuildRowsMembers().Count; }
                lblStatus.Text = (ffxivEvent != null ? "FFXIV plugin: connected" : "FFXIV plugin: waiting for it to load") +
                                 "   |   log lines read: " + linesSeen + "   |   party members shown: " + n;
                lblFile.Text = "Skill list: " + skillPath + "   (" + skillMessage + ")";
                lblIcons.Text = "Icons: " + iconDir + "   (" + Icons.Count + " loaded" + (iconMessage.Length > 0 ? ", " + iconMessage : "") + ")";

                // (12/08) running vs latest: read PluginVersion from the .cs ACT loaded, every 10 s
                if ((DateTime.Now - lastVersionCheck).TotalSeconds >= 10)
                {
                    lastVersionCheck = DateTime.Now;
                    fileVersion = ReadFileVersion();
                }
                if (fileVersion.Length == 0 || fileVersion == PluginVersion)
                    lblVersion.Text = "Version: " + PluginVersion + (fileVersion.Length > 0 ? " (latest)" : "");
                else
                    lblVersion.Text = "Version: " + PluginVersion + " (running) - latest build: " + fileVersion + " - untick and re-tick PartyCooldowns.cs to update";

                if ((DateTime.Now - lastFileCheck).TotalSeconds >= 1)
                {
                    lastFileCheck = DateTime.Now;
                    if (File.Exists(skillPath) && File.GetLastWriteTime(skillPath) != skillStamp) LoadSkills();
                }
            }
            catch { }
        }

        // (12/08) the PluginVersion written in the plugin's .cs file on disk ("" = not found)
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

        // (12/08) owner: hide outside duties / out of combat when those boxes are ticked (the test party always shows)
        public bool HiddenByDutyOrCombat()
        {
            if (TestParty) return false;
            if (OnlyInDuty && !InDuty) return true;
            if (OnlyInCombat && !InCombat) return true;
            return false;
        }

        // ==================================================================
        //  Settings file
        // ==================================================================
        void LoadSettings()
        {
            try
            {
                if (!File.Exists(settingsPath)) return;
                foreach (string raw in File.ReadAllLines(settingsPath))
                {
                    int eq = raw.IndexOf('=');
                    if (eq <= 0) continue;
                    string k = raw.Substring(0, eq).Trim();
                    string v = raw.Substring(eq + 1).Trim();
                    int iv; bool isInt = int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out iv);
                    switch (k)
                    {
                        case "show": ShowOverlay = v == "1"; break;
                        case "lock": Locked = v == "1"; break;
                        case "test": TestParty = v == "1"; break;
                        case "bg": if (isInt) BgOpacity = Clamp(iv, 0, 100); break;
                        case "icon": if (isInt) IconOpacity = Clamp(iv, 10, 100); break;
                        case "size": if (isInt) IconSize = Clamp(iv, 16, 96); break;
                        case "spacing": if (isInt) Spacing = Clamp(iv, 0, 40); break;
                        case "rowspacing": if (isInt) RowSpacing = Clamp(iv, 0, 40); break;
                        case "byrole": OrderByRole = v == "1"; break;
                        case "mefirst": MeFirst = v == "1"; break;
                        case "gamefocus": OnlyWhenGameFocused = v == "1"; break;
                        case "induty": OnlyInDuty = v == "1"; break;        // (12/08)
                        case "incombat": OnlyInCombat = v == "1"; break;    // (12/08)
                        case "x": if (isInt) PosX = iv; break;
                        case "y": if (isInt) PosY = iv; break;
                        case "hkshow": if (isInt) HkShow = (Keys)iv; break;
                        case "hklock": if (isInt) HkLock = (Keys)iv; break;
                        case "roles":
                            {
                                List<string> l = new List<string>(v.Split(new char[] { ',' }, StringSplitOptions.RemoveEmptyEntries));
                                if (l.Count == RoleOrder.Count && SameItems(l, RoleOrder)) RoleOrder = l;
                                break;
                            }
                        case "jobs":
                            {
                                List<string> l = new List<string>(v.Split(new char[] { ',' }, StringSplitOptions.RemoveEmptyEntries));
                                if (l.Count == JobOrder.Count && SameItems(l, JobOrder)) JobOrder = l;
                                break;
                            }
                        default:
                            if (k.StartsWith("cat_")) CatOn[k.Substring(4)] = v == "1";
                            break;
                    }
                }
            }
            catch { }
        }

        static bool SameItems(List<string> a, List<string> b)
        {
            foreach (string s in a) if (!b.Contains(s)) return false;
            return true;
        }

        static int Clamp(int v, int min, int max) { return Math.Max(min, Math.Min(max, v)); }

        public void SaveSettings()
        {
            try
            {
                StringBuilder sb = new StringBuilder();
                sb.AppendLine("show=" + (ShowOverlay ? "1" : "0"));
                sb.AppendLine("lock=" + (Locked ? "1" : "0"));
                sb.AppendLine("test=" + (TestParty ? "1" : "0"));
                sb.AppendLine("bg=" + BgOpacity);
                sb.AppendLine("icon=" + IconOpacity);
                sb.AppendLine("size=" + IconSize);
                sb.AppendLine("spacing=" + Spacing);
                sb.AppendLine("rowspacing=" + RowSpacing);
                sb.AppendLine("byrole=" + (OrderByRole ? "1" : "0"));
                sb.AppendLine("mefirst=" + (MeFirst ? "1" : "0"));
                sb.AppendLine("gamefocus=" + (OnlyWhenGameFocused ? "1" : "0"));
                sb.AppendLine("induty=" + (OnlyInDuty ? "1" : "0"));        // (12/08)
                sb.AppendLine("incombat=" + (OnlyInCombat ? "1" : "0"));    // (12/08)
                sb.AppendLine("x=" + PosX);
                sb.AppendLine("y=" + PosY);
                sb.AppendLine("hkshow=" + (int)HkShow);
                sb.AppendLine("hklock=" + (int)HkLock);
                sb.AppendLine("roles=" + string.Join(",", RoleOrder.ToArray()));
                sb.AppendLine("jobs=" + string.Join(",", JobOrder.ToArray()));
                foreach (KeyValuePair<string, bool> kv in CatOn) sb.AppendLine("cat_" + kv.Key + "=" + (kv.Value ? "1" : "0"));
                File.WriteAllText(settingsPath, sb.ToString());
            }
            catch { }
        }

        // ==================================================================
        //  Skill list file
        // ==================================================================
        void LoadSkills()
        {
            List<Skill> list = new List<Skill>();
            List<string> problems = new List<string>();
            try
            {
                if (!File.Exists(skillPath))
                {
                    lock (gate) { skills = list; }
                    skillMessage = "file not found";
                    return;
                }
                skillStamp = File.GetLastWriteTime(skillPath);
                string[] lines = File.ReadAllLines(skillPath);
                for (int i = 0; i < lines.Length; i++)
                {
                    string line = lines[i].Trim();
                    if (line.Length == 0 || line.StartsWith("#")) continue;
                    string[] f = line.Split('|');
                    if (f.Length < 6) { problems.Add("line " + (i + 1)); continue; }
                    Skill s = new Skill();
                    s.Job = f[0].Trim().ToUpperInvariant();
                    s.Category = f[1].Trim().ToLowerInvariant();
                    s.Name = f[2].Trim();
                    bool ok = s.Name.Length > 0;
                    foreach (string idText in f[3].Split(','))
                    {
                        string t = idText.Trim();
                        if (t.Length == 0) continue;
                        int id; if (int.TryParse(t, out id)) s.Ids.Add(id); else ok = false;
                    }
                    if (!int.TryParse(f[4].Trim(), out s.Level)) ok = false;
                    if (!double.TryParse(f[5].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out s.Recast) || s.Recast <= 0) ok = false;
                    if (f.Length > 6 && ok) ok = ParseExtras(s, f[6].Trim());
                    if (Array.IndexOf(Categories, s.Category) < 0) ok = false;
                    if (!ok) { problems.Add("line " + (i + 1)); continue; }
                    s.Order = list.Count;
                    list.Add(s);
                }
                // groups: a skill that "replaces" another shares its cooldown group
                foreach (Skill s in list) s.Group = s.Name;
                for (int pass = 0; pass < 5; pass++)
                {
                    foreach (Skill s in list)
                    {
                        if (s.Replaces.Length == 0) continue;
                        foreach (Skill o in list)
                            if (o != s && o.Name.Equals(s.Replaces, StringComparison.OrdinalIgnoreCase) && SameJobs(o, s)) s.Group = o.Group;
                    }
                }
                lock (gate) { skills = list; }
                skillMessage = list.Count + " skills loaded " + DateTime.Now.ToString("HH:mm:ss") +
                               (problems.Count > 0 ? ", could not read: " + string.Join(", ", problems.ToArray()) : "");
            }
            catch (Exception ex)
            {
                skillMessage = "could not read the file: " + ex.Message;
            }
        }

        static bool SameJobs(Skill a, Skill b) { return a.Job == b.Job; }

        static bool ParseExtras(Skill s, string text)
        {
            string[] w = text.Split(new char[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            int k = 0;
            while (k < w.Length)
            {
                string o = w[k].ToLowerInvariant();
                if (o == "charges" || o == "recast")
                {
                    k++;
                    while (k < w.Length && w[k].IndexOf('@') > 0)
                    {
                        string[] p = w[k].Split('@');
                        double val; int lvl;
                        if (!double.TryParse(p[0], NumberStyles.Float, CultureInfo.InvariantCulture, out val) || !int.TryParse(p[1], out lvl)) return false;
                        if (o == "charges") s.ChargeSteps.Add(new int[] { lvl, (int)val });
                        else s.RecastSteps.Add(new double[] { lvl, val });
                        k++;
                    }
                    continue;
                }
                if (o == "replaces")
                {
                    k++;
                    List<string> nm = new List<string>();
                    while (k < w.Length && w[k].ToLowerInvariant() != "charges" && w[k].ToLowerInvariant() != "recast") { nm.Add(w[k]); k++; }
                    s.Replaces = string.Join(" ", nm.ToArray());
                    continue;
                }
                return false;
            }
            s.ChargeSteps.Sort(delegate(int[] a, int[] b) { return a[0].CompareTo(b[0]); });
            s.RecastSteps.Sort(delegate(double[] a, double[] b) { return a[0].CompareTo(b[0]); });
            return true;
        }

        // ==================================================================
        //  Log line sources (same lines from two places; each line used once)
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
                    MethodInfo mi = typeof(PartyCooldownsPlugin).GetMethod("OnParsedLogLine", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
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

        public void OnParsedLogLine(uint sequence, int messagetype, string message)
        {
            if (message == null) return;
            Feed(message);
        }

        void OnActLogLine(bool isImport, LogLineEventArgs e)
        {
            if (isImport || e == null) return;
            string raw = e.originalLogLine;
            if (string.IsNullOrEmpty(raw) || raw.Length < 4) return;
            if (!char.IsDigit(raw[0]) || raw.IndexOf('|') < 2 || raw.IndexOf('|') > 3) return;
            Feed(raw);
        }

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
                    linesSeen++;
                    ProcessLine(line.Split('|'));
                }
            }
            catch { }
        }

        static string F(string[] p, int i) { return i < p.Length ? p[i] : ""; }

        static int Hex(string s)
        {
            int v;
            if (int.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out v)) return v;
            return -1;
        }

        Member GetMember(string id)
        {
            Member m;
            if (!members.TryGetValue(id, out m)) { m = new Member(); m.Id = id; members[id] = m; }
            return m;
        }

        // called with gate held
        void ProcessLine(string[] p)
        {
            if (p.Length < 3) return;
            switch (p[0])
            {
                case "01":   // zone change: every cooldown starts fresh
                    cds.Clear();
                    InDuty = false;      // (12/08) set again by the duty's director line
                    InCombat = false;    // (12/08)
                    break;
                case "260":  // (12/08) combat state: p[2] ACT, p[3] game
                    InCombat = F(p, 3) == "1";
                    break;
                case "02":   // me
                    myId = F(p, 2);
                    if (myId.Length > 0) GetMember(myId).Name = F(p, 3);
                    break;
                case "03":   // add combatant: name, job, level (synced level in duties)
                    {
                        string id = F(p, 2);
                        if (!id.StartsWith("10")) break;
                        Member m = GetMember(id);
                        m.Name = F(p, 3);
                        int job = Hex(F(p, 4)); if (job > 0 && job < JobAbbr.Length) m.Job = job;
                        int lvl = Hex(F(p, 5)); if (lvl > 0 && lvl <= 200) m.Level = lvl;
                        break;
                    }
                case "11":   // party list in party order
                    {
                        int cnt; if (!int.TryParse(F(p, 2), out cnt)) break;
                        partyIds = new List<string>();
                        for (int i = 0; i < cnt; i++) { string id = F(p, 3 + i); if (id.Length > 0) partyIds.Add(id); }
                        break;
                    }
                case "261":  // combatant memory: level / job changes for players
                    {
                        string id = F(p, 3);
                        if (!id.StartsWith("10")) break;
                        if (!members.ContainsKey(id)) break;
                        Member m = members[id];
                        for (int i = 4; i + 1 < p.Length; i += 2)
                        {
                            int v;
                            if (p[i] == "Level" && int.TryParse(p[i + 1], out v) && v > 0 && v <= 200) m.Level = v;
                            if (p[i] == "Job" && int.TryParse(p[i + 1], out v) && v > 0 && v < JobAbbr.Length) m.Job = v;
                        }
                        break;
                    }
                case "21":
                case "22":
                    OnAbility(F(p, 2), F(p, 4), F(p, 5));
                    break;
                case "33":   // wipe / duty restart: cooldowns reset
                    {
                        if (F(p, 2).StartsWith("8003")) InDuty = true;   // (12/08) duty director = inside a duty
                        string cmd = F(p, 3).ToUpperInvariant();
                        if (cmd == "40000005" || cmd == "4000000F" || cmd == "40000010") cds.Clear();
                        break;
                    }
            }
        }

        void OnAbility(string srcId, string idHex, string name)
        {
            if (!srcId.StartsWith("10")) return;
            Member m;
            if (!members.TryGetValue(srcId, out m) || m.Job <= 0) return;
            int id = Hex(idHex);
            Skill s = FindSkill(m, id, name);
            if (s == null) return;
            string key = srcId + "|" + s.Group;
            DateTime now = DateTime.Now;
            DateTime last;
            if (lastSeen.TryGetValue(key, out last) && (now - last).TotalSeconds < 1) return;   // one use hitting many people
            lastSeen[key] = now;

            Skill shown = VisibleSkill(m, s.Group);
            if (shown == null) shown = s;
            int lvl = LevelOf(m);
            int max = Math.Max(1, shown.ChargesAt(lvl));
            double recast = shown.RecastAt(lvl);
            CdState st;
            if (!cds.TryGetValue(key, out st)) { st = new CdState(); cds[key] = st; }
            st.Pending.RemoveAll(delegate(DateTime d) { return d <= now; });
            if (st.Pending.Count >= max) st.Pending.Clear();   // out of step (e.g. reset we did not see): start over
            DateTime start = st.Pending.Count == 0 ? now : st.Pending[st.Pending.Count - 1];
            st.Pending.Add(start.AddSeconds(recast));
            st.LastUse = now;
        }

        static int LevelOf(Member m) { return m.Level > 0 ? m.Level : 100; }

        bool SkillFor(Member m, Skill s)
        {
            if (m.Job <= 0 || m.Job >= JobAbbr.Length) return false;
            return s.Job == JobAbbr[m.Job] || s.Job == JobRole[m.Job];
        }

        Skill FindSkill(Member m, int id, string name)
        {
            foreach (Skill s in skills) if (SkillFor(m, s) && s.Ids.Contains(id)) return s;
            foreach (Skill s in skills) if (SkillFor(m, s) && s.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) return s;
            return null;
        }

        // the skill of a group that is shown at this member's level (highest learned)
        Skill VisibleSkill(Member m, string group)
        {
            int lvl = LevelOf(m);
            Skill best = null;
            foreach (Skill s in skills)
            {
                if (s.Group != group || !SkillFor(m, s) || s.Level > lvl) continue;
                if (best == null || s.Level >= best.Level) best = s;
            }
            return best;
        }

        // ==================================================================
        //  Building what the overlay draws (called with gate held)
        // ==================================================================
        List<Member> BuildRowsMembers()
        {
            List<Member> list = new List<Member>();
            if (TestParty)
            {
                if (testMembers == null) MakeTestParty();
                list.AddRange(testMembers);
            }
            else
            {
                List<string> ids = new List<string>(partyIds);
                if (ids.Count == 0 && myId.Length > 0) ids.Add(myId);
                for (int i = 0; i < ids.Count; i++)
                {
                    Member m;
                    if (members.TryGetValue(ids[i], out m) && m.Job > 0 && JobAbbr[m.Job] != null)
                    {
                        m.PartySlot = i;
                        list.Add(m);
                    }
                }
            }
            if (OrderByRole)
            {
                list.Sort(delegate(Member a, Member b)
                {
                    int ra = RoleOrder.IndexOf(JobRole[a.Job]), rb = RoleOrder.IndexOf(JobRole[b.Job]);
                    if (ra != rb) return ra.CompareTo(rb);
                    int ja = JobOrder.IndexOf(JobAbbr[a.Job]), jb = JobOrder.IndexOf(JobAbbr[b.Job]);
                    if (ja < 0) ja = 99; if (jb < 0) jb = 99;
                    if (ja != jb) return ja.CompareTo(jb);
                    return a.PartySlot.CompareTo(b.PartySlot);
                });
            }
            if (MeFirst && !TestParty && myId.Length > 0)
            {
                int at = list.FindIndex(delegate(Member mm) { return mm.Id == myId; });
                if (at > 0) { Member me = list[at]; list.RemoveAt(at); list.Insert(0, me); }
            }
            return list;
        }

        public List<DrawIcon> BuildLayout(out Size size)
        {
            List<DrawIcon> icons = new List<DrawIcon>();
            int pad = 4;
            int s = IconSize;
            int maxW = 0, y = pad;
            DateTime now = DateTime.Now;
            lock (gate)
            {
                List<Member> rows = BuildRowsMembers();
                foreach (Member m in rows)
                {
                    int x = pad;
                    int lvl = LevelOf(m);
                    DrawIcon j = new DrawIcon();
                    j.Rect = new Rectangle(x, y, s, s);
                    j.IsJob = true;
                    j.IconKey = "j_" + m.Job;
                    j.Label = JobAbbr[m.Job];
                    j.Tip = m.Name + "  (" + JobAbbr[m.Job] + " lv " + lvl + ")";
                    icons.Add(j);
                    x += s + Spacing * 2 + 2;

                    List<string> doneGroups = new List<string>();
                    foreach (Skill sk in skills)
                    {
                        if (!SkillFor(m, sk)) continue;
                        bool on; if (!CatOn.TryGetValue(sk.Category, out on)) on = true;
                        if (!on) continue;
                        if (doneGroups.Contains(sk.Group)) continue;
                        Skill vis = VisibleSkill(m, sk.Group);
                        if (vis == null) continue;          // not learned at this level
                        doneGroups.Add(sk.Group);

                        DrawIcon d = new DrawIcon();
                        d.Rect = new Rectangle(x, y, s, s);
                        d.IconKey = vis.Ids.Count > 0 ? "a_" + vis.Ids[0] : "";
                        d.Label = vis.Name;
                        d.MaxCharges = Math.Max(1, vis.ChargesAt(lvl));
                        double recast = vis.RecastAt(lvl);
                        CdState st;
                        int used = 0;
                        double remaining = 0;
                        if (TestParty) TestState(m, vis, recast, d.MaxCharges, now, out used, out remaining);
                        else if (cds.TryGetValue(m.Id + "|" + vis.Group, out st))
                        {
                            st.Pending.RemoveAll(delegate(DateTime dt) { return dt <= now; });
                            used = st.Pending.Count;
                            if (used > 0) remaining = (st.Pending[0] - now).TotalSeconds;
                        }
                        d.Available = Math.Max(0, d.MaxCharges - used);
                        d.Remaining = used > 0 ? remaining : 0;
                        d.Fraction = (d.Available == 0 && recast > 0) ? Math.Max(0, Math.Min(1, remaining / recast)) : 0;
                        string first = m.Name.IndexOf(' ') > 0 ? m.Name.Substring(0, m.Name.IndexOf(' ')) : m.Name;
                        d.Tip = vis.Name + " - " + first + "\n" +
                                (used == 0 ? "Ready" : (d.Available > 0 ? d.Available + " of " + d.MaxCharges + " ready, next in " + Secs(remaining)
                                                                         : "Ready in " + Secs(remaining))) +
                                "   (recast " + recast + " s" + (d.MaxCharges > 1 ? ", " + d.MaxCharges + " charges" : "") + ")";
                        icons.Add(d);
                        x += s + Spacing;
                    }
                    maxW = Math.Max(maxW, x - Spacing + pad);
                    y += s + RowSpacing;
                }
            }
            if (icons.Count == 0) size = new Size(0, 0);
            else size = new Size(Math.Max(maxW, s + pad * 2), y - RowSpacing + pad);
            return icons;
        }

        static string Secs(double s)
        {
            int t = (int)Math.Ceiling(s);
            if (t >= 60) return (t / 60) + ":" + (t % 60).ToString("00");
            return t + " s";
        }

        // ==================================================================
        //  Test party (only for setting up the look)
        // ==================================================================
        void MakeTestParty()
        {
            int[] jobs = { 19, 32, 24, 40, 20, 39, 23, 27 };
            string[] names = { "Tank One", "Tank Two", "Healer One", "Healer Two", "Melee One", "Melee Two", "Ranged One", "Caster One" };
            List<Member> l = new List<Member>();
            for (int i = 0; i < jobs.Length; i++)
            {
                Member m = new Member(); m.Id = "test" + i; m.Name = names[i]; m.Job = jobs[i]; m.Level = 100; m.PartySlot = i;
                l.Add(m);
            }
            testMembers = l;
            testStart = DateTime.Now;
        }

        void TestState(Member m, Skill s, double recast, int max, DateTime now, out int used, out double remaining)
        {
            // every 3rd skill is cooling down, looping so the sweep can be seen
            used = 0; remaining = 0;
            int h = (m.Id.GetHashCode() ^ s.Name.GetHashCode()) & 0x7fffffff;
            if (h % 3 != 0) return;
            double cycle = recast + 8;
            double t = ((now - testStart).TotalSeconds + (h % 97)) % cycle;
            if (t >= recast) return;
            used = max > 1 && h % 2 == 0 ? 1 : max;
            remaining = recast - t;
        }

        // ==================================================================
        //  Icons
        // ==================================================================
        void LoadIconsFromDisk()
        {
            try
            {
                if (!Directory.Exists(iconDir)) return;
                foreach (string f in Directory.GetFiles(iconDir, "*.png"))
                {
                    string key = Path.GetFileNameWithoutExtension(f);
                    Bitmap b = LoadBitmap(f);
                    if (b != null) lock (Icons) { Icons[key] = b; }
                }
            }
            catch { }
        }

        static Bitmap LoadBitmap(string path)
        {
            try
            {
                byte[] data = File.ReadAllBytes(path);
                using (MemoryStream ms = new MemoryStream(data))
                using (Image img = Image.FromStream(ms))
                {
                    return new Bitmap(img);
                }
            }
            catch { return null; }
        }

        void StartIconDownload(bool all)
        {
            if (iconBusy) return;
            iconBusy = true;
            List<int> actionIds = new List<int>();
            lock (gate)
            {
                foreach (Skill s in skills)
                    if (s.Ids.Count > 0 && !actionIds.Contains(s.Ids[0])) actionIds.Add(s.Ids[0]);
            }
            bool redo = all;
            iconThread = new Thread(delegate() { DownloadIcons(actionIds, redo); });
            iconThread.IsBackground = true;
            iconThread.Start();
        }

        void DownloadIcons(List<int> actionIds, bool all)
        {
            int got = 0, failed = 0;
            try
            {
                try { ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072; } catch { }   // TLS 1.2
                Directory.CreateDirectory(iconDir);
                using (WebClient wc = new WebClient())
                {
                    wc.Headers[HttpRequestHeader.UserAgent] = "PartyCooldowns-ACT-plugin";
                    // jobs
                    for (int job = 1; job < JobAbbr.Length; job++)
                    {
                        if (JobAbbr[job] == null) continue;
                        string file = Path.Combine(iconDir, "j_" + job + ".png");
                        if (!all && File.Exists(file)) continue;
                        string path = "ui/icon/062000/0621" + job.ToString("00") + "_hr1.tex";
                        iconMessage = "downloading job icons...";
                        if (SaveAsset(wc, path, file, "j_" + job)) got++; else failed++;
                    }
                    // skills
                    foreach (int id in actionIds)
                    {
                        string file = Path.Combine(iconDir, "a_" + id + ".png");
                        if (!all && File.Exists(file)) continue;
                        iconMessage = "downloading skill icons... " + got + " done";
                        try
                        {
                            string json = wc.DownloadString("https://v2.xivapi.com/api/sheet/Action/" + id + "?fields=Icon");
                            Match mt = Regex.Match(json, "\"path_hr1\"\\s*:\\s*\"([^\"]+)\"");
                            if (!mt.Success) mt = Regex.Match(json, "\"path\"\\s*:\\s*\"([^\"]+)\"");
                            if (mt.Success && SaveAsset(wc, mt.Groups[1].Value, file, "a_" + id)) got++; else failed++;
                        }
                        catch { failed++; }
                    }
                }
                iconMessage = (got + failed == 0) ? "" : ("download finished: " + got + " new" + (failed > 0 ? ", " + failed + " failed (press Download missing icons to try again)" : ""));
            }
            catch (Exception ex)
            {
                iconMessage = "download stopped: " + ex.Message;
            }
            iconBusy = false;
        }

        bool SaveAsset(WebClient wc, string gamePath, string file, string key)
        {
            try
            {
                byte[] data = wc.DownloadData("https://v2.xivapi.com/api/asset?path=" + Uri.EscapeDataString(gamePath) + "&format=png");
                if (data == null || data.Length < 100) return false;
                File.WriteAllBytes(file, data);
                Bitmap b = LoadBitmap(file);
                if (b == null) return false;
                lock (Icons) { Icons[key] = b; }
                return true;
            }
            catch { return false; }
        }

        // ==================================================================
        //  Hotkeys
        // ==================================================================
        void RegisterHotkeys()
        {
            if (hotkeys == null) return;
            hotkeys.UnregisterAll();
            hotkeys.Register(1, HkShow);
            hotkeys.Register(2, HkLock);
        }
    }

    // ------------------------------------------------------------------------
    //  Global hotkeys
    // ------------------------------------------------------------------------
    public class HotkeyWindow : NativeWindow
    {
        [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);
        [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr hWnd, int id);
        const int WM_HOTKEY = 0x0312;
        PartyCooldownsPlugin owner;
        List<int> registered = new List<int>();

        public HotkeyWindow(PartyCooldownsPlugin p)
        {
            owner = p;
            CreateHandle(new CreateParams());
        }

        public void Register(int id, Keys k)
        {
            if (k == Keys.None) return;
            uint mods = 0x4000;   // no repeat
            if ((k & Keys.Alt) != 0) mods |= 1;
            if ((k & Keys.Control) != 0) mods |= 2;
            if ((k & Keys.Shift) != 0) mods |= 4;
            uint vk = (uint)(k & Keys.KeyCode);
            if (RegisterHotKey(Handle, id, mods, vk)) registered.Add(id);
        }

        public void UnregisterAll()
        {
            foreach (int id in registered) UnregisterHotKey(Handle, id);
            registered.Clear();
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_HOTKEY)
            {
                int id = m.WParam.ToInt32();
                if (id == 1) owner.ToggleShow();
                if (id == 2) owner.ToggleLock();
            }
            base.WndProc(ref m);
        }
    }

    // ------------------------------------------------------------------------
    //  The overlay window (per-pixel transparent, always on top, never takes focus)
    // ------------------------------------------------------------------------
    public class OverlayForm : Form
    {
        [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; public POINT(int x, int y) { X = x; Y = y; } }
        [StructLayout(LayoutKind.Sequential)] struct SIZE { public int cx, cy; public SIZE(int x, int y) { cx = x; cy = y; } }
        [StructLayout(LayoutKind.Sequential, Pack = 1)] struct BLENDFUNCTION { public byte BlendOp, BlendFlags, SourceConstantAlpha, AlphaFormat; }
        [DllImport("user32.dll", SetLastError = true)]
        static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr hdcDst, ref POINT pptDst, ref SIZE psize, IntPtr hdcSrc, ref POINT pptSrc, int crKey, ref BLENDFUNCTION pblend, int dwFlags);
        [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr hWnd);
        [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);
        [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr hDC);
        [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr hdc);
        [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr hDC, IntPtr hObject);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr hObject);
        [DllImport("user32.dll")] static extern bool ReleaseCapture();
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);
        uint lastFgPid;
        bool lastFgIsGame;

        // (12/06) owner: is FFXIV the active window?
        bool GameFocused()
        {
            try
            {
                uint pid;
                GetWindowThreadProcessId(GetForegroundWindow(), out pid);
                if (pid == 0) return false;
                if (pid != lastFgPid)
                {
                    lastFgPid = pid;
                    string name = "";
                    try { using (System.Diagnostics.Process pr = System.Diagnostics.Process.GetProcessById((int)pid)) name = pr.ProcessName; } catch { }
                    lastFgIsGame = name.StartsWith("ffxiv", StringComparison.OrdinalIgnoreCase);
                }
                return lastFgIsGame;
            }
            catch { return true; }
        }
        [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr hWnd, int Msg, IntPtr wParam, IntPtr lParam);

        PartyCooldownsPlugin owner;
        System.Windows.Forms.Timer timer;
        List<DrawIcon> lastIcons = new List<DrawIcon>();
        ToolTip tip;
        DrawIcon hovered;
        bool dragging;

        public OverlayForm(PartyCooldownsPlugin p)
        {
            owner = p;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            TopMost = true;
            Text = "Party Cooldowns";
            tip = new ToolTip();
            tip.ShowAlways = true;
            tip.InitialDelay = 0;
            tip.UseAnimation = false;
            tip.UseFading = false;

            timer = new System.Windows.Forms.Timer();
            timer.Interval = 100;
            timer.Tick += delegate { Render(); };
            timer.Start();

            MouseDown += OnDown;
            MouseMove += OnMove;
            MouseLeave += delegate { hovered = null; tip.Hide(this); };
            LocationChanged += delegate { if (!dragging && Visible) owner.OverlayMoved(Location); };
        }

        public void StopTimer() { try { timer.Stop(); } catch { } }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= 0x00080000;   // layered
                cp.ExStyle |= 0x00000080;   // tool window (not in Alt+Tab)
                cp.ExStyle |= 0x08000000;   // never takes focus
                cp.ExStyle |= 0x00000008;   // topmost
                return cp;
            }
        }

        void OnDown(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left || owner.Locked) return;
            dragging = true;
            ReleaseCapture();
            SendMessage(Handle, 0xA1, (IntPtr)2, IntPtr.Zero);   // move the window like a title bar
            dragging = false;
            owner.OverlayMoved(Location);
        }

        void OnMove(object sender, MouseEventArgs e)
        {
            DrawIcon hit = null;
            foreach (DrawIcon d in lastIcons) if (d.Rect.Contains(e.Location)) { hit = d; break; }
            if (hit == null)
            {
                if (hovered != null) { hovered = null; tip.Hide(this); }
                return;
            }
            if (hovered == null || hovered.Rect != hit.Rect || hovered.Tip != hit.Tip)
            {
                hovered = hit;
                tip.Show(hit.Tip, this, hit.Rect.Right + 4, hit.Rect.Bottom + 4);
            }
        }

        void Render()
        {
            try
            {
                if (!Visible) return;
                Size size;
                List<DrawIcon> icons = owner.BuildLayout(out size);
                if (owner.HiddenByDutyOrCombat() || (owner.OnlyWhenGameFocused && !GameFocused()))   // (12/08) + duty / combat boxes
                {
                    // hidden while another window is active, or outside a duty / out of combat (12/08)
                    icons = new List<DrawIcon>();
                    using (Bitmap none = new Bitmap(1, 1, PixelFormat.Format32bppArgb)) SetBitmap(none);
                    lastIcons = icons;
                    if (hovered != null) { hovered = null; tip.Hide(this); }
                    return;
                }
                bool empty = icons.Count == 0;
                if (empty)
                {
                    if (owner.Locked) size = new Size(1, 1);
                    else size = new Size(170, 28);   // something to grab while unlocked
                }
                using (Bitmap bmp = new Bitmap(size.Width, size.Height, PixelFormat.Format32bppArgb))
                {
                    using (Graphics g = Graphics.FromImage(bmp))
                    {
                        g.SmoothingMode = SmoothingMode.AntiAlias;
                        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                        g.Clear(Color.Transparent);
                        int bgA = (int)(owner.BgOpacity * 2.55);
                        if (!owner.Locked) bgA = Math.Max(bgA, 60);    // unlocked: always something to grab
                        if (bgA > 0 && size.Width > 1)
                        {
                            using (SolidBrush bg = new SolidBrush(Color.FromArgb(bgA, 10, 10, 14)))
                            using (GraphicsPath gp = Rounded(new Rectangle(0, 0, size.Width - 1, size.Height - 1), 6))
                                g.FillPath(bg, gp);
                        }
                        if (!owner.Locked && size.Width > 1)
                        {
                            using (Pen pen = new Pen(Color.FromArgb(200, 255, 200, 60), 1))
                            using (GraphicsPath gp = Rounded(new Rectangle(0, 0, size.Width - 1, size.Height - 1), 6))
                                g.DrawPath(pen, gp);
                        }
                        if (empty && !owner.Locked)
                        {
                            using (Font f = new Font("Segoe UI", 9f, FontStyle.Bold))
                                g.DrawString("Party Cooldowns (drag me)", f, Brushes.White, 6, 6);
                        }
                        foreach (DrawIcon d in icons) DrawOne(g, d);
                    }
                    SetBitmap(bmp);
                }
                lastIcons = icons;
                if (hovered != null)
                {
                    foreach (DrawIcon d in icons)
                        if (d.Rect == hovered.Rect && d.Tip != hovered.Tip) { hovered = d; tip.Show(d.Tip, this, d.Rect.Right + 4, d.Rect.Bottom + 4); break; }
                }
            }
            catch { }
        }

        static GraphicsPath Rounded(Rectangle r, int rad)
        {
            GraphicsPath gp = new GraphicsPath();
            int d = rad * 2;
            gp.AddArc(r.X, r.Y, d, d, 180, 90);
            gp.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            gp.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            gp.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            gp.CloseFigure();
            return gp;
        }

        void DrawOne(Graphics g, DrawIcon d)
        {
            float alpha = owner.IconOpacity / 100f;
            bool cooling = !d.IsJob && d.Available == 0;
            Bitmap img = null;
            if (!string.IsNullOrEmpty(d.IconKey)) lock (owner.Icons) { owner.Icons.TryGetValue(d.IconKey, out img); }

            if (img != null)
            {
                ColorMatrix cm;
                if (cooling)
                {
                    cm = new ColorMatrix(new float[][] {
                        new float[] { 0.30f, 0.30f, 0.30f, 0, 0 },
                        new float[] { 0.59f, 0.59f, 0.59f, 0, 0 },
                        new float[] { 0.11f, 0.11f, 0.11f, 0, 0 },
                        new float[] { 0, 0, 0, alpha, 0 },
                        new float[] { 0, 0, 0, 0, 1 } });
                }
                else
                {
                    cm = new ColorMatrix();
                    cm.Matrix33 = alpha;
                }
                using (ImageAttributes ia = new ImageAttributes())
                {
                    ia.SetColorMatrix(cm);
                    lock (img)
                    {
                        g.DrawImage(img, d.Rect, 0, 0, img.Width, img.Height, GraphicsUnit.Pixel, ia);
                    }
                }
            }
            else
            {
                // no picture yet: a box with the name's letters
                int a = (int)(alpha * 255);
                Color c = d.IsJob ? Color.FromArgb(a, 60, 70, 110) : (cooling ? Color.FromArgb(a, 60, 60, 60) : Color.FromArgb(a, 70, 110, 70));
                using (SolidBrush b = new SolidBrush(c)) g.FillRectangle(b, d.Rect);
                string txt = Short(d.Label);
                using (Font f = new Font("Segoe UI", Math.Max(6f, d.Rect.Height * 0.26f), FontStyle.Bold))
                using (StringFormat sf = new StringFormat())
                using (SolidBrush tb = new SolidBrush(Color.FromArgb(a, 255, 255, 255)))
                {
                    sf.Alignment = StringAlignment.Center; sf.LineAlignment = StringAlignment.Center;
                    g.DrawString(txt, f, tb, d.Rect, sf);
                }
            }

            if (d.IsJob) return;

            // cooldown sweep: the dark part shrinks clockwise from 12 o'clock
            if (cooling && d.Fraction > 0)
            {
                Region old = g.Clip;
                g.SetClip(d.Rect);
                RectangleF pie = new RectangleF(d.Rect.X - d.Rect.Width * 0.25f, d.Rect.Y - d.Rect.Height * 0.25f, d.Rect.Width * 1.5f, d.Rect.Height * 1.5f);
                float sweep = (float)(360.0 * d.Fraction);
                float start = -90f + (360f - sweep);
                using (SolidBrush dark = new SolidBrush(Color.FromArgb((int)(150 * alpha), 0, 0, 0)))
                    g.FillPie(dark, pie.X, pie.Y, pie.Width, pie.Height, start, sweep);
                g.Clip = old;
            }

            // seconds left
            if (d.Remaining > 0 && (cooling || d.MaxCharges > 1))
            {
                int secs = (int)Math.Ceiling(d.Remaining);
                string t = secs.ToString();
                float size = cooling ? d.Rect.Height * 0.42f : d.Rect.Height * 0.28f;
                RectangleF area = cooling ? (RectangleF)d.Rect : new RectangleF(d.Rect.X, d.Rect.Y, d.Rect.Width, d.Rect.Height * 0.5f);
                OutlinedText(g, t, size, area, StringAlignment.Center, StringAlignment.Center, Color.White);
            }

            // charges left (bottom right)
            if (d.MaxCharges > 1)
            {
                OutlinedText(g, d.Available.ToString(), d.Rect.Height * 0.30f,
                    new RectangleF(d.Rect.X, d.Rect.Y + d.Rect.Height * 0.5f, d.Rect.Width - 1, d.Rect.Height * 0.5f),
                    StringAlignment.Far, StringAlignment.Far, d.Available > 0 ? Color.FromArgb(255, 255, 230, 120) : Color.FromArgb(255, 200, 200, 200));
            }
        }

        static FontFamily uiFamily;
        static FontFamily UiFamily
        {
            get
            {
                if (uiFamily == null)
                {
                    try { uiFamily = new FontFamily("Segoe UI"); } catch { uiFamily = FontFamily.GenericSansSerif; }
                }
                return uiFamily;
            }
        }

        static string Short(string name)
        {
            if (string.IsNullOrEmpty(name)) return "?";
            string[] w = name.Split(new char[] { ' ', '\'' }, StringSplitOptions.RemoveEmptyEntries);
            if (w.Length >= 2) return (w[0].Substring(0, 1) + w[1].Substring(0, 1)).ToUpperInvariant();
            return name.Length <= 3 ? name : name.Substring(0, 3);
        }

        static void OutlinedText(Graphics g, string text, float emSize, RectangleF area, StringAlignment h, StringAlignment v, Color fill)
        {
            if (emSize < 5) emSize = 5;
            using (GraphicsPath gp = new GraphicsPath())
            using (StringFormat sf = new StringFormat())
            {
                sf.Alignment = h; sf.LineAlignment = v;
                gp.AddString(text, UiFamily, (int)FontStyle.Bold, emSize, area, sf);
                using (Pen pen = new Pen(Color.FromArgb(230, 0, 0, 0), Math.Max(2f, emSize / 6f)))
                {
                    pen.LineJoin = LineJoin.Round;
                    g.DrawPath(pen, gp);
                }
                using (SolidBrush b = new SolidBrush(fill)) g.FillPath(b, gp);
            }
        }

        void SetBitmap(Bitmap bitmap)
        {
            IntPtr screenDc = GetDC(IntPtr.Zero);
            IntPtr memDc = CreateCompatibleDC(screenDc);
            IntPtr hBitmap = IntPtr.Zero;
            IntPtr oldBitmap = IntPtr.Zero;
            try
            {
                hBitmap = bitmap.GetHbitmap(Color.FromArgb(0));
                oldBitmap = SelectObject(memDc, hBitmap);
                SIZE size = new SIZE(bitmap.Width, bitmap.Height);
                POINT src = new POINT(0, 0);
                POINT dst = new POINT(Left, Top);
                BLENDFUNCTION blend = new BLENDFUNCTION();
                blend.BlendOp = 0;            // AC_SRC_OVER
                blend.BlendFlags = 0;
                blend.SourceConstantAlpha = 255;
                blend.AlphaFormat = 1;        // AC_SRC_ALPHA
                UpdateLayeredWindow(Handle, screenDc, ref dst, ref size, memDc, ref src, 0, ref blend, 2);   // ULW_ALPHA
                if (Width != bitmap.Width || Height != bitmap.Height) Size = new Size(bitmap.Width, bitmap.Height);
            }
            finally
            {
                ReleaseDC(IntPtr.Zero, screenDc);
                if (hBitmap != IntPtr.Zero)
                {
                    SelectObject(memDc, oldBitmap);
                    DeleteObject(hBitmap);
                }
                DeleteDC(memDc);
            }
        }
    }
}
