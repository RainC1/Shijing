using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Shijing
{
    // A single worker owns the WIC decoder. Only frozen, fully composited frames
    // leave it. The normal viewer's still image remains the fallback.
    internal sealed class GifPlayback : IDisposable
    {
        private const int MaxFileBytes = 64 * 1024 * 1024;
        private const int MaxCanvasPixels = 4096 * 2160;
        private const int MaxFrames = 4096;
        private readonly Dispatcher dispatcher = Dispatcher.CurrentDispatcher;
        private readonly object gate = new object();
        private readonly Stopwatch clock = Stopwatch.StartNew();
        private volatile bool disposed;
        private volatile bool animated;
        private bool paused;
        private Action<BitmapSource> display;

        internal GifPlayback(string path, Action<BitmapSource> onFrame, Action finished = null)
        {
            if (onFrame == null) throw new ArgumentNullException("onFrame");
            display = onFrame;
            Task.Factory.StartNew(() => {
                Run(path);
                if(finished!=null&&!disposed&&!dispatcher.HasShutdownStarted)
                    dispatcher.BeginInvoke(new Action(()=>{if(!disposed)finished();}));
            }, CancellationToken.None,
                TaskCreationOptions.LongRunning, TaskScheduler.Default);
        }

        internal bool IsAnimated { get { return animated && !disposed; } }
        internal bool Paused
        {
            get { lock (gate) return paused; }
            set
            {
                lock (gate)
                {
                    if (disposed || paused == value) return;
                    paused = value;
                    if (paused) clock.Stop(); else clock.Start();
                    Monitor.PulseAll(gate);
                }
            }
        }

        public void Dispose()
        {
            // Never join the worker from the UI thread: a frame may be en route.
            lock (gate)
            {
                disposed = true;
                display = null;
                Monitor.PulseAll(gate);
            }
        }

        private bool WaitUntil(long deadline)
        {
            lock (gate)
            {
                while (!disposed)
                {
                    long remaining = deadline - clock.ElapsedMilliseconds;
                    if (!paused && remaining <= 0) return true;
                    Monitor.Wait(gate, paused ? Timeout.Infinite : (int)remaining);
                }
                return false;
            }
        }

        private sealed class Patch
        {
            public int X, Y, W, H, Disposal;
            public int Delay = 100;
            public bool Transparent;
        }

        private sealed class Movie
        {
            public int Width, Height, Background, MaxPatch;
            public int Passes = 1; // No loop extension means play once; zero means repeat.
            public readonly List<Patch> Frames = new List<Patch>();
        }

        private static void SkipBlocks(BinaryReader reader)
        {
            int count;
            while ((count = reader.ReadByte()) != 0) reader.BaseStream.Position += count;
        }

        // Read the GIF container, not the compressed image data. This also checks
        // the dimensions before asking WIC to allocate any pixel buffers.
        private Movie Inspect(MemoryStream stream)
        {
            var r = new BinaryReader(stream, Encoding.ASCII, true);
            string signature = Encoding.ASCII.GetString(r.ReadBytes(6));
            if (signature != "GIF87a" && signature != "GIF89a") return null;
            var movie = new Movie { Width = r.ReadUInt16(), Height = r.ReadUInt16() };
            if (movie.Width == 0 || movie.Height == 0 ||
                (long)movie.Width * movie.Height > MaxCanvasPixels) return null;
            int flags = r.ReadByte(), bgIndex = r.ReadByte();
            r.ReadByte();
            if ((flags & 128) != 0)
            {
                int entries = 2 << (flags & 7);
                for (int i = 0; i < entries; i++)
                {
                    int rgb = (r.ReadByte() << 16) | (r.ReadByte() << 8) | r.ReadByte();
                    if (i == bgIndex) movie.Background = unchecked((int)0xff000000) | rgb;
                }
            }
            Patch p = new Patch();
            while (!disposed)
            {
                int type = r.ReadByte();
                if (type == 0x3b) break;
                if (type == 0x21)
                {
                    int label = r.ReadByte();
                    if (label == 0xf9)
                    {
                        if (r.ReadByte() != 4) return null;
                        flags = r.ReadByte();
                        p.Disposal = (flags >> 2) & 7;
                        p.Transparent = (flags & 1) != 0;
                        int ms = r.ReadUInt16() * 10;
                        p.Delay = ms == 0 ? 100 : ms;
                        r.ReadByte();
                        if (r.ReadByte() != 0) return null;
                    }
                    else
                    {
                        if (label == 0xff)
                        {
                            string app = Encoding.ASCII.GetString(r.ReadBytes(r.ReadByte()));
                            if (app == "NETSCAPE2.0" || app == "ANIMEXTS1.0")
                            {
                                if (r.ReadByte() != 3 || r.ReadByte() != 1) return null;
                                int loops = r.ReadUInt16();
                                movie.Passes = loops == 0 ? 0 : loops + 1;
                            }
                        }
                        SkipBlocks(r);
                    }
                }
                else if (type == 0x2c)
                {
                    p.X = r.ReadUInt16(); p.Y = r.ReadUInt16();
                    p.W = r.ReadUInt16(); p.H = r.ReadUInt16();
                    if (p.W == 0 || p.H == 0 || p.X + p.W > movie.Width || p.Y + p.H > movie.Height ||
                        movie.Frames.Count >= MaxFrames) return null;
                    flags = r.ReadByte();
                    if ((flags & 128) != 0) stream.Position += 3 * (2 << (flags & 7));
                    r.ReadByte();
                    SkipBlocks(r);
                    movie.MaxPatch = Math.Max(movie.MaxPatch, p.W * p.H);
                    movie.Frames.Add(p);
                    p = new Patch();
                }
                else return null;
            }
            if (disposed || movie.Frames.Count < 2) return null;
            if (movie.Frames[0].Transparent) movie.Background = 0;
            stream.Position = 0;
            return movie;
        }

        private void Run(string path)
        {
            try
            {
                if (disposed || String.IsNullOrEmpty(path) || !Path.IsPathRooted(path) ||
                    path.StartsWith(@"\\", StringComparison.Ordinal) || path.StartsWith("//", StringComparison.Ordinal)) return;
                byte[] bytes;
                using (var file = new FileStream(path, FileMode.Open, FileAccess.Read,
                    FileShare.ReadWrite | FileShare.Delete, 65536, FileOptions.SequentialScan))
                {
                    long size = file.Length;
                    if (size < 13 || size > MaxFileBytes) return;
                    bytes = new byte[(int)size];
                    for (int offset = 0; offset < bytes.Length; )
                    {
                        if (disposed) return;
                        int n = file.Read(bytes, offset, Math.Min(65536, bytes.Length - offset));
                        if (n == 0) return;
                        offset += n;
                    }
                }
                using (var stream = new MemoryStream(bytes, false))
                {
                    Movie movie = Inspect(stream);
                    if (movie == null) return;
                    var decoder = new GifBitmapDecoder(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.None);
                    if (decoder.Frames.Count != movie.Frames.Count) return;
                    animated = true;
                    Play(movie, decoder);
                }
            }
            catch (Exception ex)
            {
                // Damaged files and a closing dispatcher must not take down the viewer.
                Debug.WriteLine(ex.Message);
            }
            finally { animated = false; }
        }

        private void Play(Movie movie, GifBitmapDecoder decoder)
        {
            int w = movie.Width, h = movie.Height;
            var canvas = new int[w * h];
            var pixels = new int[movie.MaxPatch];
            long deadline = 0;
            for (int pass = 0; movie.Passes == 0 || pass < movie.Passes; pass++)
            {
                for (int i = 0; i < canvas.Length; i++) canvas[i] = movie.Background;
                for (int i = 0; i < movie.Frames.Count; i++)
                {
                    if (disposed) return;
                    Patch p = movie.Frames[i];
                    BitmapFrame frame = decoder.Frames[i];
                    if (frame.PixelWidth != p.W || frame.PixelHeight != p.H) return;
                    var converted = new FormatConvertedBitmap(frame, PixelFormats.Bgra32, null, 0);
                    converted.CopyPixels(pixels, p.W * 4, 0);
                    // Replace consumed patch pixels with the background or undo data.
                    for (int y = 0; y < p.H; y++)
                    {
                        int dst = (p.Y + y) * w + p.X;
                        int src = y * p.W;
                        for (int x = 0; x < p.W; x++, src++, dst++)
                        {
                            int color = pixels[src];
                            if (p.Disposal == 3) pixels[src] = canvas[dst];
                            if ((color >> 24) != 0) canvas[dst] = color;
                        }
                    }
                    if (disposed) return;
                    BitmapSource image = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, canvas, w * 4);
                    image.Freeze();
                    bool sent = false;
                    while (!sent)
                    {
                        if (!WaitUntil(deadline) || dispatcher.HasShutdownStarted) return;
                        dispatcher.Invoke(new Action(() =>
                        {
                            if (disposed || Paused) return;
                            display(image);
                            sent = true;
                        }), DispatcherPriority.Background);
                    }
                    lock (gate) deadline = clock.ElapsedMilliseconds + p.Delay;
                    if (p.Disposal == 2 || p.Disposal == 3)
                    {
                        for (int y = 0; y < p.H; y++)
                        {
                            int dst = (p.Y + y) * w + p.X;
                            if (p.Disposal == 3) Array.Copy(pixels, y * p.W, canvas, dst, p.W);
                            else for (int x = 0; x < p.W; x++) canvas[dst + x] = p.Transparent ? 0 : movie.Background;
                        }
                    }
                }
            }
        }
    }
}
