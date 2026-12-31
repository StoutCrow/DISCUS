using System.Runtime.InteropServices;
using System.Text;

namespace DiscusDesktop.App;

/// <summary>The server password in Windows Credential Manager (a generic credential, encrypted per Windows user), never in a file.</summary>
internal static class CredentialStore
{
    private const uint Generic = 1;
    private const uint PersistLocalMachine = 2;

    private static string Target(string serverUrl) => Prefix + serverUrl;

#if DEBUG
    // Automated checks use their own target name (DISCUS_CRED_PREFIX), so the real saved login is never read, written or deleted.
    private static readonly string Prefix = Environment.GetEnvironmentVariable("DISCUS_CRED_PREFIX") is { Length: > 0 } p ? p : "DiscusDesktop:";
#else
    private const string Prefix = "DiscusDesktop:";
#endif

    public static void Save(string serverUrl, string user, string password)
    {
        var blob = Encoding.Unicode.GetBytes(password);
        var ptr = Marshal.AllocHGlobal(blob.Length);
        try
        {
            Marshal.Copy(blob, 0, ptr, blob.Length);
            var cred = new Credential
            {
                Type = Generic,
                TargetName = Target(serverUrl),
                UserName = user,
                CredentialBlob = ptr,
                CredentialBlobSize = (uint)blob.Length,
                Persist = PersistLocalMachine,
            };
            if (!CredWrite(ref cred, 0))
                throw new InvalidOperationException($"Windows did not save the password (error {Marshal.GetLastWin32Error()}).");
        }
        finally
        {
            Marshal.FreeHGlobal(ptr);
        }
    }

    /// <summary>The saved password for this server and user, or null.</summary>
    public static string? Read(string serverUrl, string user)
    {
        if (!CredRead(Target(serverUrl), Generic, 0, out var ptr))
            return null;
        try
        {
            var cred = Marshal.PtrToStructure<Credential>(ptr);
            if (cred.UserName != user || cred.CredentialBlob == IntPtr.Zero)
                return null;
            return Marshal.PtrToStringUni(cred.CredentialBlob, (int)cred.CredentialBlobSize / 2);
        }
        finally
        {
            CredFree(ptr);
        }
    }

    public static void Delete(string serverUrl) => CredDelete(Target(serverUrl), Generic, 0);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct Credential
    {
        public uint Flags;
        public uint Type;
        public string TargetName;
        public string? Comment;
        public long LastWritten;
        public uint CredentialBlobSize;
        public IntPtr CredentialBlob;
        public uint Persist;
        public uint AttributeCount;
        public IntPtr Attributes;
        public string? TargetAlias;
        public string UserName;
    }

    [DllImport("advapi32.dll", EntryPoint = "CredWriteW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CredWrite(ref Credential credential, uint flags);

    [DllImport("advapi32.dll", EntryPoint = "CredReadW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CredRead(string target, uint type, uint flags, out IntPtr credential);

    [DllImport("advapi32.dll", EntryPoint = "CredDeleteW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CredDelete(string target, uint type, uint flags);

    [DllImport("advapi32.dll")]
    private static extern void CredFree(IntPtr buffer);
}
