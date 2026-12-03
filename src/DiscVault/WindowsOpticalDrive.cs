using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using DiscVault.Core.OpticalDisc;

namespace DiscVault;

internal static class WindowsOpticalDrive
{
    private const uint GenericRead = 0x80000000;
    private const uint FileShareRead = 0x00000001;
    private const uint FileShareWrite = 0x00000002;
    private const uint OpenExisting = 3;
    private const uint IoctlCdromCheckVerify = 0x00024800;
    private const uint IoctlCdromReadToc = 0x00024000;
    private const int TocBufferSize = 804;

    public static bool HasMedia(string driveName)
    {
        using var handle = OpenDrive(driveName);
        if (handle.IsInvalid)
            return false;

        var mediaChangeCount = new byte[sizeof(uint)];
        return DeviceIoControl(handle, IoctlCdromCheckVerify, IntPtr.Zero, 0,
            mediaChangeCount, mediaChangeCount.Length, out _, IntPtr.Zero);
    }

    public static IReadOnlyList<CdTrack> ReadCdToc(string driveName)
    {
        using var handle = OpenDrive(driveName);
        if (handle.IsInvalid)
            throw new Win32Exception(Marshal.GetLastWin32Error(), $"Could not open optical drive {driveName}.");

        var buffer = new byte[TocBufferSize];
        if (!DeviceIoControl(handle, IoctlCdromReadToc, IntPtr.Zero, 0,
            buffer, buffer.Length, out var bytesReturned, IntPtr.Zero))
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(),
                "Windows could not read a CD table of contents. The disc may be a DVD or a non-audio/data format.");
        }

        return CdTocParser.Parse(buffer, checked((int)bytesReturned));
    }

    private static SafeFileHandle OpenDrive(string driveName)
    {
        var path = $@"\\.\{driveName.TrimEnd('\\')}";
        return CreateFile(path, GenericRead, FileShareRead | FileShareWrite,
            IntPtr.Zero, OpenExisting, 0, IntPtr.Zero);
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(string fileName, uint desiredAccess,
        uint shareMode, IntPtr securityAttributes, uint creationDisposition,
        uint flagsAndAttributes, IntPtr templateFile);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeviceIoControl(SafeFileHandle device, uint controlCode,
        IntPtr inputBuffer, int inputBufferSize, IntPtr outputBuffer, int outputBufferSize,
        out uint bytesReturned, IntPtr overlapped);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeviceIoControl(SafeFileHandle device, uint controlCode,
        IntPtr inputBuffer, int inputBufferSize, [Out] byte[] outputBuffer, int outputBufferSize,
        out uint bytesReturned, IntPtr overlapped);
}
