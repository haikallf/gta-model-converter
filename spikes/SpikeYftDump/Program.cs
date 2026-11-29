using System;
using System.IO;
using System.Linq;
using CodeWalker.GameFiles;

// M0 spike: load a stock V vehicle .yft from the Legacy game RPFs, print skeleton,
// drawables, shaders; then run the Gen9 conversion on it and report what changed.
// Usage: spike-yft-dump <vehicle-name> <legacy-gta5-root> [outdir]

namespace GtaAssetConverter.Spikes
{
    internal static class Program
    {
        static int Main(string[] args)
        {
            if (args.Length < 2)
            {
                Console.Error.WriteLine("usage: spike-yft-dump <vehicle-name> <legacy-gta5-root> [outdir]");
                return 2;
            }

            var name = args[0].ToLowerInvariant();
            var root = args[1];
            var outdir = args.Length > 2 ? args[2] : Path.Combine(".", "spike-out");

            Console.WriteLine($"== Loading game archives from {root} ==");
            GTA5Keys.LoadFromPath(root, false); // derive keys from gta5.exe (legacy)
            var mgr = new RpfManager();
            mgr.Init(root, false, (e) => { }, (e) => { }); // legacy RPFs

            RpfFile yftRpf = null;
            RpfFileEntry yftEntry = null;
            RpfFileEntry ytdEntry = null;

            foreach (var rpf in mgr.AllRpfs)
            {
                foreach (var entry in rpf.AllEntries)
                {
                    var fe = entry as RpfFileEntry;
                    if (fe == null) continue;
                    var n = fe.NameLower;
                    if (n == name + ".yft") { yftEntry = fe; yftRpf = rpf; }
                    if (n == name + ".ytd") ytdEntry = fe;
                }
            }

            if (yftEntry == null)
            {
                Console.Error.WriteLine($"vehicle {name}.yft not found in any RPF");
                return 1;
            }

            Console.WriteLine($"found {yftEntry.Path} in {yftRpf.Path}");
            var yftBytes = yftEntry.File.ExtractFile(yftEntry);
            File.WriteAllBytes(Path.Combine(outdir, name + ".yft"), yftBytes);
            Console.WriteLine($"extracted {yftBytes.Length} bytes");

            // ExtractFile already decrypts+decompresses; load with the entry so
            // the RpfResourceFileEntry (version/flags) comes along.
            DumpYft(yftBytes, yftEntry, name);

            if (ytdEntry != null)
            {
                var ytdBytes = ytdEntry.File.ExtractFile(ytdEntry);
                File.WriteAllBytes(Path.Combine(outdir, name + ".ytd"), ytdBytes);
                Console.WriteLine($"extracted ytd {ytdBytes.Length} bytes");
                var ytd = new YtdFile();
                ytd.Load(ytdBytes, ytdEntry);
                var rfe = ytd.RpfFileEntry as RpfResourceFileEntry;
                Console.WriteLine($"ytd version: {rfe?.Version}");
                var texs = ytd.TextureDict?.Textures?.data_items;
                if (texs != null)
                {
                    foreach (var tex in texs)
                    {
                        Console.WriteLine($"  tex: {tex.Name} {tex.Width}x{tex.Height} fmt={tex.Format} levels={tex.Levels}");
                    }
                }
            }

            Console.WriteLine();
            Console.WriteLine("== Gen9 conversion ==");
            // Gen9Converter works on compressed resource bytes; YftFile.Save() with
            // RpfManager.IsGen9=true produces the same result via the resource writer.
            RpfManager.IsGen9 = true;
            // Copy ShadersGen9Conversion.xml next to the referenced Core dll's expected location:
            // EnsureShadersGen9ConversionData looks next to CodeWalker.Core.dll. In a spike we copy
            // the file to the current directory structure used by the assembly.
            GameFileCache.EnsureShadersGen9ConversionData();
            var yft = new YftFile();
            yft.Load(yftBytes, yftEntry);
            var rfeYft = yft.RpfFileEntry as RpfResourceFileEntry;
            Console.WriteLine($"yft version (input): {rfeYft?.Version}");
            var converted = yft.Save();
            File.WriteAllBytes(Path.Combine(outdir, name + "_g9.yft"), converted);
            Console.WriteLine($"converted size: {converted.Length} bytes -> {outdir}\\{name}_g9.yft");

            // re-read to verify round-trip (converted output is compressed resource bytes)
            var yft2 = new YftFile();
            yft2.Load(converted);
            var rfe2 = yft2.RpfFileEntry as RpfResourceFileEntry;
            Console.WriteLine($"yft version (re-read): {rfe2?.Version}");
            RpfManager.IsGen9 = false;

            return 0;
        }

