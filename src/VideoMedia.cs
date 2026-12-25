// Video decoding through Media Foundation (handles everything Windows' own Media Player app does).
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

class VideoMedia : Media
{
    readonly object gate = new object();
    readonly string path;
    readonly bool sound;
    readonly int volume;    // percent
    volatile bool stop;
    Bitmap latest;      // most recent decoded frame, guarded by gate
    Windows.Media.Playback.MediaPlayer audio;

    public override bool Animated { get { return true; } }

    public VideoMedia(string path, bool sound, int volume)
    {
        this.path = path;
        this.sound = sound;
        this.volume = volume;
        var t = new Thread(Decode) { IsBackground = true, Name = "video" };
        t.SetApartmentState(ApartmentState.MTA);
        t.Start();
    }

    public override Bitmap Draw(double seconds, int w, int h, string fit)
    {
        var bmp = new Bitmap(w, h, PixelFormat.Format24bppRgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.Clear(Color.Black);
            g.InterpolationMode = InterpolationMode.Bilinear;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            lock (gate)
                if (latest != null) g.DrawImage(latest, Place(latest.Width, latest.Height, w, h, fit));
        }
        return bmp;
    }

    public override void Dispose()
    {
        stop = true;    // the decoder thread cleans up after itself
    }

    void Decode()
    {
        IMFSourceReader reader = null;
        try
        {
            Mf.Check(Mf.MFStartup(0x00020070, 1));
            IMFAttributes options;
            Mf.Check(Mf.MFCreateAttributes(out options, 1));
            options.SetUINT32(Mf.AdvancedProcessing, 1);
            Mf.Check(Mf.MFCreateSourceReaderFromURL(path, options, out reader));
            reader.SetStreamSelection(Mf.AllStreams, false);
            reader.SetStreamSelection(Mf.Video, true);

            IMFMediaType native;
            reader.GetNativeMediaType(Mf.Video, 0, out native);
            long size;
            Mf.Check(native.GetUINT64(Mf.FrameSize, out size));
            int w = (int)(size >> 32), h = (int)size, rotation;
            if (native.GetUINT32(Mf.Rotation, out rotation) != 0) rotation = 0;
            if (rotation == 90 || rotation == 270) { int x = w; w = h; h = x; }   // Windows turns phone clips upright; ask for a frame of that shape

            // Let the decoder shrink big videos; the deck is only 800x480.
            double shrink = Math.Min(1, 960.0 / Math.Max(w, h));
            int ow = Math.Max(2, (int)(w * shrink) & ~1), oh = Math.Max(2, (int)(h * shrink) & ~1);
            if (SetOutput(reader, ow, oh) != 0) Mf.Check(SetOutput(reader, 0, 0));
            int stride;
            ReadFormat(reader, out ow, out oh, out stride);
            Log.Write("video " + w + "x" + h + " -> " + ow + "x" + oh + " stride " + stride + " rotation " + rotation);

            if (sound)
            {
                audio = new Windows.Media.Playback.MediaPlayer();
                audio.Volume = 0.5 * Math.Pow(volume / 100.0, 1.17);   // tuned by ear: 100% is half of full signal, because full signal is too loud
                audio.Source = Windows.Media.Core.MediaSource.CreateFromUri(new Uri(path));
                audio.Play();
            }

            var clock = System.Diagnostics.Stopwatch.StartNew();
            double offset = 0;  // clock time at which position 0 of the video plays
            bool any = false;
            while (!stop)
            {
                int stream, flags;
                long time;
                IMFSample sample;
                Mf.Check(reader.ReadSample(Mf.Video, 0, out stream, out flags, out time, out sample));
                if ((flags & 1) != 0) throw new InvalidDataException("the file is damaged");
                if ((flags & 0x20) != 0) ReadFormat(reader, out ow, out oh, out stride);
                if (sample != null)
                {
                    double at = time / 1e7, now = clock.Elapsed.TotalSeconds - offset;
                    if (!any) { offset += now - at; now = at; }
                    if (now - at > 1) { offset += now - at; now = at; }     // can't keep up: slow down rather than freeze
                    while (!stop && at > now)
                    {
                        Thread.Sleep((int)Math.Min(50, Math.Ceiling((at - now) * 1000)));
                        now = clock.Elapsed.TotalSeconds - offset;
                    }
                    if (!stop && (!any || now - at < 0.2)) Keep(sample, ow, oh, stride);
                    any = true;
                    Ready = true;
                    Marshal.ReleaseComObject(sample);
                }
                if ((flags & 2) != 0)   // end: loop
                {
                    if (!any) throw new InvalidDataException("no picture in this file");
                    var start = new PropVariant { type = 20 };
                    var none = Guid.Empty;
                    Mf.Check(reader.SetCurrentPosition(ref none, ref start));
                    offset = clock.Elapsed.TotalSeconds;
                    if (audio != null) { audio.PlaybackSession.Position = TimeSpan.Zero; audio.Play(); }
                }
            }
        }
        catch (Exception e)
        {
            Log.Write("video: " + e);
            Error = e.Message;
        }
        finally
        {
            if (audio != null) audio.Dispose();
            if (reader != null) Marshal.FinalReleaseComObject(reader);
            lock (gate) if (stop && latest != null) { latest.Dispose(); latest = null; }
        }
    }

