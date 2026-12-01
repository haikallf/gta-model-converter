using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CodeWalker.GameFiles;
using CodeWalker.Utils;
using SharpDX;
using SharpDX.Mathematics;

// M5 spike: render the WHEEL drawable of an exported .yft (the physics child that
// holds the wheel) with the textures of its sibling .ytd, so we can see exactly
// what the game would draw.
//
// usage: spike-yft-wheel-render <file.yft> [out.png] [--axis=x]

namespace GtaAssetConverter.Spikes
{
    internal static class Program
    {
        private static int Main(string[] args)
        {
            if (args.Length < 1)
            {
                Console.Error.WriteLine("usage: spike-yft-wheel-render <file.yft> [out.png] [--axis=x]");
                return 2;
            }

            var yftPath = args[0];
            var outPath = args.Length > 1 && !args[1].StartsWith("--") ? args[1] : Path.ChangeExtension(yftPath, ".png");
            var axis = args.FirstOrDefault(a => a.StartsWith("--axis="))?.Substring(7) ?? "x";
            var cull = args.FirstOrDefault(a => a.StartsWith("--cull="))?.Substring(7) ?? "none";
            var enhanced = args.Contains("--enh");

            var yft = LoadYft(yftPath, enhanced);
            var frag = yft.Fragment;
            var drawable = frag?.Drawable;
            var shaders = drawable?.ShaderGroup?.Shaders?.data_items ?? Array.Empty<ShaderFX>();

            // The textures: the sibling .ytd.
            var textures = new Dictionary<string, Texture>(StringComparer.OrdinalIgnoreCase);
            var ytdPath = Path.ChangeExtension(yftPath, ".ytd");
            if (File.Exists(ytdPath))
            {
                var ytd = LoadYtd(ytdPath, enhanced);
                foreach (var t in ytd.TextureDict?.Textures?.data_items ?? Array.Empty<Texture>())
                {
                    if (t?.Name != null)
                    {
                        textures[t.Name] = t;
                    }
                }
            }

            Console.WriteLine($"shaders: {shaders.Length}, textures: {textures.Count}");

            if (args.Contains("--probe"))
            {
                // Probe: print the raw bytes at the start of the file and try to
                // interpret it as a resource page table.
                var bytes = File.ReadAllBytes(yftPath);
                Console.WriteLine($"len={bytes.Length}");
                Console.WriteLine("head: " + string.Join(" ", bytes.Take(24).Select(b => b.ToString("X2"))));
                if (bytes.Length > 16 && bytes[0] == (byte)'R' && bytes[1] == (byte)'S')
                {
                    Console.WriteLine($"RSC7 version={BitConverter.ToInt32(bytes, 4)}");
                }

                // Look for the "RSC7" signature anywhere: a compressed resource
                // inside a raw (uncompressed) container.
                for (var i = 0; i + 4 <= bytes.Length && i < 4096; i++)
                {
                    if (bytes[i] == (byte)'R' && bytes[i + 1] == (byte)'S' && bytes[i + 2] == (byte)'C' && bytes[i + 3] == (byte)'7')
                    {
                        Console.WriteLine($"RSC7 signature at offset {i}, version={BitConverter.ToInt32(bytes, i + 4)}");
                    }
                }

                return 0;
            }

            if (args.Contains("--winding"))
            {
                // Per-geometry winding report: how many triangles face each way along
                // the wheel axis (X). The game culls back faces, so a group whose
                // triangles are ALL inverted renders as nothing.
                foreach (var lod in new[] { frag?.PhysicsLODGroup?.PhysicsLOD1, frag?.PhysicsLODGroup?.PhysicsLOD2, frag?.PhysicsLODGroup?.PhysicsLOD3 })
                {
                    foreach (var child in lod?.Children?.data_items ?? Array.Empty<FragPhysTypeChild>())
                    {
                        var dr = child?.Drawable1;
                        if (dr?.AllModels == null || dr.AllModels.Length == 0) continue;

                        foreach (var model in dr.AllModels)
                        {
                            foreach (var geom in model?.Geometries ?? Array.Empty<DrawableGeometry>())
                            {
                                var vd = geom.VertexBuffer?.Data1;
                                if (vd == null) continue;
                                var indices = geom.IndexBuffer?.Indices ?? Array.Empty<ushort>();
                                var count = geom.VerticesCount;
                                var positions = new Vector3[count];
                                for (var v = 0; v < count; v++)
                                {
                                    var p = vd.GetVector3(v, 0);
                                    positions[v] = new Vector3(p.X, p.Y, p.Z);
                                }

                                var towardCentre = 0;
                                var away = 0;
                                var edge = 0;
                                for (var t = 0; t + 2 < indices.Length; t += 3)
                                {
                                    var i0 = indices[t]; var i1 = indices[t + 1]; var i2 = indices[t + 2];
                                    if (i0 >= positions.Length || i1 >= positions.Length || i2 >= positions.Length) continue;
                                    var n = Vector3.Cross(positions[i1] - positions[i0], positions[i2] - positions[i0]);
                                    if (n.LengthSquared() < 1e-12f) { edge++; continue; }
                                    // The wheel's outer face points away from the hub (the hub is
                                    // at the wheel centre in X); compare with the outward normal.
                                    var centre = (positions[i0] + positions[i1] + positions[i2]) / 3f;
                                    var outward = new Vector3(centre.X > 0 ? 1f : -1f, 0, 0);
                                    if (Vector3.Dot(n, outward) > 0) away++; else towardCentre++;
                                }

                                var shaderId = geom.ShaderID;
                                var shader = shaderId < shaders.Length ? shaders[shaderId] : null;
                                var diffuse = shader?.ParametersList?.Parameters?
                                    .Select(p => p.Data as TextureBase).FirstOrDefault(t => t != null)?.Name;
                                Console.WriteLine($"  geom shaderId={shaderId} diffuse={diffuse} verts={count} idx={indices.Length} outward={away} inward={towardCentre} edge={edge}");
                            }
                        }

                        return 0;
                    }
                }
            }

                        if (args.Contains("--dump-tex"))
                        {
                            // Dump every YTD texture as a PNG: compares the BC-encoded output
                            // with the source texture.
                            var dir = Path.Combine(Path.GetDirectoryName(outPath) ?? ".", Path.GetFileNameWithoutExtension(outPath) + "-tex");
                            Directory.CreateDirectory(dir);
                            foreach (var (name, tex) in textures)
                            {
                                var px = DDSIO.GetPixels(tex, 0);
                                var png = WritePngBytes(tex.Width, tex.Height, px);
                                var file = Path.Combine(dir, name + ".png");
                                File.WriteAllBytes(file, png);
                                Console.WriteLine($"  texture {name} {tex.Width}x{tex.Height} -> {file}");
                            }

                            return 0;
                        }

            // --body: render the whole vehicle body (the fragment's main
            // drawable). This is the decisive "does the car draw" check
            // (the CodeWalker dev46 GUI cannot read Enhanced/Gen9 files).
            if (args.Contains("--body"))
            {
                var main = frag?.Drawable;
                if (main?.AllModels == null || main.AllModels.Length == 0)
                {
                    Console.Error.WriteLine("no main drawable");
                    return 1;
                }

                Console.WriteLine($"main drawable with {main.AllModels.Length} models");
                foreach (var model in main.AllModels)
                {
                    foreach (var geom in model?.Geometries ?? Array.Empty<DrawableGeometry>())
                    {
                        var shaderId = geom.ShaderID;
                        var shader = shaderId < shaders.Length ? shaders[shaderId] : null;
                        var diffuse = shader?.ParametersList?.Parameters?
                            .Select(p => p.Data as TextureBase).FirstOrDefault(t => t != null)?.Name;
                        Console.WriteLine($"  geom verts={geom.VerticesCount} idx={geom.IndicesCount} shaderId={shaderId} shader={shader?.Name} diffuse={diffuse}");
                    }
                }

                Render(main, shaders, textures, outPath, axis, cull);
                Console.WriteLine($"wrote {outPath}");
                return 0;
            }

            // The wheel child: the physics child whose drawable has geometry.
            foreach (var lod in new[] { frag?.PhysicsLODGroup?.PhysicsLOD1, frag?.PhysicsLODGroup?.PhysicsLOD2, frag?.PhysicsLODGroup?.PhysicsLOD3 })
            {
                foreach (var child in lod?.Children?.data_items ?? Array.Empty<FragPhysTypeChild>())
                {
                    var dr = child?.Drawable1;
                    if (dr?.AllModels == null || dr.AllModels.Length == 0) continue;

                    Console.WriteLine($"child drawable with {dr.AllModels.Length} models");
                    foreach (var model in dr.AllModels)
                    {
                        foreach (var geom in model?.Geometries ?? Array.Empty<DrawableGeometry>())
                        {
                            var shaderId = geom.ShaderID;
                            var shader = shaderId < shaders.Length ? shaders[shaderId] : null;
                            var diffuse = shader?.ParametersList?.Parameters?
                                .Select(p => p.Data as TextureBase).FirstOrDefault(t => t != null)?.Name;
                            Console.WriteLine($"  geom verts={geom.VerticesCount} idx={geom.IndicesCount} shaderId={shaderId} shader={shader?.Name} diffuse={diffuse}");
                        }
                    }

                    Render(dr, shaders, textures, outPath, axis, cull);
                    Console.WriteLine($"wrote {outPath}");
                    return 0;
                }
            }

            Console.Error.WriteLine("no child drawable with geometry");
            return 1;
        }