        static void DumpYft(byte[] data, RpfFileEntry entry, string name)
        {
            var yft = new YftFile();
            yft.Load(data, entry);
            var frag = yft.Fragment;
            if (frag == null) { Console.WriteLine("no fragment object"); return; }

            Console.WriteLine($"== Fragment: {name} ==");
            var drawable = frag.Drawable;
            if (drawable?.Skeleton != null)
            {
                var bones = drawable.Skeleton.Bones?.Items;
                Console.WriteLine($"bones: {bones?.Length}");
                if (bones != null)
                {
                    foreach (var b in bones.Take(80))
                        Console.WriteLine($"  bone {b.Index,2} {b.Name,-24} parent={b.ParentIndex,3} flags=0x{b.Flags:X}");
                }
            }
            Console.WriteLine($"name: {frag.Name ?? "-"}");

            static void DumpDrawable(DrawableBase d, string label)
            {
                if (d == null) { Console.WriteLine($"{label}: (null)"); return; }
                Console.WriteLine($"{label}: models={d.AllModels?.Length ?? 0}");
                var shaders = d.ShaderGroup?.Shaders?.data_items;
                Console.WriteLine($"  shaders: {shaders?.Length ?? 0}");
                if (shaders != null)
                {
                    foreach (var s in shaders)
                        Console.WriteLine($"  shader: {s.Name,-32} params={s.ParametersList?.Parameters?.Length ?? 0}");
                }
                var allModels = d.AllModels;
                if (allModels != null)
                {
                    Console.WriteLine($"  models={allModels.Length}");
                    foreach (var m in allModels)
                    {
                        Console.WriteLine($"  model: geoms={m?.Geometries?.Length ?? 0} skelbind=0x{m?.SkeletonBinding:X}");
                        if (m?.Geometries == null) continue;
                        foreach (var g in m.Geometries)
                        {
                            var vb = g.VertexBuffer;
                            Console.WriteLine($"    geom: verts={vb?.VertexCount ?? 0} idx={g.IndexBuffer?.IndicesCount ?? 0} " +
                                $"stride={g.VertexStride} shader={(g.Shader != null ? g.Shader.Name : g.ShaderID.ToString())}");
                        }
                    }
                }
            }

            DumpDrawable(drawable, "drawable");
            if (frag.DrawableCloth != null)
                DumpDrawable(frag.DrawableCloth, "drawableCloth");
            if (frag.DrawableArray?.data_items != null)
                for (int i = 0; i < frag.DrawableArray.data_items.Length; i++)
                    DumpDrawable(frag.DrawableArray.data_items[i], $"drawableArray[{i}]");

            var plg = frag.PhysicsLODGroup;
            if (plg == null)
            {
                Console.WriteLine("physics LOD group: (null)");
            }
            else
            {
                foreach (var lod in new[] { plg.PhysicsLOD1, plg.PhysicsLOD2, plg.PhysicsLOD3 })
                {
                    if (lod == null) continue;
                    Console.WriteLine($"physics LOD: groups={lod.Groups?.data_items?.Length ?? 0} children={lod.Children?.data_items?.Length ?? 0} bound={lod.Bound?.Type}");
                }
            }
        }
    }
}