    static int SetOutput(IMFSourceReader reader, int w, int h)
    {
        IMFMediaType type;
        Mf.Check(Mf.MFCreateMediaType(out type));
        type.SetGUID(Mf.MajorType, Mf.VideoType);
        type.SetGUID(Mf.SubType, Mf.Rgb32);
        if (w > 0) type.SetUINT64(Mf.FrameSize, ((long)w << 32) | (uint)h);
        return reader.SetCurrentMediaType(Mf.Video, IntPtr.Zero, type);
    }

    static void ReadFormat(IMFSourceReader reader, out int w, out int h, out int stride)
    {
        IMFMediaType type;
        Mf.Check(reader.GetCurrentMediaType(Mf.Video, out type));
        long size;
        Mf.Check(type.GetUINT64(Mf.FrameSize, out size));
        w = (int)(size >> 32);
        h = (int)size;
        if (type.GetUINT32(Mf.Stride, out stride) != 0 || stride == 0) stride = w * 4;
    }

    void Keep(IMFSample sample, int w, int h, int stride)
    {
        IMFMediaBuffer buffer;
        Mf.Check(sample.ConvertToContiguousBuffer(out buffer));
        IntPtr data;
        int max, length;
        Mf.Check(buffer.Lock(out data, out max, out length));
        try
        {
            if (length < Math.Abs(stride) * h) return;
            IntPtr first = stride < 0 ? data + -stride * (h - 1) : data;
            using (var view = new Bitmap(w, h, stride, PixelFormat.Format32bppRgb, first))
            {
                var copy = new Bitmap(w, h, PixelFormat.Format32bppRgb);
                using (var g = Graphics.FromImage(copy)) { g.CompositingMode = CompositingMode.SourceCopy; g.DrawImageUnscaled(view, 0, 0); }
                lock (gate) { if (latest != null) latest.Dispose(); latest = copy; }
            }
        }
        finally { buffer.Unlock(); Marshal.ReleaseComObject(buffer); }
    }
}

[StructLayout(LayoutKind.Sequential)]
struct PropVariant { public short type, r1, r2, r3; public long value, value2; }

static class Mf
{
    public const int Video = unchecked((int)0xFFFFFFFC), AllStreams = unchecked((int)0xFFFFFFFE);
    public static Guid MajorType = new Guid("48eba18e-f8c9-4687-bf11-0a74c9f96a8f");
    public static Guid SubType = new Guid("f7e34c9a-42e8-4714-b74b-cb29d72c35e5");
    public static Guid VideoType = new Guid("73646976-0000-0010-8000-00aa00389b71");
    public static Guid Rgb32 = new Guid("00000016-0000-0010-8000-00aa00389b71");
    public static Guid FrameSize = new Guid("1652c33d-d6b2-4012-b834-72030849a37d");
    public static Guid Stride = new Guid("644b4e48-1e02-4516-b0eb-c01ca9d49ac6");
    public static Guid Rotation = new Guid("c380465d-2271-428c-9b83-ecea3b4a85c1");
    public static Guid AdvancedProcessing = new Guid("0f81da2c-b537-4672-a8b2-a681b17307a3");

    [DllImport("mfplat.dll")] public static extern int MFStartup(int version, int flags);
    [DllImport("mfplat.dll")] public static extern int MFCreateAttributes(out IMFAttributes a, int size);
    [DllImport("mfplat.dll")] public static extern int MFCreateMediaType(out IMFMediaType t);
    [DllImport("mfreadwrite.dll", CharSet = CharSet.Unicode)]
    public static extern int MFCreateSourceReaderFromURL(string url, IMFAttributes a, out IMFSourceReader r);

    public static void Check(int hr, [System.Runtime.CompilerServices.CallerLineNumber] int line = 0)
    {
        if (hr >= 0) return;
        Log.Write("media call at VideoMedia.cs:" + line + " failed: 0x" + hr.ToString("X8"));
        Marshal.ThrowExceptionForHR(hr);
    }
}

