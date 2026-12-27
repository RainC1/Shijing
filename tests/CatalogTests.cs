using System;
using System.IO;
using System.Linq;
using System.Threading;

namespace Shijing {
    // Compile alongside PhotoCatalog.cs and ImageDecoder.cs, without the GUI.
    internal static class CatalogTests {
        private static void Check(bool ok, string message) {
            if (!ok) throw new Exception(message);
            Console.WriteLine("PASS " + message);
        }

        private static string[] Read(params string[] inputs) {
            return PhotoCatalog.Collect(inputs, CancellationToken.None).ToArray();
        }

        public static void Main() {
            string root = Path.Combine(Path.GetTempPath(), "拾景 看图 " + Guid.NewGuid().ToString("N"));
            string sub = Path.Combine(root, "子目录"), empty = Path.Combine(root, "空目录");
            string one = Path.Combine(root, "图 1.jpg"), two = Path.Combine(root, "图 2.PNG"),
                ten = Path.Combine(root, "图 10.gif"), text = Path.Combine(root, "说明.txt"),
                child = Path.Combine(sub, "子图.tiff");
            string[] files = { ten, text, child, two, one };
            Directory.CreateDirectory(sub);
            Directory.CreateDirectory(empty);
            try {
                foreach (string file in files) File.WriteAllText(file, "fixture");
                Check(PhotoCatalog.First(new[] { two }) == two, "explicit first image");
                Check(PhotoCatalog.First(new[] { root, one }) == null, "deferred folder scan");
                Check(Read(two).SequenceEqual(new[] { one, two, ten }), "natural order and siblings");
                Check(Read(root).SequenceEqual(new[] { one, two, ten }), "nonrecursive folder");
                Check(Read(ten, one, ten, text).SequenceEqual(new[] { ten, one }), "selection order");
                Check(Read(two, two.ToLowerInvariant()).SequenceEqual(new[] { two }), "case-insensitive deduplication");
                Check(Read(sub, one, root, root + "\\").SequenceEqual(new[] { child, one, two, ten }),
                    "multiple folders and overlap");
                Check(Read(text, two).SequenceEqual(new[] { two }), "no expansion for mixed input");
                foreach (string input in new[] { empty, text, Path.Combine(sub, "missing.jpg") }) {
                    try { Read(input); throw new Exception("expected a user-facing error"); }
                    catch (IOException ex) { Check(ex.Message.Any(c => c >= 0x4e00), "localized error"); }
                }
                try {
                    PhotoCatalog.Collect(new[] { root }, new CancellationToken(true));
                    throw new Exception("expected cancellation");
                } catch (OperationCanceledException) { Console.WriteLine("PASS cancellation"); }
                Check(files.All(file => File.ReadAllText(file) == "fixture"), "input files preserved");
            } finally {
                // Only files made by this test, in this run's unique temp directory.
                foreach (string file in files) File.Delete(file);
                Directory.Delete(sub);
                Directory.Delete(empty);
                Directory.Delete(root);
            }
        }
    }
}
