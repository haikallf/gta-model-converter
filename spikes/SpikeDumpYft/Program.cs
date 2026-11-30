using System;
using System.IO;
using System.Linq;
using CodeWalker.GameFiles;

// M5 spike: dump the structure of a loose .yft exactly as CodeWalker sees it
// (models, geometry, bounds, render masks), to debug empty rendering.
// Usage: spike-dump-yft <file.yft>

namespace GtaAssetConverter.Spikes
{
    internal static class Program
    {
        static int Main(string[] args)
        {
            if (args.Length < 1)
            {
                Console.Error.WriteLine("usage: spike-dump-yft <file.yft>");
                return 2;
            }

            var bytes = File.ReadAllBytes(args[0]);
            var yft = new YftFile();
            if (bytes.Length > 16 && bytes[0] == (byte)'R' && bytes[1] == (byte)'S' && bytes[2] == (byte)'C' && bytes[3] == (byte)'7')
            {
                // RSC7-headered compressed resource: ResourceBuilder.Decompress handles
                // the deflate stream inside (mirrors the app's ResourceFile.Read).
                var version = BitConverter.ToInt32(bytes, 4);
                Console.WriteLine($"resource version: {version} (RSC7)");
                var entry = new RpfResourceFileEntry
                {
                    SystemFlags = BitConverter.ToUInt32(bytes, 8),
                    GraphicsFlags = BitConverter.ToUInt32(bytes, 12),
                };
                var body = new byte[bytes.Length - 16];
                Buffer.BlockCopy(bytes, 16, body, 0, body.Length);
                var data = ResourceBuilder.Decompress(body) ?? body;

                // Enhanced (Gen9) resources need CodeWalker's global flag set.
                if (version == 171)
                {
                    RpfManager.IsGen9 = true;
                }

                yft.Load(data, entry);
            }
            else
            {
                Console.WriteLine("resource: headerless data (plain load)");
                var entry = new RpfResourceFileEntry
                {
                    SystemFlags = RpfResourceFileEntry.GetFlagsFromSize(bytes.Length, 162 >> 4),
                    GraphicsFlags = RpfResourceFileEntry.GetFlagsFromSize(0, 162 & 0xF),
                };
                yft.Load(bytes, entry);
            }

            var frag = yft.Fragment;
            Console.WriteLine($"fragment: {(frag == null ? "NULL" : frag.Name)}");
            var drawable = frag?.Drawable;
            Console.WriteLine($"drawable: bb {drawable?.BoundingBoxMin} .. {drawable?.BoundingBoxMax}");
            Console.WriteLine($"rendermasks: high={drawable?.RenderMaskFlagsHigh} med={drawable?.RenderMaskFlagsMed} low={drawable?.RenderMaskFlagsLow} vlow={drawable?.RenderMaskFlagsVlow}");
            Console.WriteLine($"loddist: high={drawable?.LodDistHigh} med={drawable?.LodDistMed}");

            var skel = drawable?.Skeleton;
            Console.WriteLine($"skeleton: {skel?.Bones?.Items?.Length ?? -1} bones bonetags={(skel?.BoneTags != null ? "yes" : "null")}");

            var models = drawable?.DrawableModels;
            Console.WriteLine($"models: high={Models(models?.High)} med={Models(models?.Med)} low={Models(models?.Low)} vlow={Models(models?.VLow)}");

            var shaders = drawable?.ShaderGroup?.Shaders?.data_items;
            Console.WriteLine($"shaders: {shaders?.Length ?? -1}");

            foreach (var (label, lodModels) in new[] { ("high", models?.High), ("med", models?.Med), ("low", models?.Low), ("vlow", models?.VLow) })
            {
                if (lodModels == null) continue;
                foreach (var m in lodModels)
                {
                    var geoms = m?.Geometries ?? Array.Empty<DrawableGeometry>();
                    var maxShader = geoms.Length == 0 ? -1 : geoms.Max(g => (int)(g?.ShaderID ?? 0));
                    Console.WriteLine($"lod {label}: bone={m?.BoneIndex} geoms={geoms.Length} maxShaderId={maxShader} tris={geoms.Sum(g => (long)(g?.TrianglesCount ?? 0))}");
                }
            }

            if (models?.High != null)
            {
                foreach (var model in models.High)
                {
                    if (model == null) continue;
                    Console.WriteLine($"model bone={model.BoneIndex} geoms={model.GeometriesCount1} rendermask={model.RenderMask} flags={model.Flags}");
                    foreach (var geom in model.Geometries ?? Array.Empty<DrawableGeometry>())
                    {
                        var vd = geom?.VertexBuffer?.Data1;
                        var aabb = geom?.AABB;
                        Console.WriteLine($"  geom verts={geom?.VerticesCount} idx={geom?.IndicesCount} stride={geom?.VertexStride} shader={geom?.ShaderID} aabb={aabb?.Min}..{aabb?.Max} vdbytes={(vd?.VertexBytes?.Length ?? -1)}");
                        if (vd != null && vd.VertexCount > 0)
                        {
                            var p0 = vd.GetVector3(0, 0);
                            var pn = vd.GetVector3((int)vd.VertexCount - 1, 0);
                            Console.WriteLine($"    first={p0} last={pn}");
                        }
                    }
                }
            }

            var lod = frag?.PhysicsLODGroup?.PhysicsLOD1;
            Console.WriteLine($"physicslod1: {(lod == null ? "null" : "present")} bound={(lod?.Bound?.Type.ToString() ?? "null")}");
            var comp = lod?.Bound as BoundComposite;
            if (comp?.Children?.data_items != null)
            {
                Console.WriteLine($"bounds children: {comp.Children.data_items.Length}");
            }

            return 0;
        }

        static string Models(DrawableModel[] m) => m == null ? "null" : m.Length.ToString();
    }
}
