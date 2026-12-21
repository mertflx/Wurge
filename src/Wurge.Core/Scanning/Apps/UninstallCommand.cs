using System.Text.RegularExpressions;

namespace Wurge.Core.Scanning.Apps;

/// <summary>An UninstallString split into the program and its arguments, without any shell.</summary>
public sealed partial record UninstallCommand(string Executable, string Arguments)
{
    /// <summary>Null when the program can't be told apart safely (scripts, relative names, missing files).</summary>
    public static UninstallCommand? Parse(string? command, string systemDirectory, Func<string, bool> fileExists)
    {
        if (string.IsNullOrWhiteSpace(command)) return null;
        var text = Environment.ExpandEnvironmentVariables(command.Trim().TrimEnd('\0'));
        string exe, args;

        var system = SystemTool().Match(text);
        if (WinGet().Match(text) is { Success: true } winget)
        {
            // winget's own entries name it bare; it lives in the user's app aliases.
            exe = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Microsoft\WindowsApps\winget.exe");
            args = text[winget.Length..].Trim();
        }
        else if (system.Success)
        {
            exe = system.Groups["name"].Value;
            args = text[system.Length..].Trim();
        }
        else if (text[0] == '"')
        {
            var end = text.IndexOf('"', 1);
            if (end < 0) return null;
            exe = text[1..end].Trim();
            args = text[(end + 1)..].Trim();
        }
        else
        {
            // Unquoted, possibly with spaces: the first ".exe" boundary that is a real file.
            string? found = null;
            var length = 0;
            foreach (Match m in ExeEnd().Matches(text))
            {
                var candidate = text[..(m.Index + m.Length)];
                if (!fileExists(candidate)) continue;
                found = candidate; length = candidate.Length;
                break;
            }
            if (found is null) return null;
            exe = found;
            args = text[length..].Trim();
        }

        var file = Path.GetFileName(exe).ToLowerInvariant();
        if (file is "msiexec" or "msiexec.exe")
        {
            exe = Path.Combine(systemDirectory, "msiexec.exe");
            args = InstallSwitch().Replace(args, "/X");
        }
        else if (file is "rundll32" or "rundll32.exe")
        {
            if (!Path.IsPathFullyQualified(exe)) exe = Path.Combine(systemDirectory, "rundll32.exe");
        }

        if (!Path.IsPathFullyQualified(exe) || exe.StartsWith(@"\\", StringComparison.Ordinal)) return null;
        if (!exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return null;
        // Shells would run whatever the arguments say.
        if (Path.GetFileName(exe).ToLowerInvariant() is "cmd.exe" or "powershell.exe" or "pwsh.exe" or "wscript.exe" or "cscript.exe" or "mshta.exe") return null;
        return fileExists(exe) ? new(exe, args) : null;
    }

    /// <summary>msiexec or rundll32, with or without folder, possibly glued to its first switch.</summary>
    [GeneratedRegex(@"^""?(?<name>([a-z]:\\[^""/]*?\\)?(msiexec|rundll32)(\.exe)?)""?(?=$|\s|/)", RegexOptions.IgnoreCase)]
    private static partial Regex SystemTool();

    [GeneratedRegex(@"^winget(\.exe)?(?=\s)", RegexOptions.IgnoreCase)]
    private static partial Regex WinGet();

    [GeneratedRegex(@"\.exe(?=$|\s|/)", RegexOptions.IgnoreCase)]
    private static partial Regex ExeEnd();

    [GeneratedRegex(@"(?<=^|\s)[/-][iI]\s*(?=""?\{)")]
    private static partial Regex InstallSwitch();
}
