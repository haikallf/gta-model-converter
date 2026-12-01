using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using VehicleForge.Core;
using VehicleForge.Core.Ir;
using VehicleForge.Core.Reporting;
using VehicleForge.Formats.Rw.Dff;
using VehicleForge.Formats.Rw.Txd;
using VehicleForge.Preview;

// M5 spike: render the SA wheel part (and optionally the whole car) with a tiny
// software rasteriser, so we can SEE what the wheel looks like and which material
// group carries the rim art.
//
// usage: spike-wheel-render <model.dff> [out.png] [--all]

namespace GtaAssetConverter.Spikes
{
    internal static class Program
    {
        private static int Main(string[] args)
        {
            if (args.Length < 1)
            {
                Console.Error.WriteLine("usage: spike-wheel-render <model.dff> [out.png] [--all]");
                return 2;
            }

            var dffPath = args[0];
            var outPath = args.Length > 1 && !args[1].StartsWith("--") ? args[1] : Path.ChangeExtension(dffPath, ".png");
            var all = args.Contains("--all");
                        var axisArg = args.FirstOrDefault(a => a.StartsWith("--axis="))?.Substring(7);

            var report = new Report();
            var vehicle = new DffReader().Read(dffPath, new ReadOptions(), report);
            AttachTextures(vehicle, dffPath);

            var wheelPart = vehicle.Parts.FirstOrDefault(p =>
                p.SemanticTag is SemanticTag.Wheel or SemanticTag.WheelFrontLeft or SemanticTag.WheelFrontRight
                    or SemanticTag.WheelRearLeft or SemanticTag.WheelRearRight
                && p.Meshes.Any(m => m.LodLevel == 0 && m.Positions.Count > 0));

            if (wheelPart is null)
            {
                Console.Error.WriteLine("no wheel part found");
                foreach (var p in vehicle.Parts)
                {
                    Console.Error.WriteLine($"  part {p.Name} tag={p.SemanticTag} meshes={p.Meshes.Count}");
                }

                return 1;
            }

            Console.WriteLine($"wheel part: {wheelPart.Name} tag={wheelPart.SemanticTag} bone={wheelPart.BoneIndex}");

            // The frame world matrix of the part.
            var world = ComputeWorld(vehicle, wheelPart.BoneIndex);

            var width = 512;
            var height = 512;

                        var groups = new List<(int Material, List<Mesh> Meshes)>();
                        if (all)
                        {
                            groups.Add((-1, vehicle.Parts.SelectMany(p => p.Meshes).Where(m => m.LodLevel == 0 && m.Positions.Count > 0).ToList()));
                        }
                        else
                        {
                            groups.AddRange(wheelPart.Meshes
                                .Where(m => m.LodLevel == 0 && m.Positions.Count > 0)
                                .GroupBy(m => m.MaterialIndex)
                                .Select(g => (g.Key, g.ToList())));
                        }

                        if (groups.Count > 1 && args.Contains("--groups"))
                        {
                            // One image per material group: shows which group holds which geometry.
                            foreach (var (materialIndex, meshes) in groups)
                            {
                                var pixels = NewCanvas(width, height);
                                var name = materialIndex >= 0 && materialIndex < vehicle.Materials.Count
                                    ? vehicle.Materials[materialIndex].Textures.Diffuse ?? vehicle.Materials[materialIndex].Name
                                    : "body";
                                var texture = vehicle.Textures.FirstOrDefault(t =>
                                    string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase));
                                Console.WriteLine($"  group material={materialIndex} diffuse={name} meshes={meshes.Count} texture={(texture == null ? "MISSING" : $"{texture.Width}x{texture.Height} {texture.Format}")}");
                                foreach (var mesh in meshes)
                                {
                                    Raster(pixels, width, height, mesh, world, texture, TintFor(materialIndex), axisArg ?? "x");
                                }

                                var groupPath = Path.Combine(Path.GetDirectoryName(outPath) ?? ".", $"{Path.GetFileNameWithoutExtension(outPath)}-m{materialIndex}.png");
                                File.WriteAllBytes(groupPath, PngEncoder.EncodeRgba(width, height, pixels));
                                Console.WriteLine($"  wrote {groupPath}");
                            }

                            return 0;
                        }

