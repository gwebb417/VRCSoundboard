using System;
using System.Collections.Generic;
using System.IO;
using System.Windows.Forms;
using System.Xml.Serialization;

namespace VRCSoundboard
{
    public enum Again { Restart, Overlap, Stop }
    public enum Condition { TurnsOn, TurnsOff, EqualTo, RisesAbove, FallsBelow, Changes }

    public enum PlayOrder { Shuffle, InOrder }

    public class SoundFile
    {
        public string Path = "";
        public int Volume = 100;            // percent, on top of the entry's own volume
        public bool Played;                 // already used in the current round
        public SoundFile Clone() { return (SoundFile)MemberwiseClone(); }
    }

    // One entry on the board: a trigger plus one or more audio files.
    // One avatar condition. A sound can have several; any of them plays it.
    public class Trigger
    {
        public string Parameter = "";       // name after /avatar/parameters/
        public Condition When = Condition.TurnsOn;
        public double Value;
        public Trigger Also;                // optional second condition that must be true at the same time; never "changes"
        public Trigger Clone() { var c = (Trigger)MemberwiseClone(); if (Also != null) c.Also = Also.Clone(); return c; }

        // Called when one parameter changed. get returns the current value of any parameter, or null if not known.
        public bool Fires(string name, bool had, double old, double now, Func<string, double?> get)
        {
            bool first = Parameter == name && Matches(had, old, now);
            if (Also == null) return first;
            if (When == Condition.Changes) return first && Also.True(get);
            return (first || (Also.Parameter == name && Also.Matches(had, old, now))) && True(get) && Also.True(get);
        }
        public bool Finishes(string name, bool had, double old, double now)
        {
            return (Parameter == name && Ends(had, old, now)) || (Also != null && Also.Parameter == name && Also.Ends(had, old, now));
        }
        bool True(Func<string, double?> get) { double? v = get(Parameter); return v.HasValue && Holds(v.Value); }

        public string Text()
        {
            if (Also == null || string.IsNullOrEmpty(Parameter)) return One();
            return One() + " while " + (Also.When == Condition.TurnsOn ? Also.Parameter + " is on" : Also.When == Condition.TurnsOff ? Also.Parameter + " is off" : Also.One());
        }
        string One()
        {
            if (string.IsNullOrEmpty(Parameter)) return "";
            string v = Value.ToString("0.###");
            switch (When)
            {
                case Condition.TurnsOn: return Parameter + " turns on";
                case Condition.TurnsOff: return Parameter + " turns off";
                case Condition.EqualTo: return Parameter + " = " + v;
                case Condition.RisesAbove: return Parameter + " > " + v;
                case Condition.FallsBelow: return Parameter + " < " + v;
                default: return Parameter + " changes";
            }
        }

        bool Holds(double v)
        {
            switch (When)
            {
                case Condition.TurnsOn: return v > 0.5;
                case Condition.TurnsOff: return v <= 0.5;
                case Condition.EqualTo: return Math.Abs(v - Value) < 0.0005;
                case Condition.RisesAbove: return v > Value;
                case Condition.FallsBelow: return v < Value;
                default: return true;                          // "changes" has no state to leave
            }
        }
        public bool Ends(bool hadOld, double old, double now) { return hadOld && Holds(old) && !Holds(now); }

        // Fires only on the transition into the condition, never on repeats of the same value.
        public bool Matches(bool hadOld, double old, double now)
        {
            const double e = 0.0005;
            switch (When)
            {
                case Condition.TurnsOn: return now > 0.5 && !(hadOld && old > 0.5);
                case Condition.TurnsOff: return now <= 0.5 && hadOld && old > 0.5;
                case Condition.EqualTo: return Math.Abs(now - Value) < e && !(hadOld && Math.Abs(old - Value) < e);
                case Condition.RisesAbove: return now > Value && !(hadOld && old > Value);
                case Condition.FallsBelow: return now < Value && hadOld && old >= Value;
                default: return !hadOld || now != old;
            }
        }
    }

    public class SoundItem
    {
        public string Name = "";
        public string File;                 // only in settings from before groups; moved into Files on load
        public List<SoundFile> Files = new List<SoundFile>();
        public PlayOrder Order = PlayOrder.Shuffle;
        public string LastPlayed = "";
        public int Volume = 100;            // percent, 0-200
        public Again WhenPlaying = Again.Restart;
        public double Cooldown;             // seconds; applies to avatar triggers only
        public int Hotkey;                  // System.Windows.Forms.Keys incl. modifiers, 0 = none
        public List<Trigger> Triggers = new List<Trigger>();

        // From before a sound could have several triggers; moved into Triggers on load.
        [XmlElement("Parameter")] public string OldParameter; [XmlElement("When")] public Condition OldWhen; [XmlElement("Value")] public double OldValue;
        public bool ShouldSerializeOldParameter() { return false; }
        public bool ShouldSerializeOldWhen() { return false; }
        public bool ShouldSerializeOldValue() { return false; }

