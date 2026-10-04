using System.Buffers.Binary;
using System.IO.Compression;

namespace ZipFire;

/// <summary>
/// A self-contained, allocation-free implementation of the traditional
/// PKWARE ("ZipCrypto") stream cipher together with the fast rejection
/// test used by every serious password recovery tool.
///
/// The whole point is speed: for a wrong password we only ever decrypt the
/// 12-byte encryption header and compare a single verification byte, which
/// rejects ~255/256 of all candidates without touching the (potentially
/// large) payload. Only the tiny fraction that survive that test are fully
/// decrypted, inflated and CRC-checked to rule out the 1/256 false
/// positives. That confirmation makes a reported hit mathematically
/// certain, independent of any password-encoding assumptions.
/// </summary>
internal static class ZipCrypto
{
    // Standard CRC-32 (reflected, polynomial 0xEDB88320) lookup table.
    private static readonly uint[] CrcTable = BuildCrcTable();

    private static uint[] BuildCrcTable()
    {
        var table = new uint[256];
        for (uint n = 0; n < 256; n++)
        {
            uint c = n;
            for (int k = 0; k < 8; k++)
                c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
            table[n] = c;
        }
        return table;
    }

    private static uint Crc32Update(uint crc, byte b) => CrcTable[(crc ^ b) & 0xff] ^ (crc >> 8);

    /// <summary>
    /// Everything needed to test passwords against one encrypted entry,
    /// captured once so the hot loop allocates nothing.
    /// </summary>
    internal sealed class EncryptedEntry
    {
        public required byte[] Data;            // raw encrypted bytes: 12-byte header + ciphertext
        public required uint Crc;               // expected CRC-32 of the decompressed data
        public required byte CheckByte;         // expected value of decrypted header[11]
        public required bool Deflated;          // true => method 8 (deflate), false => method 0 (stored)
        public required long UncompressedSize;  // size after decompression
        public required string Name;
    }

    /// <summary>
    /// Tests a single password. The <paramref name="passwordBytes"/> buffer and
    /// <paramref name="scratch"/> buffer are supplied by the caller so the per-attempt
    /// path performs zero heap allocation. Returns true only after full CRC confirmation.
    /// </summary>
    public static bool TryPassword(EncryptedEntry e, ReadOnlySpan<byte> passwordBytes, byte[] scratch)
    {
        // --- Key schedule: initialise from the password ---
        uint k0 = 0x12345678, k1 = 0x23456789, k2 = 0x34567890;
        foreach (byte pb in passwordBytes)
            UpdateKeys(ref k0, ref k1, ref k2, pb);

        // --- Fast path: decrypt only the 12-byte header, check the last byte ---
        ReadOnlySpan<byte> data = e.Data;
        byte last = 0;
        for (int i = 0; i < 12; i++)
        {
            byte c = DecryptByte(ref k0, ref k1, ref k2, data[i]);
            last = c;
        }

        if (last != e.CheckByte)
            return false; // ~255/256 of wrong passwords die here

        // --- Confirmation: decrypt the full payload and verify the CRC-32 ---
        int cipherLen = e.Data.Length - 12;
        // scratch is guaranteed large enough (sized once by the caller).
        for (int i = 0; i < cipherLen; i++)
            scratch[i] = DecryptByte(ref k0, ref k1, ref k2, data[12 + i]);

        return ConfirmCrc(e, scratch.AsSpan(0, cipherLen));
    }

    private static bool ConfirmCrc(EncryptedEntry e, ReadOnlySpan<byte> decrypted)
    {
        if (!e.Deflated)
            return Crc32(decrypted) == e.Crc;

        // Raw DEFLATE stream -> inflate, CRC the result. This path runs only
        // for the ~1/256 of candidates that survive the header check, so the
        // one small allocation here is not on the hot path. Guard against
        // corrupt data that would otherwise throw.
        try
        {
            byte[] copy = new byte[decrypted.Length];
            decrypted.CopyTo(copy);
            using var ms = new MemoryStream(copy, writable: false);
            using var inflate = new DeflateStream(ms, CompressionMode.Decompress);

            uint crc = 0xffffffffu;
            Span<byte> chunk = stackalloc byte[8192];
            int n;
            while ((n = inflate.Read(chunk)) > 0)
                for (int i = 0; i < n; i++)
                    crc = Crc32Update(crc, chunk[i]);
            return (crc ^ 0xffffffffu) == e.Crc;
        }
        catch
        {
            return false;
        }
    }

    private static uint Crc32(ReadOnlySpan<byte> data)
    {
        uint crc = 0xffffffffu;
        foreach (byte b in data)
            crc = Crc32Update(crc, b);
        return crc ^ 0xffffffffu;
    }

    private static void UpdateKeys(ref uint k0, ref uint k1, ref uint k2, byte c)
    {
        k0 = Crc32Update(k0, c);
        k1 = (k1 + (k0 & 0xff)) * 134775813 + 1;
        k2 = Crc32Update(k2, (byte)(k1 >> 24));
    }

    private static byte DecryptByte(ref uint k0, ref uint k1, ref uint k2, byte cipher)
    {
        ushort temp = (ushort)((k2 & 0xffff) | 2);
        byte keyByte = (byte)((temp * (temp ^ 1)) >> 8);
        byte plain = (byte)(cipher ^ keyByte);
        UpdateKeys(ref k0, ref k1, ref k2, plain);
        return plain;
    }

    /// <summary>
    /// Reads the raw (still encrypted) bytes of an entry straight out of the
    /// in-memory zip by parsing its local file header. Avoids any dependency
    /// on the library for the hot path.
    /// </summary>
    public static byte[] ReadRawEntryData(byte[] zip, long localHeaderOffset, long compressedSize)
    {
        // Local file header layout:
        //   0  signature (PK\x03\x04)
        //   26 file name length (2)
        //   28 extra field length (2)
        //   30 file name + extra, then the (encrypted) data
        if (BinaryPrimitives.ReadUInt32LittleEndian(zip.AsSpan((int)localHeaderOffset)) != 0x04034b50)
            throw new InvalidDataException("Local file header signature not found.");

        int nameLen = BinaryPrimitives.ReadUInt16LittleEndian(zip.AsSpan((int)localHeaderOffset + 26));
        int extraLen = BinaryPrimitives.ReadUInt16LittleEndian(zip.AsSpan((int)localHeaderOffset + 28));
        long dataStart = localHeaderOffset + 30 + nameLen + extraLen;

        var raw = new byte[compressedSize];
        Array.Copy(zip, dataStart, raw, 0, compressedSize);
        return raw;
    }
}
