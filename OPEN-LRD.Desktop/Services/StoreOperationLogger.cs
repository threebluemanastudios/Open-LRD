using System;
using System.IO;

namespace OPEN_LRD.Desktop.Services
{
    internal static class StoreOperationLogger
    {
        private static readonly object Sync = new();

        internal static string LogPath => Path.Combine(AppContext.BaseDirectory, "store-operations.log");

        internal static void Write(string message)
        {
            try
            {
                lock (Sync)
                {
                    File.AppendAllText(LogPath, $"{DateTimeOffset.Now:O} {message}{Environment.NewLine}");
                }
            }
            catch
            {
            }
        }
    }
}
