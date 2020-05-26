using ICSharpCode.SharpZipLib.Core;
using ICSharpCode.SharpZipLib.Zip;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;

/* Dieses Projekt ist von Marschall.
 * Dieses Projekt und seine Funktion unterliegt dem deutschen Uhrheberrecht.
 * Die Vervielfältigung, Bearbeitung, Verbreitung und jede Art der Verwertung außerhalb der Grenzen des Urheberrechtes
 * bedürfen der schriftlichen Zustimmung des jeweiligen Autors bzw. Erstellers. 
 * Downloads und Kopien dieser Software sind nur für den privaten, nicht kommerziellen Gebrauch gestattet. 
 * 
 * 01.07.2019 Marschall 
 */

namespace ZipFire
{
    class Program
    {
        static string sPATHtoZIP;
        static string sPATHtoPASS;
        static string sPATHtoOUT;

        private static bool bRunning = true;

        static void Main(string[] args)
        {
            if ((args.Length < 1) || (args.Length > 2))
            {
                Console.WriteLine(".zip-Path passlist.txt");
                return;
            }

            // CONSOLE CONFIG
            Console.Title = "ZipFire";
            Console.WriteLine("ZipFire Version 1.4 by Marschall. Copyright 2020 \r\n");

            // IN, OUT
            sPATHtoZIP = args[0];
            
            sPATHtoPASS = args[1];

            // ZIP-OBJECT
            ZipFile zip = new ZipFile(sPATHtoZIP);

            // OUTPUT-FOLDER
            sPATHtoOUT = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);

            Thread stopWatchThread = new Thread(threadMethode);
            stopWatchThread.Start();

            // LOAD FILE INTO LIST
            List<string> passList = new List<string>();

            foreach (string item in File.ReadLines(sPATHtoPASS, Encoding.UTF8))
            {
                passList.Add(item);
            }

            // CHECK EVERY PASSWORD IN FILE
            foreach (string line in passList)
            {
                Console.WriteLine("Try to encrypt with: " + line);
                try
                {                   
                    ExtractZipContent(sPATHtoZIP, line.ToString(), sPATHtoOUT);

                    // FINISH
                    break;
                }
                catch (Exception)
                {
                    // Exception
                    //Console.WriteLine("Error - Wrong Password or wrong settings. Trying next...");
                }
            }


            bRunning = false;
            Console.WriteLine();
            Console.Write("Process finished. Thank you for using ZipFire :)");
            Console.Read();
        }

        private static void threadMethode()
        {
            // START STOPWATCH
            Stopwatch stopWatch = new Stopwatch();
            stopWatch.Start();

            while (bRunning == true)
            {

            }

            stopWatch.Stop();
            Console.WriteLine("The process took " + stopWatch.ElapsedMilliseconds.ToString() + " milliseconds");
        }

        private static void ExtractZipContent(string FileZipPath, string password, string OutputFolder)
        {
            ZipFile file = null;
            try
            {
                FileStream fs = File.OpenRead(FileZipPath);
                file = new ZipFile(fs);

                if (!String.IsNullOrEmpty(password))
                {
                    file.Password = password;
                }

                foreach (ZipEntry zipEntry in file)
                {
                    if (!zipEntry.IsFile)
                    {
                        continue;
                    }

                    String entryFileName = zipEntry.Name;

                    byte[] buffer = new byte[4096];
                    Stream zipStream = file.GetInputStream(zipEntry);

                
                    String fullZipToPath = Path.Combine(OutputFolder, entryFileName);
                    string directoryName = Path.GetDirectoryName(fullZipToPath);

                    if (directoryName.Length > 0)
                    {
                        Directory.CreateDirectory(directoryName);
                    }

                    using (FileStream streamWriter = File.Create(fullZipToPath))
                    {
                        StreamUtils.Copy(zipStream, streamWriter, buffer);
                    }
                }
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
