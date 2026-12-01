using System;
using System.IO;
using System.Linq;
using CodeWalker.GameFiles;

// M0 spike: extract selected files from an RPF (used to pull meta templates
// from the user's own addon pack for Control A). Read-only on the source.
// Usage: spike-rpf-extract <rpf-file> <output-folder> [ext-filter]

namespace GtaAssetConverter.Spikes
{
    internal static class Program
    {
        static int Main(string[] args)
        {
            if (args.Length < 2)
            {
                Console.Error.WriteLine("usage: spike-rpf-extract <rpf> <outdir> [extfilter]");
                return 2;
            }

            var rpfPath = args[0];
            var outdir = args[1];
            var filter = args.Length > 2 ? args[2] : ".xml";

            var rpf = new RpfFile(rpfPath, Path.GetFileName(rpfPath));
            rpf.ScanStructure((s) => { }, (s) => Console.Error.WriteLine("scan: " + s));
            if (rpf.LastException != null)
            {
                Console.Error.WriteLine("scan failed: " + rpf.LastException);
                return 1;
            }

            Directory.CreateDirectory(outdir);

            int n = 0;
            foreach (var entry in rpf.AllEntries)
            {
                var fe = entry as RpfFileEntry;
                if (fe == null) continue;
                if (!fe.NameLower.EndsWith(filter)) continue;

                var data = rpf.ExtractFile(fe);
                if (data == null) { Console.Error.WriteLine($"extract failed: {fe.Path}"); continue; }

                var dest = Path.Combine(outdir, fe.Path.Replace('\\', '_'));
                File.WriteAllBytes(dest, data);
                Console.WriteLine($"{fe.Path} -> {dest} ({data.Length} B)");
                n++;
            }

            // Nested RPFs (e.g. vehicles.rpf): extract from the children too
            // (the parent scan already scanned them).
            foreach (var child in rpf.Children)
            {
                foreach (var entry in child.AllEntries)
                {
                    var fe = entry as RpfFileEntry;
                    if (fe == null) continue;
                    if (!fe.NameLower.EndsWith(filter)) continue;

                    var data = rpf.ExtractFile(fe);
                    if (data == null) { Console.Error.WriteLine($"extract failed: {fe.Path}"); continue; }

                    var dest = Path.Combine(outdir, fe.Path.Replace('\\', '_'));
                    File.WriteAllBytes(dest, data);
                    Console.WriteLine($"{fe.Path} -> {dest} ({data.Length} B)");
                    n++;
                }
            }

            Console.WriteLine($"extracted {n} file(s) matching '{filter}'");
            return 0;
        }
    }
}
