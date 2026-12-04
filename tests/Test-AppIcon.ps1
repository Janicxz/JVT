param(
    [Parameter(Mandatory = $true)][string]$Executable
)

$ErrorActionPreference = 'Stop'
Add-Type -TypeDefinition @'
using System;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

public static class JvtIconResourceCheck
{
    private delegate bool EnumNames(IntPtr module, IntPtr type, IntPtr name, IntPtr parameter);

    private const int IconImage = 3;
    private const int IconGroup = 14;

    [DllImport("kernel32", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr LoadLibraryEx(string path, IntPtr file, uint flags);
    [DllImport("kernel32", SetLastError = true)]
    private static extern bool FreeLibrary(IntPtr module);
    [DllImport("kernel32", EntryPoint = "EnumResourceNamesW", SetLastError = true)]
    private static extern bool EnumResourceNames(IntPtr module, IntPtr type, EnumNames callback, IntPtr parameter);
    [DllImport("kernel32", EntryPoint = "FindResourceW", SetLastError = true)]
    private static extern IntPtr FindResource(IntPtr module, IntPtr name, IntPtr type);
    [DllImport("kernel32", SetLastError = true)]
    private static extern uint SizeofResource(IntPtr module, IntPtr info);
    [DllImport("kernel32", SetLastError = true)]
    private static extern IntPtr LoadResource(IntPtr module, IntPtr info);
    [DllImport("kernel32")]
    private static extern IntPtr LockResource(IntPtr resource);

    private static byte[] ReadResource(IntPtr module, IntPtr name, int type)
    {
        var info = FindResource(module, name, (IntPtr)type);
        if (info == IntPtr.Zero) throw new Win32Exception();
        var size = SizeofResource(module, info);
        if (size == 0) throw new Win32Exception();
        var loaded = LoadResource(module, info);
        if (loaded == IntPtr.Zero) throw new Win32Exception();
        var address = LockResource(loaded);
        if (address == IntPtr.Zero) throw new InvalidDataException("Unable to read icon bytes.");
        var bytes = new byte[size];
        Marshal.Copy(address, bytes, 0, bytes.Length);
        return bytes;
    }

    public static void Verify(string executable, string sourceIcon)
    {
        var expectedSizes = new int[] { 16, 24, 32, 48, 64, 128, 256 };
        var source = File.ReadAllBytes(sourceIcon);
        // Load as a resource-only module. This does not start the executable.
        var module = LoadLibraryEx(executable, IntPtr.Zero, 0x02 | 0x20);
        if (module == IntPtr.Zero) throw new Win32Exception();
        try
        {
            // Use the first icon group (the Explorer default), not any icon
            // merely present somewhere in the executable.
            byte[] group = null;
            Exception readError = null;
            EnumResourceNames(module, (IntPtr)IconGroup, (handle, type, name, parameter) =>
            {
                try { group = ReadResource(handle, name, IconGroup); }
                catch (Exception err) { readError = err; }
                return false;
            }, IntPtr.Zero);
            if (readError != null) throw readError;
            if (group == null) throw new InvalidDataException("Missing default executable icon group.");
            if (!source.Take(6).SequenceEqual(group.Take(6)) ||
                BitConverter.ToUInt16(group, 4) != expectedSizes.Length)
                throw new InvalidDataException("Unexpected source or executable icon header/count.");
            for (int i = 0; i < expectedSizes.Length; i++)
            {
                int fileEntry = 6 + 16 * i;
                int resourceEntry = 6 + 14 * i;
                var encodedSize = (byte)(expectedSizes[i] % 256);
                if (group[resourceEntry] != encodedSize || group[resourceEntry + 1] != encodedSize ||
                    !source.Skip(fileEntry).Take(12).SequenceEqual(group.Skip(resourceEntry).Take(12)))
                    throw new InvalidDataException("Incorrect icon metadata at " + expectedSizes[i] + "px.");
                var count = BitConverter.ToInt32(source, fileEntry + 8);
                var offset = BitConverter.ToInt32(source, fileEntry + 12);
                var id = BitConverter.ToUInt16(group, resourceEntry + 12);
                var image = ReadResource(module, (IntPtr)id, IconImage);
                if (image.Length != count || !source.Skip(offset).Take(count).SequenceEqual(image))
                    throw new InvalidDataException("Incorrect icon payload at " + expectedSizes[i] + "px.");
            }
        }
        finally { FreeLibrary(module); }
    }
}
'@
$source = Join-Path $PSScriptRoot '../JVTWpf/Assets/JVT.ico'
[JvtIconResourceCheck]::Verify((Resolve-Path $Executable).Path, (Resolve-Path $source).Path)
Write-Host 'The portable executable contains the exact JVT icon artwork at all seven sizes.'
