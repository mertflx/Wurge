using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;
using Wurge.Core.Models;

namespace Wurge.Core.Cleaning;

public interface IRecycleBin
{
    /// <summary>Moves each path to the Recycle Bin. A path missing from the result moved; one in it stayed, with the reason.</summary>
    IReadOnlyDictionary<string, LText> Move(IReadOnlyList<string> paths);
    /// <summary>Room left in the bin of the drive that holds this path, or null when the drive has no usable bin.</summary>
    long? RoomFor(string path);
    long TotalBytes();
}

/// <summary>
/// The Windows shell deletes for good, without a word, whatever the bin can't take. This class never lets it:
/// a drive with no bin or not enough room is refused first, and the shell is stopped if it plans a permanent delete.
/// </summary>
public sealed class RecycleBin : IRecycleBin
{
    static readonly LText NoBin = new("The Recycle Bin can't take it, so it was left in place.", "Geri Dönüşüm Kutusu bunu alamadığı için yerinde bırakıldı.");
    static readonly LText InUse = new("An app is still using this. Close it and clean again.", "Bir uygulama bunu hâlâ kullanıyor. Kapatıp yeniden temizleyin.");
    static readonly LText Denied = new("Windows didn't allow it. It may need administrator rights.", "Windows izin vermedi. Yönetici yetkisi gerekebilir.");
    static readonly LText Other = new("Windows couldn't move it.", "Windows bunu taşıyamadı.");

    public IReadOnlyDictionary<string, LText> Move(IReadOnlyList<string> paths)
    {
        IReadOnlyDictionary<string, LText> result = new Dictionary<string, LText>();
        Exception? error = null;
        var thread = new Thread(() => { try { result = MoveOnSta(paths); } catch (Exception e) { error = e; } });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (error is not null) return paths.Where(Exists).ToDictionary(p => p, _ => Other);
        return result;
    }

    static bool Exists(string p) => File.Exists(p) || Directory.Exists(p);

    static Dictionary<string, LText> MoveOnSta(IReadOnlyList<string> paths)
    {
        var failed = new Dictionary<string, LText>(StringComparer.OrdinalIgnoreCase);
        var op = (IFileOperation)new FileOperation();
        var sink = new Sink();
        // ALLOWUNDO | NOCONFIRMATION | SILENT | NOERRORUI | RECYCLEONDELETE | ADDUNDORECORD
        op.SetOperationFlags(0x0040 | 0x0010 | 0x0004 | 0x0400 | 0x00080000 | 0x20000000);
        op.Advise(sink, out var cookie);
        var iid = typeof(IShellItem).GUID;
        var queued = 0;
        foreach (var p in paths)
        {
            if (SHCreateItemFromParsingName(p, 0, in iid, out var item) != 0) { failed[p] = Other; continue; }
            op.DeleteItem(item, null);
            queued++;
        }
        if (queued > 0) { try { op.PerformOperations(); } catch (COMException) { } }
        op.Unadvise(cookie);

        foreach (var p in paths)
        {
            if (!Exists(p)) { failed.Remove(p); continue; }
            failed[p] = sink.WouldNuke.Contains(p) ? NoBin
                : sink.Errors.TryGetValue(p, out var hr) ? Describe(hr) : failed.GetValueOrDefault(p, InUse);
        }
        Marshal.FinalReleaseComObject(op);
        return failed;
    }

    static LText Describe(int hr) => (uint)hr switch
    {
        0x80070020 or 0x80070021 or 0x80270224 or 0x80270027 => InUse,
        0x80070005 or 0x80270022 or 0x80270021 => Denied,
        _ => InUse,
    };

    public long? RoomFor(string path)
    {
        try
        {
            var root = Path.GetPathRoot(Path.GetFullPath(path))!;
            if (new DriveInfo(root).DriveType != DriveType.Fixed) return null;
            var name = new StringBuilder(64);
            if (!GetVolumeNameForVolumeMountPoint(root, name, name.Capacity)) return null;
            var guid = name.ToString(); guid = guid[guid.IndexOf('{')..(guid.IndexOf('}') + 1)];
            using var key = Registry.CurrentUser.OpenSubKey($@"Software\Microsoft\Windows\CurrentVersion\Explorer\BitBucket\Volume\{guid}");
            if (key?.GetValue("NukeOnDelete") is int nuke && nuke != 0) return null;
            // Windows sets the figure the first time it uses the bin; until then assume its own 5 % default.
            var capacity = key?.GetValue("MaxCapacity") is int mb ? (long)(uint)mb * 1024 * 1024 : new DriveInfo(root).TotalSize / 20;
            return Math.Max(0, capacity - Query(root));
        }
        catch { return null; }
    }

