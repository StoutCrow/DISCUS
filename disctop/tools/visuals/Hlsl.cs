using System;
using System.Runtime.InteropServices;

/// <summary>Windows' own shader compiler. Used by compile.ps1 and by the test that keeps the compiled visuals up to date.</summary>
public static class Hlsl
{
    [DllImport("d3dcompiler_47.dll", CharSet = CharSet.Unicode)]
    private static extern int D3DCompileFromFile(string file, IntPtr defines, IntPtr include, [MarshalAs(UnmanagedType.LPStr)] string entry,
        [MarshalAs(UnmanagedType.LPStr)] string target, uint flags, uint flags2, out IntPtr code, out IntPtr errors);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate IntPtr Getter(IntPtr self);

    public static byte[] Compile(string file)
    {
        IntPtr code, errors;
        var result = D3DCompileFromFile(file, IntPtr.Zero, (IntPtr)1, "main", "ps_3_0", 1u << 15, 0, out code, out errors); // 1: includes from beside the file; 1 << 15: best optimisation
        var text = errors == IntPtr.Zero ? "" : System.Text.Encoding.ASCII.GetString(Bytes(errors));
        if (result < 0)
            throw new InvalidOperationException(file + ": " + text);
        return Bytes(code);
    }

    private static byte[] Bytes(IntPtr blob)
    {
        var table = Marshal.ReadIntPtr(blob);
        var at = Call(table, 3, blob);
        var bytes = new byte[(int)Call(table, 4, blob)];
        Marshal.Copy(at, bytes, 0, bytes.Length);
        Marshal.Release(blob);
        return bytes;
    }

    private static IntPtr Call(IntPtr table, int slot, IntPtr blob)
    {
        return ((Getter)Marshal.GetDelegateForFunctionPointer(Marshal.ReadIntPtr(table, slot * IntPtr.Size), typeof(Getter)))(blob);
    }
}
