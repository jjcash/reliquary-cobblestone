using System;
using System.IO;
using System.Threading.Tasks;

namespace ReliquaryCobblestone
{
    internal sealed class ReferenceFiles
    {
        private readonly Func<string> dataPath;

        public ReferenceFiles(Func<string> dataPath) => this.dataPath = dataPath;

        private string GameFolder(Guid gameId) => Path.Combine(dataPath(), "References", gameId.ToString("N"));

        public bool Contains(Guid gameId, Uri address) => address.IsFile &&
            string.Equals(Path.GetDirectoryName(address.LocalPath), GameFolder(gameId), StringComparison.OrdinalIgnoreCase) &&
            Guid.TryParseExact(Path.GetFileNameWithoutExtension(address.LocalPath), "N", out _);

        public Task<Uri> Copy(Guid gameId, Uri source) => Task.Run(() =>
        {
            var folder = GameFolder(gameId);
            Directory.CreateDirectory(folder);
            var destination = Path.Combine(folder, Guid.NewGuid().ToString("N") + Path.GetExtension(source.LocalPath));
            var staging = destination + ".partial";
            var address = new Uri(destination);
            var staged = false;
            try
            {
                using (var input = File.OpenRead(source.LocalPath))
                using (var output = new FileStream(staging, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    staged = true;
                    input.CopyTo(output);
                }
                File.Move(staging, destination);
                return address;
            }
            finally { if (staged) DeleteIfPossible(staging); }
        });

        public void Discard(Guid gameId, Uri address)
        {
            if (Contains(gameId, address)) DeleteIfPossible(address.LocalPath);
        }

        private static void DeleteIfPossible(string path)
        {
            try { File.Delete(path); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
