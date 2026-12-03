using System.ComponentModel;
using System.IO;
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
    private const uint IoctlCdromReadTocEx = 0x00024054;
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

        // Explicitly request the TOC in MSF (minute/second/frame) format.
        // The legacy IOCTL_CDROM_READ_TOC can return addresses in a format
        // that must not be interpreted as MSF by CdTocParser.
        var input = new byte[] { 0x10, 0x00 }; // Format=TOC, Msf=1, SessionTrack=0
        var buffer = new byte[TocBufferSize];
        if (!DeviceIoControl(handle, IoctlCdromReadTocEx, input, input.Length,
            buffer, buffer.Length, out var bytesReturned, IntPtr.Zero))
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(),
                "Windows could not read a CD table of contents in MSF format. The disc may be a DVD or a non-audio/data format.");
        }

        return CdTocParser.Parse(buffer, checked((int)bytesReturned));
    }

    public static DvdDiscMetadata? ReadDvdMetadata(string driveName)
    {
        var root = driveName.EndsWith('\\') ? driveName : driveName + "\\";
        try
        {
            if (!Directory.Exists(root))
                return null;
            var entries = Directory.GetFileSystemEntries(root);
            var videoTsPath = Path.Combine(root, "VIDEO_TS");
            var hasVideoTs = Directory.Exists(videoTsPath);
            var ifoFiles = hasVideoTs
                ? Directory.GetFiles(videoTsPath, "*.IFO", SearchOption.TopDirectoryOnly)
                    .Select(Path.GetFileName).Where(name => name is not null).Cast<string>().ToArray()
                : Array.Empty<string>();
            var vobFiles = hasVideoTs
                ? Directory.GetFiles(videoTsPath, "*.VOB", SearchOption.TopDirectoryOnly)
                : Array.Empty<string>();
            var totalVideoBytes = vobFiles.Sum(file => new FileInfo(file).Length);
            string? volumeLabel = null;
            try { volumeLabel = new DriveInfo(driveName).VolumeLabel; }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }

            if (entries.Length == 0 && !hasVideoTs)
                return null;
            return new DvdDiscMetadata(volumeLabel, hasVideoTs, ifoFiles, vobFiles.Length, totalVideoBytes, entries.Length);
        }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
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

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeviceIoControl(SafeFileHandle device, uint controlCode,
        [In] byte[] inputBuffer, int inputBufferSize, [Out] byte[] outputBuffer, int outputBufferSize,
        out uint bytesReturned, IntPtr overlapped);
}


internal sealed record DvdDiscMetadata(
    string? VolumeLabel,
    bool HasVideoTs,
    IReadOnlyList<string> IfoFiles,
    int VobFileCount,
    long TotalVideoBytes,
    int RootEntryCount);
