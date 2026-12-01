using System;
using System.Collections.Generic;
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

                    if (args[0].EndsWith(".ytd", StringComparison.OrdinalIgnoreCase))
                    {
                        return DumpYtd(args[0]);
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

                // Enhanced (Gen9) resources need CodeWalker's global flag set
                // (guarded: dev46 has no Gen9 support at all).
                if (version == 171)
                {
                    try
                    {
                        typeof(RpfManager).GetProperty("IsGen9")?.SetValue(null, true);
                    }
                    catch
                    {
                    }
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
            foreach (var d in new[] { drawable })
            {
                if (d == null) continue;
                Console.WriteLine($"  drawable name={d.Name} bb={d.BoundingBoxMin}..{d.BoundingBoxMax} lodDist={d.LodDistHigh}");
            }
            Console.WriteLine($"rendermasks: high={drawable?.RenderMaskFlagsHigh} med={drawable?.RenderMaskFlagsMed} low={drawable?.RenderMaskFlagsLow} vlow={drawable?.RenderMaskFlagsVlow}");
            Console.WriteLine($"loddist: high={drawable?.LodDistHigh} med={drawable?.LodDistMed}");

            var skel = drawable?.Skeleton;
            Console.WriteLine($"skeleton: {skel?.Bones?.Items?.Length ?? -1} bones bonetags={(skel?.BoneTags != null ? "yes" : "null")}");

                        // The wheel bones: the wheel child drawable is placed by the wheel_lf bone,
                        // so its world position decides where the wheel appears.
                        if (skel?.Bones?.Items != null)
                        {
                            var bones = skel.Bones.Items;
                            var world = new SharpDX.Vector3[bones.Length];
                            var rot = new SharpDX.Quaternion[bones.Length];
                            for (var i = 0; i < bones.Length; i++)
                            {
                                var b = bones[i];
                                if (b.ParentIndex >= 0 && b.ParentIndex < bones.Length)
                                {
                                    world[i] = world[b.ParentIndex] + SharpDX.Vector3.Transform(b.Translation, rot[b.ParentIndex]);
                                    rot[i] = rot[b.ParentIndex] * b.Rotation;
                                }
                                else
                                {
                                    world[i] = b.Translation;
                                    rot[i] = b.Rotation;
                                }
                            }

                            foreach (var b in bones)
                            {
                                if (b.Name == null) continue;
                                if (!b.Name.Contains("wheel", StringComparison.OrdinalIgnoreCase)
                                    && !b.Name.Contains("hub", StringComparison.OrdinalIgnoreCase)) continue;
                                var i = Array.IndexOf(bones, b);
                                Console.WriteLine($"  bone {b.Name} tag={b.Tag} parent={b.ParentIndex} worldPos={world[i]} local={b.Translation}");
                            }
                        }

            var models = drawable?.DrawableModels;
            Console.WriteLine($"models: high={Models(models?.High)} med={Models(models?.Med)} low={Models(models?.Low)} vlow={Models(models?.VLow)}");

            var shaders = drawable?.ShaderGroup?.Shaders?.data_items;
            Console.WriteLine($"shaders: {shaders?.Length ?? -1}");
                        if (shaders != null)
                        {
                            for (var si = 0; si < shaders.Length; si++)
                            {
                                var s = shaders[si];
                                var tex = s?.ParametersList?.Parameters?.Select(p => p.Data as TextureBase).FirstOrDefault(t => t != null);
                                var allTex = s?.ParametersList?.Parameters?.Select(p => p.Data as TextureBase).Where(t => t != null).Select(t => t.Name).ToArray() ?? Array.Empty<string>();
                                var hashes = s?.ParametersList?.Hashes;
                                var texHashes = new List<string>();
                                if (hashes != null && s?.ParametersList?.Parameters != null)
                                {
                                    for (var pi = 0; pi < s.ParametersList.Parameters.Length; pi++)
                                    {
                                        if (s.ParametersList.Parameters[pi].Data is TextureBase)
                                        {
                                            texHashes.Add($"{hashes[pi]}:{(uint)hashes[pi]}");
                                        }
                                    }
                                }
                                Console.WriteLine($"  shader[{si}] name={s?.Name} resolved={ResolveShaderName(s?.Name ?? default)} bucket={s?.RenderBucket} diffuse={tex?.Name} params={s?.ParametersList?.Parameters?.Length}");
                                if (allTex.Length > 0)
                                {
                                    Console.WriteLine($"      textures: {string.Join(", ", allTex)}  [{string.Join(", ", texHashes)}]");
                                }
                            }
                        }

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
                        Console.WriteLine($"fragment DrawableArray: {frag?.DrawableArray?.data_items?.Length ?? -1} entries");
                        if (frag?.DrawableArray?.data_items != null)
                        {
                            for (var di = 0; di < frag.DrawableArray.data_items.Length; di++)
                            {
                                var da = frag.DrawableArray.data_items[di];
                                Console.WriteLine($"  drawableArray[{di}] name={da?.Name} geoms={da?.AllModels?.Sum(m => m?.Geometries?.Length ?? 0) ?? 0} models={da?.AllModels?.Length ?? 0} bb={da?.BoundingBoxMin}..{da?.BoundingBoxMax}");
                                foreach (var g in (da?.AllModels?[0]?.Geometries ?? Array.Empty<DrawableGeometry>()))
                                {
                                    Console.WriteLine($"      geom verts={g?.VerticesCount} idx={g?.IndicesCount} shaderId={g?.ShaderID}");
                                }
                            }
                        }
            var comp = lod?.Bound as BoundComposite;
            if (comp?.Children?.data_items != null)
            {
                Console.WriteLine($"bounds children: {comp.Children.data_items.Length}");
                            // Each physics child carries its own bounding box: that is where the
                            // game places the child drawable (e.g. the wheel).
                            for (var ci = 0; ci < comp.Children.data_items.Length; ci++)
                            {
                                var bc = comp.Children.data_items[ci];
                                if (bc == null) continue;
                                var box = bc;
                                Console.WriteLine($"  bound[{ci}] type={box.Type} centre={box.BoxCenter} min={box.BoxMin} max={box.BoxMax} radius={box.SphereRadius}");
                            }
                        }

            // The physics children drawables (wheels, hubs, glass): their shader ids
            // must resolve in the main drawable's shader set, or rendering NREs.
            var childGeoms = 0;
            var childMaxShader = -1;
            var childShaderCount = drawable?.ShaderGroup?.Shaders?.data_items?.Length ?? 0;
            foreach (var lod2 in new[] { frag?.PhysicsLODGroup?.PhysicsLOD1, frag?.PhysicsLODGroup?.PhysicsLOD2, frag?.PhysicsLODGroup?.PhysicsLOD3 })
                        {
                            if (lod2?.Children?.data_items == null) continue;
                            foreach (var child in lod2.Children.data_items)
                            {
                                Console.WriteLine($"  child: d1={(child?.Drawable1 == null ? "null" : "yes")} d2={(child?.Drawable2 == null ? "null" : "yes")} drawable1name={(child?.Drawable1?.Name ?? "-")} boneTag={child?.BoneTag} geoms={child?.Drawable1?.AllModels?.Sum(m => m?.Geometries?.Length ?? 0) ?? 0}");
                    Console.WriteLine($"    child misc: unk04={child?.Unknown_04h} pristineMass={child?.PristineMass} damagedMass={child?.DamagedMass} groupIndex={child?.GroupIndex} evtSet={(child?.EvtSet == null ? "null" : "present")} d1Ptr={child?.Drawable1Pointer:X} d2Ptr={child?.Drawable2Pointer:X} evtPtr={child?.EvtSetPointer:X}");
                    if (child?.Drawable1 is { } cd && cd.AllModels?.Length > 0)
                    {
                        var fm = cd.FragMatrix;
                                                Console.WriteLine($"    fragMatrix c1={fm.Column1} c2={fm.Column2} c3={fm.Column3} c4={fm.Column4} flags={fm.Flags1},{fm.Flags2},{fm.Flags3},{fm.Flags4}");
                        Console.WriteLine($"    drawable bb={cd.BoundingBoxMin}..{cd.BoundingBoxMax} centre={cd.BoundingCenter} radius={cd.BoundingSphereRadius} lodDist={cd.LodDistHigh}");
                        var cb = cd.Bound;
                        if (cb != null)
                        {
                            Console.WriteLine($"    child bound type={cb.Type} centre={cb.BoxCenter} min={cb.BoxMin} max={cb.BoxMax} radius={cb.SphereRadius}");
                        }

                                                Console.WriteLine($"    flags H={cd.FlagsHigh} M={cd.FlagsMed} L={cd.FlagsLow} VL={cd.FlagsVlow} mask H={cd.RenderMaskHigh} M={cd.RenderMaskMed} L={cd.RenderMaskLow} VL={cd.RenderMaskVlow}");
                                                Console.WriteLine($"    modelsBlockSize={cd.DrawableModelsBlocksSize} joints={(cd.Joints == null ? "null" : "present")} skeleton={(cd.Skeleton == null ? "null" : "present")} shaderGroup={(cd.ShaderGroup == null ? "null" : "present")} decls={cd.VertexDecls?.Count}");
                                                Console.WriteLine($"    lodDist H={cd.LodDistHigh} M={cd.LodDistMed} L={cd.LodDistLow} VL={cd.LodDistVlow}");
                                                for (var mi = 0; mi < cd.AllModels.Length; mi++)
                                                {
                                                    var m = cd.AllModels[mi];
                                                    Console.WriteLine($"    model[{mi}] bone={m?.BoneIndex} renderMaskFlags={m?.RenderMaskFlags} skelBinding=0x{(m?.SkeletonBinding ?? 0):X} hasSkin={m?.HasSkin} unk2={m?.SkeletonBindUnk2} geoms={m?.GeometriesCount1}/{m?.GeometriesCount2}/{m?.GeometriesCount3} shaderMap={string.Join(",", m?.ShaderMapping ?? Array.Empty<ushort>())} bounds={m?.BoundsData?.Length}");
                                                }
                                        }
                    foreach (var dr in new[] { child?.Drawable1, child?.Drawable2 })
                    {
                        if (dr == null) continue;
                        Console.WriteLine($"    drawable: high={(dr.DrawableModels?.High?.Length ?? -1)} med={(dr.DrawableModels?.Med?.Length ?? -1)} low={(dr.DrawableModels?.Low?.Length ?? -1)} vlow={(dr.DrawableModels?.VLow?.Length ?? -1)} all={(dr.AllModels?.Length ?? -1)}");
                                            // A child drawable has its OWN shader group: its geometry shader ids
                                            // index that set, not the main drawable's.
                                            var childShaders = dr.ShaderGroup?.Shaders?.data_items;
                                            if (childShaders != null && childShaders.Length > 0)
                                            {
                                                Console.WriteLine($"    child shaders ({childShaders.Length}): {string.Join(", ", childShaders.Select(s => s == null ? "-" : s.Name.ToString()))}");
                                            }
                                            foreach (var m in (dr.AllModels ?? Array.Empty<DrawableModel>()))
                                            {
                                                Console.WriteLine($"    child model bone={m?.BoneIndex} renderMask={m?.RenderMask} flags={m?.Flags} geoms1={m?.GeometriesCount1} geoms2={m?.GeometriesCount2} geoms3={m?.GeometriesCount3} shaderMap={(m?.ShaderMapping == null ? "null" : m.ShaderMapping.Length.ToString())} bounds={(m?.BoundsData == null ? "null" : m.BoundsData.Length.ToString())}");
                                                foreach (var g in m?.Geometries ?? Array.Empty<DrawableGeometry>())
                                                {
                                                    childGeoms++;
                                                    childMaxShader = Math.Max(childMaxShader, (int)(g?.ShaderID ?? 0));
                                                    if ((g?.ShaderID ?? 0) >= childShaderCount)
                                                    {
                                                        Console.WriteLine($"    STALE: geom shaderId={g?.ShaderID} (shaderCount={childShaderCount})");
                                                    }
                                                    var gb = g?.AABB;
                                                    var decl = g?.VertexBuffer?.Info;
                                                    Console.WriteLine($"    child geom verts={g?.VerticesCount} idx={g?.IndicesCount} shaderId={g?.ShaderID} childShaderCount={childShaders?.Length ?? -1} stride={g?.VertexStride} declFlags=0x{(decl?.Flags ?? 0):X} boneIds={(g?.BoneIds == null ? "null" : string.Join(",", g.BoneIds.Take(6)))}{(g?.BoneIds != null && g.BoneIds.Length > 6 ? "..." : "")} boneIdsCount={g?.BoneIdsCount}");
                                                    if (g != null)
                                                    {
                                                        Console.WriteLine($"      geom aabb min={g.AABB.Min} max={g.AABB.Max}");
                                                    }
                                                    if (decl != null)
                                                    {
                                                        var sems = new List<string>();
                                                        for (var bi = 0; bi < 32; bi++)
                                                        {
                                                            if (((decl.Flags >> bi) & 1) == 1)
                                                            {
                                                                sems.Add($"{bi}:{decl.GetComponentType(bi)}");
                                                            }
                                                        }

                                                        Console.WriteLine($"      decl stride={decl.Stride} components={string.Join(",", sems)}");
                                                    }

                                                    // The index buffer: the winding decides whether the game
                                                    // sees the triangle or culls it.
                                                    var idx = g?.IndexBuffer?.Indices;
                                                    if (idx != null && idx.Length >= 6)
                                                    {
                                                        Console.WriteLine($"      indices[0..5]={idx[0]},{idx[1]},{idx[2]},{idx[3]},{idx[4]},{idx[5]} count={idx.Length} idxType={idx.GetType().Name}");
                                                    }

                                                    // The first vertex: position, normal, uv.
                                                    var vdata = g?.VertexBuffer?.Data1;
                                                    if (vdata != null && vdata.VertexCount > 0)
                                                    {
                                                        var p = vdata.GetVector3(0, 0);
                                                        var n = vdata.GetVector3(0, 3);
                                                        var uv = vdata.GetVector2(0, 6);
                                                        var col = vdata.GetColour(0, 4);
                                                        Console.WriteLine($"      v0 pos={p} nrm={n} uv={uv} col={col} bytes0..8={string.Join(",", vdata.VertexBytes.Take(8))}");
                                                    }
                                                }
                                            }
                                        }
                }
            }

            Console.WriteLine($"children: geoms={childGeoms} maxShaderId={childMaxShader} shaderCount={childShaderCount} inRange={(childGeoms == 0 || childMaxShader < childShaderCount ? "YES" : "NO - STALE IDS")}");

            return 0;
        }

        static string Models(DrawableModel[] m) => m == null ? "null" : m.Length.ToString();

        static int DumpYtd(string path)
        {
            var bytes = File.ReadAllBytes(path);
            var ytd = new YtdFile();
            if (bytes.Length > 16 && bytes[0] == (byte)'R' && bytes[1] == (byte)'S' && bytes[2] == (byte)'C' && bytes[3] == (byte)'7')
            {
                var entry = new RpfResourceFileEntry
                {
                    SystemFlags = BitConverter.ToUInt32(bytes, 8),
                    GraphicsFlags = BitConverter.ToUInt32(bytes, 12),
                };
                var body = new byte[bytes.Length - 16];
                Buffer.BlockCopy(bytes, 16, body, 0, body.Length);
                var data = ResourceBuilder.Decompress(body) ?? body;
                ytd.Load(data, entry);
            }
            else
            {
                var entry = new RpfResourceFileEntry
                {
                    SystemFlags = RpfResourceFileEntry.GetFlagsFromSize(bytes.Length, 13 >> 4),
                    GraphicsFlags = RpfResourceFileEntry.GetFlagsFromSize(0, 13 & 0xF),
                };
                ytd.Load(bytes, entry);
            }

            var items = ytd.TextureDict?.Textures?.data_items ?? Array.Empty<Texture>();
            Console.WriteLine($"ytd textures: {items.Length}");
            foreach (var t in items)
            {
                if (t == null) { Console.WriteLine("  (null)"); continue; }
                Console.WriteLine($"  {t.Name} {t.Width}x{t.Height} format={t.Format}");
            }

            return 0;
        }

        static string ResolveShaderName(MetaHash hash)
        {
            var names = new[]
            {
                "vehicle_paint1", "vehicle_paint2", "vehicle_paint2_enveff", "vehicle_paint3",
                "vehicle_paint3_enveff", "vehicle_paint4", "vehicle_mesh", "vehicle_tire",
                "vehicle_tire_emissive", "vehicle_vehglass", "vehicle_vehglass_inner",
                "vehicle_interior", "vehicle_interior2", "vehicle_interior3", "vehicle_shuts",
                "vehicle_lightsemissive", "vehicle_lightsemissive_glass", "vehicle_badges",
                "vehicle_licenseplate", "vehicle_dash_emissive", "vehicle_blur",
                "vehicle_blur2", "vehicle_chrome", "vehicle_chrome2", "vehicle_generic",
                "ped_default", "ped_alpha", "normal.spec", "normal.specreflect",
                "normal.emissive", "normal_spec.sps", "terrain_cb_4lyr", "decal",
                "cutout", "clouds", "distance", "liveried", "gign", "fur", "basic",
                "mirror_breakable", "glass_breakable", "glass_displacement",
                "weapon_normal", "weapon_normal_spec", "weapon_clip", "weapon_fur",
                "ped_wetness_add", "ped_hair_spiked", "ped_default_spiked",
                "vehicle_paint_enveff", "emissive_additive_uv_scroll",
                "emissive_alpha", "emissivenight", "spec_reflect",
            };
            var value = (uint)hash;
            foreach (var n in names)
            {
                if (JenkHash.GenHash(n) == value)
                {
                    return n;
                }
            }

            return value.ToString();
        }
    }
}