    public long TotalBytes()
    {
        long total = 0;
        foreach (var d in DriveInfo.GetDrives())
            try { if (d.DriveType == DriveType.Fixed && d.IsReady) total += Query(d.Name); } catch { }
        return total;
    }

    static long Query(string root)
    {
        var info = new SHQUERYRBINFO { cbSize = Marshal.SizeOf<SHQUERYRBINFO>() };
        return SHQueryRecycleBin(root, ref info) == 0 ? info.i64Size : 0;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct SHQUERYRBINFO { public int cbSize; public long i64Size; public long i64NumItems; }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHQueryRecycleBin(string root, ref SHQUERYRBINFO info);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHCreateItemFromParsingName(string path, nint bc, in Guid iid, [MarshalAs(UnmanagedType.Interface)] out IShellItem item);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool GetVolumeNameForVolumeMountPoint(string root, StringBuilder name, int length);

    [ComImport, Guid("3AD05575-8857-4850-9277-11B85BDB8E09")] class FileOperation { }

    [ComImport, Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellItem
    {
        void BindToHandler(nint pbc, in Guid bhid, in Guid riid, out nint ppv);
        void GetParent(out IShellItem ppsi);
        void GetDisplayName(uint sigdn, [MarshalAs(UnmanagedType.LPWStr)] out string name);
        void GetAttributes(uint mask, out uint attributes);
        void Compare(IShellItem psi, uint hint, out int order);
    }

    [ComImport, Guid("947AAB5F-0A5C-4C13-B4D6-4BF7836FC9F8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IFileOperation
    {
        void Advise(IFileOperationProgressSink sink, out uint cookie);
        void Unadvise(uint cookie);
        void SetOperationFlags(uint flags);
        void SetProgressMessage([MarshalAs(UnmanagedType.LPWStr)] string message);
        void SetProgressDialog(nint dialog);
        void SetProperties(nint properties);
        void SetOwnerWindow(nint owner);
        void ApplyPropertiesToItem(IShellItem item);
        void ApplyPropertiesToItems(nint items);
        void RenameItem(IShellItem item, [MarshalAs(UnmanagedType.LPWStr)] string name, IFileOperationProgressSink? sink);
        void RenameItems(nint items, [MarshalAs(UnmanagedType.LPWStr)] string name);
        void MoveItem(IShellItem item, IShellItem folder, [MarshalAs(UnmanagedType.LPWStr)] string? name, IFileOperationProgressSink? sink);
        void MoveItems(nint items, IShellItem folder);
        void CopyItem(IShellItem item, IShellItem folder, [MarshalAs(UnmanagedType.LPWStr)] string? name, IFileOperationProgressSink? sink);
        void CopyItems(nint items, IShellItem folder);
        void DeleteItem(IShellItem item, IFileOperationProgressSink? sink);
        void DeleteItems(nint items);
        void NewItem(IShellItem folder, uint attributes, [MarshalAs(UnmanagedType.LPWStr)] string name, [MarshalAs(UnmanagedType.LPWStr)] string? template, IFileOperationProgressSink? sink);
        void PerformOperations();
        void GetAnyOperationsAborted([MarshalAs(UnmanagedType.Bool)] out bool aborted);
    }

    [ComImport, Guid("04B0F1A7-9490-44BC-96E1-4296A31252E2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IFileOperationProgressSink
    {
        [PreserveSig] int StartOperations();
        [PreserveSig] int FinishOperations(int hr);
        [PreserveSig] int PreRenameItem(uint flags, IShellItem item, [MarshalAs(UnmanagedType.LPWStr)] string? name);
        [PreserveSig] int PostRenameItem(uint flags, IShellItem item, [MarshalAs(UnmanagedType.LPWStr)] string? name, int hr, IShellItem? created);
        [PreserveSig] int PreMoveItem(uint flags, IShellItem item, IShellItem folder, [MarshalAs(UnmanagedType.LPWStr)] string? name);
        [PreserveSig] int PostMoveItem(uint flags, IShellItem item, IShellItem folder, [MarshalAs(UnmanagedType.LPWStr)] string? name, int hr, IShellItem? created);
        [PreserveSig] int PreCopyItem(uint flags, IShellItem item, IShellItem folder, [MarshalAs(UnmanagedType.LPWStr)] string? name);
        [PreserveSig] int PostCopyItem(uint flags, IShellItem item, IShellItem folder, [MarshalAs(UnmanagedType.LPWStr)] string? name, int hr, IShellItem? created);
        [PreserveSig] int PreDeleteItem(uint flags, IShellItem item);
        [PreserveSig] int PostDeleteItem(uint flags, IShellItem item, int hr, IShellItem? created);
        [PreserveSig] int PreNewItem(uint flags, IShellItem folder, [MarshalAs(UnmanagedType.LPWStr)] string? name);
        [PreserveSig] int PostNewItem(uint flags, IShellItem folder, [MarshalAs(UnmanagedType.LPWStr)] string? name, [MarshalAs(UnmanagedType.LPWStr)] string? template, uint attributes, int hr, IShellItem? created);
        [PreserveSig] int UpdateProgress(uint total, uint done);
        [PreserveSig] int ResetTimer();
        [PreserveSig] int PauseTimer();
        [PreserveSig] int ResumeTimer();
    }

    [ComVisible(true), ClassInterface(ClassInterfaceType.None)]
    public sealed class Sink : IFileOperationProgressSink
    {
        internal readonly HashSet<string> WouldNuke = new(StringComparer.OrdinalIgnoreCase);
        internal readonly Dictionary<string, int> Errors = new(StringComparer.OrdinalIgnoreCase);
        static string? Name(IShellItem item) { try { item.GetDisplayName(0x80058000, out var n); return n; } catch { return null; } }

        int IFileOperationProgressSink.PreDeleteItem(uint flags, IShellItem item)
        {
            if ((flags & 0x80) != 0) return 0; // TSF_DELETE_RECYCLE_IF_POSSIBLE
            if (Name(item) is { } n) WouldNuke.Add(n);
            return unchecked((int)0x80004004); // E_ABORT: better left in place than gone for good
        }
        int IFileOperationProgressSink.PostDeleteItem(uint flags, IShellItem item, int hr, IShellItem? created)
        {
            if (hr < 0 && Name(item) is { } n) Errors[n] = hr;
            return 0;
        }
        int IFileOperationProgressSink.StartOperations() => 0;
        int IFileOperationProgressSink.FinishOperations(int hr) => 0;
        int IFileOperationProgressSink.PreRenameItem(uint f, IShellItem i, string? n) => 0;
        int IFileOperationProgressSink.PostRenameItem(uint f, IShellItem i, string? n, int hr, IShellItem? c) => 0;
        int IFileOperationProgressSink.PreMoveItem(uint f, IShellItem i, IShellItem d, string? n) => 0;
        int IFileOperationProgressSink.PostMoveItem(uint f, IShellItem i, IShellItem d, string? n, int hr, IShellItem? c) => 0;
        int IFileOperationProgressSink.PreCopyItem(uint f, IShellItem i, IShellItem d, string? n) => 0;
        int IFileOperationProgressSink.PostCopyItem(uint f, IShellItem i, IShellItem d, string? n, int hr, IShellItem? c) => 0;
        int IFileOperationProgressSink.PreNewItem(uint f, IShellItem d, string? n) => 0;
        int IFileOperationProgressSink.PostNewItem(uint f, IShellItem d, string? n, string? t, uint a, int hr, IShellItem? c) => 0;
        int IFileOperationProgressSink.UpdateProgress(uint t, uint d) => 0;
        int IFileOperationProgressSink.ResetTimer() => 0;
        int IFileOperationProgressSink.PauseTimer() => 0;
        int IFileOperationProgressSink.ResumeTimer() => 0;
    }
}