                        var canvas = NewCanvas(width, height);
                        foreach (var (materialIndex, meshes) in groups)
                        {
                            var name = materialIndex >= 0 && materialIndex < vehicle.Materials.Count
                                ? vehicle.Materials[materialIndex].Textures.Diffuse ?? vehicle.Materials[materialIndex].Name
                                : "body";
                            var texture = vehicle.Textures.FirstOrDefault(t =>
                                string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase));
                            Console.WriteLine($"  group material={materialIndex} diffuse={name} meshes={meshes.Count} texture={(texture == null ? "MISSING" : $"{texture.Width}x{texture.Height} {texture.Format}")}");

                            foreach (var mesh in meshes)
                            {
                                Raster(canvas, width, height, mesh, world, texture, TintFor(materialIndex), axisArg ?? "x");
                            }
                        }

                        File.WriteAllBytes(outPath, PngEncoder.EncodeRgba(width, height, canvas));
                        Console.WriteLine($"wrote {outPath}");
                        return 0;
                    }

                    private static byte[] NewCanvas(int width, int height)
                    {
                        var pixels = new byte[width * height * 4];
                        for (var i = 0; i < width * height; i++)
                        {
                            pixels[i * 4] = 30; pixels[i * 4 + 1] = 30; pixels[i * 4 + 2] = 35; pixels[i * 4 + 3] = 255;
                        }

                        return pixels;
                    }

        private static (byte R, byte G, byte B) TintFor(int materialIndex) => materialIndex switch
        {
            0 => (200, 200, 200),
            1 => (200, 120, 120),
            2 => (120, 200, 120),
            3 => (120, 120, 220),
            4 => (220, 200, 100),
            _ => (180, 180, 180),
        };

        private static void AttachTextures(Vehicle vehicle, string dffPath)
        {
            var dir = Path.GetDirectoryName(dffPath) ?? ".";
            var reader = new TxdReader();
            var report = new Report();
            foreach (var path in new[] { Path.ChangeExtension(dffPath, ".txd"), Path.Combine(dir, "vehicle.txd"), Path.Combine(dir, "wheels.txd") })
            {
                if (!File.Exists(path)) continue;
                foreach (var texture in reader.Read(path, report))
                {
                    if (vehicle.Textures.Any(t => string.Equals(t.Name, texture.Name, StringComparison.OrdinalIgnoreCase))) continue;
                    vehicle.AddTexture(texture);
                }
            }
        }

        private static Matrix4x4 ComputeWorld(Vehicle vehicle, int boneIndex)
        {
            Matrix4x4 World(int i)
            {
                if (i < 0) return Matrix4x4.Identity;
                var bone = vehicle.Skeleton[i];
                return bone.LocalTransform * World(bone.ParentIndex);
            }

            return World(boneIndex);
        }

        private static void Raster(byte[] pixels, int width, int height, Mesh mesh, Matrix4x4 world, Texture texture, (byte R, byte G, byte B) tint, string axisArg = "x")
        {
            var positions = mesh.Positions.Select(p => Vector3.Transform(p, world)).ToArray();
            var normals = mesh.Normals is { Count: > 0 } n ? n : null;
            var min = new Vector3(float.MaxValue);
            var max = new Vector3(float.MinValue);
            foreach (var p in positions)
            {
                min = Vector3.Min(min, p);
                max = Vector3.Max(max, p);
            }

            var size = max - min;
            var centre = (min + max) / 2f;
            var extent = MathF.Max(size.X, MathF.Max(size.Y, size.Z));
            if (extent < 1e-5f) return;
            var scale = MathF.Min(width, height) * 0.8f / extent;

            // Camera: looking along the wheel axis (X in model space) shows the rim face.
                        var axis = axisArg ?? "x";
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
                        var eye = centre + dir * 4f;
                        var view = Matrix4x4.CreateLookAt(eye, centre, up);

            var screen = new Vector2[positions.Length];
            for (var i = 0; i < positions.Length; i++)
            {
                var v = Vector3.Transform(positions[i], view);
                var x = (v.X * scale) + width / 2f;
                var y = height / 2f - (v.Y * scale);
                screen[i] = new Vector2(x, y);
            }

            var light = Vector3.Normalize(new Vector3(-0.4f, 0.6f, 0.7f));
            for (var t = 0; t + 2 < mesh.Indices.Count; t += 3)
            {
                var i0 = mesh.Indices[t]; var i1 = mesh.Indices[t + 1]; var i2 = mesh.Indices[t + 2];
                if (i0 < 0 || i1 < 0 || i2 < 0 || i0 >= screen.Length || i1 >= screen.Length || i2 >= screen.Length) continue;

                var p0 = positions[i0]; var p1 = positions[i1]; var p2 = positions[i2];
                var edge1 = p1 - p0; var edge2 = p2 - p0;
                                var faceNormal = Vector3.Cross(edge1, edge2);
                                if (faceNormal.LengthSquared() < 1e-12f) continue;
                                faceNormal = Vector3.Normalize(faceNormal);

                var tri = new[] { screen[i0], screen[i1], screen[i2] };
                var minX = (int)MathF.Floor(tri.Min(p => p.X));
                var maxX = (int)MathF.Ceiling(tri.Max(p => p.X));
                var minY = (int)MathF.Floor(tri.Min(p => p.Y));
                var maxY = (int)MathF.Ceiling(tri.Max(p => p.Y));
                minX = Math.Max(minX, 0); minY = Math.Max(minY, 0);
                maxX = Math.Min(maxX, width - 1); maxY = Math.Min(maxY, height - 1);
                if (maxX < minX || maxY < minY) continue;

                var area = (tri[1].X - tri[0].X) * (tri[2].Y - tri[0].Y) - (tri[2].X - tri[0].X) * (tri[1].Y - tri[0].Y);
                if (MathF.Abs(area) < 1e-9f) continue;

                for (var y = minY; y <= maxY; y++)
                {
                    for (var x = minX; x <= maxX; x++)
                    {
                        var px = x + 0.5f; var py = y + 0.5f;
                        var w0 = ((tri[1].X - tri[0].X) * (py - tri[0].Y) - (px - tri[0].X) * (tri[1].Y - tri[0].Y)) / area;
                        var w1 = ((px - tri[0].X) * (tri[2].Y - tri[0].Y) - (tri[2].X - tri[0].X) * (py - tri[0].Y)) / area;
                        var w2 = 1f - w0 - w1;
                        if (w0 < 0 || w1 < 0 || w2 < 0) continue;

                        var u = w1 * mesh.UV0![i0].X + w2 * mesh.UV0[i1].X + w0 * mesh.UV0[i2].X;
                        var v = w1 * mesh.UV0[i0].Y + w2 * mesh.UV0[i1].Y + w0 * mesh.UV0[i2].Y;

                        var shade = MathF.Max(0.25f, MathF.Abs(Vector3.Dot(faceNormal, light)));
                        byte r, g, b;
                        if (texture != null && texture.Pixels is { Length: > 0 } && mesh.UV0 is { Count: > 0 })
                        {
                            var tx = (int)(u * texture.Width) % texture.Width;
                            var ty = (int)((1f - v) * texture.Height) % texture.Height;
                            if (tx < 0) tx += texture.Width;
                            if (ty < 0) ty += texture.Height;
                            var o = (ty * texture.Width + tx) * 4;
                            r = texture.Pixels[o]; g = texture.Pixels[o + 1]; b = texture.Pixels[o + 2];
                        }
                        else
                        {
                            r = tint.R; g = tint.G; b = tint.B;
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
    }
}