// Only the methods used here have real signatures; the _n ones hold their place in the COM vtable.
[ComImport, Guid("2cd2d921-c447-44a7-a13c-4adabfc247e3"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IMFAttributes
{
    void _0();
    void _1();
    void _2();
    void _3();
    [PreserveSig] int GetUINT32([MarshalAs(UnmanagedType.LPStruct)] Guid k, out int v);
    [PreserveSig] int GetUINT64([MarshalAs(UnmanagedType.LPStruct)] Guid k, out long v);
    void _6();
    void _7();
    void _8();
    void _9();
    void _10();
    void _11();
    void _12();
    void _13();
    void _14();
    void _15();
    void _16();
    void _17();
    void SetUINT32([MarshalAs(UnmanagedType.LPStruct)] Guid k, int v);
    void SetUINT64([MarshalAs(UnmanagedType.LPStruct)] Guid k, long v);
    void _20();
    void SetGUID([MarshalAs(UnmanagedType.LPStruct)] Guid k, [MarshalAs(UnmanagedType.LPStruct)] Guid v);
    void _22();
    void _23();
    void _24();
    void _25();
    void _26();
    void _27();
    void _28();
    void _29();
}

[ComImport, Guid("44ae0fa8-ea31-4109-8d2e-4cae4997c555"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IMFMediaType
{
    void _0();
    void _1();
    void _2();
    void _3();
    [PreserveSig] int GetUINT32([MarshalAs(UnmanagedType.LPStruct)] Guid k, out int v);
    [PreserveSig] int GetUINT64([MarshalAs(UnmanagedType.LPStruct)] Guid k, out long v);
    void _6();
    void _7();
    void _8();
    void _9();
    void _10();
    void _11();
    void _12();
    void _13();
    void _14();
    void _15();
    void _16();
    void _17();
    void SetUINT32([MarshalAs(UnmanagedType.LPStruct)] Guid k, int v);
    void SetUINT64([MarshalAs(UnmanagedType.LPStruct)] Guid k, long v);
    void _20();
    void SetGUID([MarshalAs(UnmanagedType.LPStruct)] Guid k, [MarshalAs(UnmanagedType.LPStruct)] Guid v);
    void _22();
    void _23();
    void _24();
    void _25();
    void _26();
    void _27();
    void _28();
    void _29();
}

[ComImport, Guid("c40a00f2-b93a-4d80-ae8c-5a1c634f58e4"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IMFSample
{
    void _0();
    void _1();
    void _2();
    void _3();
    [PreserveSig] int GetUINT32([MarshalAs(UnmanagedType.LPStruct)] Guid k, out int v);
    [PreserveSig] int GetUINT64([MarshalAs(UnmanagedType.LPStruct)] Guid k, out long v);
    void _6();
    void _7();
    void _8();
    void _9();
    void _10();
    void _11();
    void _12();
    void _13();
    void _14();
    void _15();
    void _16();
    void _17();
    void SetUINT32([MarshalAs(UnmanagedType.LPStruct)] Guid k, int v);
    void SetUINT64([MarshalAs(UnmanagedType.LPStruct)] Guid k, long v);
    void _20();
    void SetGUID([MarshalAs(UnmanagedType.LPStruct)] Guid k, [MarshalAs(UnmanagedType.LPStruct)] Guid v);
    void _22();
    void _23();
    void _24();
    void _25();
    void _26();
    void _27();
    void _28();
    void _29();
    void _30();
    void _31();
    void _32();
    void _33();
    void _34();
    void _35();
    void _36();
    void _37();
    [PreserveSig] int ConvertToContiguousBuffer(out IMFMediaBuffer b);
}

[ComImport, Guid("045fa593-8799-42b8-bc8d-8968c6453507"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IMFMediaBuffer
{
    [PreserveSig] int Lock(out IntPtr data, out int max, out int length);
    [PreserveSig] int Unlock();
}

[ComImport, Guid("70ae66f2-c809-4e4f-8915-bdcb406b7993"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IMFSourceReader
{
    void _0();
    void SetStreamSelection(int stream, bool on);
    void GetNativeMediaType(int stream, int index, out IMFMediaType t);
    [PreserveSig] int GetCurrentMediaType(int stream, out IMFMediaType t);
    [PreserveSig] int SetCurrentMediaType(int stream, IntPtr reserved, IMFMediaType t);
    [PreserveSig] int SetCurrentPosition(ref Guid format, ref PropVariant position);
    [PreserveSig] int ReadSample(int stream, int flags, out int actual, out int streamFlags, out long time, out IMFSample sample);
}
