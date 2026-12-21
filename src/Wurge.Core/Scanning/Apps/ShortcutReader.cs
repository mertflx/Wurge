using System.Text;

namespace Wurge.Core.Scanning.Apps;

/// <summary>Reads the local target of a .lnk file without the shell (MS-SHLLINK, LinkInfo only).</summary>
internal static class ShortcutReader
{
    public static string? Target(string path)
    {
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists || info.Length is < 76 or > 1_000_000) return null;
            var b = File.ReadAllBytes(path);
            if (BitConverter.ToInt32(b, 0) != 0x4C) return null;
            var flags = BitConverter.ToUInt32(b, 20);
            if ((flags & 2) == 0) return null; // no LinkInfo
            var at = 76;
            if ((flags & 1) != 0) at += 2 + BitConverter.ToUInt16(b, at);
            var header = BitConverter.ToInt32(b, at + 4);
            if ((BitConverter.ToInt32(b, at + 8) & 1) == 0) return null; // not a local path
            if (header >= 0x24)
            {
                var start = at + BitConverter.ToInt32(b, at + 28);
                var end = start;
                while (end + 1 < b.Length && (b[end] | b[end + 1]) != 0) end += 2;
                return Encoding.Unicode.GetString(b, start, end - start);
            }
            var from = at + BitConverter.ToInt32(b, at + 16);
            var to = Array.IndexOf(b, (byte)0, from);
            var text = Encoding.Latin1.GetString(b, from, to - from);
            // Non-ASCII ANSI paths depend on the code page: don't guess.
            return text.All(char.IsAscii) ? text : null;
        }
        catch { return null; }
    }
}
