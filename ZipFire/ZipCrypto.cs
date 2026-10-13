using System;

namespace ZipFire
{
    /// <summary>
    /// Implementation of the classic "PKWARE traditional" ZipCrypto stream cipher
    /// (APPNOTE.TXT, section 6.1 / the well known Info-ZIP "crypt.c" algorithm).
    ///
    /// ZipCrypto is NOT used to decrypt the actual file content here. It is only
    /// used for the "quick header check": every encrypted ZIP entry starts with a
    /// 12 byte encryption header. After deriving the three cipher keys from a
    /// candidate password, decrypting those 12 bytes and comparing the last
    /// decrypted byte against an expected "check byte" rejects a wrong password
    /// about 255 times out of 256 - without ever touching the (potentially large)
    /// compressed payload. That makes it cheap enough to run for millions of
    /// candidates per second, and it is exactly the primitive that is simple
    /// enough to run as a GPU kernel (see <see cref="GpuCracker"/>).
    ///
    /// A "hit" from this check is only a candidate - ZipFire always re-verifies a
    /// hit by actually extracting the archive with SharpZipLib before reporting
    /// success, so a false positive here can never produce a wrong final result,
    /// only a wasted verification attempt.
    ///
    /// This only applies to the traditional ZipCrypto encryption. WinZip/7-Zip
    /// "AES-256" encrypted archives use a completely different scheme (PBKDF2 +
    /// AES + HMAC) and are handled by the CPU fallback path instead.
    /// </summary>
    public static class ZipCrypto
    {
        public const int HeaderLength = 12;

        /// <summary>
        /// Builds the standard CRC-32 (IEEE 802.3, polynomial 0xEDB88320) lookup
        /// table used both by normal ZIP CRC32 checksums and by the ZipCrypto key
        /// update function.
        /// </summary>
        public static uint[] BuildCrcTable()
        {
            uint[] table = new uint[256];
            for (uint i = 0; i < 256; i++)
            {
                uint c = i;
                for (int k = 0; k < 8; k++)
                {
                    c = ((c & 1) != 0) ? (0xEDB88320u ^ (c >> 1)) : (c >> 1);
                }
                table[i] = c;
            }
            return table;
        }

        private static uint UpdateCrc(uint crc, byte c, uint[] table)
        {
            return table[(crc ^ c) & 0xFF] ^ (crc >> 8);
        }

        private static byte DecryptByte(uint key2)
        {
            uint temp = key2 | 2;
            return (byte)((temp * (temp ^ 1)) >> 8);
        }

        /// <summary>
        /// Derives the three 32-bit ZipCrypto keys from a password, CPU reference
        /// implementation (mirrors the GPU kernel byte for byte).
        /// </summary>
        public static void InitKeys(byte[] password, uint[] crcTable, out uint key0, out uint key1, out uint key2)
        {
            key0 = 0x12345678;
            key1 = 0x23456789;
            key2 = 0x34567890;

            for (int i = 0; i < password.Length; i++)
            {
                byte c = password[i];
                key0 = UpdateCrc(key0, c, crcTable);
                key1 = (key1 + (key0 & 0xFF)) * 134775813u + 1u;
                key2 = UpdateCrc(key2, (byte)(key1 >> 24), crcTable);
            }
        }

        /// <summary>
        /// Runs the 12-byte header quick-check for a single password candidate.
        /// Returns true if the password is a plausible candidate (~1/256 chance
        /// for a wrong password, always true for the correct one).
        /// </summary>
        public static bool QuickCheck(byte[] password, uint[] crcTable, byte[] encryptionHeader, byte checkByte)
        {
            InitKeys(password, crcTable, out uint key0, out uint key1, out uint key2);

            byte lastDecrypted = 0;
            for (int i = 0; i < HeaderLength; i++)
            {
                byte decrypted = (byte)(encryptionHeader[i] ^ DecryptByte(key2));
                key0 = UpdateCrc(key0, decrypted, crcTable);
                key1 = (key1 + (key0 & 0xFF)) * 134775813u + 1u;
                key2 = UpdateCrc(key2, (byte)(key1 >> 24), crcTable);
                lastDecrypted = decrypted;
            }

            return lastDecrypted == checkByte;
        }
    }
}
