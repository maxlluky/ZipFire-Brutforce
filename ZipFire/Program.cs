using ICSharpCode.SharpZipLib.Checksum;
using ICSharpCode.SharpZipLib.Zip;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

/* Dieses Projekt ist von Marschall.
 * Dieses Projekt und seine Funktion unterliegt dem deutschen Uhrheberrecht.
 * Die Vervielfältigung, Bearbeitung, Verbreitung und jede Art der Verwertung außerhalb der Grenzen des Urheberrechtes
 * bedürfen der schriftlichen Zustimmung des jeweiligen Autors bzw. Erstellers.
 * Downloads und Kopien dieser Software sind nur für den privaten, nicht kommerziellen Gebrauch gestattet.
 *
 * 01.07.2019 Marschall
 *
 * Version 1.6: GPU-accelerated (CUDA/OpenCL via ILGPU) password screening for
 * traditional ("ZipCrypto") encrypted archives, with an automatic multi-threaded
 * CPU fallback for WinZip/7-Zip AES-encrypted archives or when no compatible
 * GPU/driver is present.
 */

namespace ZipFire
{
    class Program
    {
        private const string Version = "1.6";

        static string sPATHtoZIP;
        static string sPATHtoPASS;
        static string sPATHtoOUT;
        static bool bForceCpu;

        static void Main(string[] args)
        {
            if ((args.Length < 2) || (args.Length > 3))
            {
                Console.WriteLine(".zip-Path passlist.txt [--cpu]");
                Console.WriteLine("  --cpu   Skip GPU detection and only use the CPU.");
                return;
            }

            // CONSOLE CONFIG
            Console.Title = "ZipFire";
            Console.WriteLine("ZipFire Version " + Version + " by Marschall. Copyright 2020 \r\n");

            // IN, OUT
            sPATHtoZIP = args[0];
            sPATHtoPASS = args[1];
            bForceCpu = args.Length == 3 && string.Equals(args[2], "--cpu", StringComparison.OrdinalIgnoreCase);

            if (!File.Exists(sPATHtoZIP))
            {
                Console.WriteLine("Error: .zip file not found: " + sPATHtoZIP);
                return;
            }

            if (!File.Exists(sPATHtoPASS))
            {
                Console.WriteLine("Error: password list not found: " + sPATHtoPASS);
                return;
            }

            // OUTPUT-FOLDER
            sPATHtoOUT = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);

            Stopwatch stopWatch = new Stopwatch();
            stopWatch.Start();

            string foundPassword = RunCracker();

            stopWatch.Stop();

            Console.WriteLine();
            if (foundPassword != null)
            {
                Console.WriteLine("Process finished. Thank you for using ZipFire :) The correct password was: \"" + foundPassword + "\"");
            }
            else
            {
                Console.WriteLine("Process finished. Thank you for using ZipFire :) No matching password was found in the list.");
            }
            Console.WriteLine("The process took " + stopWatch.ElapsedMilliseconds.ToString() + " milliseconds");
            Console.Read();
        }

        /// <summary>
        /// Picks the fastest available strategy for this archive and runs it.
        /// Returns the correct password, or null if none of the candidates matched.
        /// </summary>
        private static string RunCracker()
        {
            ZipLocalHeaderInfo headerInfo;
            try
            {
                headerInfo = ZipLocalHeaderInfo.Read(sPATHtoZIP);
            }
            catch (Exception ex)
            {
                Console.WriteLine("Could not inspect the archive header (" + ex.Message + "), falling back to the plain CPU path.");
                headerInfo = new ZipLocalHeaderInfo();
            }

            if (headerInfo.EncryptionType == ZipEncryptionType.TraditionalZipCrypto)
            {
                GpuCracker cracker = GpuCracker.TryCreate(bForceCpu, out string status);
                Console.WriteLine(status);

                if (cracker != null)
                {
                    try
                    {
                        return RunGpuAcceleratedCrack(cracker, headerInfo);
                    }
                    finally
                    {
                        cracker.Dispose();
                    }
                }

                Console.WriteLine("Falling back to the multi-threaded CPU path.");
            }
            else if (headerInfo.EncryptionType == ZipEncryptionType.WinZipAes)
            {
                Console.WriteLine("This archive uses AES encryption. The fast ZipCrypto/GPU header-check does not");
                Console.WriteLine("apply to AES archives, so ZipFire uses the multi-threaded CPU path for this file.");
            }
            else
            {
                Console.WriteLine("Could not determine the encryption scheme (or the archive is not encrypted);");
                Console.WriteLine("using the plain CPU path.");
            }

            return RunCpuFallbackCrack();
        }

