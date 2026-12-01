using System;
using System.IO;
using System.Linq;
using CodeWalker.GameFiles;

namespace GtaAssetConverter.Spikes;

// M6 spike: list all entries of an RPF (debugging "CodeWalker shows nothing").
// Usage: spike-rpf-list <rpf-file>
internal static class Program
{
    private static int Main(string[] args)
    {
        if (args.Length < 1)
        {
            Console.Error.WriteLine("usage: spike-rpf-list <rpf>");
            return 2;
        }

        var rpf = new RpfFile(args[0], Path.GetFileName(args[0]));
        rpf.ScanStructure(_ => { }, s => Console.Error.WriteLine("scan: " + s));
        Console.WriteLine("exception: " + rpf.LastException);

        foreach (var entry in rpf.AllEntries)
        {
            var file = entry as RpfFileEntry;
            var version = (entry as RpfResourceFileEntry)?.Version;
            Console.WriteLine($"{entry.Path}  len={file?.FileSize}  v={version}");
        }

        // Nested RPFs (e.g. vehicles.rpf) are scanned as children.
        foreach (var child in rpf.Children)
        {
            Console.WriteLine($"--- {child.Path} (exception: {child.LastException}) ---");
            foreach (var entry in child.AllEntries)
            {
                var file = entry as RpfFileEntry;
                var version = (entry as RpfResourceFileEntry)?.Version;
                Console.WriteLine($"{entry.Path}  len={file?.FileSize}  v={version}");
            }
        }

        // --load <kind>: load a vehicle resource straight from its RPF entry
        // (the entry carries the resource version, so Gen9 files load correctly).
        var loadIndex = Array.FindIndex(args, a => a == "--load");
        if (loadIndex >= 0 && loadIndex + 1 < args.Length)
        {
            var kind = args[loadIndex + 1];
            foreach (var child in rpf.Children)
            {
                foreach (var entry in child.AllEntries.OfType<RpfResourceFileEntry>())
                {
                    if (!entry.NameLower.EndsWith("." + kind)) continue;

                    var data = rpf.ExtractFile(entry);
                    if (data is null)
                    {
                        Console.WriteLine("extract failed");
                        continue;
                    }

                    if (kind == "yft")
                    {
                        try
                        {
                            typeof(RpfManager).GetProperty("IsGen9")?.SetValue(null, true);
                        }
                        catch
                        {
                            // Older CodeWalker builds have no Gen9 support.
                        }

                        var yft = new YftFile();
                        yft.Load(data, entry);
                        var frag = yft.Fragment;
                        var drawable = frag?.Drawable;
                        Console.WriteLine($"loaded {entry.Path}: fragment={frag?.Name}");
                        Console.WriteLine($"  models: {drawable?.AllModels?.Length}");
                        Console.WriteLine($"  geometries: {drawable?.AllModels?.Sum(m => m?.Geometries?.Length ?? 0)}");
                        Console.WriteLine($"  shaders: {drawable?.ShaderGroup?.Shaders?.data_items?.Length}");
                    }
                    else if (kind == "ytd")
                    {
                        var ytd = new YtdFile();
                        ytd.Load(data, entry);
                        foreach (var t in ytd.TextureDict?.Textures?.data_items ?? Array.Empty<Texture>())
                        {
                            if (t is null) continue;
                            Console.WriteLine($"  texture {t.Name} {t.Width}x{t.Height}");
                        }
                    }
                }
            }
        }

        return rpf.LastException is null ? 0 : 1;
    }
}