        private static void Render(FragDrawable dr, ShaderFX[] shaders, Dictionary<string, Texture> textures, string outPath, string axis, string cull)
        {
            const int width = 512;
            const int height = 512;
            var pixels = new byte[width * height * 4];
            for (var i = 0; i < width * height; i++)
            {
                pixels[i * 4] = 30; pixels[i * 4 + 1] = 30; pixels[i * 4 + 2] = 35; pixels[i * 4 + 3] = 255;
            }

            var model = dr.AllModels[0];
            var all = new List<(DrawableGeometry Geometry, Texture? Texture)>();
                        var pixelCache = new Dictionary<string, byte[]>();
                        var min = new Vector3(float.MaxValue);
                        var max = new Vector3(float.MinValue);
                        foreach (var geom in model.Geometries ?? Array.Empty<DrawableGeometry>())
                        {
                            var vd = geom.VertexBuffer?.Data1;
                            if (vd == null) continue;
                            var shaderId = geom.ShaderID;
                            var shader = shaderId < shaders.Length ? shaders[shaderId] : null;
                            var diffuseName = shader?.ParametersList?.Parameters?
                                .Select(p => p.Data as TextureBase).FirstOrDefault(t => t != null)?.Name;
                            Texture? tex = null;
                            if (diffuseName != null && textures.TryGetValue(diffuseName, out var found))
                            {
                                tex = found;
                                if (!pixelCache.ContainsKey(diffuseName))
                                {
                                    pixelCache[diffuseName] = DDSIO.GetPixels(found, 0);
                                }
                            }

                            all.Add((geom, tex));

                for (var v = 0; v < geom.VerticesCount; v++)
                {
                    var p = vd.GetVector3(v, 0);
                    min = Vector3.Min(min, new Vector3(p.X, p.Y, p.Z));
                    max = Vector3.Max(max, new Vector3(p.X, p.Y, p.Z));
                }
            }

            var centre = (min + max) / 2f;
            var extent = MathF.Max(max.X - min.X, MathF.Max(max.Y - min.Y, max.Z - min.Z));
            if (extent < 1e-5f) extent = 1f;
            var scale = MathF.Min(width, height) * 0.85f / extent;

            var dir = axis switch
            {
                "-x" => new Vector3(-1, 0, 0),
                "y" => new Vector3(0, 1, 0),
                "-y" => new Vector3(0, -1, 0),
                "z" => new Vector3(0, 0, 1),
                "-z" => new Vector3(0, 0, -1),
                _ => new Vector3(1, 0, 0),
            };
            var up = MathF.Abs(Vector3.Dot(dir, Vector3.UnitY)) > 0.9f ? Vector3.UnitZ : Vector3.UnitY;
                        var view = Matrix.LookAt(centre + dir * 4f, centre, up);
            var light = Vector3.Normalize(new Vector3(-0.4f, 0.6f, 0.7f));

            foreach (var (geom, tex) in all)
            {
                var vd = geom.VertexBuffer?.Data1;
                if (vd == null) continue;
                var count = geom.VerticesCount;
                var positions = new Vector3[count];
                for (var v = 0; v < count; v++)
                {
                    var p = vd.GetVector3(v, 0);
                    positions[v] = new Vector3(p.X, p.Y, p.Z);
                }

                var indices = geom.IndexBuffer?.Indices ?? Array.Empty<ushort>();
                for (var t = 0; t + 2 < indices.Length; t += 3)
                {
                    var i0 = indices[t]; var i1 = indices[t + 1]; var i2 = indices[t + 2];
                    if (i0 >= positions.Length || i1 >= positions.Length || i2 >= positions.Length) continue;

                    var p0 = positions[i0]; var p1 = positions[i1]; var p2 = positions[i2];
                    var faceNormal = Vector3.Cross(p1 - p0, p2 - p0);
                    if (faceNormal.LengthSquared() < 1e-12f) continue;
                    faceNormal = Vector3.Normalize(faceNormal);

                    var s0 = Project(p0, view, scale, width, height);
                    var s1 = Project(p1, view, scale, width, height);
                    var s2 = Project(p2, view, scale, width, height);

                    var area = (s1.X - s0.X) * (s2.Y - s0.Y) - (s2.X - s0.X) * (s1.Y - s0.Y);
                    if (MathF.Abs(area) < 1e-9f) continue;

                                        // Backface culling: the game culls the triangles that face away
                                        // from the camera, so the render must do the same to show what
                                        // the player sees.
                                        if (cull == "ccw" && area <= 0) continue;
                                        if (cull == "cw" && area >= 0) continue;

                    var minX = Math.Max(0, (int)MathF.Floor(MathF.Min(s0.X, MathF.Min(s1.X, s2.X))));
                    var maxX = Math.Min(width - 1, (int)MathF.Ceiling(MathF.Max(s0.X, MathF.Max(s1.X, s2.X))));
                    var minY = Math.Max(0, (int)MathF.Floor(MathF.Min(s0.Y, MathF.Min(s1.Y, s2.Y))));
                    var maxY = Math.Min(height - 1, (int)MathF.Ceiling(MathF.Max(s0.Y, MathF.Max(s1.Y, s2.Y))));

                    for (var y = minY; y <= maxY; y++)
                    {
                        for (var x = minX; x <= maxX; x++)
                        {
                            var px = x + 0.5f; var py = y + 0.5f;
                            var w0 = ((s1.X - s0.X) * (py - s0.Y) - (px - s0.X) * (s1.Y - s0.Y)) / area;
                            var w1 = ((px - s0.X) * (s2.Y - s0.Y) - (s2.X - s0.X) * (py - s0.Y)) / area;
                            var w2 = 1f - w0 - w1;
                            if (w0 < 0 || w1 < 0 || w2 < 0) continue;

                            var shade = MathF.Max(0.3f, MathF.Abs(Vector3.Dot(faceNormal, light)));
                            byte r = 200, g = 200, b = 200;
                                                        if (tex != null && pixelCache.TryGetValue(tex.Name, out var pixels2))
                                                        {
                                                            var uv0 = vd.GetVector2(i0, 6);
                                                            var uv1 = vd.GetVector2(i1, 6);
                                                            var uv2 = vd.GetVector2(i2, 6);
                                                            var u = w1 * uv0.X + w2 * uv1.X + w0 * uv2.X;
                                                            var v = w1 * uv0.Y + w2 * uv1.Y + w0 * uv2.Y;
                                                            var tx = (int)(u * tex.Width) % tex.Width;
                                                            var ty = (int)((1f - v) * tex.Height) % tex.Height;
                                                            if (tx < 0) tx += tex.Width;
                                                            if (ty < 0) ty += tex.Height;
                                                            var o = (ty * tex.Width + tx) * 4;
                                                            if (o + 3 < pixels2.Length)
                                                            {
                                                                r = pixels2[o]; g = pixels2[o + 1]; b = pixels2[o + 2];
                                                            }
                                                        }

                            r = (byte)MathF.Min(255, r * shade);
                            g = (byte)MathF.Min(255, g * shade);
                            b = (byte)MathF.Min(255, b * shade);

                            var oo = (y * width + x) * 4;
                            pixels[oo] = r; pixels[oo + 1] = g; pixels[oo + 2] = b; pixels[oo + 3] = 255;
                        }
                    }
                }
            }

            WritePng(width, height, pixels, outPath);
        }

