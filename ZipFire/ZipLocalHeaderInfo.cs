using System;
using System.IO;

namespace ZipFire
{
    public enum ZipEncryptionType
    {
        None,
        TraditionalZipCrypto,
        WinZipAes
    }

    /// <summary>
    /// Minimal, read-only parser for the first local file header of a .zip
    /// archive. It only reads the handful of bytes needed to tell traditional
    /// ("ZipCrypto") encryption apart from WinZip/7-Zip AES encryption and, for
    /// the former, to grab the 12 byte encryption header plus the expected
    /// "check byte" that <see cref="ZipCrypto.QuickCheck"/> needs.
    ///
    /// This intentionally does not depend on SharpZipLib - it is a tiny,
    /// read-only reader for metadata SharpZipLib does not expose publicly.
    /// </summary>
    public sealed class ZipLocalHeaderInfo
    {
        private const uint LocalFileHeaderSignature = 0x04034b50;
        private const ushort AesExtraFieldId = 0x9901;

        public ZipEncryptionType EncryptionType { get; private set; } = ZipEncryptionType.None;
        public byte[] EncryptionHeader { get; private set; }
        public byte CheckByte { get; private set; }

        public static ZipLocalHeaderInfo Read(string zipPath)
        {
            var info = new ZipLocalHeaderInfo();

            using (FileStream fs = File.OpenRead(zipPath))
            using (BinaryReader reader = new BinaryReader(fs))
            {
                uint signature = reader.ReadUInt32();
                if (signature != LocalFileHeaderSignature)
                {
                    // Not a (plain) local file header at offset 0 - could be an
                    // empty archive, a self-extracting stub, or similar. Let the
                    // caller fall back to the CPU path in that case.
                    return info;
                }

                reader.ReadUInt16();                       // version needed to extract
                ushort flags = reader.ReadUInt16();         // general purpose bit flag
                ushort compressionMethod = reader.ReadUInt16();
                ushort modTime = reader.ReadUInt16();
                reader.ReadUInt16();                        // mod date
                uint crc32 = reader.ReadUInt32();
                reader.ReadUInt32();                        // compressed size
                reader.ReadUInt32();                        // uncompressed size
                ushort fileNameLength = reader.ReadUInt16();
                ushort extraFieldLength = reader.ReadUInt16();

                bool isEncrypted = (flags & 0x1) != 0;
                if (!isEncrypted)
                {
                    info.EncryptionType = ZipEncryptionType.None;
                    return info;
                }

                reader.ReadBytes(fileNameLength);           // file name, not needed
                byte[] extra = reader.ReadBytes(extraFieldLength);

                bool isAes = compressionMethod == 99 || ContainsAesExtraField(extra);

                if (isAes)
                {
                    info.EncryptionType = ZipEncryptionType.WinZipAes;
                    return info;
                }

                info.EncryptionType = ZipEncryptionType.TraditionalZipCrypto;
                info.EncryptionHeader = reader.ReadBytes(ZipCrypto.HeaderLength);

                // Per APPNOTE.TXT: if general purpose bit 3 (data descriptor used)
                // is set, the check byte is the high byte of the last-modified
                // time, otherwise it is the high byte of the CRC-32.
                bool usesDataDescriptor = (flags & 0x8) != 0;
                info.CheckByte = usesDataDescriptor
                    ? (byte)((modTime >> 8) & 0xFF)
                    : (byte)((crc32 >> 24) & 0xFF);

                return info;
            }
        }

        private static bool ContainsAesExtraField(byte[] extra)
        {
            int pos = 0;
            while (pos + 4 <= extra.Length)
            {
                ushort id = (ushort)(extra[pos] | (extra[pos + 1] << 8));
                ushort size = (ushort)(extra[pos + 2] | (extra[pos + 3] << 8));
                if (id == AesExtraFieldId)
                {
                    return true;
                }
                pos += 4 + size;
            }
            return false;
        }
    }
}