        /// <summary>
        /// Fast path: scans the password list in large batches on the GPU
        /// (or ILGPU's CPU accelerator if no GPU/driver was found) using the
        /// ZipCrypto quick header check, and only ever fully decrypts/extracts
        /// the archive for the few candidates that pass that check.
        /// </summary>
        private static string RunGpuAcceleratedCrack(GpuCracker cracker, ZipLocalHeaderInfo headerInfo)
        {
            uint[] crcTable = ZipCrypto.BuildCrcTable();
            long processed = 0;
            long verified = 0;

            foreach (List<string> batch in ReadPasswordsInBatches(sPATHtoPASS, GpuCracker.RecommendedBatchSize))
            {
                List<int> hits = cracker.ScanBatch(batch, crcTable, headerInfo.EncryptionHeader, headerInfo.CheckByte);

                foreach (int index in hits)
                {
                    string candidate = batch[index];
                    verified++;
                    Console.WriteLine("Candidate passed quick-check, verifying: " + candidate);

                    try
                    {
                        ExtractZipContent(sPATHtoZIP, candidate, sPATHtoOUT);
                        return candidate;
                    }
                    catch (Exception)
                    {
                        // Quick-check false positive (~1/256 chance per wrong password) - continue.
                    }
                }

                processed += batch.Count;
                Console.WriteLine("Checked " + processed + " passwords on GPU (" + verified + " verified so far)...");
            }

            return null;
        }

        /// <summary>
        /// Fallback path used for AES-encrypted archives and whenever no GPU
        /// acceleration could be set up at all. Still a lot faster than the
        /// original single-threaded loop, because it fans the decrypt attempts
        /// out across all CPU cores. Candidates are only *verified* in parallel
        /// (decrypted and drained into Stream.Null, never written to disk) -
        /// writing the real output files concurrently from multiple threads
        /// would risk corrupt/partial files, so the actual extraction happens
        /// exactly once, single-threaded, after a password has been confirmed.
        /// </summary>
        private static string RunCpuFallbackCrack()
        {
            List<string> passList = File.ReadLines(sPATHtoPASS, Encoding.UTF8).ToList();

            string foundPassword = null;
            object sync = new object();

            Parallel.ForEach(passList, new ParallelOptions { MaxDegreeOfParallelism = Environment.ProcessorCount }, (line, loopState) =>
            {
                try
                {
                    if (!TryPassword(sPATHtoZIP, line))
                    {
                        return;
                    }

                    lock (sync)
                    {
                        if (foundPassword == null)
                        {
                            foundPassword = line;
                        }
                    }
                    loopState.Stop();
                }
                catch (Exception)
                {
                    // Wrong password or wrong settings, keep trying.
                }
            });

            if (foundPassword != null)
            {
                // Single, safe extraction with the confirmed password.
                ExtractZipContent(sPATHtoZIP, foundPassword, sPATHtoOUT);
            }

            return foundPassword;
        }