        private static Vector2 Project(Vector3 p, Matrix view, float scale, int width, int height)
        {
                    var v = view.Transform(p);
            return new Vector2((v.X * scale) + width / 2f, height / 2f - (v.Y * scale));
        }

                /// <summary>A right-handed look-at view matrix (row-vector convention).</summary>
                private sealed class Matrix
                {
                    private readonly float[] m = new float[16];

                    public static Matrix LookAt(Vector3 eye, Vector3 target, Vector3 up)
                    {
                        var forward = Vector3.Normalize(target - eye);
                        var right = Vector3.Normalize(Vector3.Cross(up, forward));
                        var trueUp = Vector3.Cross(forward, right);
                        var matrix = new Matrix();
                        matrix.m[0] = right.X; matrix.m[4] = right.Y; matrix.m[8] = right.Z;
                        matrix.m[1] = trueUp.X; matrix.m[5] = trueUp.Y; matrix.m[9] = trueUp.Z;
                        matrix.m[2] = forward.X; matrix.m[6] = forward.Y; matrix.m[10] = forward.Z;
                        matrix.m[12] = -Vector3.Dot(right, eye);
                        matrix.m[13] = -Vector3.Dot(trueUp, eye);
                        matrix.m[14] = -Vector3.Dot(forward, eye);
                        matrix.m[15] = 1f;
                        return matrix;
                    }

