using System;
using System.Collections.Generic;
using System.Drawing;
using System.Threading;
using System.Windows.Forms;

namespace VRCSoundboard
{
    // Voice-guided binding. Learns which parameters change during normal movement, then for each sound
    // waits for a parameter that changes on two separate occasions while the user repeats the action.
    enum BindKind { Action, Movement, Gesture }

    class BindSession
    {
        public Action<SoundItem, string> Status;                       // null item = general status
        public Action<SoundItem, string, Condition, double> Bound;
        public Action Finished;
        public BindKind Kind;
        public int DelaySeconds = 30, LearnSeconds = 10, TimeoutSeconds = 45;
        const double Gap = 0.8, Settle = 0.7;                          // seconds

        // One possible trigger. A number has one entry per value, so two emotes (both VRCEmote) are never mixed up.
        class Seen { public string Name; public char Type; public double Value, Max; public int Episodes; public DateTime First, Last; }
        static readonly HashSet<string> BuiltIn = new HashSet<string> { "GestureLeft", "GestureRight", "Grounded", "Seated", "InStation", "AFK", "TrackingType", "VRMode", "MuteSelf", "Earmuffs", "IsOnFriendsList", "AvatarVersion",
            "ScaleModified", "ScaleFactor", "ScaleFactorInverse", "EyeHeightAsMeters", "EyeHeightAsPercent", "IsAnimatorEnabled", "PreviewMode" };
        readonly OscReceiver osc; readonly Player player; readonly List<SoundItem> items;
        readonly object gate = new object();
        readonly HashSet<string> noisy = new HashSet<string>(), used = new HashSet<string>();
        readonly Dictionary<string, Seen> seen = new Dictionary<string, Seen>();
        readonly Dictionary<string, double> rest = new Dictionary<string, double>();      // numbers: the value when nothing is being done
        readonly Dictionary<string, HashSet<double>> moved = new Dictionary<string, HashSet<double>>();
        bool learning, listening; volatile bool cancel;

        public BindSession(OscReceiver o, Player p, List<SoundItem> i) { osc = o; player = p; items = i; }
        public void Start()
        {
            var t = new Thread(Run) { IsBackground = true }; t.SetApartmentState(ApartmentState.MTA); t.Start();
        }
        public void Cancel() { cancel = true; }

        void OnParam(string name, bool had, double old, double now)
        {
            lock (gate)
            {
                char type = osc.TypeOf(name);
                if (learning) { Learn(name, type, had, old, now); return; }
                if (!listening) return;
                if (Kind != BindKind.Action) { Move(name, now); return; }
                double value = 0;
                if (type == 'i')
                {
                    double r; if (!rest.TryGetValue(name, out r)) rest[name] = r = name == Emote || !had ? 0 : old;
                    value = now != r ? now : old;                      // going back to rest belongs to the value it leaves
                    if (value == r) return;
                }
                var t = DateTime.UtcNow; Seen s; string key = KeyOf(name, type, value);
                if (!seen.TryGetValue(key, out s)) seen[key] = s = new Seen { Name = name, Type = type, Value = value, First = t };
                if (s.Episodes == 0 || (t - s.Last).TotalSeconds > Gap) s.Episodes++;
                s.Last = t; s.Max = Math.Max(s.Max, now);
            }
        }

        // Movements and gestures: each one counts when it is over, so its full size is known.
        class Act { public string Name; public Condition When; public double Value, Peak, Size; public int Rank, Need, Count; public bool On; public DateTime Since, Last; }
        readonly Dictionary<string, Act> acts = new Dictionary<string, Act>();
        double upright = 1, restLeft, restRight;