        public double Delay;                // seconds between the avatar trigger and the sound
        public bool StopOnRelease;          // the hotkey plays the sound only while it is held down
        public bool StopWhenOff = true;     // stop as soon as the trigger that started it is no longer true

        [XmlIgnore] public int Pending;     // delayed plays waiting; guarded by the player's lock
        [XmlIgnore] public int StopCount;   // guarded by the player's lock; cancels a play that is still loading
        [XmlIgnore] public List<Trigger> Running = new List<Trigger>();     // what started the current sound; lock it to use it
        public static readonly Trigger ByHotkey = new Trigger();                  // stands for the hotkey in Running
        [XmlIgnore] public DateTime LastTrigger;
        [XmlIgnore] public bool HotkeyFailed;

        static readonly Random random = new Random();

        public bool ShouldSerializeFile() { return false; }
        public void Upgrade()
        {
            if (!string.IsNullOrEmpty(File) && Files.Count == 0) Files.Add(new SoundFile { Path = File }); File = null;
            if (!string.IsNullOrEmpty(OldParameter) && Triggers.Count == 0) Triggers.Add(new Trigger { Parameter = OldParameter, When = OldWhen, Value = OldValue });
            OldParameter = null;
        }

        public SoundItem Clone()
        {
            var c = (SoundItem)MemberwiseClone();
            c.Files = Files.ConvertAll(delegate(SoundFile f) { return f.Clone(); });
            c.Triggers = Triggers.ConvertAll(delegate(Trigger x) { return x.Clone(); }); c.Running = new List<Trigger>();
            c.Pending = c.StopCount = 0; c.HotkeyFailed = false;
            return c;
        }

        // Next file for the trigger. Every file plays once before any repeats, in both orders.
        // A new shuffled round never starts with the file that ended the previous one. Missing files are skipped.
        public SoundFile Next()
        {
            lock (Files)
            {
                var ok = Files.FindAll(delegate(SoundFile f) { return System.IO.File.Exists(f.Path); });
                if (ok.Count == 0) return null;
                var left = ok.FindAll(delegate(SoundFile f) { return !f.Played; });
                if (left.Count == 0)
                {
                    foreach (var f in Files) f.Played = false;
                    left = ok;
                    if (Order == PlayOrder.Shuffle && ok.Count > 1)
                    {
                        left = ok.FindAll(delegate(SoundFile f) { return f.Path != LastPlayed; });
                        if (left.Count == 0) left = ok;
                    }
                }
                SoundFile pick;
                if (Order == PlayOrder.InOrder) pick = left[0];
                else lock (random) pick = left[random.Next(left.Count)];
                pick.Played = true; LastPlayed = pick.Path;
                return pick;
            }
        }

        public bool AnyMissing() { return Files.Count == 0 || Files.Exists(delegate(SoundFile f) { return !System.IO.File.Exists(f.Path); }); }
        public string CountText() { return Files.Count < 2 ? "1" : Files.Count + (Order == PlayOrder.Shuffle ? ", shuffled" : ", in order"); }

        public bool HasTrigger { get { return Triggers.Count > 0; } }
        public bool Holdable { get { return StopWhenOff && Triggers.Exists(delegate(Trigger x) { return x.When != Condition.Changes || x.Also != null; }); } }
        public string TriggerText() { return string.Join(" or ", Triggers.ConvertAll(delegate(Trigger x) { return x.Text(); }).ToArray()); }
    }

    // Used: when this profile was last active on this avatar. With several profiles, the most recent one is opened.
    public class AvatarRef { public string Id = "", Name = ""; public long Used; }

    // A complete set of sounds and triggers. The first profile is the default, used for every avatar without its own.
    public class Profile
    {
        public string Name = "";
        public List<AvatarRef> Avatars = new List<AvatarRef>();
        public List<SoundItem> Sounds = new List<SoundItem>();
        public override string ToString() { return Name; }
    }

    static class Avatars
    {
        public static string Unescape(string json) { return System.Text.RegularExpressions.Regex.Replace(json, @"\\(u([0-9a-fA-F]{4})|.)", delegate(System.Text.RegularExpressions.Match x) { return x.Groups[2].Success ? ((char)Convert.ToInt32(x.Groups[2].Value, 16)).ToString() : x.Groups[1].Value; }); }