                    public Vector3 Transform(Vector3 v) => new Vector3(
                        m[0] * v.X + m[4] * v.Y + m[8] * v.Z + m[12],
                        m[1] * v.X + m[5] * v.Y + m[9] * v.Z + m[13],
                        m[2] * v.X + m[6] * v.Y + m[10] * v.Z + m[14]);
                }

        private static void WritePng(int width, int height, byte[] rgba, string path)
        {
                    File.WriteAllBytes(path, WritePngBytes(width, height, rgba));
                }

                private static byte[] WritePngBytes(int width, int height, byte[] rgba)
                {
                    using var ms = new MemoryStream();
                    using (var zlib = new System.IO.Compression.ZLibStream(ms, System.IO.Compression.CompressionLevel.Optimal, true))
                    {
                        var raw = new byte[height * (1 + width * 4)];
                        for (var y = 0; y < height; y++)
                        {
                            raw[y * (1 + width * 4)] = 0;
                            Array.Copy(rgba, y * width * 4, raw, y * (1 + width * 4) + 1, width * 4);
                        }

                        zlib.Write(raw, 0, raw.Length);
                    }

                    var body = ms.ToArray();
                    using var outFs = new MemoryStream();
                    outFs.Write(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }, 0, 8);
                    WriteChunk(outFs, "IHDR", MakeIhdr(width, height));
                    WriteChunk(outFs, "IDAT", body);
                    WriteChunk(outFs, "IEND", Array.Empty<byte>());
                    return outFs.ToArray();
                }

