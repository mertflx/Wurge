namespace Wurge.Core.Util;

public sealed record DiskInfo(string Root, long Total, long Free, string Label = "");

public static class Drives
{
    /// <summary>The local disks the user can pick. Cloud drives that show up as disks are left out.</summary>
    public static IReadOnlyList<DiskInfo> Local()
    {
        var found = new List<DiskInfo>();
        foreach (var d in DriveInfo.GetDrives())
            try
            {
                if (d.DriveType != DriveType.Fixed || !d.IsReady || d.VolumeLabel.Equals("Google Drive", StringComparison.OrdinalIgnoreCase)) continue;
                found.Add(new(d.Name, d.TotalSize, d.TotalFreeSpace, d.VolumeLabel));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return found;
    }
}
