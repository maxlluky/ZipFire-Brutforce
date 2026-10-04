using System.Diagnostics;
using System.Text;
using ICSharpCode.SharpZipLib.Zip;

/*
 * ZipFire 1.5 - .zip password recovery tool.
 *
 * Originally by Marschall (2019). Rewritten for performance in 1.5:
 *   - loads the archive once into memory (no per-attempt disk I/O),
 *   - verifies passwords without extracting anything to disk,
 *   - uses every CPU core,
 *   - adds a native ZipCrypto fast-path that rejects ~255/256 of wrong
 *     passwords after decrypting just 12 bytes,
 *   - reports progress periodically instead of printing every attempt.
 *
 * This project is for demonstration / legitimate password-recovery purposes
 * and is subject to German copyright law (see README).
 */

namespace ZipFire;

internal static class Program
{
    private static int Main(string[] args)
    {
        Console.WriteLine("ZipFire Version 1.5 by Marschall. Copyright 2026\n");

        if (args.Length is < 2 or > 3)
        {
            Console.WriteLine("Usage: ZipFire <archive.zip> <passwords.txt> [output-folder]");
            Console.WriteLine("  <archive.zip>    path to the password-protected .zip");
            Console.WriteLine("  <passwords.txt>  newline-separated password list (UTF-8)");
            Console.WriteLine("  [output-folder]  where to extract on success (default: ./ZipFire_out)");
            return 1;
        }

        string zipPath = args[0];
        string passPath = args[1];
        string outPath = args.Length == 3
            ? args[2]
            : Path.Combine(Directory.GetCurrentDirectory(), "ZipFire_out");

        if (!File.Exists(zipPath)) { Console.Error.WriteLine($"Archive not found: {zipPath}"); return 2; }
        if (!File.Exists(passPath)) { Console.Error.WriteLine($"Password list not found: {passPath}"); return 2; }

        // Load the whole archive into memory exactly once. Every password
        // attempt then works against RAM instead of re-reading the file.
        byte[] zipBytes = File.ReadAllBytes(zipPath);

        TestTarget target;
        try
        {
            target = SelectTestEntry(zipBytes);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Could not read archive: {ex.Message}");
            return 3;
        }

        if (target.Mode == CryptoMode.None)
        {
            Console.WriteLine("Archive is not password protected - extracting directly.");
            Extract(zipBytes, outPath, password: null);
            Console.WriteLine($"Done. Files written to: {outPath}");
            return 0;
        }

        Console.WriteLine($"Encryption : {(target.Mode == CryptoMode.ZipCrypto ? "ZipCrypto (classic)" : $"AES-{target.AesKeyBits}")}");
        Console.WriteLine($"Test entry : {target.Name} ({target.CompressedSize:N0} bytes compressed)");
        Console.WriteLine($"Cores      : {Environment.ProcessorCount}");
        Console.WriteLine();

        var sw = Stopwatch.StartNew();
        long[] triedBox = new long[1];
        string? found;

        using var progress = new Timer(_ =>
        {
            if (Console.IsOutputRedirected) return;
            long n = Interlocked.Read(ref triedBox[0]);
            double secs = sw.Elapsed.TotalSeconds;
            double rate = secs > 0 ? n / secs : 0;
            Console.Write($"\rTested {n:N0} passwords  ({rate:N0}/s)   ");
        }, null, dueTime: 500, period: 500);

        found = target.Mode == CryptoMode.ZipCrypto
            ? SearchZipCrypto(target.ZipCrypto!, passPath, triedBox)
            : SearchAes(zipBytes, target.Name, passPath, triedBox);

        progress.Dispose();
        sw.Stop();

        if (!Console.IsOutputRedirected) Console.Write('\r' + new string(' ', 60));
        Console.WriteLine($"\rTested {Interlocked.Read(ref triedBox[0]):N0} passwords in {sw.ElapsedMilliseconds:N0} ms.");

        if (found is null)
        {
            Console.WriteLine("\nPassword NOT found in the supplied list.");
            return 4;
        }

        Console.WriteLine($"\nPASSWORD FOUND: {found}");
        try
        {
            Extract(zipBytes, outPath, found);
            Console.WriteLine($"Extracted to: {outPath}");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"(Password is correct, but extraction failed: {ex.Message})");
        }

