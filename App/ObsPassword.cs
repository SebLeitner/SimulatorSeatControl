using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace SeatControl;

// Windows DPAPI, current user scope. The portable layout contains only ciphertext;
// copying it to another Windows account requires entering the OBS password again.
internal static class ObsPassword
{
    public static string Protect(string password) => password.Length == 0 ? "" : Convert.ToBase64String(Transform(Encoding.UTF8.GetBytes(password), true));
    public static string Unprotect(string ciphertext)
    {
        if (ciphertext.Length == 0) return "";
        byte[] clear = Transform(Convert.FromBase64String(ciphertext), false);
        try { return Encoding.UTF8.GetString(clear); }
        finally { CryptographicOperations.ZeroMemory(clear); }
    }

    private static byte[] Transform(byte[] bytes, bool encrypt)
    {
        var pinned = GCHandle.Alloc(bytes, GCHandleType.Pinned);
        var input = new Blob { Size = bytes.Length, Data = pinned.AddrOfPinnedObject() };
        Blob output = default;
        try
        {
            bool success = encrypt
                ? CryptProtectData(ref input, null, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 1, out output)
                : CryptUnprotectData(ref input, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 1, out output);
            if (!success) throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error(), "OBS-Kennwort konnte nicht verarbeitet werden.");
            var result = new byte[output.Size];
            Marshal.Copy(output.Data, result, 0, output.Size);
            return result;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(bytes);
            pinned.Free();
            if (output.Data != IntPtr.Zero)
            {
                if (!encrypt) Marshal.Copy(new byte[output.Size], 0, output.Data, output.Size);
                LocalFree(output.Data);
            }
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Blob { public int Size; public IntPtr Data; }
    [DllImport("crypt32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptProtectData(ref Blob input, string? description, IntPtr entropy,
        IntPtr reserved, IntPtr prompt, uint flags, out Blob output);
    [DllImport("crypt32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptUnprotectData(ref Blob input, IntPtr description, IntPtr entropy,
        IntPtr reserved, IntPtr prompt, uint flags, out Blob output);
    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr pointer);
}
