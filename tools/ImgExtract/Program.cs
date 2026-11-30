using System.Buffers.Binary;
using System.Text;

// Extracts entries from a GTA SA IMG v2 archive (VER2 header + inline directory).
// Usage: imgx <archive.img> <outDir> <name-filter>
var imgPath = args[0];
var outDir = args[1];
var filter = args.Length > 2 ? args[2].ToLowerInvariant() : string.Empty;

using var fs = File.OpenRead(imgPath);
using var reader = new BinaryReader(fs);

var magic = new string(reader.ReadChars(4));
if (magic != "VER2")
{
    Console.Error.WriteLine($"Unsupported IMG version: '{magic}' (only VER2 handled).");
    return 1;
}

var entryCount = reader.ReadUInt32();
Directory.CreateDirectory(outDir);

var extracted = 0;
for (var i = 0; i < entryCount; i++)
{
    var entry = reader.ReadBytes(32);
    var offsetBlocks = BinaryPrimitives.ReadUInt32LittleEndian(entry.AsSpan(0, 4));
    var sizeBytes = BinaryPrimitives.ReadUInt32LittleEndian(entry.AsSpan(4, 4)) * 2048;
    var rawName = Encoding.ASCII.GetString(entry, 8, 24);
    var nullIndex = rawName.IndexOf('\0');
    var name = (nullIndex >= 0 ? rawName[..nullIndex] : rawName).ToLowerInvariant();
    if (name.Length == 0) continue;
    if (filter.Length > 0 && !name.Contains(filter)) continue;

    var data = new byte[sizeBytes];
    fs.Position = (long)offsetBlocks * 2048;
    var read = fs.Read(data);
    Array.Resize(ref data, read);
    File.WriteAllBytes(Path.Combine(outDir, name), data);
    Console.WriteLine($"{name} ({read} bytes)");
    extracted++;
}

Console.WriteLine($"extracted {extracted} of {entryCount} entries");
return 0;
