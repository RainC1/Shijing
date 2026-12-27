using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows.Threading;

namespace Shijing
{
    internal static class GifTests
    {
        private static void Check(bool condition, string message)
        {
            if (!condition) throw new Exception(message);
        }

        // Test GIF: a 3x1 canvas, a global RGB palette and short subrectangles.
        // Insert a clear code before each index, so every LZW code has 3 bits.
        private static void Patch(BinaryWriter w, int x, int disposal, params int[] colors)
        {
            w.Write(new byte[] { 0x21, 0xf9, 4, (byte)(disposal * 4 + 1), 8, 0, 0, 0 });
            w.Write(new byte[] { 0x2c, (byte)x, 0, 0, 0, (byte)colors.Length, 0, 1, 0, 0, 2 });
            int bits = 0, n = 0;
            foreach (int c in colors)
            {
                bits |= (4 | (c << 3)) << n;
                n += 6;
            }
            bits |= 5 << n;
            int count = (n + 3 + 7) / 8;
            w.Write((byte)count);
            for (int i = 0; i < count; i++) w.Write((byte)(bits >> (i * 8)));
            w.Write((byte)0);
        }

        private static void Generate(string path, bool moving, int repeats)
        {
            using (var w = new BinaryWriter(File.Create(path)))
            {
                w.Write(Encoding.ASCII.GetBytes("GIF89a"));
                w.Write(new byte[] { 3, 0, 1, 0, 0x81, 0, 0,
                    0, 0, 0, 255, 0, 0, 0, 255, 0, 0, 0, 255 });
                if (moving)
                {
                    w.Write(new byte[] { 0x21, 0xff, 11 });
                    w.Write(Encoding.ASCII.GetBytes("NETSCAPE2.0"));
                    w.Write(new byte[] { 3, 1, (byte)repeats, 0, 0 });
                }
                Patch(w, 0, 1, 1, 1, 1);
                if (moving)
                {
                    Patch(w, 0, 3, 2, 0);
                    Patch(w, 1, 2, 3);
                    Patch(w, 2, 1, 2);
                }
                w.Write((byte)0x3b);
            }
        }

        private static void Pump(int ms)
        {
            var f = new DispatcherFrame();
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) };
            timer.Tick += delegate { timer.Stop(); f.Continue = false; };
            timer.Start();
            Dispatcher.PushFrame(f);
        }

        [STAThread]
        private static void Main()
        {
            string path = Path.Combine(Path.GetTempPath(), "shijing-" + Guid.NewGuid() + ".gif");
            try
            {
                int ui = Thread.CurrentThread.ManagedThreadId;
                var frames = new List<int[]>();
                var times = new List<long>();
                var clock = Stopwatch.StartNew();
                Generate(path, true, 1);
                using (var player = new GifPlayback(path, frame =>
                {
                    Check(ui == Thread.CurrentThread.ManagedThreadId && frame.IsFrozen, "wrong UI thread or frame");
                    var colors = new int[3];
                    frame.CopyPixels(colors, 12, 0);
                    frames.Add(colors);
                    times.Add(clock.ElapsedMilliseconds);
                }))
                {
                    Pump(1400);
                    Check(frames.Count == 8, "expected two passes, received " + frames.Count + " frames");
                    const int red = -65536, green = -16711936, blue = -16776961;
                    var expected = new[] { new[] {red, red, red}, new[] {green, red, red},
                        new[] {red, blue, red}, new[] {red, 0, green} };
                    for (int i = 0; i < frames.Count; ++i)
                    {
                        for (int x = 0; x < 3; x++)
                            Check(frames[i][x] == expected[i % 4][x], "incorrect disposal or alpha");
                        if (i > 0) Check(times[i] - times[i - 1] >= 70, "frame advanced too early");
                    }
                    Check(!player.IsAnimated, "loop did not stop");
                }
                int count = 0;
                Generate(path, true, 0);
                var loop = new GifPlayback(path, frame => count++);
                Pump(250);
                loop.Paused = true;
                int pausedAt = count;
                Check(pausedAt > 0 && loop.IsAnimated, "not playing");
                using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.None)) { }
                Pump(210);
                Check(pausedAt == count, "pause failed");
                loop.Paused = false;
                Pump(250);
                Check(count > pausedAt, "resume failed");
                loop.Dispose();
                int end = count;
                Pump(150);
                Check(count == end && !loop.IsAnimated, "callback after release");
                Generate(path, false, 0);
                using (var still = new GifPlayback(path, image => count++)) Pump(150);
                File.WriteAllBytes(path, new byte[100]);
                using (var broken = new GifPlayback(path, image => count++)) Pump(150);
                Check(count == end, "invalid or static image incorrectly animated");
                Console.WriteLine("PASS compositing, alpha, both disposal modes, timing, loop, thread, pause/resume, file access and disposal");
            }
            finally { File.Delete(path); }
        }
    }
}
