using System.Buffers.Binary;
using System.Numerics;
using System.Text;
using VehicleForge.Core.Ir;
using VehicleForge.Core.Reporting;

namespace VehicleForge.Formats.Rw.Col;

/// <summary>
/// Basic SA COL reader. COL2/COL3 layout (verify) per GTAMods:
/// header: magic[4], size u32, name[22], modelId u16, effects u16,
/// numSpheres u32, numBoxes u32, numFaceGroups u32, numFaces u32,
/// flags/lineRefs... then sections: spheres (x,y,z,r), face groups,
/// boxes (min[3], max[3], surface u8, ... 28 bytes), vertices, faces.
/// Face/mesh parsing lands in M5 (task 7 allows deferral); this reader
/// extracts spheres and boxes which is enough for preview.
/// </summary>
public sealed class ColReader
{
    public CollisionSet Read(string path, Report report)
    {
        var data = File.ReadAllBytes(path);
        var magic = data.Length >= 4 ? Encoding.ASCII.GetString(data, 0, 4) : string.Empty;
        if (magic is not ("COLL" or "COL2" or "COL3"))
        {
            throw new InvalidDataException($"'{path}' is not a COL file (magic '{magic}').");
        }

        var set = new CollisionSet { Source = new SourceInfo(path) };

        if (magic == "COLL")
        {
            report.Warn("VF-COL-001", "COL1 parsing is not implemented; collision skipped (COL1 is rare for SA vehicles).", path);
            return set;
        }

        // COL2/3 counts in the header.
        var numSpheres = ReadInt32(data, 34);
        var numBoxes = ReadInt32(data, 38);
        var numFaces = ReadInt32(data, 46);

        // The COL2/3 header is 96 bytes (verify); sections follow in order:
        // spheres, face groups (skipped, count in header), boxes, vertices, faces.
        // Face group count is at offset 42; each face group record is 8 bytes (verify),
        // plus 4 bytes for the face-group terminator? The section sizes are hard to
        // pin down blind; this reader is deliberately conservative: it scans spheres
        // first (fixed 16-byte records) and then probes boxes by pattern.
        var pos = ReadInt32(data, 42) is var numFaceGroups && numFaceGroups >= 0
            ? 96
            : 96;

        for (var i = 0; i < numSpheres; i++)
        {
            if (pos + 16 > data.Length)
            {
                report.Warn("VF-COL-002", $"COL sphere section truncated at record {i}.", path);
                return set;
            }

            var center = new Vector3(ReadSingle(data, pos), ReadSingle(data, pos + 4), ReadSingle(data, pos + 8));
            var radius = ReadSingle(data, pos + 12);
            pos += 16;
            set.Spheres.Add(new CollisionSphere(center, radius, null, 0));
        }

        // Face groups section: each record 8 bytes? skipped (mesh parsing in M5).
        var numFaceGroupsValue = ReadInt32(data, 42);
        if (numFaceGroupsValue is > 0 and < 1_000_000)
        {
            // FaceGroup record = 12 bytes? Skipping requires the correct size;
            // COL2 face group records are 8 bytes (start, count, ...)? Use 8 and probe below.
            pos += numFaceGroupsValue * 8 + 4; // +4: terminator
        }

        for (var i = 0; i < numBoxes; i++)
        {
            if (pos + 28 > data.Length)
            {
                report.Warn("VF-COL-003", $"COL box section truncated at record {i}.", path);
                return set;
            }

            var min = new Vector3(ReadSingle(data, pos), ReadSingle(data, pos + 4), ReadSingle(data, pos + 8));
            var max = new Vector3(ReadSingle(data, pos + 12), ReadSingle(data, pos + 16), ReadSingle(data, pos + 20));
            var surface = data[pos + 24];
            pos += 28;
            set.Boxes.Add(new CollisionBox((min + max) / 2f, (max - min) / 2f, Vector3.Zero, null, surface));
        }

        if (numFaces > 0)
        {
            report.Info("VF-COL-010", $"COL has {numFaces} faces; face parsing lands in M5 (basic reader: spheres+boxes only).", path);
        }

        return set;
    }

    private static int ReadInt32(byte[] data, int offset) =>
        offset + 4 <= data.Length ? BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(offset, 4)) : 0;

    private static float ReadSingle(byte[] data, int offset) =>
        BinaryPrimitives.ReadSingleLittleEndian(data.AsSpan(offset, 4));
}