        return 0;
    }

    // ---------------------------------------------------------------------
    //  Password search loops
    // ---------------------------------------------------------------------

    /// <summary>Per-thread scratch so the hot loop never allocates and the
    /// progress counter is updated without cross-core contention.</summary>
    private sealed class Local
    {
        public byte[] Scratch = [];
        public byte[] PwBuf = new byte[256];
        public long Count;
    }

    private sealed class AesLocal
    {
        public required ZipFile Zf;
        public long Count;
    }

    private static string? SearchZipCrypto(ZipCrypto.EncryptedEntry entry, string passPath, long[] triedBox)
    {
        string? found = null;
        long scratchSize = Math.Max(1, entry.Data.Length - 12);
        var options = new ParallelOptions { MaxDegreeOfParallelism = Environment.ProcessorCount };

        Parallel.ForEach(
            File.ReadLines(passPath, Encoding.UTF8),
            options,
            () => new Local { Scratch = new byte[scratchSize] },
            (password, state, _, tl) =>
            {
                if (state.ShouldExitCurrentIteration) return tl;
                tl.Count++;

                int need = Encoding.UTF8.GetByteCount(password);
                if (need > tl.PwBuf.Length) tl.PwBuf = new byte[need];
                int n = Encoding.UTF8.GetBytes(password, tl.PwBuf);

                if (ZipCrypto.TryPassword(entry, tl.PwBuf.AsSpan(0, n), tl.Scratch))
                {
                    Volatile.Write(ref found, password);
                    state.Stop();
                }
                return tl;
            },
            tl => Interlocked.Add(ref triedBox[0], tl.Count));

        return found;
    }

    private static string? SearchAes(byte[] zipBytes, string entryName, string passPath, long[] triedBox)
    {
        // AES has no cheap rejection test, so we fall back to the library.
        // Each worker gets its own ZipFile over a shared, read-only view of
        // the bytes (MemoryStream does not copy the buffer).
        string? found = null;
        var options = new ParallelOptions { MaxDegreeOfParallelism = Environment.ProcessorCount };

        Parallel.ForEach(
            File.ReadLines(passPath, Encoding.UTF8),
            options,
            () => new AesLocal { Zf = new ZipFile(new MemoryStream(zipBytes, writable: false)) },
            (password, state, _, tl) =>
            {
                if (state.ShouldExitCurrentIteration) return tl;
                tl.Count++;

                if (TryAes(tl.Zf, entryName, password))
                {
                    Volatile.Write(ref found, password);
                    state.Stop();
                }
                return tl;
            },
            tl =>
            {
                Interlocked.Add(ref triedBox[0], tl.Count);
                tl.Zf.Close();
            });

        return found;
    }

    private static bool TryAes(ZipFile zf, string entryName, string password)
    {
        try
        {
            zf.Password = password;
            int idx = (int)zf.FindEntry(entryName, true);
            if (idx < 0) return false;
            using Stream s = zf.GetInputStream(zf[idx]);
            Span<byte> buf = stackalloc byte[8192];
            // Reading to the end forces SharpZipLib's CRC/AES-MAC validation,
            // which throws on a wrong password.
            while (s.Read(buf) > 0) { }
            return true;
        }
        catch
        {
            return false;
        }
    }

    // ---------------------------------------------------------------------
    //  Archive inspection
    // ---------------------------------------------------------------------

    private enum CryptoMode { None, ZipCrypto, Aes }

    private sealed class TestTarget
    {
        public CryptoMode Mode;
        public string Name = "";
        public long CompressedSize;
        public int AesKeyBits;
        public ZipCrypto.EncryptedEntry? ZipCrypto;
    }

    /// <summary>
    /// Enumerates the archive once and picks the smallest encrypted file as
    /// the verification target (smallest = cheapest to fully confirm).
    /// </summary>
    private static TestTarget SelectTestEntry(byte[] zipBytes)
    {
        using var zf = new ZipFile(new MemoryStream(zipBytes, writable: false));

        ZipEntry? best = null;
        foreach (ZipEntry e in zf)
        {
            if (!e.IsFile || !e.IsCrypted) continue;
            if (best is null || e.CompressedSize < best.CompressedSize)
                best = e;
        }

        if (best is null)
            return new TestTarget { Mode = CryptoMode.None };

        if (best.AESKeySize > 0)
        {
            return new TestTarget
            {
                Mode = CryptoMode.Aes,
                Name = best.Name,
                CompressedSize = best.CompressedSize,
                AesKeyBits = best.AESKeySize,
            };
        }

        // Classic ZipCrypto: build the standalone verifier.
        bool bit3 = (best.Flags & 0x08) != 0;
        byte checkByte = bit3
            ? (byte)((best.DosTime >> 8) & 0xff)   // high byte of DOS time
            : (byte)((best.Crc >> 24) & 0xff);     // high byte of CRC-32

        byte[] raw = ZipCrypto.ReadRawEntryData(zipBytes, best.Offset, best.CompressedSize);

        var enc = new ZipCrypto.EncryptedEntry
        {
            Data = raw,
            Crc = unchecked((uint)best.Crc),
            CheckByte = checkByte,
            Deflated = best.CompressionMethod == CompressionMethod.Deflated,
            UncompressedSize = best.Size,
            Name = best.Name,
        };

        return new TestTarget
        {
            Mode = CryptoMode.ZipCrypto,
            Name = best.Name,
            CompressedSize = best.CompressedSize,
            ZipCrypto = enc,
        };
    }

    // ---------------------------------------------------------------------
    //  Extraction (only runs once, after the password is known)
    // ---------------------------------------------------------------------

    private static void Extract(byte[] zipBytes, string outFolder, string? password)
    {
        using var zf = new ZipFile(new MemoryStream(zipBytes, writable: false));
        if (!string.IsNullOrEmpty(password)) zf.Password = password;

        Directory.CreateDirectory(outFolder);
        byte[] buffer = new byte[81920];

        foreach (ZipEntry entry in zf)
        {
            if (!entry.IsFile) continue;

            string target = Path.GetFullPath(Path.Combine(outFolder, entry.Name));
            // Guard against path traversal ("zip slip").
            if (!target.StartsWith(Path.GetFullPath(outFolder), StringComparison.Ordinal))
                continue;

            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            using Stream input = zf.GetInputStream(entry);
            using FileStream fs = File.Create(target);
            int read;
            while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
                fs.Write(buffer, 0, read);
        }
    }
}