        void Move(string name, double now)
        {
            if (Kind == BindKind.Gesture)
            {
                if (name != "GestureLeft" && name != "GestureRight") return;
                double r = name == "GestureLeft" ? restLeft : restRight;
                for (int v = 0; v < 8; v++) if (v != r) Track(name, Condition.EqualTo, v, 0, 2, now == v ? 1 : 0, 1, 0, 0.2);
                return;
            }
            switch (name)
            {
                case "AFK": case "Seated": Track(name, Condition.TurnsOn, 0, 0, 1, now, 1, 0, 0); break;
                case "Grounded": Track(name, Condition.TurnsOff, 0, 1, 2, 1 - now, 1, 0, 0); break;
                case "Upright": Track(name, Condition.FallsBelow, 0, 2, 2, upright - now, 0.15, 0.08, 0); break;
                case "VelocityX": case "VelocityY": case "VelocityZ":
                    Track(name, Condition.RisesAbove, 0, 3, 2, now, 0.8, 0.3, 0.2); Track(name, Condition.FallsBelow, 0, 3, 2, -now, 0.8, 0.3, 0.2); break;
            }
        }
        void Track(string name, Condition c, double v, int rank, int need, double size, double enter, double leave, double least)
        {
            Act a; string key = name + c + v; var t = DateTime.UtcNow;
            if (!acts.TryGetValue(key, out a)) acts[key] = a = new Act { Name = name, When = c, Value = v, Rank = rank, Need = need };
            if (!a.On) { if (size >= enter) { a.On = true; a.Since = t; a.Peak = size; } return; }
            a.Peak = Math.Max(a.Peak, size);
            if (size > leave) return;
            a.On = false; if ((t - a.Since).TotalSeconds < least) return;
            a.Size = a.Count == 0 ? a.Peak : Math.Min(a.Size, a.Peak); a.Count++; a.Last = t;
        }
        // The limit goes partway to the smaller of the repeats, so doing it a little less still counts.
        Act BestAct()
        {
            Act best = null; bool ready = false;
            foreach (var a in acts.Values)
            {
                if (a.Count < a.Need) continue;
                if ((DateTime.UtcNow - a.Last).TotalSeconds > Settle) ready = true;
                if (best == null || a.Rank < best.Rank || (a.Rank == best.Rank && a.Size > best.Size)) best = a;
            }
            if (!ready) return null;
            if (best.Name == "Upright") best.Value = Math.Round(upright - best.Size / 2, 2);
            else if (best.Rank == 3) best.Value = Math.Round(best.Size * (best.When == Condition.RisesAbove ? 0.6 : -0.6), 1);
            return best;
        }
        static string Spoken(string n, Condition c, double v)
        {
            switch (n)
            {
                case "AFK": return "A F K";
                case "Seated": return "Sitting in a seat";
                case "Grounded": return "Leaving the ground";
                case "Upright": return "Getting lower";
                case "VelocityX": return c == Condition.RisesAbove ? "Moving right" : "Moving left";
                case "VelocityY": return c == Condition.RisesAbove ? "Moving up" : "Moving down";
                case "VelocityZ": return c == Condition.RisesAbove ? "Moving forward" : "Moving backward";
                case "GestureLeft": return "Left hand, " + Hands[(int)v & 7];
                case "GestureRight": return "Right hand, " + Hands[(int)v & 7];
            }
            return Speakable(n);
        }
        static readonly string[] Hands = { "relaxed", "fist", "open hand", "point", "peace sign", "rock and roll", "finger gun", "thumbs up" };

        const string Emote = "VRCEmote";
        void Learn(string name, char type, bool had, double old, double now)
        {
            if (name == Emote) return;                                 // only changes when an emote is used
            if (type != 'i') { noisy.Add(KeyOf(name, type, 0)); return; }
            HashSet<double> m; if (!moved.TryGetValue(name, out m)) moved[name] = m = new HashSet<double>();
            m.Add(now); if (had) m.Add(old);
        }
        // A number that took more than three values by itself is ignored altogether, otherwise only the values it took.
        bool Noisy(Seen s)
        {
            HashSet<double> m;
            return noisy.Contains(KeyOf(s.Name, s.Type, 0)) || (s.Type == 'i' && moved.TryGetValue(s.Name, out m) && (m.Count > 3 || m.Contains(s.Value)));
        }

        bool Wait(double seconds) { var end = DateTime.UtcNow.AddSeconds(seconds); while (!cancel && DateTime.UtcNow < end) Thread.Sleep(30); return !cancel; }
        void Say(string text) { if (!cancel) player.Say(text, delegate { return cancel; }); }
        void Tell(SoundItem i, string s) { if (Status != null) Status(i, s); }

        void Run()
        {
            osc.ParamChanged += OnParam;
            try { Session(); }
            catch (Exception ex) { Log.Write("Bind: " + ex); Tell(null, "Stopped: " + ex.Message); }
            finally { osc.ParamChanged -= OnParam; if (Finished != null) Finished(); }
        }

