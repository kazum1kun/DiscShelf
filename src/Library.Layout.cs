using Microsoft.Win32.SafeHandles;
using System.Buffers.Binary;
using System.ComponentModel;
using System.Runtime.InteropServices;

namespace DiscShelf;

public sealed partial class Library
{
    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool DeviceIoControl(SafeFileHandle file, uint control, ref long start, int inputSize,
        [Out] byte[] output, int size, out int returned, IntPtr overlapped);

    // The iODD reads VHD sectors directly. Check the completed file before
    // publishing it, even if the user chose to skip the byte-for-byte readback.
    internal static void EnsureContiguous(string path)
    {
        const uint getRetrievalPointers = 0x00090073;
        const string advice = "The existing images are unchanged. Free a larger contiguous area or use iODD VHD Tool++ to transfer the PC copy.";
        using var file = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        long start = 0;
        byte[] layout = new byte[16 + 64 * 16];
        if (!DeviceIoControl(file, getRetrievalPointers, ref start, sizeof(long), layout, layout.Length, out int count, IntPtr.Zero))
        {
            int error = Marshal.GetLastWin32Error();
            if (error != 234) // ERROR_MORE_DATA also indicates many extents.
                throw new IOException("Windows could not check the iODD file layout. " + new Win32Exception(error).Message + " " + advice);
        }
        else if (Contiguous(layout.AsSpan(0, count))) return;
        throw new IOException("The iODD needs a contiguous VHD. Windows split the file across the drive. " + advice);
    }

    // RETRIEVAL_POINTERS_BUFFER contains pairs of next virtual and start physical
    // cluster numbers. Some filesystems report adjacent runs separately.
    internal static bool Contiguous(ReadOnlySpan<byte> layout)
    {
        if (layout.Length < 32 || BinaryPrimitives.ReadInt64LittleEndian(layout[8..]) != 0) return false;
        int count = BinaryPrimitives.ReadInt32LittleEndian(layout);
        if (count < 1 || count > (layout.Length - 16) / 16) return false;
        long previous = 0, first = -1;
        for (int i = 0; i < count; i++)
        {
            var extent = layout[(16 + i * 16)..];
            long next = BinaryPrimitives.ReadInt64LittleEndian(extent);
            long physical = BinaryPrimitives.ReadInt64LittleEndian(extent[8..]);
            if (i == 0) first = physical;
            if (physical < 0 || next <= previous || physical - first != previous) return false;
            previous = next;
        }
        return true;
    }
}
