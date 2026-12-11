using System;
using System.IO;

namespace OrbitIt
{
    static class Log
    {
        static readonly object Gate = new object();
        public static string Dir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "OrbitIt");
        static string FilePath => Path.Combine(Dir, "orbitit.log");

        public static void Info(string msg) => Write("INFO", msg);
        public static void Error(string msg, Exception ex = null) => Write("ERR ", ex == null ? msg : msg + ": " + ex);

        static void Write(string level, string msg)
        {
            try
            {
                lock (Gate)
                {
                    Directory.CreateDirectory(Dir);
                    var f = new FileInfo(FilePath);
                    if (f.Exists && f.Length > 1024 * 1024) f.Delete();
                    File.AppendAllText(FilePath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} {level} {msg}{Environment.NewLine}");
                }
            }
            catch { }
        }
    }
}
