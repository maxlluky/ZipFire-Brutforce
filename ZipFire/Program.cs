using ICSharpCode.SharpZipLib.Core;
using ICSharpCode.SharpZipLib.Zip;
using System;
using System.IO;
using System.Text;

/* Dieses Projekt ist von Max Luckert.
 * Dieses Projekt und seine Funktion unterliegt dem deutschen Uhrheberrecht.
 * Die Vervielfältigung, Bearbeitung, Verbreitung und jede Art der Verwertung außerhalb der Grenzen des Urheberrechtes
 * bedürfen der schriftlichen Zustimmung des jeweiligen Autors bzw. Erstellers. 
 * Downloads und Kopien dieser Seite sind nur für den privaten, nicht kommerziellen Gebrauch gestattet. 
 * 
 * 01.07.2019 Max Luckert 
 */

namespace ZipFire
{
    class Program
    {
        static string sPATHtoZIP;
        static string sPATHtoPASS;
        static string sPATHtoOUT;

        static void Main(string[] args)
        {
            // CONSOLE CONFIG
            Console.Title = "ZipFire";
            Console.WriteLine("ZipFire Version 1.3 by Max Luckert. Copyright 2019 \r\n");

            // IN, OUT
            Console.Write("Path to .zip-File: ");
            sPATHtoZIP = Console.ReadLine();
            
            Console.Write("Path to Password-File: ");
            sPATHtoPASS = Console.ReadLine();

            // ZIP-OBJECT
            ZipFile zip = new ZipFile(sPATHtoZIP);

            // OUTPUT-FOLDER
            sPATHtoOUT = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);

            // CHECK EVERY PASSWORD IN FILE
            foreach (string line in File.ReadLines(sPATHtoPASS, Encoding.UTF8))
            {
                Console.WriteLine("Try to encrypt with: " + line);
                try
                {                   
                    ExtractZipContent(sPATHtoZIP, line.ToString(), sPATHtoOUT);

                    // FINISH
                    break;
                }
                catch (Exception eX)
                {
                    // Exception
                    //Console.WriteLine("Error - Wrong Password or wrong settings. Trying next...");
                }
            }

            Console.WriteLine();
            Console.Write("Process finished. Thank you for using ZipFire :)");
            Console.Read();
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