        void Session()
        {
            for (int s = DelaySeconds; s > 0; s--) { Tell(null, "Put your headset on. Starting in " + s + " s"); if (!Wait(1)) return; }
            Tell(null, "Talking to you in the headset");
            Say("Soundboard setup.");
            if ((DateTime.UtcNow - osc.LastPacket).TotalSeconds > 30)
            {
                Tell(null, "Waiting for avatar data. Turn on OSC in VRChat's Action Menu.");
                Say("I am not receiving anything from VR Chat yet. Move around, and check that O S C is turned on in the action menu.");
                while ((DateTime.UtcNow - osc.LastPacket).TotalSeconds > 30) if (!Wait(0.2)) return;
            }
            Tell(null, "Learning your normal movement");
            if (Kind == BindKind.Action) Say("First, move your head and hands, and talk normally, until I say stop. Don't do any of your sound actions yet.");
            else Say(Kind == BindKind.Movement ? "First, stay still in your normal position until I say stop." : "First, relax both hands until I say stop.");
            lock (gate) learning = true;
            bool go = Wait(Kind == BindKind.Action ? LearnSeconds : Math.Min(3, LearnSeconds));
            lock (gate) { upright = osc.Get("Upright") ?? 1; restLeft = osc.Get("GestureLeft") ?? 0; restRight = osc.Get("GestureRight") ?? 0; learning = false; foreach (var p in osc.Snapshot()) if (p.Type == 'i') rest[p.Name] = p.Name == Emote ? 0 : p.Value; }
            if (!go) return;
            Say("Stop.");
            int done = 0;
            for (int i = 0; i < items.Count && !cancel; i++)
            {
                var item = items[i];
                Tell(null, "Sound " + (i + 1) + " of " + items.Count + ": " + item.Name); Tell(item, "Listening...");
                lock (gate) { seen.Clear(); acts.Clear(); listening = true; }        // before the prompt, in case the user acts early
                Say((items.Count > 1 ? "Sound " + (i + 1) + " of " + items.Count + ". " : "") + Speakable(item.Name) + (Kind == BindKind.Action ? ". Do the action twice, with a short pause between." : Kind == BindKind.Movement ? ". Do the movement twice, and go back to normal after each one." : ". Make the gesture twice, and relax your hand after each one."));
                if (cancel) return;
                Seen hit = null; Act act = null;
                var end = DateTime.UtcNow.AddSeconds(TimeoutSeconds);
                while (!cancel && hit == null && act == null && DateTime.UtcNow < end) { Thread.Sleep(30); lock (gate) if (Kind == BindKind.Action) hit = Best(); else act = BestAct(); }
                double value = 0; Condition when = Condition.TurnsOn;
                lock (gate)
                {
                    listening = false;
                    if (hit != null) Describe(hit, out when, out value);
                }
                if (cancel) return;
                if (hit == null && act == null)
                {
                    Tell(item, "Skipped: no clear action seen");
                    Say("I didn't notice a clear " + (Kind == BindKind.Action ? "action" : Kind == BindKind.Movement ? "movement" : "gesture") + ". Skipping this one.");
                    continue;
                }
                string name = hit != null ? hit.Name : act.Name; done++;
                if (hit != null) used.Add(KeyOf(name, hit.Type, hit.Value)); else { when = act.When; value = act.Value; }
                if (Bound != null) Bound(item, name, when, value);
                Tell(item, new Trigger { Parameter = name, When = when, Value = value }.Text());
                Log.Write("Bound " + item.Name + " to " + name + " " + when + " " + value);
                Say("Got it. " + (act == null ? Speakable(name) : Spoken(name, when, value)) + ".");
                if (cancel) return;
                player.Preview(item); Wait(1.5);
            }
            if (cancel) return;
            Tell(null, "Finished: " + done + " of " + items.Count + " set up");
            Say("Finished. " + done + " of " + items.Count + " set up. You can use them now.");
        }

        static string KeyOf(string n, char type, double v) { return type == 'i' ? n + "|" + v.ToString("0") : n; }
        static string Speakable(string s) { return s.Replace('/', ' ').Replace('_', ' '); }

        // Called with the lock held. Toggles and numbers win over decimals; then whichever changed first.
        Seen Best()
        {
            Seen best = null; bool ready = false;
            foreach (var kv in seen)
            {
                var s = kv.Value;
                if (s.Episodes < 2 || Noisy(s) || BuiltIn.Contains(s.Name) || PickForm.IsNoise(s.Name)) continue;
                if (used.Contains(kv.Key)) continue;                   // undoing an earlier sound's action
                if ((DateTime.UtcNow - s.Last).TotalSeconds > Settle) ready = true;
                bool f = s.Type == 'f', bf = best != null && best.Type == 'f';
                if (best == null || (bf && !f) || (bf == f && s.First < best.First)) best = s;
            }
            return ready ? best : null;
        }
        static void Describe(Seen s, out Condition c, out double v)
        {
            c = Condition.TurnsOn; v = 0;
            if (s.Type == 'i') { c = Condition.EqualTo; v = s.Value; }
            else if (s.Type == 'f') { c = Condition.RisesAbove; v = s.Max > 0.5 ? 0.5 : Math.Round(Math.Max(0, s.Max / 2), 2); }
        }
    }

