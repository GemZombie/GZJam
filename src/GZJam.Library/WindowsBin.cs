using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using Microsoft.Win32;

namespace GZJam.Library;

/// <summary>
/// Windows' Recycle Bin, through the shell's own file operation. It says beforehand when a delete
/// wouldn't go to the bin, so that can be stopped (the older call deletes for good without a word),
/// and says where the bin put the file, so it can be taken out again.
/// </summary>
[SupportedOSPlatform("windows")]
internal static class WindowsBin
{
    private const uint NoWindows = 0x4 | 0x10 | 0x200 | 0x400;   // silent, no questions, no errors shown
    private const uint AllowUndo = 0x40, RecycleOnDelete = 0x0008_0000, FailAtOnce = 0x0010_0000;
    private const uint ToTheBin = 0x80;   // TSF_DELETE_RECYCLE_IF_POSSIBLE
    private const uint FilePath = 0x8005_8000;   // SIGDN_FILESYSPATH
    private const int Ok = 0, Abort = unchecked((int)0x80004004);
    private const int FileInUse = unchecked((int)0x80270027), InsideInUse = unchecked((int)0x80270028);   // the shell's words for a sharing violation
    private const int SharingViolation = unchecked((int)0x80070020);

    /// <summary>
    /// Puts a file or folder in the bin. The shell wants a thread of its own kind. It waits about a
    /// second itself for a file in use, but not for one in a folder (#576): tried again as long as
    /// <see cref="BusyFile"/> would.
    /// </summary>
    public static Recycled Recycle(string path)
    {
        Recycled? recycled = null;
        Exception? failed = null;
        var thread = new Thread(() =>
        {
            try
            {
                long start = Environment.TickCount64;
                while (recycled is null)
                {
                    try
                    {
                        recycled = RecycleHere(path);
                    }
                    catch (IOException e) when (BusyFile.InUse(e) && Environment.TickCount64 - start < BusyFile.MaxWait.TotalMilliseconds)
                    {
                        Thread.Sleep(200);
                    }
                }
            }
            catch (Exception e)
            {
                failed = e as IOException ?? new IOException($"Windows couldn't move it to the Recycle Bin ({e.Message}).", e);
            }
        }) { IsBackground = true, Name = "Recycle Bin" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        return failed is null ? recycled! : throw failed;
    }

    private static Recycled RecycleHere(string path)
    {
        var id = typeof(IShellItem).GUID;
        SHCreateItemFromParsingName(path, IntPtr.Zero, ref id, out var item);
        var operation = (IFileOperation)new FileOperation();
        var watch = new Watch();
        try
        {
            operation.SetOperationFlags(NoWindows | AllowUndo | RecycleOnDelete | FailAtOnce);
            operation.DeleteItem(item, watch);
            int result = operation.PerformOperations();
            if (watch.ForGood)
                throw new IOException("There's no Recycle Bin for it.");
            int error = watch.Result < 0 ? watch.Result : result;
            if (error is FileInUse or InsideInUse)
                throw new IOException("Another program has it open.", SharingViolation);
            if (error < 0)
                throw new IOException($"Windows couldn't move it to the Recycle Bin (error 0x{error:X}).");
            // Beside "$RABC123.mp3", the bin keeps where it was in "$IABC123.mp3".
            string? note = watch.Place is { } place && Path.GetFileName(place) is { } name && name.StartsWith("$R", StringComparison.OrdinalIgnoreCase)
                ? Path.Combine(Path.GetDirectoryName(place)!, "$I" + name[2..]) : null;
            return new Recycled(path, watch.Place, note);
        }
        finally
        {
            Marshal.FinalReleaseComObject(operation);
            Marshal.FinalReleaseComObject(item);
        }
    }

    /// <summary>What the bin of that drive is set to take, in bytes, as its properties window has it; 0: files are deleted at once.</summary>
    public static long? Room(string path)
    {
        try
        {
            if (Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Policies\Explorer", "NoRecycleFiles", null) is int and not 0)
                return 0;
            var (mount, volume) = (new StringBuilder(1024), new StringBuilder(64));
            if (!GetVolumePathNameW(path, mount, mount.Capacity) || !GetVolumeNameForVolumeMountPointW(mount.ToString(), volume, volume.Capacity))
                return null;
            string name = volume.ToString();
            int brace = name.IndexOf('{');
            if (brace < 0)
                return null;
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\BitBucket\Volume\" + name[brace..].TrimEnd('\\'));
            return key?.GetValue("NukeOnDelete") is int and not 0 ? 0
                : key?.GetValue("MaxCapacity") is int megabytes ? (uint)megabytes * 1024L * 1024 : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return null;
        }
    }

    /// <summary>Stops a delete that wouldn't go to the bin, and hears where the bin put it.</summary>
    [ComVisible(true)]
    private sealed class Watch : IFileOperationProgressSink
    {
        public bool ForGood { get; private set; }
        public int Result { get; private set; }
        public string? Place { get; private set; }

        public int PreDeleteItem(uint flags, IShellItem item)
        {
            ForGood |= (flags & ToTheBin) == 0;
            return ForGood ? Abort : Ok;
        }

        public int PostDeleteItem(uint flags, IShellItem item, int result, IShellItem? now)
        {
            Result = result;
            if (result >= 0 && now is not null && now.GetDisplayName(FilePath, out IntPtr text) >= 0)
            {
                Place = Marshal.PtrToStringUni(text);
                Marshal.FreeCoTaskMem(text);
            }
            return Ok;
        }

        public int StartOperations() => Ok;
        public int FinishOperations(int result) => Ok;
        public int PreRenameItem(uint flags, IShellItem item, string? name) => Ok;
        public int PostRenameItem(uint flags, IShellItem item, string? name, int result, IShellItem? now) => Ok;
        public int PreMoveItem(uint flags, IShellItem item, IShellItem into, string? name) => Ok;
        public int PostMoveItem(uint flags, IShellItem item, IShellItem into, string? name, int result, IShellItem? now) => Ok;
        public int PreCopyItem(uint flags, IShellItem item, IShellItem into, string? name) => Ok;
        public int PostCopyItem(uint flags, IShellItem item, IShellItem into, string? name, int result, IShellItem? now) => Ok;
        public int PreNewItem(uint flags, IShellItem into, string? name) => Ok;
        public int PostNewItem(uint flags, IShellItem into, string? name, string? template, uint attributes, int result, IShellItem? now) => Ok;
        public int UpdateProgress(uint total, uint soFar) => Ok;
        public int ResetTimer() => Ok;
        public int PauseTimer() => Ok;
        public int ResumeTimer() => Ok;
    }

    // ───────────── The shell's own, each in its order ─────────────

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
    private static extern void SHCreateItemFromParsingName(string path, IntPtr context, ref Guid id, [MarshalAs(UnmanagedType.Interface)] out IShellItem item);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetVolumePathNameW(string path, StringBuilder mount, int length);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetVolumeNameForVolumeMountPointW(string mount, StringBuilder volume, int length);

    [ComImport, Guid("3ad05575-8857-4850-9277-11b85bdb8e09")]
    private class FileOperation;

    [ComImport, Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItem
    {
        [PreserveSig] int BindToHandler(IntPtr context, ref Guid handler, ref Guid id, out IntPtr found);
        [PreserveSig] int GetParent(out IShellItem parent);
        [PreserveSig] int GetDisplayName(uint kind, out IntPtr name);
        [PreserveSig] int GetAttributes(uint mask, out uint attributes);
        [PreserveSig] int Compare(IShellItem other, uint hint, out int order);
    }

    [ComImport, Guid("947aab5f-0a5c-4c13-b4d6-4bf7836fc9f8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IFileOperation
    {
        uint Advise(IFileOperationProgressSink sink);
        void Unadvise(uint cookie);
        void SetOperationFlags(uint flags);
        void SetProgressMessage([MarshalAs(UnmanagedType.LPWStr)] string message);
        void SetProgressDialog(IntPtr dialog);
        void SetProperties(IntPtr properties);
        void SetOwnerWindow(IntPtr window);
        void ApplyPropertiesToItem(IShellItem item);
        void ApplyPropertiesToItems(IntPtr items);
        void RenameItem(IShellItem item, [MarshalAs(UnmanagedType.LPWStr)] string name, IFileOperationProgressSink? sink);
        void RenameItems(IntPtr items, [MarshalAs(UnmanagedType.LPWStr)] string name);
        void MoveItem(IShellItem item, IShellItem into, [MarshalAs(UnmanagedType.LPWStr)] string? name, IFileOperationProgressSink? sink);
        void MoveItems(IntPtr items, IShellItem into);
        void CopyItem(IShellItem item, IShellItem into, [MarshalAs(UnmanagedType.LPWStr)] string? name, IFileOperationProgressSink? sink);
        void CopyItems(IntPtr items, IShellItem into);
        void DeleteItem(IShellItem item, IFileOperationProgressSink? sink);
        void DeleteItems(IntPtr items);
        void NewItem(IShellItem into, uint attributes, [MarshalAs(UnmanagedType.LPWStr)] string name, [MarshalAs(UnmanagedType.LPWStr)] string? template, IFileOperationProgressSink? sink);
        [PreserveSig] int PerformOperations();
        [PreserveSig] int GetAnyOperationsAborted([MarshalAs(UnmanagedType.Bool)] out bool aborted);
    }

    [ComImport, Guid("04b0f1a7-9490-44bc-96e1-4296a31252e2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IFileOperationProgressSink
    {
        [PreserveSig] int StartOperations();
        [PreserveSig] int FinishOperations(int result);
        [PreserveSig] int PreRenameItem(uint flags, IShellItem item, [MarshalAs(UnmanagedType.LPWStr)] string? name);
        [PreserveSig] int PostRenameItem(uint flags, IShellItem item, [MarshalAs(UnmanagedType.LPWStr)] string? name, int result, IShellItem? now);
        [PreserveSig] int PreMoveItem(uint flags, IShellItem item, IShellItem into, [MarshalAs(UnmanagedType.LPWStr)] string? name);
        [PreserveSig] int PostMoveItem(uint flags, IShellItem item, IShellItem into, [MarshalAs(UnmanagedType.LPWStr)] string? name, int result, IShellItem? now);
        [PreserveSig] int PreCopyItem(uint flags, IShellItem item, IShellItem into, [MarshalAs(UnmanagedType.LPWStr)] string? name);
        [PreserveSig] int PostCopyItem(uint flags, IShellItem item, IShellItem into, [MarshalAs(UnmanagedType.LPWStr)] string? name, int result, IShellItem? now);
        [PreserveSig] int PreDeleteItem(uint flags, IShellItem item);
        [PreserveSig] int PostDeleteItem(uint flags, IShellItem item, int result, IShellItem? now);
        [PreserveSig] int PreNewItem(uint flags, IShellItem into, [MarshalAs(UnmanagedType.LPWStr)] string? name);
        [PreserveSig] int PostNewItem(uint flags, IShellItem into, [MarshalAs(UnmanagedType.LPWStr)] string? name, [MarshalAs(UnmanagedType.LPWStr)] string? template, uint attributes, int result, IShellItem? now);
        [PreserveSig] int UpdateProgress(uint total, uint soFar);
        [PreserveSig] int ResetTimer();
        [PreserveSig] int PauseTimer();
        [PreserveSig] int ResumeTimer();
    }
}
