using VehicleForge.Core.Reporting;
using VehicleForge.Formats.Rw.Txd;

var report = new Report();
var textures = new TxdReader().Read(args[0], report);

foreach (var t in textures)
{
    // ASCII art of a downscaled version so we can eyeball the decoded pixels.
    const int cols = 32;
    var rows = Math.Max(1, t.Height * cols / t.Width);
    Console.WriteLine($"--- {t.Name} {t.Width}x{t.Height} ---");
    for (var ry = 0; ry < rows; ry++)
    {
        var line = new char[cols];
        for (var rx = 0; rx < cols; rx++)
        {
            var x = rx * t.Width / cols;
            var y = ry * t.Height / rows;
            var i = (y * t.Width + x) * 4;
            var lum = (t.Pixels[i] * 299 + t.Pixels[i + 1] * 587 + t.Pixels[i + 2] * 114) / 1000;
            line[rx] = " .:-=+*#%@"[Math.Clamp(lum * 10 / 256, 0, 9)];
        }

        Console.WriteLine(new string(line));
    }
}
