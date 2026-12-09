using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using LivpVideoExporter;

internal static class ExporterTests
{
    private static int count;
    private static void Check(bool condition, string label)
    {
        if (!condition) throw new Exception("FAIL: " + label);
        count++; Console.WriteLine("PASS: " + label);
    }
    private static string Archive(string folder, string name, params KeyValuePair<string, byte[]>[] entries)
    {
        string path = Path.Combine(folder, name);
        using (ZipArchive archive = ZipFile.Open(path, ZipArchiveMode.Create))
            foreach (KeyValuePair<string, byte[]> pair in entries)
                using (Stream stream = archive.CreateEntry(pair.Key, CompressionLevel.Optimal).Open())
                    stream.Write(pair.Value, 0, pair.Value.Length);
        return path;
    }
    private static KeyValuePair<string, byte[]> Entry(string name, byte[] data)
    {
        return new KeyValuePair<string, byte[]>(name, data);
    }
    private static void Main(string[] args)
    {
        string root = Path.GetFullPath(args[0]);
        Directory.CreateDirectory(root);
        string input = Directory.CreateDirectory(Path.Combine(root, "测试源文件")).FullName;
        string output = Path.Combine(root, "中文输出 目录");
        byte[] movie = new byte[900000];
        new Random(42).NextBytes(movie);
        // The payload is intentionally synthetic: validate container extraction, not a codec.
        string source = Archive(input, "旅行 片段.livp", Entry("photo.heic", new byte[] { 1, 2, 3 }),
            Entry("nested/original.MOV", movie), Entry("__MACOSX/ghost.mov", new byte[] { 8 }),
            Entry("._resource.mov", new byte[] { 9 }));
        long done = 0, total = 0;
        List<string> results = Exporter.Export(source, output, CancellationToken.None, delegate(long d, long t) { done = d; total = t; });
        Check(results.Count == 1 && results[0].EndsWith("旅行 片段.mov"), "Chinese names, nested video, uppercase extension and metadata filtering");
        Check(File.ReadAllBytes(results[0]).SequenceEqual(movie), "Exported bytes exactly match the original video");
        Check(done == movie.Length && total == movie.Length, "Progress reaches the video byte count");
        Check(File.Exists(source), "Source archive is preserved");
        results = Exporter.Export(source, output, CancellationToken.None, null);
        Check(results[0].EndsWith("旅行 片段 (2).mov"), "Existing output is kept and a numbered file is created");
        string multi = Archive(input, "多个.LIVP", Entry("../../escape.mp4", new byte[] { 4, 5 }),
            Entry("folder/other.m4v", new byte[] { 6, 7 }));
        results = Exporter.Export(multi, output, CancellationToken.None, null);
        Check(results.Count == 2 && results.All(path => Path.GetDirectoryName(path) == output)
            && results[0].EndsWith("多个.mp4") && results[1].EndsWith("多个_2.m4v"), "Multiple videos and archive traversal paths stay in the chosen folder");
        string empty = Archive(input, "纯照片.livp", Entry("photo.heic", movie), Entry("empty.mov", new byte[0]));
        bool rejected = false;
        try { Exporter.Export(empty, output, CancellationToken.None, null); } catch (InvalidDataException) { rejected = true; }
        Check(rejected, "Photo-only and zero-length video archive is rejected");
        string broken = Path.Combine(input, "损坏.livp");
        File.WriteAllText(broken, "not a zip");
        rejected = false;
        try { Exporter.Export(broken, output, CancellationToken.None, null); } catch (InvalidDataException) { rejected = true; }
        Check(rejected, "Invalid container is rejected");
        string cancelledFolder = Path.Combine(root, "cancelled");
        using (CancellationTokenSource cancellation = new CancellationTokenSource())
        {
            rejected = false;
            try { Exporter.Export(source, cancelledFolder, cancellation.Token, delegate(long d, long t) { cancellation.Cancel(); }); }
            catch (OperationCanceledException) { rejected = true; }
            Check(rejected && Directory.GetFiles(cancelledFolder).Length == 0, "Mid-copy cancellation removes the incomplete temporary file");
        }
        string blocked = Path.Combine(root, "not-a-folder");
        File.WriteAllText(blocked, "keep");
        rejected = false;
        try { Exporter.Export(source, blocked, CancellationToken.None, null); } catch (IOException) { rejected = true; }
        Check(rejected && File.ReadAllText(blocked) == "keep", "Invalid output location leaves existing data intact");
        string concurrent = Path.Combine(root, "concurrent");
        Task<List<string>>[] tasks = Enumerable.Range(0, 5).Select(index => Task.Run(() =>
            Exporter.Export(source, concurrent, CancellationToken.None, null))).ToArray();
        Task.WaitAll(tasks);
        Check(tasks.SelectMany(task => task.Result).Distinct().Count() == 5
            && Directory.GetFiles(concurrent).All(path => File.ReadAllBytes(path).SequenceEqual(movie)),
            "Concurrent exports never overwrite each other");
        Check(Directory.GetFiles(output, "*.tmp").Length == 0, "Successful exports leave no temporary files");

        results = Exporter.Export(source, output, ExportMode.Photo, CancellationToken.None, null);
        Check(results.Count == 1 && results[0].EndsWith("旅行 片段.heic")
            && File.ReadAllBytes(results[0]).SequenceEqual(new byte[] { 1, 2, 3 }) && File.Exists(source),
            "Photo mode extracts the original image after video export and preserves the LIVP source");
        results = Exporter.Export(empty, output, ExportMode.Photo, CancellationToken.None, null);
        Check(results.Count == 1 && File.ReadAllBytes(results[0]).SequenceEqual(movie),
            "Photo-only LIVP succeeds in photo mode");
        string manyPhotos = Archive(input, "照片集合.livp", Entry("../outside.JPG", new byte[] { 11, 12 }),
            Entry("nested/image.PNG", new byte[] { 13 }), Entry("nested/__MACOSX/ghost.jpg", movie),
            Entry("nested/._ghost.HEIC", movie), Entry("video.mov", movie));
        results = Exporter.Export(manyPhotos, output, ExportMode.Photo, CancellationToken.None, null);
        Check(results.Count == 2 && results.All(path => Path.GetDirectoryName(path) == output)
            && results[0].EndsWith("照片集合.jpg") && results[1].EndsWith("照片集合_2.png"),
            "Photo mode filters videos and nested metadata while containing archive paths");
        rejected = false;
        try { Exporter.Export(multi, output, ExportMode.Photo, CancellationToken.None, null); }
        catch (InvalidDataException) { rejected = true; }
        Check(rejected, "Video-only LIVP reports no photo in photo mode");

        foreach (ExportMode mode in new[] { ExportMode.Video, ExportMode.Photo })
        {
            string photo = Path.Combine(input, "原照片 " + mode + ".JPG");
            File.WriteAllBytes(photo, movie);
            results = Exporter.Export(photo, output, mode, CancellationToken.None, null);
            Check(!File.Exists(photo) && results.Count == 1 && Path.GetFileName(results[0]) == Path.GetFileName(photo)
                && File.ReadAllBytes(results[0]).SequenceEqual(movie),
                "Ordinary photo is moved with unchanged bytes and filename in " + mode + " mode");
        }
        string collisionSource = Path.Combine(input, "同名照片.png");
        string collisionTarget = Path.Combine(output, "同名照片.png");
        File.WriteAllBytes(collisionSource, movie);
        File.WriteAllBytes(collisionTarget, new byte[] { 99 });
        results = Exporter.Export(collisionSource, output, ExportMode.Photo, CancellationToken.None, null);
        Check(!File.Exists(collisionSource) && results[0].EndsWith("同名照片 (2).png")
            && File.ReadAllBytes(collisionTarget).SequenceEqual(new byte[] { 99 })
            && File.ReadAllBytes(results[0]).SequenceEqual(movie),
            "Photo move numbers collisions without overwriting either photo");
        int countBefore = Directory.GetFiles(output).Length;
        results = Exporter.Export(collisionTarget, output + Path.DirectorySeparatorChar, ExportMode.Video, CancellationToken.None, null);
        Check(results[0] == collisionTarget && Directory.GetFiles(output).Length == countBefore
            && File.ReadAllBytes(collisionTarget).SequenceEqual(new byte[] { 99 }),
            "Photo already in the destination remains in place without duplicates");
        string cancelPhoto = Path.Combine(input, "取消移动.heic");
        File.WriteAllBytes(cancelPhoto, movie);
        using (CancellationTokenSource cancellation = new CancellationTokenSource())
        {
            cancellation.Cancel(); rejected = false;
            try { Exporter.Export(cancelPhoto, output, ExportMode.Photo, cancellation.Token, null); }
            catch (OperationCanceledException) { rejected = true; }
            Check(rejected && File.ReadAllBytes(cancelPhoto).SequenceEqual(movie)
                && !File.Exists(Path.Combine(output, Path.GetFileName(cancelPhoto))),
                "Cancellation before moving a photo preserves its source");
        }
        rejected = false;
        try { Exporter.Export(cancelPhoto, blocked, ExportMode.Video, CancellationToken.None, null); }
        catch (IOException) { rejected = true; }
        Check(rejected && File.ReadAllBytes(cancelPhoto).SequenceEqual(movie),
            "Photo source remains intact when destination creation fails");
        string lockedPhoto = Path.Combine(input, "占用中.webp");
        File.WriteAllBytes(lockedPhoto, movie);
        using (FileStream locked = new FileStream(lockedPhoto, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            rejected = false;
            try { Exporter.Export(lockedPhoto, output, ExportMode.Photo, CancellationToken.None, null); }
            catch (IOException) { rejected = true; }
            Check(rejected && File.Exists(lockedPhoto) && !File.Exists(Path.Combine(output, Path.GetFileName(lockedPhoto))),
                "Locked photo reports move failure and retains the source");
        }
        Check(new[] { "a.JPG", "a.HeIc", "a.png", "a.webp", "a.tiff", "a.avif", "a.dng", "a.LIVP" }
            .All(Exporter.IsSupportedInput) && !Exporter.IsSupportedInput("a.txt") && !Exporter.IsSupportedInput("a.mov"),
            "Input detection accepts photos and LIVP independently of case");
        Console.WriteLine("All " + count + " checks passed. Fixtures: " + root);
    }
}
