using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.Principal;

namespace Alfred.UI.Services;

// User-scoped DPAPI; credentials and client history never persist as plaintext.
public static class OsSecrets
{
    [StructLayout(LayoutKind.Sequential)] private struct Blob { public int Size; public IntPtr Data; }
    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptProtectData(ref Blob input, string description, IntPtr entropy, IntPtr reserved, IntPtr prompt, int flags, out Blob output);
    [DllImport("crypt32.dll", SetLastError = true)]
    private static extern bool CryptUnprotectData(ref Blob input, IntPtr description, IntPtr entropy, IntPtr reserved, IntPtr prompt, int flags, out Blob output);
    [DllImport("kernel32.dll")] private static extern IntPtr LocalFree(IntPtr value);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool ConvertStringSecurityDescriptorToSecurityDescriptor(string value, uint revision, out IntPtr descriptor, out uint size);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool SetFileSecurity(string path, uint information, IntPtr descriptor);

    public static byte[] Protect(byte[] value) => Transform(value, true);
    public static byte[] Unprotect(byte[] value) => Transform(value, false);
    private static byte[] Transform(byte[] value, bool protect)
    {
        IntPtr memory = Marshal.AllocHGlobal(value.Length);
        try
        {
            Marshal.Copy(value, 0, memory, value.Length);
            var input = new Blob { Size = value.Length, Data = memory };
            Blob output;
            bool success = protect ? CryptProtectData(ref input, "Alfred Desktop", IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 1, out output)
                : CryptUnprotectData(ref input, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 1, out output);
            if (!success) throw new Win32Exception(Marshal.GetLastWin32Error());
            try { var result = new byte[output.Size]; Marshal.Copy(output.Data, result, 0, result.Length); return result; }
            finally { LocalFree(output.Data); }
        }
        finally { Marshal.Copy(new byte[value.Length], 0, memory, value.Length); Marshal.FreeHGlobal(memory); }
    }
    public static void SecureDirectory(string directory)
    {
        Directory.CreateDirectory(directory);
        for (var current = new DirectoryInfo(directory); current != null; current = current.Parent)
            if ((current.Attributes & FileAttributes.ReparsePoint) != 0) throw new IOException("El perfil no admite enlaces o junctions.");
        string sid = WindowsIdentity.GetCurrent().User?.Value ?? throw new IOException("Usuario Windows no disponible.");
        if (!ConvertStringSecurityDescriptorToSecurityDescriptor($"D:P(A;OICI;FA;;;SY)(A;OICI;FA;;;{sid})", 1, out var descriptor, out _))
            throw new Win32Exception(Marshal.GetLastWin32Error());
        try { if (!SetFileSecurity(directory, 0x80000004, descriptor)) throw new Win32Exception(Marshal.GetLastWin32Error()); }
        finally { LocalFree(descriptor); }
    }
    public static void Write(string path, byte[] plaintext)
    {
        SecureDirectory(Path.GetDirectoryName(path)!);
        if (File.Exists(path) && (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) throw new IOException("Archivo de perfil no seguro.");
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            { file.Write(Protect(plaintext)); file.Flush(true); }
            File.Move(temporary, path, true);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }
}
