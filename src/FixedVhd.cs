using System.Buffers.Binary;

namespace DiscShelf;

// A fixed VHD is the sector-for-sector disk followed by a big-endian footer.
// Keep all partition offsets and the original EFI files untouched.
internal static class FixedVhd
{
    public const int FooterSize = 512;

    public static byte[] Footer(long length, DateTime stamp, ReadOnlySpan<byte> identity)
    {
        if (length <= 0 || length % 512 != 0 || identity.Length < 16)
            throw new InvalidDataException("The USB disk image must contain whole 512-byte sectors.");
        byte[] bytes = new byte[FooterSize];
        void U32(int offset, uint value) => BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(offset), value);
        void U64(int offset, ulong value) => BinaryPrimitives.WriteUInt64BigEndian(bytes.AsSpan(offset), value);

        "conectix"u8.CopyTo(bytes);
        U32(8, 2);
        U32(12, 0x00010000);
        U64(16, ulong.MaxValue);
        // Use the ZIP's date and a stable image ID so a retry can verify a cached VHD.
        U32(24, (uint)Math.Clamp((stamp - new DateTime(2000, 1, 1)).TotalSeconds, 0, uint.MaxValue));
        "DShf"u8.CopyTo(bytes.AsSpan(28));
        U32(32, 0x00010004);
        "Wi2k"u8.CopyTo(bytes.AsSpan(36));
        U64(40, (ulong)length);
        U64(48, (ulong)length);

        // Legacy CHS geometry from the VHD specification. The two size fields
        // above carry the exact byte count even when the last cylinder is partial.
        long sectors = Math.Min(length / 512, 65535L * 16 * 255);
        long track = 17, heads = Math.Max(4, (sectors / track + 1023) / 1024);
        if (sectors >= 65535L * 16 * 63) { track = 255; heads = 16; }
        else if (heads > 16 || sectors / track >= 1024 * heads)
        {
            heads = 16;
            track = sectors / 31 >= 1024 * heads ? 63 : 31;
        }
        BinaryPrimitives.WriteUInt16BigEndian(bytes.AsSpan(56), (ushort)(sectors / track / heads));
        bytes[58] = (byte)heads;
        bytes[59] = (byte)track;
        U32(60, 2); // Fixed hard disk
        identity[..16].CopyTo(bytes.AsSpan(68));
        bytes[74] = (byte)((bytes[74] & 0x0f) | 0x80);
        bytes[76] = (byte)((bytes[76] & 0x3f) | 0x80);
        uint sum = 0;
        foreach (byte b in bytes) sum += b;
        U32(64, ~sum);
        return bytes;
    }
}