        private static byte[] MakeIhdr(int width, int height)
        {
            var ihdr = new byte[13];
            System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(0, 4), width);
            System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(4, 4), height);
            ihdr[8] = 8; ihdr[9] = 6; ihdr[10] = 0; ihdr[11] = 0; ihdr[12] = 0;
            return ihdr;
        }

        private static void WriteChunk(Stream s, string type, byte[] data)
        {
            var length = new byte[4];
            System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(length, data.Length);
            s.Write(length);
            var typeBytes = System.Text.Encoding.ASCII.GetBytes(type);
            s.Write(typeBytes);
            s.Write(data);
            var crcBytes = new byte[4];
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(crcBytes, Crc32(typeBytes, data));
            s.Write(crcBytes);
        }

        private static uint Crc32(byte[] type, byte[] data)
        {
            uint crc = 0xFFFFFFFF;
            foreach (var b in type.Concat(data))
            {
                crc ^= b;
                for (var k = 0; k < 8; k++)
                {
                    crc = (crc & 1) != 0 ? 0xEDB88320u ^ (crc >> 1) : crc >> 1;
                }
            }

            return crc ^ 0xFFFFFFFF;
        }

        private static YftFile LoadYft(string path, bool enhancedVersion)
        {
            var bytes = File.ReadAllBytes(path);
            var yft = new YftFile();
            if (bytes.Length > 16 && bytes[0] == (byte)'R' && bytes[1] == (byte)'S' && bytes[2] == (byte)'C' && bytes[3] == (byte)'7')
            {
                var version = BitConverter.ToInt32(bytes, 4);
                var entry = new RpfResourceFileEntry
                {
                    SystemFlags = BitConverter.ToUInt32(bytes, 8),
                    GraphicsFlags = BitConverter.ToUInt32(bytes, 12),
                };
                var body = new byte[bytes.Length - 16];
                Buffer.BlockCopy(bytes, 16, body, 0, body.Length);
                var data = ResourceBuilder.Decompress(body) ?? body;
                if (version == 171)
                {
                    try { typeof(RpfManager).GetProperty("IsGen9")?.SetValue(null, true); } catch { }
                }

                yft.Load(data, entry);
            }
            else
            {
                // Headerless resource data (what RPF extraction produces).
                // The flavour must be told: --ver=171 for Enhanced (Gen9).
                var version = enhancedVersion ? 171 : 162;
                if (enhancedVersion)
                {
                    try { typeof(RpfManager).GetProperty("IsGen9")?.SetValue(null, true); } catch { }
                }

                var entry = new RpfResourceFileEntry
                {
                    SystemFlags = RpfResourceFileEntry.GetFlagsFromSize(bytes.Length, (uint)(version >> 4)),
                    GraphicsFlags = RpfResourceFileEntry.GetFlagsFromSize(0, (uint)(version & 0xF)),
                };
                yft.Load(bytes, entry);
            }

            return yft;
        }

        private static YtdFile LoadYtd(string path, bool enhancedVersion)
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
                // Headerless: the flavour must be told (--enh for the Gen9 YTD).
                var version = enhancedVersion ? 5 : 13;
                if (enhancedVersion)
                {
                    try { typeof(RpfManager).GetProperty("IsGen9")?.SetValue(null, true); } catch { }
                }

                var entry = new RpfResourceFileEntry
                {
                    SystemFlags = RpfResourceFileEntry.GetFlagsFromSize(bytes.Length, (uint)(version >> 4)),
                    GraphicsFlags = RpfResourceFileEntry.GetFlagsFromSize(0, (uint)(version & 0xF)),
                };
                ytd.Load(bytes, entry);
            }

            return ytd;
        }
    }
}