        /// <summary>
        /// Verifies a password candidate by decrypting every entry and
        /// checking its CRC32 against the value stored in the archive -
        /// without writing anything to disk. This does NOT rely on SharpZipLib
        /// throwing for a wrong password: a wrong ZipCrypto password still
        /// "decrypts" to some byte stream, and for small/stored entries that
        /// can decompress (or simply copy) without ever raising an exception,
        /// silently producing garbage. Comparing the CRC32 is the only check
        /// that actually proves the password was correct.
        /// </summary>
        private static bool TryPassword(string fileZipPath, string password)
        {
            using (FileStream fs = File.OpenRead(fileZipPath))
            using (ZipFile file = new ZipFile(fs))
            {
                if (!String.IsNullOrEmpty(password))
                {
                    file.Password = password;
                }

                byte[] buffer = new byte[8192];

                foreach (ZipEntry zipEntry in file)
                {
                    if (!zipEntry.IsFile)
                    {
                        continue;
                    }

                    Crc32 crc = new Crc32();
                    using (Stream zipStream = file.GetInputStream(zipEntry))
                    {
                        int read;
                        while ((read = zipStream.Read(buffer, 0, buffer.Length)) > 0)
                        {
                            crc.Update(new ArraySegment<byte>(buffer, 0, read));
                        }
                    }

                    if (crc.Value != zipEntry.Crc)
                    {
                        return false;
                    }
                }

                return true;
            }
        }

        private static IEnumerable<List<string>> ReadPasswordsInBatches(string path, int batchSize)
        {
            List<string> batch = new List<string>(batchSize);
            foreach (string line in File.ReadLines(path, Encoding.UTF8))
            {
                if (line.Length == 0)
                {
                    continue;
                }

                batch.Add(line);
                if (batch.Count >= batchSize)
                {
                    yield return batch;
                    batch = new List<string>(batchSize);
                }
            }

            if (batch.Count > 0)
            {
                yield return batch;
            }
        }

        /// <summary>
        /// Extracts the archive with the given password and verifies every
        /// entry's CRC32 against the value stored in the archive while doing
        /// so - the only reliable proof that the password was actually
        /// correct (SharpZipLib does not always throw for a wrong ZipCrypto
        /// password; see <see cref="TryPassword"/>). Throws on a CRC mismatch
        /// and removes whatever it already wrote for this attempt, so a
        /// failed/wrong-password attempt never leaves partial output behind.
        /// </summary>
        private static void ExtractZipContent(string FileZipPath, string password, string OutputFolder)
        {
            ZipFile file = null;
            List<string> writtenFiles = new List<string>();
            try
            {
                FileStream fs = File.OpenRead(FileZipPath);
                file = new ZipFile(fs);

                if (!String.IsNullOrEmpty(password))
                {
                    file.Password = password;
                }

                byte[] buffer = new byte[8192];

                foreach (ZipEntry zipEntry in file)
                {
                    if (!zipEntry.IsFile)
                    {
                        continue;
                    }

                    String entryFileName = zipEntry.Name;
                    String fullZipToPath = Path.Combine(OutputFolder, entryFileName);
                    string directoryName = Path.GetDirectoryName(fullZipToPath);

                    if (directoryName.Length > 0)
                    {
                        Directory.CreateDirectory(directoryName);
                    }

                    Crc32 crc = new Crc32();
                    using (Stream zipStream = file.GetInputStream(zipEntry))
                    using (FileStream streamWriter = File.Create(fullZipToPath))
                    {
                        int read;
                        while ((read = zipStream.Read(buffer, 0, buffer.Length)) > 0)
                        {
                            crc.Update(new ArraySegment<byte>(buffer, 0, read));
                            streamWriter.Write(buffer, 0, read);
                        }
                    }

                    writtenFiles.Add(fullZipToPath);

                    if (crc.Value != zipEntry.Crc)
                    {
                        throw new InvalidDataException("CRC32 mismatch for \"" + entryFileName + "\" - wrong password.");
                    }
                }
            }
            catch
            {
                foreach (string path in writtenFiles)
                {
                    try { File.Delete(path); } catch { /* best effort cleanup */ }
                }
                throw;
            }
            finally
            {
                if (file != null)
                {
                    file.IsStreamOwner = true;
                    file.Close();
                }
            }
        }
    }
}
