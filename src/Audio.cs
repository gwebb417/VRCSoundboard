using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace VRCSoundboard
{
    // ---------- Core Audio ----------
    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class MMDeviceEnumerator { }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDeviceEnumerator
    {
        void EnumAudioEndpoints(int flow, int mask, out IMMDeviceCollection c);
        void GetDefaultAudioEndpoint(int flow, int role, out IMMDevice d);
        [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice d);
    }
    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDeviceCollection { void GetCount(out int n); void Item(int i, out IMMDevice d); }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDevice
    {
        void Activate(ref Guid iid, int ctx, IntPtr p, [MarshalAs(UnmanagedType.IUnknown)] out object o);
        void OpenPropertyStore(int access, out IPropertyStore s);
        void GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
        void GetState(out int state);
    }
    [StructLayout(LayoutKind.Sequential)] struct PropKey { public Guid fmt; public int pid; }
    [StructLayout(LayoutKind.Sequential)] struct PropVariant { public short vt; public short r1, r2, r3; public IntPtr p; public IntPtr p2; }

    [ComImport, Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IPropertyStore { void GetCount(out int n); void GetAt(int i, out PropKey k); void GetValue(ref PropKey k, out PropVariant v); }

    [StructLayout(LayoutKind.Sequential, Pack = 2)]
    struct WaveFormatEx { public short tag, channels; public int rate, bytesPerSec; public short blockAlign, bits, cb; }

    [ComImport, Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioClient
    {
        void Initialize(int share, uint flags, long duration, long period, ref WaveFormatEx f, IntPtr session);
        void GetBufferSize(out int frames);
        void GetStreamLatency(out long l);
        void GetCurrentPadding(out int frames);
        void IsFormatSupported(int share, IntPtr f, IntPtr closest);
        void GetMixFormat(out IntPtr f);
        void GetDevicePeriod(out long d, out long m);
        void Start(); void Stop(); void Reset();
        void SetEventHandle(IntPtr h);
        void GetService(ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object o);
    }
    [ComImport, Guid("F294ACFC-3146-4483-A7BF-ADDCA7C260E2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioRenderClient { void GetBuffer(int frames, out IntPtr p); void ReleaseBuffer(int frames, int flags); }

    // ---------- Media Foundation (decoding) ----------
    [ComImport, Guid("44ae0fa8-ea31-4109-8d2e-4cae4997c555"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMFMediaType
    {
        void a1(); void a2(); void a3(); void a4();
        [PreserveSig] int GetUINT32(ref Guid k, out int v);
        void a6(); void a7();
        [PreserveSig] int GetGUID(ref Guid k, out Guid v);
        void a9(); void a10(); void a11(); void a12(); void a13(); void a14(); void a15(); void a16(); void a17(); void a18();
        void SetUINT32(ref Guid k, int v);
        void a20(); void a21();
        void SetGUID(ref Guid k, ref Guid v);
    }
    [ComImport, Guid("c40a00f2-b93a-4d80-ae8c-5a1c634f58e4"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMFSample
    {
        void a1(); void a2(); void a3(); void a4(); void a5(); void a6(); void a7(); void a8(); void a9(); void a10();
        void a11(); void a12(); void a13(); void a14(); void a15(); void a16(); void a17(); void a18(); void a19(); void a20();
        void a21(); void a22(); void a23(); void a24(); void a25(); void a26(); void a27(); void a28(); void a29(); void a30();
        void s1(); void s2(); void s3(); void s4(); void s5(); void s6(); void s7(); void s8();
        void ConvertToContiguousBuffer(out IMFMediaBuffer b);
    }
    [ComImport, Guid("045FA593-8799-42b8-BC8D-8968C6453507"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMFMediaBuffer { void Lock(out IntPtr p, out int max, out int cur); void Unlock(); }

    [ComImport, Guid("70ae66f2-c809-4e4f-8915-bdcb406b7993"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMFSourceReader
    {
        void a1();
        void SetStreamSelection(uint i, bool on);
        void a3();
        void GetCurrentMediaType(uint i, out IMFMediaType t);
        [PreserveSig] int SetCurrentMediaType(uint i, IntPtr r, IMFMediaType t);
        void a6();
        void ReadSample(uint i, int ctl, out int actual, out int flags, out long ts, out IMFSample s);
    }

    class AudioDevice
    {
        public string Id, Name;
        public override string ToString() { return Name; }
    }

    class Clip
    {
        public int Rate, Channels;
        public short[] Data;
        public float Level = 1f;            // gain that brings it to the common loudness
        public int Lead;                    // frames of silence at the start

        // Silence = more than 30 dB below the file's peak. Keeps 10 ms before the first real sound.
        public void FindLead()
        {
            int peak = 0; foreach (short s in Data) peak = Math.Max(peak, Math.Abs((int)s));
            double limit = peak * 0.0316; int i = 0;
            while (i < Data.Length && Math.Abs((int)Data[i]) < limit) i++;
            Lead = i >= Data.Length ? 0 : Math.Max(0, i / Channels - Rate / 100);
        }
        public double Seconds { get { return (double)Data.Length / Channels / Rate; } }
    }

    // Loudness as heard (ITU-R BS.1770 weighting), taken from the loudest 400 ms so that silence
    // around a short sound does not count.
    static class Loudness
    {
        public const double Target = -16;                 // LUFS
        const double MaxBoost = 4, MaxPeak = 1.6;         // +12 dB; peaks above full scale are rounded off by Limit

        public static double Measure(Clip c)
        {
            double k = Math.Tan(Math.PI * 1681.974450955533 / c.Rate), q = 0.7071752369554196;
            double vh = Math.Pow(10, 3.999843853973347 / 20), vb = Math.Pow(vh, 0.4996667741545416), a0 = 1 + k / q + k * k;
            double b0 = (vh + vb * k / q + k * k) / a0, b1 = 2 * (k * k - vh) / a0, b2 = (vh - vb * k / q + k * k) / a0, a1 = 2 * (k * k - 1) / a0, a2 = (1 - k / q + k * k) / a0;
            k = Math.Tan(Math.PI * 38.13547087602444 / c.Rate); q = 0.5003270373238773; a0 = 1 + k / q + k * k;
            double h1 = 2 * (k * k - 1) / a0, h2 = (1 - k / q + k * k) / a0;
            int n = c.Data.Length / c.Channels, w = Math.Max(1, (int)(c.Rate * 0.4));
            var e = new double[n];
            for (int ch = 0; ch < c.Channels; ch++)
            {
                double x1 = 0, x2 = 0, y1 = 0, y2 = 0, z1 = 0, z2 = 0;
                for (int i = 0; i < n; i++)
                {
                    double x = c.Data[i * c.Channels + ch] / 32768.0;
                    double y = b0 * x + b1 * x1 + b2 * x2 - a1 * y1 - a2 * y2;
                    double z = y - 2 * y1 + y2 - h1 * z1 - h2 * z2;
                    x2 = x1; x1 = x; y2 = y1; y1 = y; z2 = z1; z1 = z;
                    e[i] += z * z;
                }
            }
            double sum = 0, best = 0;
            for (int i = 0; i < n; i++) { sum += e[i]; if (i >= w) sum -= e[i - w]; if (sum > best) best = sum; }
            if (c.Channels == 1) best *= 2;               // mono comes out of both speakers
            return -0.691 + 10 * Math.Log10(best / w + 1e-12);
        }

        public static float Gain(Clip c)
        {
            int peak = 1; foreach (short s in c.Data) peak = Math.Max(peak, Math.Abs((int)s));
            double g = Math.Pow(10, (Target - Measure(c)) / 20);
            if (g > 1) g = Math.Max(1, Math.Min(g, Math.Min(MaxBoost, MaxPeak * 32768 / peak)));
            return (float)g;
        }

        // Untouched up to 80%, then bends smoothly towards full scale instead of clipping.
        public static short Limit(float v)
        {
            const float knee = 26214f, room = 32767f - knee;
            float a = Math.Abs(v); if (a <= knee) return (short)v;
            float r = knee + room * (float)Math.Tanh((a - knee) / room);
            return (short)(v < 0 ? -r : r);
        }
    }

    static class Decoder
    {
        [DllImport("mfplat.dll", PreserveSig = false)] static extern void MFStartup(int v, int f);
        [DllImport("mfplat.dll", PreserveSig = false)] static extern void MFCreateMediaType(out IMFMediaType t);
        [DllImport("mfreadwrite.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
        static extern void MFCreateSourceReaderFromURL(string url, IntPtr attr, out IMFSourceReader r);

        static Guid Major = new Guid("48eba18e-f8c9-4687-bf11-0a74c9f96a8f"), Sub = new Guid("f7e34c9a-42e8-4714-b74b-cb29d72c35e5"),
            Audio = new Guid("73647561-0000-0010-8000-00AA00389B71"), Pcm = new Guid("00000001-0000-0010-8000-00AA00389B71"),
            Ch = new Guid("37e48bf5-645e-4c5b-89de-ada9e29b696a"), Sr = new Guid("5faeeae7-0290-4c31-9e8a-c534f68d9dba"),
            Bits = new Guid("f2deb57f-40fa-4764-aa33-ed4f2d1ff669");
        static bool started;
        static readonly object gate = new object();

        // Must run on an MTA thread.
        public static Clip Decode(string file)
        {
            lock (gate) if (!started) { MFStartup(0x20070, 0); started = true; }
            const uint first = 0xFFFFFFFD, all = 0xFFFFFFFE;
            IMFSourceReader r; IMFMediaType t;
            try { MFCreateSourceReaderFromURL(file, IntPtr.Zero, out r); }
            catch (COMException ex)
            {
                if ((uint)ex.ErrorCode == 0xC00D36C4) throw new InvalidDataException("this file type is not supported; convert it to MP3 or WAV");
                throw;
            }
            try
            {
                r.SetStreamSelection(all, false);
                r.SetStreamSelection(first, true);
                MFCreateMediaType(out t);
                t.SetGUID(ref Major, ref Audio); t.SetGUID(ref Sub, ref Pcm); t.SetUINT32(ref Bits, 16);
                Marshal.ThrowExceptionForHR(r.SetCurrentMediaType(first, IntPtr.Zero, t));
                r.GetCurrentMediaType(first, out t);
                int ch, sr, bits;
                Marshal.ThrowExceptionForHR(t.GetUINT32(ref Ch, out ch));
                Marshal.ThrowExceptionForHR(t.GetUINT32(ref Sr, out sr));
                Marshal.ThrowExceptionForHR(t.GetUINT32(ref Bits, out bits));
                if (bits != 16) throw new InvalidDataException("Unexpected audio format (" + bits + "-bit)");
                var ms = new MemoryStream();
                byte[] tmp = new byte[0];
                while (true)
                {
                    int actual, flags; long ts; IMFSample s;
                    r.ReadSample(first, 0, out actual, out flags, out ts, out s);
                    if (s != null)
                    {
                        IMFMediaBuffer b; IntPtr p; int max, cur;
                        s.ConvertToContiguousBuffer(out b);
                        b.Lock(out p, out max, out cur);
                        if (tmp.Length < cur) tmp = new byte[cur];
                        Marshal.Copy(p, tmp, 0, cur);
                        b.Unlock();
                        ms.Write(tmp, 0, cur);
                        Marshal.ReleaseComObject(b); Marshal.ReleaseComObject(s);
                    }
                    if ((flags & 1) != 0) throw new InvalidDataException("The file could not be decoded");
                    if ((flags & 2) != 0) break;
                }
                var data = new short[ms.Length / 2];
                Buffer.BlockCopy(ms.GetBuffer(), 0, data, 0, data.Length * 2);
                if (data.Length == 0) throw new InvalidDataException("The file has no audio");
                if (ch > 2) { data = Downmix(data, ch); ch = 2; }
                return new Clip { Rate = sr, Channels = ch, Data = data };
            }
            finally { Marshal.ReleaseComObject(r); }
        }

        static short[] Downmix(short[] d, int ch)
        {
            int n = d.Length / ch; var o = new short[n * 2];
            for (int i = 0; i < n; i++)
            {
                float c = d[i * ch + 2] * 0.7f;
                o[i * 2] = Clamp((d[i * ch] + c) * 0.7f); o[i * 2 + 1] = Clamp((d[i * ch + 1] + c) * 0.7f);
            }
            return o;
        }
        public static short Clamp(float v) { return v > 32767 ? (short)32767 : v < -32768 ? (short)-32768 : (short)v; }
    }

    // One sound playing on one device.
    class Voice
    {
        public readonly SoundItem Item;
        readonly Clip clip; readonly string id, name; readonly Player owner;
        volatile bool stop;
        public bool IgnoreMaster;
        public SoundFile Source;                                // its own volume, if any
        public Voice(Player o, SoundItem i, Clip c, string devId, string devName) { owner = o; Item = i; clip = c; id = devId; name = devName; }
        public void Stop() { stop = true; }

        public void Run()
        {
            IAudioClient ac = null;
            try
            {
                var dev = Player.Open(id, name);
                if (dev == null) throw new Exception("Output device not found: " + name);
                Guid iid = typeof(IAudioClient).GUID; object o;
                dev.Activate(ref iid, 23, IntPtr.Zero, out o);
                ac = (IAudioClient)o;
                var f = new WaveFormatEx { tag = 1, channels = (short)clip.Channels, rate = clip.Rate, bits = 16 };
                f.blockAlign = (short)(clip.Channels * 2); f.bytesPerSec = clip.Rate * f.blockAlign;
                ac.Initialize(0, 0x88000000, 600000, 0, ref f, IntPtr.Zero);   // 60 ms, Windows converts the rate
                int size; ac.GetBufferSize(out size);
                iid = typeof(IAudioRenderClient).GUID;
                ac.GetService(ref iid, out o);
                var rc = (IAudioRenderClient)o;
                int first = owner.SkipSilence ? clip.Lead : 0, fade = first > 0 ? clip.Rate / 200 : 0;   // 5 ms fade-in so the cut cannot click
                int pos = first, total = clip.Data.Length / clip.Channels, ch = clip.Channels;
                var buf = new short[size * ch];
                bool started = false;
                while (pos < total)
                {
                    int pad; ac.GetCurrentPadding(out pad);
                    int n = Math.Min(size - pad, total - pos);
                    if (n > 0)
                    {
                        bool last = stop;
                        float g = (owner.LevelVolumes ? clip.Level : 1f) * Item.Volume / 100f * (Source == null ? 1f : Source.Volume / 100f) * (IgnoreMaster ? 1f : owner.MasterVolume / 100f);
                        for (int i = 0; i < n; i++)
                        {
                            float k = last ? g * (n - i) / n : g;      // short fade avoids a click on stop
                            if (pos + i - first < fade) k *= (float)(pos + i - first) / fade;
                            for (int c = 0; c < ch; c++) buf[i * ch + c] = k > 1f ? Loudness.Limit(clip.Data[(pos + i) * ch + c] * k) : (short)(clip.Data[(pos + i) * ch + c] * k);
                        }
                        IntPtr p; rc.GetBuffer(n, out p);
                        Marshal.Copy(buf, 0, p, n * ch);
                        rc.ReleaseBuffer(n, 0);
                        pos += n;
                        if (!started) { ac.Start(); started = true; }
                        if (last) break;
                    }
                    Thread.Sleep(8);
                }
                for (int i = 0; i < 40; i++) { int pad; ac.GetCurrentPadding(out pad); if (pad == 0) break; Thread.Sleep(5); }
                Thread.Sleep(15);
                ac.Stop();
            }
            catch (Exception ex) { owner.Report(Item.Name + ": " + ex.Message); }
            finally { if (ac != null) Marshal.ReleaseComObject(ac); owner.Done(this); }
        }
    }

    class Player
    {
        public volatile int MasterVolume = 100;
        public volatile bool LevelVolumes, SkipSilence;
        public event Action<string> Error;
        public event Action Changed;
        readonly Settings set;
        readonly List<Voice> voices = new List<Voice>();
        readonly Dictionary<string, Clip> cache = new Dictionary<string, Clip>(StringComparer.OrdinalIgnoreCase);
        public Player(Settings s) { set = s; MasterVolume = s.MasterVolume; LevelVolumes = s.LevelVolumes; SkipSilence = s.SkipSilence; }

        public static List<AudioDevice> Devices()
        {
            var list = new List<AudioDevice>();
            var e = (IMMDeviceEnumerator)new MMDeviceEnumerator();
            IMMDeviceCollection c; int n;
            e.EnumAudioEndpoints(0, 1, out c); c.GetCount(out n);
            for (int i = 0; i < n; i++)
            {
                IMMDevice d; string id; c.Item(i, out d); d.GetId(out id);
                list.Add(new AudioDevice { Id = id, Name = NameOf(d) });
            }
            return list;
        }

        [DllImport("ole32.dll")] static extern int PropVariantClear(ref PropVariant v);
        static string NameOf(IMMDevice d)
        {
            IPropertyStore s; PropVariant v;
            var k = new PropKey { fmt = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), pid = 14 };
            d.OpenPropertyStore(0, out s); s.GetValue(ref k, out v);
            string name = v.vt == 31 ? Marshal.PtrToStringUni(v.p) : "(unnamed)";
            PropVariantClear(ref v);
            return name;
        }

        // By id first; by name if Windows gave the device a new id. Never falls back to another device.
        public static IMMDevice Open(string id, string name)
        {
            var e = (IMMDeviceEnumerator)new MMDeviceEnumerator();
            IMMDevice d; int state;
            if (e.GetDevice(id, out d) == 0 && d != null) { d.GetState(out state); if (state == 1) return d; }
            foreach (var a in Devices()) if (a.Name == name && e.GetDevice(a.Id, out d) == 0) return d;
            return null;
        }

        static string Key(string f) { return f + "|" + File.GetLastWriteTimeUtc(f).Ticks; }

        Clip Get(string file)
        {
            if (!File.Exists(file)) throw new FileNotFoundException("file not found: " + file);
            string k = Key(file); Clip c;
            lock (cache) if (cache.TryGetValue(k, out c)) return c;
            c = Decoder.Decode(file);
            c.Level = Loudness.Gain(c);
            c.FindLead();
            if (c.Seconds <= 120) lock (cache) cache[k] = c;    // long files are decoded each time to save memory
            return c;
        }

        public void Preload(IEnumerable<SoundItem> items)
        {
            var files = new List<string>(); foreach (var i in items) foreach (var f in i.Files) files.Add(f.Path);
            Start(delegate { foreach (var f in files) try { Get(f); } catch (Exception ex) { Log.Write("Preload " + f + ": " + ex.Message); } });
        }

        static void Start(ThreadStart a)
        {
            var t = new Thread(a) { IsBackground = true, Priority = ThreadPriority.AboveNormal };
            t.SetApartmentState(ApartmentState.MTA); t.Start();
        }

        public void Trigger(SoundItem item, string why) { Trigger(item, why, null); }
        // A specific file (the Test button) does not count towards the shuffle round.
        public void Trigger(SoundItem item, string why, SoundFile file) { Trigger(item, why, file, null); }

        // Plays after the delay unless the sound is stopped, or triggered again, in the meantime.
        public void TriggerLater(SoundItem item, string why, double seconds)
        {
            if (seconds <= 0) { Trigger(item, why); return; }
            int[] expect;
            lock (voices)
            {
                if (item.Pending > 0 && item.WhenPlaying != Again.Overlap)
                {
                    item.StopCount++;                         // cancels the one that was waiting
                    if (item.WhenPlaying == Again.Stop) return;
                }
                item.Pending++; expect = new[] { item.StopCount, stopAllCount };
            }
            Start(delegate
            {
                var end = DateTime.UtcNow.AddSeconds(seconds);
                while (DateTime.UtcNow < end)
                {
                    lock (voices) if (item.StopCount != expect[0] || stopAllCount != expect[1]) break;
                    Thread.Sleep((int)Math.Max(1, Math.Min(20, (end - DateTime.UtcNow).TotalMilliseconds)));
                }
                lock (voices) item.Pending--;
                Trigger(item, why, null, expect);
            });
        }

        void Trigger(SoundItem item, string why, SoundFile file, int[] expect)
        {
            int ticket, all;
            lock (voices)
            {
                if (expect != null && (item.StopCount != expect[0] || stopAllCount != expect[1])) return;
                if (item.WhenPlaying != Again.Overlap && Stop(item) && item.WhenPlaying == Again.Stop) return;
                ticket = item.StopCount; all = stopAllCount;
            }
            string id = set.OutputId, name = set.OutputName, mid = set.MonitorId, mname = set.MonitorName;
            if (string.IsNullOrEmpty(id)) { Report("Choose an output device first."); return; }
            if (file == null) file = item.Next();
            if (file == null) { Report(item.Name + ": audio file not found"); return; }
            Log.Write("Play " + item.Name + " (" + why + ")" + (item.Files.Count > 1 ? ": " + Path.GetFileName(file.Path) : ""));
            Start(delegate
            {
                Clip c;
                try { c = Get(file.Path); }
                catch (Exception ex) { Report(item.Name + ": " + ex.Message); return; }
                var main = new Voice(this, item, c, id, name) { Source = file };
                var second = !string.IsNullOrEmpty(mid) && mid != id ? new Voice(this, item, c, mid, mname) { Source = file } : null;
                lock (voices)
                {
                    if (item.StopCount != ticket || stopAllCount != all) return;     // stopped while it was loading
                    voices.Add(main); if (second != null) voices.Add(second);
                }
                Fire(); Start(main.Run); if (second != null) Start(second.Run);
            });
        }

        // Where only the user listens: "Also play on", else the Windows default device. Null if that is the soundboard output.
        AudioDevice VoiceDevice()
        {
            if (!string.IsNullOrEmpty(set.MonitorId)) return new AudioDevice { Id = set.MonitorId, Name = set.MonitorName };
            IMMDevice d; string id;
            ((IMMDeviceEnumerator)new MMDeviceEnumerator()).GetDefaultAudioEndpoint(0, 1, out d); d.GetId(out id);
            return id == set.OutputId ? null : new AudioDevice { Id = id, Name = NameOf(d) };
        }
        public string VoiceDeviceName() { try { var d = VoiceDevice(); return d == null ? null : d.Name; } catch (COMException) { return null; } }

        // Speaks and returns when done. The device is looked up each time because putting a headset on can change it.
        public void Say(string text, Func<bool> cancelled)
        {
            var ms = new MemoryStream();
            using (var s = new System.Speech.Synthesis.SpeechSynthesizer())
            {
                s.SetOutputToAudioStream(ms, new System.Speech.AudioFormat.SpeechAudioFormatInfo(22050, System.Speech.AudioFormat.AudioBitsPerSample.Sixteen, System.Speech.AudioFormat.AudioChannel.Mono));
                s.Speak(text);
            }
            var data = new short[ms.Length / 2]; Buffer.BlockCopy(ms.ToArray(), 0, data, 0, data.Length * 2);
            PlayPrivately(new SoundItem { Name = "Voice" }, new Clip { Rate = 22050, Channels = 1, Data = data }, cancelled);
        }
        public void Preview(SoundItem item)
        {
            if (item.Files.Count == 0) return;
            try { PlayPrivately(item, Get(item.Files[0].Path), null); } catch (Exception ex) { Report(item.Name + ": " + ex.Message); }
        }
        void PlayPrivately(SoundItem item, Clip c, Func<bool> cancelled)
        {
            var d = VoiceDevice(); if (d == null) { Report("No private device for the voice. Choose one under Also play on."); return; }
            var v = new Voice(this, item, c, d.Id, d.Name) { IgnoreMaster = cancelled != null };
            Launch(v);
            if (cancelled == null) return;
            while (true) { lock (voices) if (!voices.Contains(v)) return; if (cancelled()) v.Stop(); Thread.Sleep(20); }
        }

        void Launch(Voice v) { lock (voices) voices.Add(v); Fire(); Start(v.Run); }

        int stopAllCount;
        public bool Stop(SoundItem item)
        {
            bool any = false;
            lock (voices) { item.StopCount++; foreach (var v in voices) if (v.Item == item) { v.Stop(); any = true; } }
            return any;
        }
        public void StopAll() { lock (voices) { stopAllCount++; foreach (var v in voices) v.Stop(); } }
        public bool IsPlaying(SoundItem i) { lock (voices) return voices.Exists(delegate(Voice v) { return v.Item == i; }); }
        internal void Done(Voice v) { lock (voices) voices.Remove(v); Fire(); }
        void Fire() { var h = Changed; if (h != null) h(); }
        internal void Report(string m) { Log.Write("ERROR " + m); var h = Error; if (h != null) h(m); }
    }
}
