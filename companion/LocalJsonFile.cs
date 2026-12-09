using Playnite.SDK.Data;
using System;
using System.IO;

namespace ReliquaryCobblestone
{
    internal static class LocalJsonFile
    {
        public static void Write<T>(string path, T data)
        {
            var directory = Path.GetDirectoryName(path);
            Directory.CreateDirectory(directory);
            var stage = Path.Combine(directory, Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                File.WriteAllText(stage, Serialization.ToJson(data, true));
                if (File.Exists(path)) File.Replace(stage, path, null);
                else File.Move(stage, path);
            }
            finally
            {
                try { File.Delete(stage); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
    }
}