    class BindForm : Form
    {
        readonly ListView list = new ListView(); readonly Label status = new Label { AutoSize = true, MaximumSize = new Size(500, 0), Margin = new Padding(3, 8, 3, 6) };
        readonly NumericUpDown delay = new NumericUpDown { Minimum = 0, Maximum = 300, Value = 30, Width = 60 };
        readonly Button start = new Button { Text = "Start", AutoSize = true }, close = new Button { Text = "Close", AutoSize = true };
        readonly ComboBox kind = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 420 };
        readonly ComboBox mode = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 420 };
        readonly OscReceiver osc; readonly Player player; readonly Action<SoundItem> changed; BindSession session;

        public BindForm(List<SoundItem> sounds, List<SoundItem> selected, OscReceiver o, Player p, Action<SoundItem> onChanged, int startAfter, Action<int> delayChanged)
        {
            osc = o; player = p; changed = onChanged; delay.Value = Math.Max(delay.Minimum, Math.Min(delay.Maximum, startAfter));
            Text = "Bind in VR"; Font = new Font("Segoe UI", 9f); AutoScaleDimensions = new SizeF(96, 96); AutoScaleMode = AutoScaleMode.Dpi;
            ClientSize = new Size(560, 530); StartPosition = FormStartPosition.CenterParent; ShowInTaskbar = false; MinimizeBox = false;
            var top = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, Padding = new Padding(8) };
            top.Controls.Add(new Label { AutoSize = true, MaximumSize = new Size(530, 0), Text = "Tick the sounds to set up, press Start, then put your headset on. A voice names each sound; do its avatar action twice. Nothing needs clicking in VR, and only you hear the voice." });
            var d = new FlowLayoutPanel { AutoSize = true, Margin = new Padding(0, 6, 0, 0) };
            d.Controls.Add(new Label { Text = "Start after", AutoSize = true, Margin = new Padding(3, 6, 3, 0) }); d.Controls.Add(delay); d.Controls.Add(new Label { Text = "seconds", AutoSize = true, Margin = new Padding(3, 6, 3, 0) });
            top.Controls.Add(d);
            var k = new FlowLayoutPanel { AutoSize = true, Margin = new Padding(0, 4, 0, 0), WrapContents = false };
            kind.Items.AddRange(new object[] { "Avatar actions (toggle, emote, contact)", "Movements (crouch, lie down, jump, walk, run, sit, AFK)", "Hand gestures" }); kind.SelectedIndex = 0;
            k.Controls.Add(new Label { Text = "Listen for", AutoSize = true, Margin = new Padding(3, 6, 14, 0) }); k.Controls.Add(kind); top.Controls.Add(k);
            var m = new FlowLayoutPanel { AutoSize = true, Margin = new Padding(0, 4, 0, 0), WrapContents = false };
            m.Controls.Add(new Label { Text = "New trigger", AutoSize = true, Margin = new Padding(3, 6, 3, 0) }); m.Controls.Add(mode); top.Controls.Add(m);
            top.Controls.Add(status);
            list.Dock = DockStyle.Fill; list.View = View.Details; list.CheckBoxes = true; list.FullRowSelect = true;
            list.Columns.Add("Sound", 200); list.Columns.Add("VRChat trigger", 330);
            foreach (var s in sounds) list.Items.Add(new ListViewItem(new[] { s.Name, s.TriggerText() }) { Tag = s, Checked = selected.Count > 0 ? selected.Contains(s) : !s.HasTrigger });
            foreach (ListViewItem i in list.CheckedItems) { i.EnsureVisible(); break; }
            list.ItemChecked += delegate { Modes(); };
            var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Padding = new Padding(7) };
            bar.Controls.Add(close); bar.Controls.Add(start);
            var none = new Button { Text = "Untick all", AutoSize = true }; none.Click += delegate { Tick(delegate { return false; }); };
            var unset = new Button { Text = "Tick those without a trigger", AutoSize = true }; unset.Click += delegate { Tick(delegate(SoundItem s) { return !s.HasTrigger; }); };
            bar.Controls.Add(none); bar.Controls.Add(unset);
            Controls.Add(list); Controls.Add(top); Controls.Add(bar);
            start.Click += delegate { Toggle(); }; close.Click += delegate { Close(); };
            FormClosing += delegate { if (session != null) session.Cancel(); delayChanged((int)delay.Value); };
            Modes();
            string dev = player.VoiceDeviceName(); status.Text = dev == null ? "" : "Voice will play on: " + dev;
        }

        class Mode { public string Label; public bool All; public Trigger Old; public override string ToString() { return Label; } }

        void Tick(Predicate<SoundItem> want) { if (session != null) return; foreach (ListViewItem i in list.Items) i.Checked = want((SoundItem)i.Tag); }

        // With one sound ticked, a single trigger can be swapped; a sound with just one trigger offers that first.
        void Modes()
        {
            if (session != null) return;
            var c = list.CheckedItems; mode.Items.Clear(); start.Enabled = c.Count > 0;
            var one = c.Count == 1 ? (SoundItem)c[0].Tag : null; bool any = false;
            foreach (ListViewItem i in c) any |= ((SoundItem)i.Tag).HasTrigger;
            mode.Items.Add(new Mode { Label = any ? "Add it to the triggers already there" : "Add it" });
            if (one != null) foreach (var x in one.Triggers) mode.Items.Add(new Mode { Label = "Replace: " + x.Text(), Old = x });
            if (any && (one == null || one.Triggers.Count > 1)) mode.Items.Add(new Mode { Label = "Replace all triggers of each ticked sound", All = true });
            mode.SelectedIndex = one != null && one.Triggers.Count == 1 ? 1 : 0; mode.Enabled = any;
        }

        // Replaces the list instead of changing it, because the OSC thread may be reading it.
        // A replaced trigger keeps its place and its "Only while" condition.
        internal static void SetTrigger(SoundItem s, Trigger x, Trigger old, bool all)
        {
            var l = all ? new List<Trigger>() : new List<Trigger>(s.Triggers);
            int at = old == null ? -1 : l.IndexOf(old);
            if (at >= 0) { var n = old.Clone(); n.Parameter = x.Parameter; n.When = x.When; n.Value = x.Value; x = n; l.RemoveAt(at); } else at = l.Count;
            if (!l.Exists(delegate(Trigger y) { return y.Text() == x.Text(); })) l.Insert(at, x);
            s.Triggers = l;
        }
        void Post(MethodInvoker a) { try { if (IsHandleCreated && !IsDisposed) BeginInvoke(a); } catch (InvalidOperationException) { } }
        ListViewItem Row(SoundItem s) { foreach (ListViewItem i in list.Items) if (i.Tag == s) return i; return null; }

        void Toggle()
        {
            if (session != null) { session.Cancel(); status.Text = "Stopped"; return; }
            var picked = new List<SoundItem>(); foreach (ListViewItem i in list.CheckedItems) picked.Add((SoundItem)i.Tag);
            if (picked.Count == 0) { status.Text = "Tick at least one sound."; return; }
            if (player.VoiceDeviceName() == null) { MessageBox.Show(this, "Windows' default playback device is the soundboard's own output, so other people would hear the voice.\n\nChoose your headset under \"Also play on\" first.", Text); return; }
            var how = (Mode)mode.SelectedItem;
            session = new BindSession(osc, player, picked) { DelaySeconds = (int)delay.Value, Kind = (BindKind)kind.SelectedIndex };
            session.Status = delegate(SoundItem s, string t) { Post(delegate { if (session == null) return; if (s == null) status.Text = t; else { var r = Row(s); if (r != null) r.SubItems[1].Text = t; } }); };
            session.Bound = delegate(SoundItem s, string n, Condition c, double v) { Post(delegate { SetTrigger(s, new Trigger { Parameter = n, When = c, Value = v }, how.Old, how.All); var r = Row(s); if (r != null) r.Checked = false; changed(s); }); };
            session.Finished = delegate { Post(delegate { session = null; start.Text = "Start"; delay.Enabled = kind.Enabled = true; foreach (ListViewItem r in list.Items) if (r.SubItems[1].Text == "Listening...") r.SubItems[1].Text = ((SoundItem)r.Tag).TriggerText(); Modes(); }); };
            start.Text = "Stop"; delay.Enabled = kind.Enabled = mode.Enabled = false; session.Start();
        }
    }
}
