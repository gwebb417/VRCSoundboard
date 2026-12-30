using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace VRCSoundboard
{
    class EditForm : Form
    {
        public readonly SoundItem Item;
        readonly Player player; readonly OscReceiver osc;
        readonly TextBox name = new TextBox(), param = new TextBox();
        readonly TrackBar vol = new TrackBar(); readonly Label volText = new Label { AutoSize = true, Anchor = AnchorStyles.Left };
        readonly ListView files = new ListView(); readonly TrackBar fileVol = new TrackBar(); readonly Label fileVolText = new Label { AutoSize = true, Anchor = AnchorStyles.Left };
        readonly ComboBox order = new ComboBox(); Button del, up, down; readonly string filter; readonly bool onlyTriggers; bool busy;
        readonly ComboBox again = new ComboBox(), when = new ComboBox();
        readonly NumericUpDown value = new NumericUpDown(), cool = new NumericUpDown(), delay = new NumericUpDown();
        readonly HotkeyBox key = new HotkeyBox();
        readonly CheckBox release = new CheckBox { Text = "Stop the sound when the hotkey is released", AutoSize = true };
        readonly CheckBox hold = new CheckBox { Text = "Stop the sound when its trigger is no longer true", AutoSize = true };

        [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)] static extern IntPtr SendMessage(IntPtr h, int m, IntPtr w, string l);
        readonly TextBox also = new TextBox(); readonly ComboBox alsoWhen = new ComboBox(); readonly NumericUpDown alsoValue = new NumericUpDown();
        readonly ListView trigs = new ListView(); Button delTrig; bool loadingTrig;

        public EditForm(SoundItem item, Player p, OscReceiver o, string audioFilter)
        {
            filter = audioFilter; onlyTriggers = audioFilter == null;
            Item = item; player = p; osc = o;
            Text = "Edit sound"; Font = new Font("Segoe UI", 9f); AutoScaleDimensions = new SizeF(96, 96); AutoScaleMode = AutoScaleMode.Dpi;
            FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = false; ShowInTaskbar = false; StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(560, 892);
            var t = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, Padding = new Padding(10) };
            t.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize)); t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); t.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            foreach (Control c in new Control[] { also, alsoWhen, name, files, trigs, fileVol, order, param, vol, again, when, key }) c.Dock = DockStyle.Fill;
            alsoWhen.DropDownStyle = order.DropDownStyle = again.DropDownStyle = when.DropDownStyle = ComboBoxStyle.DropDownList;
            again.Items.AddRange(new object[] { "Stop it and start again (next sound in a group)", "Play on top of it", "Just stop it" });
            when.Items.AddRange(new object[] { "Turns on", "Turns off", "Becomes equal to", "Rises above", "Falls below", "Changes at all" });
            alsoWhen.Items.AddRange(new object[] { "Is on", "Is off", "Is equal to", "Is above", "Is below" }); alsoWhen.SelectedIndex = 0;
            alsoValue.DecimalPlaces = 2; alsoValue.Minimum = -10000; alsoValue.Maximum = 10000; alsoValue.Increment = 0.1m; alsoValue.Width = 80;
            also.HandleCreated += delegate { SendMessage(also.Handle, 0x1501, (IntPtr)1, "Optional: a second action that must also be true"); };
            vol.Maximum = 200; vol.TickStyle = TickStyle.None; vol.AutoSize = false; vol.Height = 26; vol.LargeChange = 10;
            value.DecimalPlaces = 2; value.Minimum = -10000; value.Maximum = 10000; value.Increment = 0.1m; value.Width = 80;
            cool.DecimalPlaces = 1; cool.Maximum = 3600; cool.Increment = 0.5m; cool.Width = 80; delay.DecimalPlaces = 1; delay.Maximum = 3600; delay.Increment = 0.1m; delay.Width = 80;

            name.Text = item.Name; vol.Value = Math.Max(0, Math.Min(200, item.Volume)); volText.Text = vol.Value + "%";
            again.SelectedIndex = (int)item.WhenPlaying; cool.Value = (decimal)item.Cooldown; delay.Value = (decimal)item.Delay; key.Hotkey = item.Hotkey;
            vol.ValueChanged += delegate { volText.Text = vol.Value + "%"; Item.Volume = vol.Value; };

            order.Items.AddRange(new object[] { "Shuffle (all play once before any repeats)", "In order, from the top" }); order.SelectedIndex = (int)item.Order;
            fileVol.Maximum = 200; fileVol.TickStyle = TickStyle.None; fileVol.AutoSize = false; fileVol.Height = 26; fileVol.LargeChange = 10;
            fileVol.ValueChanged += delegate { if (busy) return; foreach (var f in Picked()) f.Volume = fileVol.Value; ShowFiles(); };
            files.View = View.Details; files.FullRowSelect = true; files.HideSelection = false; files.Height = 130; files.AllowDrop = true; files.ShowItemToolTips = true;
            files.Columns.Add("Sound", 300); files.Columns.Add("Volume", 60);
            files.Resize += delegate { files.Columns[0].Width = Math.Max(80, files.ClientSize.Width - files.Columns[1].Width - 4); };
            files.SelectedIndexChanged += delegate { FileButtons(); };
            files.KeyDown += delegate(object s, KeyEventArgs e) { if (e.KeyCode == Keys.Delete) RemoveFiles(); };
            files.DragEnter += delegate(object s, DragEventArgs e) { if (e.Data.GetDataPresent(DataFormats.FileDrop)) e.Effect = DragDropEffects.Copy; };
            files.DragDrop += delegate(object s, DragEventArgs e) { AddFiles((string[])e.Data.GetData(DataFormats.FileDrop)); };
            var fb = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false, Margin = Padding.Empty };
            fb.Controls.Add(B("Add...", delegate { using (var d = new OpenFileDialog { Filter = filter, Multiselect = true }) if (d.ShowDialog(this) == DialogResult.OK) AddFiles(d.FileNames); }));
            fb.Controls.Add(del = B("Remove", delegate { RemoveFiles(); })); fb.Controls.Add(up = B("Up", delegate { MoveFile(-1); })); fb.Controls.Add(down = B("Down", delegate { MoveFile(1); }));

            int r = 0;
            Row(t, r++, "Name", name, null);
            Row(t, r++, "Sounds", files, fb);
            Row(t, r++, "Selected sound", fileVol, fileVolText);
            Row(t, r++, "Play order", order, null);
            Row(t, r++, "Overall volume", vol, volText);
            Row(t, r++, "If already playing", again, B("Test", delegate { if (Store(false)) { var l = Picked(); player.Trigger(Item, "test", l.Count > 0 ? l[0] : Item.Files[0]); } }));
            int soundRows = r; Head(t, r++, "Hotkey");
            Row(t, r++, "Key", key, B("Clear", delegate { key.Hotkey = 0; Values(); }));
            release.Checked = item.StopOnRelease; Row(t, r++, "", release, null);
            Note(t, r++, "Click the box and press a key. The key stops working in other programs, so use a combination such as Ctrl+Alt+1.");
            Head(t, r++, "Avatar actions in VRChat");
            trigs.View = View.Details; trigs.HeaderStyle = ColumnHeaderStyle.None; trigs.FullRowSelect = true; trigs.HideSelection = false; trigs.MultiSelect = false; trigs.Height = 66;
            trigs.Columns.Add("", 330); trigs.Resize += delegate { trigs.Columns[0].Width = Math.Max(80, trigs.ClientSize.Width - 4); };
            var tb = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false, Margin = Padding.Empty };
            tb.Controls.Add(B("Add", delegate { AddTrig(new Trigger()); param.Focus(); })); tb.Controls.Add(delTrig = B("Remove", delegate { RemoveTrig(); }));
            Row(t, r++, "Any of these", trigs, tb);
            Row(t, r++, "Parameter", param, B("Pick...", delegate { Pick(param, when, value); }));
            Row(t, r++, "Play when it", Pair(when, value), null);
            Row(t, r++, "Only while", also, B("Pick...", delegate { Pick(also, alsoWhen, alsoValue); }));
            Row(t, r++, "", Pair(alsoWhen, alsoValue), null);
            hold.Checked = item.StopWhenOff; Row(t, r++, "", hold, null);
            Row(t, r++, "Delay before playing", Seconds(delay), null);
            Row(t, r++, "Ignore repeats for", Seconds(cool), null);
            if (onlyTriggers)
            {
                Text = "Switch to the avatar's next profile"; ClientSize = new Size(560, 520);
                foreach (Control c in t.Controls)
                {
                    int at = t.GetRow(c); if (at < soundRows || c == release || c == hold || c == delay.Parent || c.Text == "Delay before playing") c.Visible = false;
                    if (c.Text == "Play when it") c.Text = "Switch when it";
                }
            }
            t.Controls.Add(new Label { AutoSize = true }, 0, r++);      // takes the spare height, so the rows above keep theirs
            foreach (var x in item.Triggers) AddRow(x);
            if (trigs.Items.Count == 0) AddTrig(new Trigger()); else trigs.Items[0].Selected = true;
            trigs.SelectedIndexChanged += delegate { LoadTrig(); };
            param.TextChanged += delegate { SaveTrig(); }; when.SelectedIndexChanged += delegate { SaveTrig(); }; value.ValueChanged += delegate { SaveTrig(); };
            also.TextChanged += delegate { SaveTrig(); }; alsoWhen.SelectedIndexChanged += delegate { SaveTrig(); }; alsoValue.ValueChanged += delegate { SaveTrig(); };
            key.HotkeyChanged += delegate { Values(); };
            LoadTrig();
            ShowFiles(); if (files.Items.Count > 0) files.Items[0].Selected = true; FileButtons();

            var ok = B("Save", delegate { if (Store(true)) DialogResult = DialogResult.OK; }); var cancel = B("Cancel", null); cancel.DialogResult = DialogResult.Cancel;
            var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Padding = new Padding(7) };
            bar.Controls.Add(cancel); bar.Controls.Add(ok); AcceptButton = ok; CancelButton = cancel;
            Controls.Add(t); Controls.Add(bar);
        }

        List<SoundFile> Picked() { var l = new List<SoundFile>(); foreach (ListViewItem i in files.SelectedItems) l.Add((SoundFile)i.Tag); return l; }
        void ShowFiles()
        {
            var keep = Picked(); busy = true; files.BeginUpdate();
            if (files.Items.Count != Item.Files.Count) { files.Items.Clear(); foreach (var f in Item.Files) files.Items.Add(new ListViewItem(new[] { "", "" })); }
            for (int i = 0; i < Item.Files.Count; i++)
            {
                var f = Item.Files[i]; var it = files.Items[i]; bool gone = !File.Exists(f.Path);
                it.Tag = f; it.Text = Path.GetFileNameWithoutExtension(f.Path) + (gone ? " (missing)" : ""); it.SubItems[1].Text = f.Volume + "%"; it.ToolTipText = f.Path;
                it.ForeColor = gone ? Color.Firebrick : SystemColors.WindowText; it.Selected = keep.Contains(f);
            }
            files.EndUpdate(); busy = false; FileButtons();
        }
        void FileButtons()
        {
            if (busy) return;
            var l = Picked(); busy = true;
            del.Enabled = fileVol.Enabled = l.Count > 0; up.Enabled = down.Enabled = l.Count == 1; order.Enabled = Item.Files.Count > 1;
            fileVol.Value = l.Count > 0 ? Math.Max(0, Math.Min(200, l[0].Volume)) : 100; fileVolText.Text = l.Count > 0 ? fileVol.Value + "%" : ""; busy = false;
        }
        void AddFiles(string[] paths)
        {
            foreach (var p in paths) if (File.Exists(p) && !Item.Files.Exists(delegate(SoundFile f) { return string.Equals(f.Path, p, StringComparison.OrdinalIgnoreCase); })) Item.Files.Add(new SoundFile { Path = p });
            ShowFiles();
        }
        void RemoveFiles() { foreach (var f in Picked()) Item.Files.Remove(f); ShowFiles(); }
        void MoveFile(int by)
        {
            var l = Picked(); if (l.Count != 1) return;
            int i = Item.Files.IndexOf(l[0]), j = i + by; if (j < 0 || j >= Item.Files.Count) return;
            Item.Files[i] = Item.Files[j]; Item.Files[j] = l[0]; ShowFiles();
        }

        // ---------- triggers: the boxes below the list always show and change the selected one ----------
        Trigger Trig() { return trigs.SelectedItems.Count == 0 ? null : (Trigger)trigs.SelectedItems[0].Tag; }
        static string Describe(Trigger x) { return x.Parameter == "" ? "(none yet)" : x.Text(); }
        ListViewItem AddRow(Trigger x) { var i = new ListViewItem(Describe(x)) { Tag = x }; trigs.Items.Add(i); return i; }
        void AddTrig(Trigger x)
        {
            foreach (ListViewItem i in trigs.Items) if (((Trigger)i.Tag).Parameter == "") { i.Selected = true; return; }     // use the empty one first
            Item.Triggers.Add(x); var n = AddRow(x); n.Selected = true; n.EnsureVisible();
        }
        void RemoveTrig()
        {
            var x = Trig(); if (x == null) return;
            int at = trigs.SelectedIndices[0]; Item.Triggers.Remove(x); trigs.Items.RemoveAt(at);
            if (trigs.Items.Count == 0) AddTrig(new Trigger()); else trigs.Items[Math.Min(at, trigs.Items.Count - 1)].Selected = true;
        }
        void LoadTrig()
        {
            var x = Trig(); loadingTrig = true;
            also.Enabled = param.Enabled = when.Enabled = value.Enabled = delTrig.Enabled = x != null;
            if (x != null) { param.Text = x.Parameter; when.SelectedIndex = (int)x.When; value.Value = Math.Max(value.Minimum, Math.Min(value.Maximum, (decimal)x.Value)); }
            var y = x == null ? null : x.Also; also.Text = y == null ? "" : y.Parameter; alsoWhen.SelectedIndex = y == null ? 0 : Math.Min(4, (int)y.When);
            alsoValue.Value = y == null ? 0 : Math.Max(alsoValue.Minimum, Math.Min(alsoValue.Maximum, (decimal)y.Value));
            loadingTrig = false; Values();
        }
        static string Clean(string p) { const string pre = "/avatar/parameters/"; p = p.Trim(); return p.StartsWith(pre) ? p.Substring(pre.Length) : p; }
        void SaveTrig()
        {
            var x = Trig(); if (loadingTrig || x == null) return;
            string a = Clean(also.Text); x.Also = a == "" ? null : new Trigger { Parameter = a, When = (Condition)alsoWhen.SelectedIndex, Value = (double)alsoValue.Value };
            x.Parameter = Clean(param.Text); x.When = (Condition)when.SelectedIndex; x.Value = (double)value.Value;
            trigs.SelectedItems[0].Text = Describe(x); Values();
        }
        void Values()
        {
            value.Visible = when.SelectedIndex >= 2 && when.SelectedIndex <= 4;
            alsoWhen.Enabled = alsoValue.Enabled = Trig() != null && also.Text.Trim() != ""; alsoValue.Visible = alsoWhen.SelectedIndex >= 2;
            release.Enabled = key.Hotkey != 0;
            hold.Enabled = Item.Triggers.Exists(delegate(Trigger x) { return x.When != Condition.Changes || x.Also != null; });
        }

        bool Store(bool full)
        {
            if (Item.Files.Count == 0 && !onlyTriggers) { MessageBox.Show(this, "Add at least one sound.", Text); return false; }
            Item.Order = (PlayOrder)order.SelectedIndex; Item.Volume = vol.Value; Item.WhenPlaying = (Again)again.SelectedIndex;
            if (full)
            {
                if (!onlyTriggers) Item.Name = name.Text.Trim() == "" ? Path.GetFileNameWithoutExtension(Item.Files[0].Path) : name.Text.Trim();
                Item.Hotkey = key.Hotkey;
                var seen = new HashSet<string>(); Item.Triggers.RemoveAll(delegate(Trigger x) { return x.Parameter == "" || !seen.Add(x.Text()); });
                Item.StopWhenOff = hold.Checked; Item.StopOnRelease = release.Checked; Item.Cooldown = (double)cool.Value; Item.Delay = (double)delay.Value;
            }
            return true;
        }

        void Pick(TextBox param, ComboBox when, NumericUpDown value)
        {
            using (var f = new PickForm(osc))
                if (f.ShowDialog(this) == DialogResult.OK)
                {
                    if (Trig() == null) AddTrig(new Trigger());
                    param.Text = f.Chosen.Name;
                    if (f.Chosen.Type == 'b') when.SelectedIndex = 0;
                    else if (f.Chosen.Type == 'i') { when.SelectedIndex = 2; value.Value = Math.Max(value.Minimum, Math.Min(value.Maximum, (decimal)f.Chosen.Value)); }
                    else { when.SelectedIndex = 3; value.Value = 0.5m; }
                }
        }

        static Control Pair(ComboBox c, NumericUpDown n)
        {
            var w = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, Dock = DockStyle.Fill, Margin = Padding.Empty };
            w.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); w.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize)); w.Controls.Add(c, 0, 0); w.Controls.Add(n, 1, 0); return w;
        }
        static Control Seconds(NumericUpDown n) { var f = new FlowLayoutPanel { AutoSize = true, Margin = Padding.Empty }; f.Controls.Add(n); f.Controls.Add(new Label { Text = "seconds", AutoSize = true, Margin = new Padding(3, 6, 3, 0) }); return f; }
        static Button B(string s, EventHandler h) { var b = new Button { Text = s, AutoSize = true }; if (h != null) b.Click += h; return b; }
        static void Row(TableLayoutPanel t, int r, string label, Control a, Control b)
        {
            t.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 6, 8, 6) }, 0, r);
            t.Controls.Add(a, 1, r); if (b != null) t.Controls.Add(b, 2, r); else t.SetColumnSpan(a, 2);
        }
        void Head(TableLayoutPanel t, int r, string s) { var l = new Label { Text = s, AutoSize = true, Font = new Font(Font, FontStyle.Bold), Margin = new Padding(3, 12, 3, 4) }; t.Controls.Add(l, 0, r); t.SetColumnSpan(l, 3); }
        static void Note(TableLayoutPanel t, int r, string s) { var l = new Label { Text = s, AutoSize = true, MaximumSize = new Size(500, 0), ForeColor = SystemColors.GrayText, Margin = new Padding(3, 2, 3, 4) }; t.Controls.Add(l, 0, r); t.SetColumnSpan(l, 3); }
    }

    // Live list of avatar parameters; the one the user just changed appears at the top.
    class PickForm : Form
    {
        public Param Chosen;
        readonly OscReceiver osc; readonly DateTime opened = DateTime.UtcNow;
        readonly ListView list = new ListView(); readonly TextBox filter = new TextBox { Width = 200 };
        readonly CheckBox hide = new CheckBox { Text = "Hide movement and face tracking", Checked = true, AutoSize = true, Margin = new Padding(12, 5, 3, 3) };
        readonly Timer timer = new Timer { Interval = 300 }; readonly Button ok;
        static readonly HashSet<string> Noise = new HashSet<string> { "VelocityX", "VelocityY", "VelocityZ", "VelocityMagnitude", "AngularY", "Upright", "Viseme", "Voice", "GestureLeftWeight", "GestureRightWeight" };

        public static bool IsNoise(string n) { return Noise.Contains(n) || n.StartsWith("v2/") || n.Contains("/v2/") || n.StartsWith("FT/"); }

        public PickForm(OscReceiver o)
        {
            osc = o; Text = "Pick an avatar action"; Font = new Font("Segoe UI", 9f); AutoScaleDimensions = new SizeF(96, 96); AutoScaleMode = AutoScaleMode.Dpi;
            ClientSize = new Size(580, 420); StartPosition = FormStartPosition.CenterParent; ShowInTaskbar = false; MinimizeBox = false;
            var top = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(8, 8, 8, 4) };
            var help = new Label { AutoSize = true, MaximumSize = new Size(550, 0), Margin = new Padding(3, 0, 3, 8), Text = "Do the action on your avatar in VRChat now. It appears at the top of this list in bold; select it. If the list stays empty, turn on OSC in VRChat: Action Menu > Options > OSC > Enabled." };
            top.Controls.Add(help); top.SetFlowBreak(help, true);
            top.Controls.Add(new Label { Text = "Search", AutoSize = true, Margin = new Padding(3, 6, 3, 0) }); top.Controls.Add(filter); top.Controls.Add(hide);
            list.Dock = DockStyle.Fill; list.View = View.Details; list.FullRowSelect = true; list.MultiSelect = false; list.HideSelection = false;
            list.Columns.Add("Parameter", 340); list.Columns.Add("Type", 90); list.Columns.Add("Value now", 100);
            ok = new Button { Text = "Use this", AutoSize = true, Enabled = false }; var cancel = new Button { Text = "Cancel", AutoSize = true, DialogResult = DialogResult.Cancel };
            ok.Click += delegate { Accept(); }; list.DoubleClick += delegate { Accept(); };
            list.SelectedIndexChanged += delegate { ok.Enabled = list.SelectedItems.Count > 0; };
            var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Padding = new Padding(7) };
            bar.Controls.Add(cancel); bar.Controls.Add(ok); AcceptButton = ok; CancelButton = cancel;
            Controls.Add(list); Controls.Add(top); Controls.Add(bar);
            typeof(Control).GetProperty("DoubleBuffered", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).SetValue(list, true, null);
            timer.Tick += delegate { Reload(); }; timer.Start(); Reload();
            filter.TextChanged += delegate { Reload(); }; hide.CheckedChanged += delegate { Reload(); };
            FormClosed += delegate { timer.Dispose(); };
        }

        void Accept() { if (list.SelectedItems.Count == 0) return; Chosen = (Param)list.SelectedItems[0].Tag; DialogResult = DialogResult.OK; }

        void Reload()
        {
            var l = osc.Snapshot();
            l.RemoveAll(delegate(Param p)
            {
                if (filter.Text != "" && p.Name.IndexOf(filter.Text, StringComparison.OrdinalIgnoreCase) < 0) return true;
                return hide.Checked && IsNoise(p.Name);
            });
            l.Sort(delegate(Param a, Param b)
            {
                bool na = a.Changed > opened, nb = b.Changed > opened;
                if (na != nb) return na ? -1 : 1;
                if (na) return b.Changed.CompareTo(a.Changed);
                return string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
            });
            // Update rows in place, and keep the selected one, so the list does not jump while clicking.
            string sel = list.SelectedItems.Count > 0 ? ((Param)list.SelectedItems[0].Tag).Name : null;
            list.BeginUpdate();
            while (list.Items.Count > l.Count) list.Items.RemoveAt(list.Items.Count - 1);
            while (list.Items.Count < l.Count) list.Items.Add(new ListViewItem(new[] { "", "", "" }));
            for (int i = 0; i < l.Count; i++)
            {
                var it = list.Items[i]; var p = l[i];
                it.Tag = p;
                if (it.Text != p.Name) it.Text = p.Name;
                if (it.SubItems[1].Text != p.TypeText) it.SubItems[1].Text = p.TypeText;
                if (it.SubItems[2].Text != p.ValueText) it.SubItems[2].Text = p.ValueText;
                bool bold = p.Changed > opened; if (it.Font.Bold != bold) it.Font = bold ? new Font(list.Font, FontStyle.Bold) : list.Font;
                bool s = p.Name == sel; if (it.Selected != s) it.Selected = s;
            }
            list.EndUpdate();
            ok.Enabled = list.SelectedItems.Count > 0;
        }
    }
}
