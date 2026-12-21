using Wurge.Core.Util;

namespace Wurge.Tests.Core;

public sealed class PathRulesTests
{
    [Theory]
    [InlineData(@"C:\Windows \x")]
    [InlineData(@"C:\Windows.\x")]
    [InlineData(@"C:\a\b ")]
    [InlineData(@"C:\a\b.")]
    [InlineData(@"C:/a /b")]
    [InlineData(@"C:\a\..\b")]
    [InlineData(@"C:\a\.\b")]
    public void Trailing_space_or_dot_names_are_refused(string path) => Assert.Null(PathRules.Normalize(path));

    [Theory]
    [InlineData(@"\\server\share\x")]
    [InlineData("//server/share/x")]
    [InlineData(@"\\?\C:\Windows")]
    [InlineData(@"\\.\C:")]
    public void Unc_and_device_paths_are_refused(string path) => Assert.Null(PathRules.Normalize(path));

    /// <summary>Windows reads any two leading separators as a share or device path.</summary>
    [Theory]
    [InlineData(@"\/server\share\x")]
    [InlineData(@"/\server\share\x")]
    [InlineData(@"\/?\C:\Windows")]
    public void Unc_written_with_mixed_separators_is_refused(string path) => Assert.Null(PathRules.Normalize(path));

    [Theory]
    [InlineData(@"C:\a\file.txt:hidden")]
    [InlineData(@"C:\a\file.txt::$DATA")]
    [InlineData(@"C:\a:b\c")]
    public void Alternate_streams_are_refused(string path) => Assert.Null(PathRules.Normalize(path));

    [Theory]
    [InlineData(null)]
    [InlineData("   ")]
    [InlineData("C:")]
    [InlineData(@"C:file")]
    [InlineData(@"\rooted")]
    [InlineData(@"a\b")]
    public void Paths_that_are_not_fully_qualified_are_refused(string? path) => Assert.Null(PathRules.Normalize(path));

    [Fact]
    public void Drive_root_keeps_its_separator_and_holds_everything_on_the_drive()
    {
        Assert.Equal(@"C:\", PathRules.Normalize(@"C:\"));
        Assert.True(PathRules.IsInside(@"C:\a", @"C:\"));
        Assert.False(PathRules.IsInside(@"C:\", @"C:\"));
        Assert.False(PathRules.IsInside(@"D:\a", @"C:\"));
    }

    [Fact]
    public void Comparisons_ignore_case_and_trailing_separators_and_respect_name_boundaries()
    {
        Assert.True(PathRules.Same(@"C:\A\B\", @"c:\a\b"));
        Assert.True(PathRules.IsInside(@"C:\a\b", @"C:\A"));
        Assert.False(PathRules.IsInside(@"C:\ab", @"C:\a"));
        Assert.True(PathRules.IsSameOrInside(@"C:\a", @"C:\a"));
    }
}
