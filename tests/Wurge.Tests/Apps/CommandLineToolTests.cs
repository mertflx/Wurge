using Wurge.Core.Models;
using Wurge.Core.Scanning.Apps;

namespace Wurge.Tests.Apps;

public class CommandLineToolTests
{
    [Theory]
    [InlineData("npm", "@scope/tool", true)]
    [InlineData("npm", "vercel", true)]
    [InlineData("npm", "a & calc", false)]
    [InlineData("npm", "a\"b", false)]
    [InlineData("npm", "%PATH%", false)]
    [InlineData("npm", "-g", false)]
    [InlineData("npm", "x\n", false)]
    [InlineData("pipx", "a/b", false)]
    [InlineData("cargo", "rip-grep_2", true)]
    public void Names(string manager, string name, bool ok) => Assert.Equal(ok, CommandLineToolScanner.IsValidName(manager, name));

    [Fact]
    public async Task ReadsToolsFromDisk()
    {
        using var t = new Tree();
        var bin = Path.GetDirectoryName(t.File(@"bin\npm.cmd", 1))!;
        t.File(@"bin\cargo.exe", 1);
        void Package(string name, string version)
        {
            var file = t.File(Path.Combine(t.Paths.RoamingAppData, "npm", "node_modules", name, "package.json"), 1);
            File.WriteAllText(file, $$"""{"version":"{{version}}"}""");
        }
        Package("vercel", "1.0.0");
        Package(@"@openai\codex", "2.0.0");
        Package("npm", "9");
        Package("corepack", "1");
        File.WriteAllText(t.File(Path.Combine(t.Paths.Home, ".cargo", ".crates.toml"), 1),
            "[v1]\n\"ripgrep 14.1.0 (registry+https://x)\" = [\"rg.exe\"]\n");
        t.File(Path.Combine(t.Paths.Home, ".dotnet", "tools", ".store", "dotnet-ef", "9.0.0", "a.dll")); // no dotnet on PATH

        var tools = await new CommandLineToolScanner(bin).ScanAsync(t.Paths, default);
        Assert.Equal(["cargo:ripgrep", "npm:@openai/codex", "npm:vercel"], tools.Select(x => x.Id));
        Assert.Equal([Path.Combine(bin, "npm.cmd"), "uninstall", "-g", "vercel"], tools[2].RemoveCommand);
    }

    [Fact]
    public async Task RemoveRefusesForgedCommands()
    {
        var tool = new CommandLineTool { Id = "x", Name = "x", Manager = "npm", RemoveCommand = [@"C:\Windows\System32\cmd.exe", "uninstall", "-g", "x"] };
        Assert.False((await new CommandLineToolScanner("").RemoveAsync(tool, default)).Ok);
    }
}
