using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace VRCSoundboard
{
    static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            bool first;
            using (var mutex = new Mutex(true, "Local\\VRCSoundboard", out first))
            using (var show = new EventWaitHandle(false, EventResetMode.AutoReset, "Local\\VRCSoundboardShow"))
            {
                if (!first) { show.Set(); return; }
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.Run(new MainForm(show, Array.IndexOf(args, "--minimized") >= 0));
            }
        }
    }

    class MainForm : Form
    {
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run", RunName = "VRCSoundboard";
        const string Audio = "Audio files|*.wav;*.mp3;*.m4a;*.aac;*.flac;*.wma|All files|*.*";
        readonly Settings set; readonly Player player; readonly HotkeyWindow hot = new HotkeyWindow();
        OscReceiver osc; string oscError;
        volatile bool binding;
        volatile SoundItem[] active = new SoundItem[0];       // read by the OSC thread
        readonly ListView list = new ListView();
        readonly ComboBox output = new ComboBox(), monitor = new ComboBox();
        readonly TrackBar master = new TrackBar(); readonly Label masterText = new Label();
        readonly HotkeyBox stopKey = new HotkeyBox();
        readonly ToolStripStatusLabel vrc = new ToolStripStatusLabel(), msg = new ToolStripStatusLabel();
        readonly NotifyIcon tray = new NotifyIcon();
        readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer { Interval = 1000 };
        readonly ComboBox profiles = new ComboBox(); readonly Label avatarText = new Label { AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 6, 6, 6) };
        readonly ToolTip tip = new ToolTip(); volatile int saying;
        Button assign, delProfile, renProfile; string avatarId = "", avatarName; bool wantSwitch;
        Button edit, remove, play, group; bool loading = true, exiting, startHidden, toldTray; int procTick; bool vrcRunning;
        DateTime msgUntil;

        public MainForm(EventWaitHandle show, bool minimized)
        {
            startHidden = minimized;
            set = Settings.Load(); player = new Player(set);
            Text = "VRC Soundboard"; Font = new Font("Segoe UI", 9f);
            AutoScaleDimensions = new SizeF(96, 96); AutoScaleMode = AutoScaleMode.Dpi;
            ClientSize = new Size(860, 560); MinimumSize = new Size(760, 440); StartPosition = FormStartPosition.CenterScreen;
            Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            Build();
            var h = Handle;                                    // create now so background threads can post to it
            player.Error += delegate(string m) { Post(delegate { ShowMessage(m); }); };
            player.Changed += delegate { Post(MarkPlaying); };
            ShowProfiles(); RefreshDevices(); RefreshList(); ApplyHotkeys(); StartOsc();
            player.Preload(set.Sounds);
            timer.Tick += delegate { UpdateStatus(); }; timer.Start(); UpdateStatus();
            loading = false;
            new Thread(delegate() { while (show.WaitOne()) Post(ShowMe); }) { IsBackground = true }.Start();
        }

        void Post(MethodInvoker a) { try { if (IsHandleCreated && !IsDisposed) BeginInvoke(a); } catch (InvalidOperationException) { } }

        protected override void SetVisibleCore(bool v)
        {
            if (startHidden) { startHidden = false; v = false; }
            base.SetVisibleCore(v);
        }

        void Build()
        {
            var menu = new MenuStrip();
            var opt = new ToolStripMenuItem("&Options");
            var auto = new ToolStripMenuItem("VRChat connection: automatic (recommended)");
            var fix = new ToolStripMenuItem("VRChat connection: fixed port 9001");
            var level = new ToolStripMenuItem("Level volumes automatically");
            level.Click += delegate { player.LevelVolumes = set.LevelVolumes = !set.LevelVolumes; Save(); };
            var skip = new ToolStripMenuItem("Skip silence at the start of sounds");
            skip.Click += delegate { player.SkipSilence = set.SkipSilence = !set.SkipSilence; Save(); };
            var sw = new ToolStripMenuItem("Switch profile when I change avatar");
            sw.Click += delegate { set.AutoSwitch = !set.AutoSwitch; Save(); };
            var next = new ToolStripMenuItem("Switch between an avatar's profiles");
            var say = new ToolStripMenuItem("Say the profile's name (only you hear it)"); say.Click += delegate { set.SayProfile = !set.SayProfile; Save(); };
            next.DropDownItems.AddRange(new ToolStripItem[] { Item("Hotkey and triggers...", "", true, EditNext), Item("Bind in VR...", "", true, delegate { Bind(new List<SoundItem> { set.NextProfile }, new List<SoundItem> { set.NextProfile }); }), say, new ToolStripSeparator(), Item("Next profile now", "", true, NextProfile) });
            next.DropDownOpening += delegate { say.Checked = set.SayProfile; };
            var boot = new ToolStripMenuItem("Start with Windows");
            auto.Click += delegate { SetPort(0); }; fix.Click += delegate { SetPort(9001); };
            boot.Click += delegate { ToggleStartup(); };
            var log = new ToolStripMenuItem("Open log"); log.Click += delegate { string p = Path.Combine(Settings.Folder, "VRCSoundboard.log"); if (File.Exists(p)) Process.Start("notepad.exe", "\"" + p + "\""); };
            var exit = new ToolStripMenuItem("Exit"); exit.Click += delegate { exiting = true; Close(); };
            opt.DropDownItems.AddRange(new ToolStripItem[] { sw, next, new ToolStripSeparator(), level, skip, new ToolStripSeparator(), auto, fix, new ToolStripSeparator(), boot, log, new ToolStripSeparator(), exit });
            opt.DropDownOpening += delegate { auto.Checked = set.FixedOscPort == 0; fix.Checked = !auto.Checked; boot.Checked = StartupOn(); level.Checked = set.LevelVolumes; skip.Checked = set.SkipSilence; sw.Checked = set.AutoSwitch; };
            menu.Items.Add(opt); MainMenuStrip = menu;

            var top = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 5, Padding = new Padding(8, 8, 8, 4) };
            top.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize)); top.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 60));
            top.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize)); top.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 40)); top.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 48));
            foreach (var c in new[] { output, monitor }) { c.DropDownStyle = ComboBoxStyle.DropDownList; c.Dock = DockStyle.Fill; c.DropDown += delegate { RefreshDevices(); }; c.SelectionChangeCommitted += delegate { DeviceChosen(); }; }
            master.Maximum = 150; master.TickStyle = TickStyle.None; master.AutoSize = false; master.Height = 26; master.Dock = DockStyle.Fill; master.LargeChange = 10;
            master.Value = Math.Max(0, Math.Min(150, set.MasterVolume)); masterText.Text = master.Value + "%";
            master.ValueChanged += delegate { player.MasterVolume = set.MasterVolume = master.Value; masterText.Text = master.Value + "%"; };
            master.MouseUp += delegate { Save(); }; master.KeyUp += delegate { Save(); };
            stopKey.Dock = DockStyle.Fill; stopKey.Hotkey = set.StopHotkey;
            keyTimer.Tick += delegate { CheckHeld(); };
            stopKey.Enter += delegate { hot.Clear(); }; stopKey.Leave += delegate { ApplyHotkeys(); };
            stopKey.HotkeyChanged += delegate { set.StopHotkey = stopKey.Hotkey; Save(); };
            profiles.DropDownStyle = ComboBoxStyle.DropDownList; profiles.Dock = DockStyle.Fill;
            profiles.SelectionChangeCommitted += delegate { UseProfile((Profile)profiles.SelectedItem); };
            var pb = new FlowLayoutPanel { AutoSize = true, Margin = Padding.Empty, WrapContents = false };
            pb.Controls.Add(B("&New...", delegate { NewProfile(); })); pb.Controls.Add(renProfile = B("Rena&me...", delegate { RenameProfile(); })); pb.Controls.Add(delProfile = B("&Delete", delegate { DeleteProfile(); }));
            top.Controls.Add(L("Profile"), 0, 2); top.Controls.Add(profiles, 1, 2); top.Controls.Add(pb, 2, 2); top.SetColumnSpan(pb, 3);
            assign = B("", delegate { ToggleAssign(); });
            top.Controls.Add(L("Avatar"), 0, 3); top.Controls.Add(avatarText, 1, 3); top.Controls.Add(assign, 2, 3); top.SetColumnSpan(assign, 3);
            top.Controls.Add(L("Output device"), 0, 0); top.Controls.Add(output, 1, 0); top.Controls.Add(L("Master volume"), 2, 0); top.Controls.Add(master, 3, 0);
            masterText.Anchor = AnchorStyles.Left; masterText.AutoSize = true; top.Controls.Add(masterText, 4, 0);
            top.Controls.Add(L("Also play on"), 0, 1); top.Controls.Add(monitor, 1, 1); top.Controls.Add(L("Stop-all hotkey"), 2, 1); top.Controls.Add(stopKey, 3, 1);

            list.Dock = DockStyle.Fill; list.View = View.Details; list.FullRowSelect = true; list.HideSelection = false; list.MultiSelect = true; list.AllowDrop = true; list.ShowItemToolTips = true;
            foreach (var c in new[] { "Sound", "Files", "Hotkey", "VRChat trigger", "Volume", "" }) list.Columns.Add(c);
            list.SelectedIndexChanged += delegate { Buttons(); };
            list.DoubleClick += delegate { EditSelected(); };
            list.KeyDown += delegate(object s, KeyEventArgs e) { if (e.KeyCode == Keys.Delete) RemoveSelected(); else if (e.KeyCode == Keys.Enter) EditSelected(); else if (e.KeyData == (Keys.Control | Keys.D)) { DuplicateSelected(); e.SuppressKeyPress = true; } };
            list.DragEnter += delegate(object s, DragEventArgs e) { if (e.Data.GetDataPresent(DataFormats.FileDrop)) e.Effect = DragDropEffects.Copy; };
            list.DragDrop += delegate(object s, DragEventArgs e) { AddFiles((string[])e.Data.GetData(DataFormats.FileDrop)); };
            list.Resize += delegate { SizeColumns(); };
            var cm = new ContextMenuStrip(); cm.Opening += delegate(object s, System.ComponentModel.CancelEventArgs e) { FillMenu(cm); e.Cancel = false; }; list.ContextMenuStrip = cm;

            var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, Padding = new Padding(5) };
            bar.Controls.Add(B("&Add sounds...", delegate { AddDialog(); }));
            bar.Controls.Add(edit = B("&Edit...", delegate { EditSelected(); }));
            bar.Controls.Add(remove = B("&Remove", delegate { RemoveSelected(); }));
            bar.Controls.Add(group = B("&Group", delegate { GroupOrSplit(); }));
            bar.Controls.Add(play = B("&Play", delegate { PlaySelected(); }));
            bar.Controls.Add(B("&Bind in VR...", delegate { BindInVr(); }));
            bar.Controls.Add(B("&Stop all", delegate { player.StopAll(); }));

            var status = new StatusStrip { ShowItemToolTips = true };
            msg.Spring = true; msg.TextAlign = ContentAlignment.MiddleRight; msg.ForeColor = Color.Firebrick;
            status.Items.AddRange(new ToolStripItem[] { vrc, msg });

            Controls.Add(list); Controls.Add(top); Controls.Add(menu); Controls.Add(bar); Controls.Add(status);

            tray.Icon = Icon; tray.Text = "VRC Soundboard"; tray.Visible = true;
            tray.DoubleClick += delegate { ShowMe(); };
            var tm = new ContextMenuStrip();
            tm.Items.Add("Open", null, delegate { ShowMe(); });
            tm.Items.Add("Stop all sounds", null, delegate { player.StopAll(); });
            tm.Items.Add("Exit", null, delegate { exiting = true; Close(); });
            tray.ContextMenuStrip = tm;
            Buttons();
        }

        static Label L(string t) { return new Label { Text = t, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 6, 6, 6) }; }
        static Button B(string t, EventHandler h) { var b = new Button { Text = t, AutoSize = true, Padding = new Padding(6, 1, 6, 1) }; b.Click += h; return b; }

        void ShowMe() { Show(); if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal; Activate(); }

        void SizeColumns()
        {
            if (list.Columns.Count < 6) return;
            int w = list.ClientSize.Width; double[] p = { .26, .13, .17, .25, .08, .11 };
            for (int i = 0; i < 6; i++) list.Columns[i].Width = (int)(w * p[i]) - (i == 5 ? 2 : 0);
        }

        // ---------- devices ----------
        void RefreshDevices()
        {
            List<AudioDevice> d;
            try { d = Player.Devices(); } catch (Exception ex) { ShowMessage("Could not list audio devices: " + ex.Message); return; }
            Fill(output, d, set.OutputId, set.OutputName, "(choose a device)");
            Fill(monitor, d, set.MonitorId, set.MonitorName, "(nothing)");
        }
        static void Fill(ComboBox c, List<AudioDevice> d, string id, string name, string none)
        {
            c.BeginUpdate(); c.Items.Clear();
            c.Items.Add(new AudioDevice { Id = "", Name = none });
            foreach (var a in d) c.Items.Add(a);
            int i = 0;
            if (!string.IsNullOrEmpty(id))
            {
                i = 1 + d.FindIndex(delegate(AudioDevice a) { return a.Id == id; });
                if (i == 0) i = 1 + d.FindIndex(delegate(AudioDevice a) { return a.Name == name; });
                if (i == 0) i = c.Items.Add(new AudioDevice { Id = id, Name = name + " (not connected)" });
            }
            c.SelectedIndex = i; c.EndUpdate();
        }
        void DeviceChosen()
        {
            var o = (AudioDevice)output.SelectedItem; var m = (AudioDevice)monitor.SelectedItem;
            const string gone = " (not connected)";
            if (o != null) { set.OutputId = o.Id; set.OutputName = o.Id == "" ? "" : o.Name.Replace(gone, ""); }
            if (m != null) { set.MonitorId = m.Id; set.MonitorName = m.Id == "" ? "" : m.Name.Replace(gone, ""); }
            Save();
        }

        // ---------- profiles ----------
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool IsWindowEnabled(IntPtr h);

        void ShowProfiles()
        {
            profiles.Items.Clear(); foreach (var p in set.Profiles) profiles.Items.Add(p);
            if (profiles.Items.Count == 0) profiles.Items.Add(set.Current);
            profiles.SelectedItem = set.Current;
            bool def = set.Current == set.Profiles[0]; renProfile.Enabled = delProfile.Enabled = !def;
            var mine = set.AllFor(avatarId); bool linked = mine.Contains(set.Current);
            avatarText.Text = avatarId == "" ? "Not known yet" : (avatarName ?? "(name not known)") + (mine.Count == 0 ? "  -  uses " + set.Profiles[0].Name : mine.Count == 1 && linked ? "" : "  -  uses " + string.Join(", ", mine.ConvertAll(delegate(Profile p) { return p.Name; }).ToArray()));
            tip.SetToolTip(avatarText, avatarText.Text);
            assign.Text = linked ? "Stop using this profile for this avatar" : "Use this profile for this avatar";
            assign.Enabled = avatarId != "";
        }
        void UseProfile(Profile p)
        {
            // Their triggers are no longer watched, so nothing would end them.
            if (p != set.Current) foreach (var s in active) lock (s.Running) { if (s.Running.RemoveAll(delegate(Trigger x) { return x != SoundItem.ByHotkey; }) > 0 && s.Running.Count == 0 && s.Holdable) player.Stop(s); }
            set.Current = p; set.Used(p, avatarId); Save(); player.Preload(p.Sounds); ApplyHotkeys(); ShowProfiles();
        }
        void OnAvatar(string id)
        {
            if (id == avatarId) return;                        // same avatar again (e.g. a new world): keep a profile picked by hand
            avatarId = id; avatarName = Avatars.NameOf(id);
            wantSwitch = id != set.LastAvatar; ShowProfiles(); TrySwitch();
        }
        // Waits while a dialog is open, because that dialog is editing the current profile.
        void TrySwitch()
        {
            if (!wantSwitch || !IsWindowEnabled(Handle)) return;
            wantSwitch = false; set.LastAvatar = avatarId;
            var p = set.ForAvatar(avatarId) ?? set.Profiles[0];
            if (set.AutoSwitch && p != set.Current) { Log.Write("Avatar " + (avatarName ?? avatarId) + ": profile " + p.Name); UseProfile(p); } else Save();
        }
        void NextProfile()
        {
            if (!IsWindowEnabled(Handle)) return;              // a dialog is editing the current profile
            var l = set.AllFor(avatarId); var p = l.Count == 0 ? set.Current : l[(l.IndexOf(set.Current) + 1) % l.Count];
            if (p == set.Current) { ShowMessage("This avatar has no other profile to switch to."); Announce("No other profile for this avatar."); return; }
            Log.Write("Next profile: " + p.Name); UseProfile(p); Announce(p.Name);
        }
        // A newer announcement cuts off the one before. Silent if only the soundboard's own output is available.
        void Announce(string text)
        {
            if (!set.SayProfile) return;
            int me = ++saying;
            var t = new Thread(delegate() { try { if (player.VoiceDeviceName() != null) player.Say(text, delegate { return me != saying; }); } catch (Exception ex) { Log.Write("Voice: " + ex.Message); } }) { IsBackground = true };
            t.SetApartmentState(ApartmentState.MTA); t.Start();
        }
        void EditNext()
        {
            hot.Clear();
            using (var f = new EditForm(set.NextProfile.Clone(), player, osc, null))
                if (f.ShowDialog(this) == DialogResult.OK) { set.NextProfile = f.Item; Save(); }
            ApplyHotkeys();
        }
        bool NameTaken(string n, Profile except) { var p = set.Find(n); return p != null && p != except; }
        void NewProfile()
        {
            string suggest = avatarName ?? "New profile"; for (int i = 2; NameTaken(suggest, null); i++) suggest = (avatarName ?? "New profile") + " " + i;
            using (var f = new ProfileForm(suggest, set.Current.Name, avatarId == "" ? null : avatarName ?? "the current avatar", delegate(string n) { return NameTaken(n, null); }))
            {
                if (f.ShowDialog(this) != DialogResult.OK) return;
                var p = new Profile { Name = f.ProfileName };
                if (f.Copy < 2) p.Sounds = set.Sounds.ConvertAll(delegate(SoundItem s) { return s.Clone(); });
                if (f.Copy == 1) foreach (var s in p.Sounds) ClearTrigger(s);
                set.Profiles.Add(p); if (f.Assign) Assign(p);
                UseProfile(p);
            }
        }
        static void ClearTrigger(SoundItem s) { s.Triggers.Clear(); s.StopWhenOff = true; s.Delay = 0; }
        void RenameProfile()
        {
            var p = set.Current;
            using (var f = new ProfileForm(p.Name, null, null, delegate(string n) { return NameTaken(n, p); }))
                if (f.ShowDialog(this) == DialogResult.OK) { p.Name = f.ProfileName; set.Current = p; Save(); ShowProfiles(); }
        }
        void DeleteProfile()
        {
            var p = set.Current; if (p == set.Profiles[0]) return;
            if (MessageBox.Show(this, "Delete the profile \"" + p.Name + "\" with its " + p.Sounds.Count + " entries and triggers?\nThe audio files themselves are not deleted. This cannot be undone.", Text, MessageBoxButtons.OKCancel, MessageBoxIcon.Warning) != DialogResult.OK) return;
            set.Profiles.Remove(p); UseProfile(set.Profiles[0]);
        }
        void Assign(Profile p) { set.Unassign(p, avatarId); p.Avatars.Add(new AvatarRef { Id = avatarId, Name = avatarName ?? "" }); set.Used(p, avatarId); set.LastAvatar = avatarId; }
        void ToggleAssign()
        {
            if (avatarId == "") return;
            if (set.AllFor(avatarId).Contains(set.Current)) set.Unassign(set.Current, avatarId); else Assign(set.Current);
            Save(); ShowProfiles();
        }
        static ToolStripMenuItem Item(string text, string keys, bool on, Action a) { return new ToolStripMenuItem(text, null, delegate { a(); }) { ShortcutKeyDisplayString = keys, Enabled = on }; }

        // Same commands as the buttons at the bottom, plus the ones that only make sense for a selection.
        void FillMenu(ContextMenuStrip cm)
        {
            cm.Items.Clear(); var sel = AllSelected(); int n = sel.Count; var m = cm.Items;
            if (n > 0)
            {
                m.Add(Item("Play", "", play.Enabled, PlaySelected));
                m.Add(Item("Edit...", "Enter", edit.Enabled, EditSelected));
                m.Add(Item("Duplicate", "Ctrl+D", true, DuplicateSelected));
                m.Add(Item(group.Text.Replace("&", ""), "", group.Enabled, GroupOrSplit));
                if (set.Profiles.Count > 1)
                {
                    var copy = new ToolStripMenuItem("Copy to profile");
                    foreach (var p in set.Profiles) { if (p == set.Current) continue; var to = p; copy.DropDownItems.Add(Item(p.Name.Replace("&", "&&"), "", true, delegate { foreach (var s in sel) to.Sounds.Add(s.Clone()); Save(); })); }
                    m.Add(copy);
                }
                m.Add(Item("Remove all VRChat triggers...", "", sel.Exists(delegate(SoundItem s) { return s.HasTrigger; }), RemoveTriggers));
                m.Add(Item("Remove", "Del", true, RemoveSelected));
                m.Add(new ToolStripSeparator());
            }
            m.Add(Item(n == 0 ? "Bind in VR..." : n == 1 ? "Bind this sound in VR..." : "Bind these sounds in VR...", "", true, BindInVr));
            m.Add(new ToolStripSeparator());
            m.Add(Item("Add sounds...", "", true, AddDialog));
            m.Add(Item("Stop all", "", true, player.StopAll));
        }
        void PlaySelected() { var i = Selected(); if (i != null) player.Trigger(i, "button"); }

        // ---------- sounds ----------
        SoundItem Selected() { return list.SelectedItems.Count == 0 ? null : (SoundItem)list.SelectedItems[0].Tag; }
        List<SoundItem> AllSelected() { var l = new List<SoundItem>(); foreach (ListViewItem i in list.SelectedItems) l.Add((SoundItem)i.Tag); return l; }
        void Buttons()
        {
            int n = list.SelectedItems.Count;
            edit.Enabled = play.Enabled = n == 1; remove.Enabled = n > 0;
            bool split = n == 1 && Selected().Files.Count > 1;
            group.Text = split ? "&Ungroup" : "&Group"; group.Enabled = split || n > 1;
        }

        void RefreshList()
        {
            var keep = AllSelected();
            active = set.Sounds.ToArray();
            list.BeginUpdate(); list.Items.Clear();
            foreach (var s in set.Sounds)
            {
                bool missing = s.AnyMissing();
                var it = new ListViewItem(new[] { s.Name, s.CountText(), HotkeyBox.Describe(s.Hotkey) + (s.StopOnRelease && s.Hotkey != 0 ? " (hold)" : "") + (s.HotkeyFailed ? " (in use)" : ""), s.TriggerText() + (s.Holdable ? " (hold)" : "") + (s.Delay > 0 && s.HasTrigger ? " after " + s.Delay.ToString("0.#") + " s" : ""), s.Volume + "%", missing ? "File missing" : "" });
                it.Tag = s; it.ToolTipText = s.HotkeyFailed ? "Another program already uses this hotkey" : string.Join("\n", s.Files.ConvertAll(delegate(SoundFile f) { return f.Path; }).ToArray());
                if (missing || s.HotkeyFailed) it.ForeColor = Color.Firebrick;
                if (keep.Contains(s)) it.Selected = true;
                list.Items.Add(it);
            }
            list.EndUpdate(); SizeColumns(); Buttons(); MarkPlaying();
        }
        void MarkPlaying()
        {
            foreach (ListViewItem it in list.Items)
            {
                string t = player.IsPlaying((SoundItem)it.Tag) ? "Playing" : ((SoundItem)it.Tag).AnyMissing() ? "File missing" : "";
                if (it.SubItems[5].Text != t) it.SubItems[5].Text = t;
            }
        }

        void AddDialog() { using (var d = new OpenFileDialog { Filter = Audio, Multiselect = true, Title = "Add sounds" }) if (d.ShowDialog(this) == DialogResult.OK) AddFiles(d.FileNames); }
        void AddFiles(string[] files)
        {
            var added = new List<SoundItem>();
            foreach (var f in files) if (File.Exists(f)) { var i = new SoundItem { Name = Path.GetFileNameWithoutExtension(f) }; i.Files.Add(new SoundFile { Path = f }); added.Add(i); }
            if (added.Count == 0) return;
            if (added.Count > 1)
            {
                var r = MessageBox.Show(this, "Put these " + added.Count + " sounds in one group that shares a trigger?\n\nYes: one group\nNo: separate sounds", Text, MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
                if (r == DialogResult.Cancel) return;
                if (r == DialogResult.Yes) added = new List<SoundItem> { Merge(added) };
            }
            set.Sounds.AddRange(added); Save(); player.Preload(added); RefreshList();
            list.SelectedItems.Clear(); list.Items[list.Items.Count - 1].Selected = true;
            if (added.Count == 1) EditSelected();
        }
        // The first entry with a trigger or hotkey supplies the settings; each sound keeps its loudness.
        internal static SoundItem Merge(List<SoundItem> items)
        {
            var b = (items.Find(delegate(SoundItem s) { return s.HasTrigger || s.Hotkey != 0; }) ?? items[0]).Clone();
            b.Name = items.Count > 1 && items.TrueForAll(delegate(SoundItem s) { return s.Files.Count == 1; }) ? items[0].Name + " group" : b.Name;
            b.Files.Clear(); b.LastPlayed = "";
            foreach (var s in items) foreach (var f in s.Files)
                b.Files.Add(new SoundFile { Path = f.Path, Volume = Math.Min(200, f.Volume * s.Volume / 100) });
            b.Volume = 100;
            return b;
        }
        void GroupOrSplit()
        {
            var sel = AllSelected(); if (sel.Count == 0) return;
            int at = set.Sounds.IndexOf(sel[0]);
            List<SoundItem> made;
            if (sel.Count > 1)
            {
                var m = Merge(sel);
                bool loses = sel.Exists(delegate(SoundItem s) { return (s.HasTrigger && s.TriggerText() != m.TriggerText()) || (s.Hotkey != 0 && s.Hotkey != m.Hotkey); });
                if (loses && MessageBox.Show(this, "These sounds have different triggers or hotkeys. The group will only keep:\n\n" + (m.Hotkey == 0 ? "" : HotkeyBox.Describe(m.Hotkey) + "\n") + m.TriggerText(), Text, MessageBoxButtons.OKCancel) != DialogResult.OK) return;
                made = new List<SoundItem> { m };
            }
            else
            {
                if (sel[0].Files.Count < 2) return;
                made = Split(sel[0]);
            }
            foreach (var s in sel) set.Sounds.Remove(s);
            set.Sounds.InsertRange(at, made); Save(); ApplyHotkeys();
            list.SelectedItems.Clear(); foreach (ListViewItem i in list.Items) if (made.Contains((SoundItem)i.Tag)) i.Selected = true;
            if (made.Count == 1) EditSelected();
        }
        // Each copy goes right below its original. It gets no hotkey, because a key can only belong to one entry.
        internal static List<SoundItem> Duplicate(List<SoundItem> all, List<SoundItem> which)
        {
            var made = new List<SoundItem>();
            foreach (var s in which)
            {
                var c = s.Clone(); c.Hotkey = 0; c.LastPlayed = "";
                string root = System.Text.RegularExpressions.Regex.Replace(s.Name, @" \(\d+\)$", ""); int n = 2;
                while (all.Exists(delegate(SoundItem x) { return x.Name == root + " (" + n + ")"; })) n++;
                c.Name = root + " (" + n + ")";
                all.Insert(all.IndexOf(s) + 1, c); made.Add(c);
            }
            return made;
        }
        void DuplicateSelected()
        {
            var sel = AllSelected(); if (sel.Count == 0) return;
            var made = Duplicate(set.Sounds, sel); Save(); RefreshList();
            list.SelectedItems.Clear(); foreach (ListViewItem i in list.Items) if (made.Contains((SoundItem)i.Tag)) { i.Selected = true; i.Focused = true; i.EnsureVisible(); }
        }
        // The first sound keeps the hotkey and trigger.
        internal static List<SoundItem> Split(SoundItem g)
        {
            var l = new List<SoundItem>();
            foreach (var f in g.Files)
            {
                var s = g.Clone(); s.Files.Clear(); s.LastPlayed = ""; s.Files.Add(new SoundFile { Path = f.Path }); s.Volume = Math.Min(200, f.Volume * g.Volume / 100);
                s.Name = Path.GetFileNameWithoutExtension(f.Path);
                if (l.Count > 0) { s.Hotkey = 0; s.Triggers.Clear(); }
                l.Add(s);
            }
            return l;
        }

        void EditSelected()
        {
            var s = Selected(); if (s == null || list.SelectedItems.Count > 1) return;
            hot.Clear();                                       // so an assigned key can be typed into the box
            using (var f = new EditForm(s.Clone(), player, osc, Audio))
                if (f.ShowDialog(this) == DialogResult.OK)
                {
                    player.Stop(s); int i = set.Sounds.IndexOf(s); set.Sounds[i] = f.Item; Save(); player.Preload(new[] { f.Item });
                    RefreshList(); list.Items[i].Selected = true;
                }
            ApplyHotkeys();
        }
        void BindInVr()
        {
            if (set.Sounds.Count == 0) { ShowMessage("Add some sounds first."); return; }
            Bind(set.Sounds, AllSelected());
        }
        void Bind(List<SoundItem> all, List<SoundItem> chosen)
        {
            binding = true;                                    // avatar triggers stay silent while learning
            try { using (var f = new BindForm(all, chosen, osc, player, delegate { Save(); RefreshList(); }, set.BindDelay, delegate(int s) { if (s != set.BindDelay) { set.BindDelay = s; Save(); } })) f.ShowDialog(this); }
            finally { binding = false; }
        }
        void RemoveTriggers()
        {
            var sel = AllSelected().FindAll(delegate(SoundItem s) { return s.HasTrigger; }); if (sel.Count == 0) return;
            var lines = new List<string>();
            foreach (var s in sel) foreach (var x in s.Triggers) lines.Add((sel.Count > 1 ? s.Name + ": " : "") + x.Text());
            int more = lines.Count - 12; if (more > 0) { lines.RemoveRange(12, more); lines.Add("and " + more + " more"); }
            string what = sel.Count == 1 ? "\"" + sel[0].Name + "\"" : sel.Count + " entries";
            if (MessageBox.Show(this, "Remove all VRChat triggers from " + what + "?\n\n" + string.Join("\n", lines.ToArray()) + "\n\nThis can't be undone. Hotkeys and other settings are kept.", Text, MessageBoxButtons.OKCancel, MessageBoxIcon.Warning) != DialogResult.OK) return;
            foreach (var s in sel)
            {
                bool playing; s.Triggers = new List<Trigger>();        // a new list, because the OSC thread may be reading the old one
                lock (s.Running) { playing = s.Running.Exists(delegate(Trigger x) { return x != SoundItem.ByHotkey; }); s.Running.RemoveAll(delegate(Trigger x) { return x != SoundItem.ByHotkey; }); }
                if (playing) player.Stop(s);                           // nothing is left that would end it
            }
            Save(); RefreshList();
        }
        void RemoveSelected()
        {
            var sel = AllSelected(); if (sel.Count == 0) return;
            string what = sel.Count == 1 ? "\"" + sel[0].Name + "\"" : sel.Count + " entries";
            if (MessageBox.Show(this, "Remove " + what + " from the soundboard?\nThe audio files themselves are not deleted.", Text, MessageBoxButtons.OKCancel) != DialogResult.OK) return;
            foreach (var s in sel) set.Sounds.Remove(s); Save(); ApplyHotkeys();
        }

        // Only runs while a hotkey that stops its sound on release is held down.
        readonly System.Windows.Forms.Timer keyTimer = new System.Windows.Forms.Timer { Interval = 15 }; readonly List<KeyValuePair<SoundItem, int>> held = new List<KeyValuePair<SoundItem, int>>();
        void HotkeyPressed(SoundItem s)
        {
            Started(s, SoundItem.ByHotkey);
            player.Trigger(s, "hotkey");
            if (!s.StopOnRelease) return;
            held.RemoveAll(delegate(KeyValuePair<SoundItem, int> h) { return h.Key == s; });
            held.Add(new KeyValuePair<SoundItem, int>(s, s.Hotkey)); keyTimer.Start();
        }
        void CheckHeld()
        {
            for (int i = held.Count - 1; i >= 0; i--)
            {
                var h = held[i]; if (HotkeyWindow.Down(h.Value)) continue;
                held.RemoveAt(i); Ended(h.Key, SoundItem.ByHotkey);
            }
            if (held.Count == 0) keyTimer.Stop();
        }
        // The sound follows whatever started it. Only sounds playing on top of each other can have several.
        void Started(SoundItem s, Trigger by)
        {
            lock (s.Running)
            {
                if (s.WhenPlaying != Again.Overlap || (s.Pending == 0 && !player.IsPlaying(s))) s.Running.Clear();
                if (!s.Running.Contains(by)) s.Running.Add(by);
            }
        }
        void Ended(SoundItem s, Trigger by)
        {
            lock (s.Running) if (s.Running.Remove(by) && s.Running.Count == 0 && (by == SoundItem.ByHotkey ? s.StopOnRelease : s.StopWhenOff)) player.Stop(s);
        }
        void ApplyHotkeys()
        {
            hot.Clear(); var next = set.NextProfile;           // first, so it works the same in every profile
            if (next.Hotkey != 0 && !hot.Add(next.Hotkey, NextProfile)) ShowMessage("The next-profile hotkey is already in use.");
            foreach (var s in set.Sounds) { var item = s; s.HotkeyFailed = s.Hotkey != 0 && !hot.Add(s.Hotkey, delegate { HotkeyPressed(item); }); }
            if (set.StopHotkey != 0 && !hot.Add(set.StopHotkey, delegate { player.StopAll(); })) ShowMessage("The stop-all hotkey is already in use.");
            RefreshList();
        }

        // ---------- VRChat ----------
        void SetPort(int p) { set.FixedOscPort = p; Save(); StartOsc(); UpdateStatus(); }
        void StartOsc()
        {
            if (osc != null) osc.Dispose();
            osc = new OscReceiver(); oscError = null;
            osc.ParamChanged += OnParam;
            osc.AvatarKnown += delegate(string id) { Post(delegate { OnAvatar(id); }); };
            osc.AvatarChanged += delegate { foreach (var s in active) lock (s.Running) { if (s.Running.Contains(SoundItem.ByHotkey)) continue; s.Running.Clear(); if (s.Holdable) player.Stop(s); } };
            try { osc.Start(set.FixedOscPort); } catch (Exception ex) { oscError = ex.Message; Log.Write("OSC: " + ex.Message); }
        }
        void OnParam(string name, bool had, double old, double now)
        {
            foreach (var s in active) foreach (var x in s.Triggers)
                if (x.Finishes(name, had, old, now)) Ended(s, x);
            if (binding) return;
            var next = set.NextProfile;
            if ((DateTime.UtcNow - next.LastTrigger).TotalSeconds >= next.Cooldown && next.Triggers.Exists(delegate(Trigger x) { return x.Fires(name, had, old, now, osc.Get); })) { next.LastTrigger = DateTime.UtcNow; Post(NextProfile); }
            foreach (var s in active)
            {
                var hit = s.Triggers.Find(delegate(Trigger x) { return x.Fires(name, had, old, now, osc.Get); });
                if (hit == null) continue;
                var t = DateTime.UtcNow;
                if ((t - s.LastTrigger).TotalSeconds < s.Cooldown) continue;
                s.LastTrigger = t;
                Started(s, hit);
                player.TriggerLater(s, "avatar: " + name, s.Delay);
            }
        }
        void UpdateStatus()
        {
            TrySwitch();
            if (avatarId != "" && avatarName == null && (avatarName = Avatars.NameOf(avatarId)) != null) ShowProfiles();
            if (procTick++ % 5 == 0) { var p = Process.GetProcessesByName("VRChat"); vrcRunning = p.Length > 0; foreach (var x in p) x.Dispose(); }
            bool got = osc != null && osc.LastPacket != DateTime.MinValue;
            double age = got ? (DateTime.UtcNow - osc.LastPacket).TotalSeconds : 1e9;
            if (oscError != null) { vrc.Text = oscError; vrc.ForeColor = Color.Firebrick; }
            else if (age < 60 || (got && vrcRunning)) { vrc.Text = "VRChat: connected"; vrc.ForeColor = Color.ForestGreen; }
            else if (vrcRunning) { vrc.Text = "VRChat: running, no avatar data yet. Turn on OSC in the Action Menu."; vrc.ForeColor = Color.DarkGoldenrod; }
            else { vrc.Text = "VRChat: not running"; vrc.ForeColor = SystemColors.GrayText; }
            if (msg.Text != "" && DateTime.UtcNow > msgUntil) msg.Text = "";
        }
        void ShowMessage(string m) { msg.Text = m; msg.ToolTipText = m; msgUntil = DateTime.UtcNow.AddSeconds(12); }

        // ---------- misc ----------
        void Save() { if (loading) return; try { set.Save(); } catch (Exception ex) { ShowMessage("Settings not saved: " + ex.Message); } }
        static bool StartupOn() { using (var k = Registry.CurrentUser.OpenSubKey(RunKey)) return k != null && k.GetValue(RunName) != null; }
        static void ToggleStartup()
        {
            using (var k = Registry.CurrentUser.CreateSubKey(RunKey))
                if (k.GetValue(RunName) != null) k.DeleteValue(RunName); else k.SetValue(RunName, "\"" + Application.ExecutablePath + "\" --minimized");
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (e.CloseReason == CloseReason.UserClosing && !exiting)
            {
                e.Cancel = true; Hide(); ApplyHotkeys();
                if (!toldTray) { toldTray = true; tray.ShowBalloonTip(4000, "VRC Soundboard is still running", "Hotkeys and avatar triggers keep working. Right-click this icon to exit.", ToolTipIcon.None); }
                return;
            }
            timer.Stop(); player.StopAll(); hot.Clear(); Save();
            if (osc != null) osc.Dispose();
            tray.Visible = false; tray.Dispose();
            base.OnFormClosing(e);
        }
    }
}
