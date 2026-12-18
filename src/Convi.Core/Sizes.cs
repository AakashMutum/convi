using System.Globalization;

namespace Convi.Core;

public static class Sizes
{
    public static string Format(long bytes)
    {
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        double v = bytes;
        var u = 0;
        while (v >= 1024 && u < units.Length - 1) { v /= 1024; u++; }
        var fmt = u == 0 || v >= 100 ? "0" : "0.#";
        return v.ToString(fmt, CultureInfo.InvariantCulture) + " " + units[u];
    }

    /// <summary>"2.4 MB to 610 KB, 75% smaller" style summary.</summary>
    public static string Change(long before, long after)
    {
        var text = $"{Format(before)} to {Format(after)}";
        if (before <= 0) return text;
        var pct = (int)Math.Round((1 - (double)after / before) * 100);
        return pct switch
        {
            > 0 => $"{text}, {pct}% smaller",
            < 0 => $"{text}, {-pct}% larger",
            _ => $"{text}, same size",
        };
    }

    public static long Total(IEnumerable<string> paths) =>
        paths.Where(File.Exists).Sum(p => new FileInfo(p).Length);
}