        // VRChat writes a small file per avatar that includes its name. Null if it is not there (yet).
        public static string NameOf(string id)
        {
            if (!System.Text.RegularExpressions.Regex.IsMatch(id, "^avtr_[0-9A-Za-z-]+$")) return null;
            try
            {
                string root = Path.Combine(Path.GetDirectoryName(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)), @"LocalLow\VRChat\VRChat\OSC");
                foreach (var user in Directory.GetDirectories(root))
                {
                    string f = Path.Combine(user, "Avatars", id + ".json"); if (!File.Exists(f)) continue;
                    var m = System.Text.RegularExpressions.Regex.Match(File.ReadAllText(f), "\"name\"\\s*:\\s*\"((?:[^\"\\\\]|\\\\.)*)\"");
                    if (m.Success) return Unescape(m.Groups[1].Value);
                }
            }
            catch (IOException) { } catch (UnauthorizedAccessException) { }
            return null;
        }
    }

    public class Settings
    {
        public string OutputId = "", OutputName = "";
        public string MonitorId = "", MonitorName = "";
        public int MasterVolume = 100;
        public bool LevelVolumes = true;
        public bool SkipSilence = true;
        public int Version;                 // 0 = from before StopWhenOff was on by default
        public int BindDelay = 30;           // seconds before Bind in VR starts talking
        public int StopHotkey;
        public int FixedOscPort;            // 0 = automatic (OSCQuery)
        public bool AutoSwitch = true;
        public SoundItem NextProfile = new SoundItem { Name = "Next profile", Cooldown = 1 };      // no sound; only its hotkey and triggers are used
        public bool SayProfile = true;
        public string ActiveProfile = "", LastAvatar = "";
        public List<Profile> Profiles = new List<Profile>();
        [XmlArray("Sounds")] public List<SoundItem> OldSounds;       // from before profiles; becomes the default profile on load
        public bool ShouldSerializeOldSounds() { return false; }

        [XmlIgnore] public Profile Current
        {
            get
            {
                if (Profiles.Count == 0) Profiles.Add(new Profile { Name = "Default" });
                return Find(ActiveProfile) ?? Profiles[0];
            }
            set { ActiveProfile = value.Name; }
        }
        [XmlIgnore] public List<SoundItem> Sounds { get { return Current.Sounds; } }
        public Profile Find(string name) { return Profiles.Find(delegate(Profile p) { return string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase); }); }
        static AvatarRef Link(Profile p, string id) { return p.Avatars.Find(delegate(AvatarRef a) { return a.Id == id; }); }
        public List<Profile> AllFor(string id) { return Profiles.FindAll(delegate(Profile p) { return Link(p, id) != null; }); }
        public Profile ForAvatar(string id)
        {
            Profile best = null;
            foreach (var p in AllFor(id)) if (best == null || Link(p, id).Used > Link(best, id).Used) best = p;
            return best;
        }
        public void Unassign(Profile p, string id) { p.Avatars.RemoveAll(delegate(AvatarRef a) { return a.Id == id; }); }
        public void Used(Profile p, string id) { var a = Link(p, id); if (a != null) a.Used = DateTime.UtcNow.Ticks; }

        public static string Folder { get { return AppDomain.CurrentDomain.BaseDirectory; } }
        static string FilePath { get { return Path.Combine(Folder, "settings.xml"); } }

        public static Settings Load()
        {
            if (!System.IO.File.Exists(FilePath)) return new Settings { Version = 1 };
            try
            {
                using (var s = System.IO.File.OpenRead(FilePath))
                {
                    var r = (Settings)new XmlSerializer(typeof(Settings)).Deserialize(s);
                    if (r.Profiles.Count == 0 && r.OldSounds != null) r.Current.Sounds.AddRange(r.OldSounds);
                    r.OldSounds = null;
                    foreach (var p in r.Profiles) foreach (var i in p.Sounds) i.Upgrade();
                    // Sounds without a trigger get the new default; ones with a trigger keep what they have.
                    if (r.Version < 1) foreach (var p in r.Profiles) foreach (var i in p.Sounds) if (!i.HasTrigger) i.StopWhenOff = true;
                    r.Version = 1;
                    return r;
                }
            }
            catch (Exception ex)
            {
                string bad = FilePath + ".bad";
                try { System.IO.File.Copy(FilePath, bad, true); } catch { }
                MessageBox.Show("settings.xml could not be read, so the soundboard is starting empty.\nThe old file was kept as " + bad + "\n\n" + ex.Message, "VRC Soundboard");
                return new Settings { Version = 1 };
            }
        }

        public void Save()
        {
            string tmp = FilePath + ".tmp";
            using (var s = System.IO.File.Create(tmp))
                new XmlSerializer(typeof(Settings)).Serialize(s, this);
            if (System.IO.File.Exists(FilePath)) System.IO.File.Replace(tmp, FilePath, null);
            else System.IO.File.Move(tmp, FilePath);
        }
    }

    static class Log
    {
        static readonly object gate = new object();
        public static void Write(string text)
        {
            lock (gate)
            {
                try
                {
                    string p = Path.Combine(Settings.Folder, "VRCSoundboard.log");
                    var fi = new FileInfo(p);
                    if (fi.Exists && fi.Length > 500000) fi.Delete();
                    System.IO.File.AppendAllText(p, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff ") + text + "\r\n");
                }
                catch { }
            }
        }
    }
}
