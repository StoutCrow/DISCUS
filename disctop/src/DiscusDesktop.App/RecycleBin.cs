using System.IO;
using System.Runtime.InteropServices;

namespace DiscusDesktop.App;

/// <summary>Moves a file to the Recycle Bin, or leaves it where it is. The older shell calls and the .NET helper delete for
/// good when the bin cannot take a file (or ask with a box a stray key can answer). This one is told before each delete
/// whether the file will be recycled, and stops it when not.</summary>
internal static class RecycleBin
{
    private const uint Silent = 0x4, NoConfirmation = 0x10, AllowUndo = 0x40, NoErrorUi = 0x400,
        RecycleOnDelete = 0x80000, EarlyFailure = 0x100000;
    private const uint Quiet = Silent | NoConfirmation | NoErrorUi | EarlyFailure;
    private const uint WillRecycle = 0x80; // TSF_DELETE_RECYCLE_IF_POSSIBLE
    private const int Ok = 0, Abort = unchecked((int)0x80004004);

    public static void Send(string path) => Delete(path, Quiet | AllowUndo | RecycleOnDelete);

    /// <summary>Internal so a test can ask for a permanent delete and see it refused.</summary>
    internal static void Delete(string path, uint flags)
    {
        var full = Path.GetFullPath(path);
        if (full.StartsWith(@"\\", StringComparison.Ordinal) || new DriveInfo(Path.GetPathRoot(full)!).DriveType != DriveType.Fixed)
            throw new IOException("This drive has no Recycle Bin, so the file was left alone.");
        const string Failed = "Windows could not move it to the Recycle Bin, so it was left alone. If it is playing, press Stop and try again.";
        var operation = (IFileOperation)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("3ad05575-8857-4850-9277-11b85bdb8e09"))!)!;
        try
        {
            var shellItem = typeof(IShellItem).GUID;
            SHCreateItemFromParsingName(full, IntPtr.Zero, ref shellItem, out var item);
            try
            {
                var guard = new Guard();
                operation.SetOperationFlags(flags);
                operation.DeleteItem(item, guard);
                var result = operation.PerformOperations();
                if (guard.Refused)
                    throw new IOException("The Recycle Bin cannot take this file, so it was left alone.");
                if (result < 0 || operation.GetAnyOperationsAborted())
                    throw new IOException(Failed);
            }
            finally
            {
                Marshal.ReleaseComObject(item);
            }
        }
        catch (COMException ex)
        {
            throw new IOException(Failed, ex);
        }
        finally
        {
            Marshal.ReleaseComObject(operation);
        }
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
    private static extern void SHCreateItemFromParsingName(string path, IntPtr context, ref Guid iid,
        out IShellItem item);

    [ComImport, Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItem { } // only passed along, never called

    /// <summary>The method order is the shell's; only the ones used have their real arguments.</summary>
    [ComImport, Guid("947aab5f-0a5c-4c13-b4d6-4bf7836fc9f8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IFileOperation
    {
        void Advise();
        void Unadvise();
        void SetOperationFlags(uint flags);
        void SetProgressDialog();
        void SetProgressMessage();
        void SetProperties();
        void SetOwnerWindow();
        void ApplyPropertiesToItem();
        void ApplyPropertiesToItems();
        void RenameItem();
        void RenameItems();
        void MoveItem();
        void MoveItems();
        void CopyItem();
        void CopyItems();
        void DeleteItem(IShellItem item, IProgressSink sink);
        void DeleteItems();
        void NewItem();
        [PreserveSig] int PerformOperations();
        [return: MarshalAs(UnmanagedType.Bool)] bool GetAnyOperationsAborted();
    }

    [ComVisible(true), Guid("04b0f1a7-9490-44bc-96e1-4296a31252e2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IProgressSink
    {
        [PreserveSig] int StartOperations();
        [PreserveSig] int FinishOperations(int result);
        [PreserveSig] int PreRenameItem(uint flags, IntPtr item, IntPtr name);
        [PreserveSig] int PostRenameItem(uint flags, IntPtr item, IntPtr name, int result, IntPtr created);
        [PreserveSig] int PreMoveItem(uint flags, IntPtr item, IntPtr folder, IntPtr name);
        [PreserveSig] int PostMoveItem(uint flags, IntPtr item, IntPtr folder, IntPtr name, int result, IntPtr created);
        [PreserveSig] int PreCopyItem(uint flags, IntPtr item, IntPtr folder, IntPtr name);
        [PreserveSig] int PostCopyItem(uint flags, IntPtr item, IntPtr folder, IntPtr name, int result, IntPtr created);
        [PreserveSig] int PreDeleteItem(uint flags, IntPtr item);
        [PreserveSig] int PostDeleteItem(uint flags, IntPtr item, int result, IntPtr created);
        [PreserveSig] int PreNewItem(uint flags, IntPtr folder, IntPtr name);
        [PreserveSig] int PostNewItem(uint flags, IntPtr folder, IntPtr name, IntPtr template, uint attributes, int result, IntPtr created);
        [PreserveSig] int UpdateProgress(uint total, uint done);
        [PreserveSig] int ResetTimer();
        [PreserveSig] int PauseTimer();
        [PreserveSig] int ResumeTimer();
    }

    private sealed class Guard : IProgressSink
    {
        public bool Refused { get; private set; }

        public int PreDeleteItem(uint flags, IntPtr item)
        {
            if ((flags & WillRecycle) != 0)
                return Ok;
            Refused = true;
            return Abort;
        }

        public int StartOperations() => Ok;
        public int FinishOperations(int result) => Ok;
        public int PreRenameItem(uint flags, IntPtr item, IntPtr name) => Ok;
        public int PostRenameItem(uint flags, IntPtr item, IntPtr name, int result, IntPtr created) => Ok;
        public int PreMoveItem(uint flags, IntPtr item, IntPtr folder, IntPtr name) => Ok;
        public int PostMoveItem(uint flags, IntPtr item, IntPtr folder, IntPtr name, int result, IntPtr created) => Ok;
        public int PreCopyItem(uint flags, IntPtr item, IntPtr folder, IntPtr name) => Ok;
        public int PostCopyItem(uint flags, IntPtr item, IntPtr folder, IntPtr name, int result, IntPtr created) => Ok;
        public int PostDeleteItem(uint flags, IntPtr item, int result, IntPtr created) => Ok;
        public int PreNewItem(uint flags, IntPtr folder, IntPtr name) => Ok;
        public int PostNewItem(uint flags, IntPtr folder, IntPtr name, IntPtr template, uint attributes, int result, IntPtr created) => Ok;
        public int UpdateProgress(uint total, uint done) => Ok;
        public int ResetTimer() => Ok;
        public int PauseTimer() => Ok;
        public int ResumeTimer() => Ok;
    }
}
