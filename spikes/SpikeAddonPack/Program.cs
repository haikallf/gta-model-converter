using System;
using System.IO;
using System.Linq;
using System.Text;
using CodeWalker.GameFiles;

// M0 spike (Control A): build a minimal Enhanced addon dlc.rpf containing a
// Gen9-converted stock Legacy vehicle. Models the structure of the user's
// working packs (flatbed3): content.xml, setup2.xml, x64/levels/gta5/vehicles.rpf
// with <vehicle>.yft/.ytd inside, plus the common/data meta files.
//
// Usage: spike-addon-pack <vehicle-name> <legacy-gta5-root> <output-dlc.rpf> <meta-template-dir>
//   <meta-template-dir> holds content.xml/setup2.xml/vehicles.meta/handling.meta etc.
//   (extracted beforehand from the user's own flatbed3 pack, edited for the new model name)

namespace GtaAssetConverter.Spikes
{
    internal static class Program
    {
        static int Main(string[] args)
        {
            if (args.Length < 4)
            {
                Console.Error.WriteLine("usage: spike-addon-pack <vehicle> <legacy-root> <out.dlc.rpf> <meta-template-dir> [out-model-name]");
                return 2;
            }

            var name = args[0].ToLowerInvariant();
            var root = args[1];
            var outPath = args[2];
            var metaDir = args[3];
            var outName = args.Length > 4 ? args[4].ToLowerInvariant() : name; // model name in the pack (may differ)

            if (File.Exists(outPath)) { Console.Error.WriteLine($"output exists, delete it first: {outPath}"); return 1; }

            Console.WriteLine("== keys ==");
            GTA5Keys.LoadFromPath(root, false);

            Console.WriteLine("== scan archives ==");
            var mgr = new RpfManager();
            mgr.Init(root, false, (e) => { }, (e) => { });

            RpfResourceFileEntry yftEntry = null, ytdEntry = null, ytdHiEntry = null;
            foreach (var rpf in mgr.AllRpfs)
            {
                foreach (var entry in rpf.AllEntries)
                {
                    var fe = entry as RpfResourceFileEntry;
                    if (fe == null) continue;
                    var n = fe.NameLower;
                    if (n == name + ".yft") yftEntry = fe;
                    if (n == name + ".ytd") ytdEntry = fe;
                    if (n == name + "_hi.ytd") ytdHiEntry = fe;
                }
            }
            if (yftEntry == null) { Console.Error.WriteLine($"{name}.yft not found"); return 1; }
            Console.WriteLine($"yft: {yftEntry.Path} v={yftEntry.Version}");
            if (ytdEntry != null) Console.WriteLine($"ytd: {ytdEntry.Path} v={ytdEntry.Version}");

            Console.WriteLine("== gen9 convert ==");
            RpfManager.IsGen9 = true;
            var yft = new YftFile();
            yft.Load(yftEntry.File.ExtractFile(yftEntry), yftEntry);
            var g9Yft = yft.Save();
            Console.WriteLine($"yft converted: {g9Yft.Length} bytes");

            byte[] g9YtdBytes = null;
            if (ytdEntry != null)
            {
                var ytd = new YtdFile();
                ytd.Load(ytdEntry.File.ExtractFile(ytdEntry), ytdEntry);
                g9YtdBytes = ytd.Save();
                Console.WriteLine($"ytd converted: {g9YtdBytes.Length} bytes");
            }
            RpfManager.IsGen9 = false;

            Console.WriteLine("== build dlc.rpf ==");
            var dir = Path.GetDirectoryName(outPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

            // Convert to RSC7-headered resource bytes for CreateFile (it detects 'RSC7')
            // YftFile.Save() output already starts with the RSC7 header (resource format),
            // so bytes can go straight in.

            var dlc = RpfFile.CreateNew(Path.GetDirectoryName(outPath) ?? ".", Path.GetFileName(outPath), RpfEncryption.OPEN);
            var common = RpfFile.CreateDirectory(dlc.Root, "common");
            var commonData = RpfFile.CreateDirectory(common, "data");
            var x64 = RpfFile.CreateDirectory(dlc.Root, "x64");
            var levels = RpfFile.CreateDirectory(x64, "levels");
            var gta5 = RpfFile.CreateDirectory(levels, "gta5");

            // meta files (from the user's own template pack, renamed)
            var metaFiles = Directory.GetFiles(metaDir).Where(m => !m.EndsWith("content.xml") && !m.EndsWith("setup2.xml"));
            foreach (var mf in metaFiles)
            {
                var b = File.ReadAllBytes(mf);
                RpfFile.CreateFile(commonData, Path.GetFileName(mf), b);
                Console.WriteLine($"meta: {Path.GetFileName(mf)} ({b.Length} B)");
            }

            // content.xml + setup2.xml at the root of dlc.rpf
            foreach (var rootMeta in new[] { "content.xml", "setup2.xml" })
            {
                var p = Path.Combine(metaDir, rootMeta);
                if (File.Exists(p))
                    RpfFile.CreateFile(dlc.Root, rootMeta, File.ReadAllBytes(p));
            }

            // empty mods.rpf (flatbed3's is a 512-byte empty RPF; content.xml references it)
            var modsRpf = RpfFile.CreateNew(gta5, "mods.rpf", RpfEncryption.OPEN);
            Console.WriteLine("mods.rpf created (empty)");
            // vehicles.rpf holding the converted vehicle files
            var vehiclesRpf = RpfFile.CreateNew(gta5, "vehicles.rpf", RpfEncryption.OPEN);

            // yft as resource: CreateFile handles RSC7 detection and builds a
            // RpfResourceFileEntry, but version/flags for Gen9 need to be right:
            // YftFile.Save emits RSC7 header with gen9 version/flags baked in.
            var yftEntryOut = RpfFile.CreateFile(vehiclesRpf.Root, outName + ".yft", g9Yft);
            Console.WriteLine($"yft written as {outName}.yft: version={(yftEntryOut as RpfResourceFileEntry)?.Version}");

            if (g9YtdBytes != null)
            {
                var ytdEntryOut = RpfFile.CreateFile(vehiclesRpf.Root, outName + ".ytd", g9YtdBytes);
                Console.WriteLine($"ytd written as {outName}.ytd: version={(ytdEntryOut as RpfResourceFileEntry)?.Version}");
            }

            Console.WriteLine("== verify ==");
            // rescan the new archive and check it parses
            var verify = new RpfFile(outPath, Path.GetFileName(outPath));
            verify.ScanStructure((s) => { }, (s) => { Console.Error.WriteLine("scan error: " + s); });
            if (verify.LastException != null)
            {
                Console.Error.WriteLine("verify failed: " + verify.LastException);
                return 1;
            }
            var inner = verify.Children.FirstOrDefault(c => c.NameLower == "vehicles.rpf");
            RpfResourceFileEntry outYft = null, outYtd = null;
            if (inner != null)
            {
                foreach (var e in inner.AllEntries)
                {
                    var fe = e as RpfResourceFileEntry;
                    if (fe == null) continue;
                    Console.WriteLine($"inner entry: {fe.NameLower} version={fe.Version}");
                    if (fe.NameLower == outName + ".yft") outYft = fe;
                    if (fe.NameLower == outName + ".ytd") outYtd = fe;
                }
            }
            Console.WriteLine($"verify: entries={verify.AllEntries?.Count ?? 0}, yft v={(outYft?.Version.ToString() ?? "MISSING")}, ytd v={(outYtd?.Version.ToString() ?? "MISSING")}");

            // round-trip: re-read the converted yft out of the built pack
            if (outYft != null)
            {
                RpfManager.IsGen9 = true;
                var yftCheck = new YftFile();
                yftCheck.Load(inner.ExtractFile(outYft), outYft);
                Console.WriteLine($"round-trip yft: version={(yftCheck.RpfFileEntry as RpfResourceFileEntry)?.Version}, frag={(yftCheck.Fragment != null ? "OK" : "NULL")}, bones={yftCheck.Fragment?.Drawable?.Skeleton?.Bones?.Items?.Length}");
                RpfManager.IsGen9 = false;
            }
            if (outYtd != null)
            {
                RpfManager.IsGen9 = true;
                var ytdCheck = new YtdFile();
                ytdCheck.Load(inner.ExtractFile(outYtd), outYtd);
                Console.WriteLine($"round-trip ytd: version={(ytdCheck.RpfFileEntry as RpfResourceFileEntry)?.Version}, textures={ytdCheck.TextureDict?.Textures?.data_items?.Length}");
                RpfManager.IsGen9 = false;
            }

            Console.WriteLine($"DONE: {outPath}");
            return 0;
        }
    }
}



