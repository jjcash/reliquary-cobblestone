using Playnite.SDK;
using Playnite.SDK.Data;
using System;
using System.Collections.Generic;
using System.IO;

namespace ReliquaryCobblestone
{
    internal sealed partial class ActivityHistory
    {
        public ActivityImportReview ImportSessions(IEnumerable<ActivityRecord> candidates)
        {
            lock (gate)
            {
                Load();
                var review = new ActivityImportReview(loaded ? sessions.ToArray() : null, candidates);
                if (!review.HistoryAvailable || review.Ready.Count == 0) return review;

                var path = LogPath();
                var directory = Path.GetDirectoryName(path);
                var staging = Path.Combine(directory, Guid.NewGuid().ToString("N") + ".tmp");
                try
                {
                    Directory.CreateDirectory(directory);
                    using (var writer = new StreamWriter(new FileStream(staging, FileMode.CreateNew)))
                    {
                        if (File.Exists(path))
                            foreach (var line in File.ReadLines(path)) writer.WriteLine(line);
                        foreach (var record in review.Ready) writer.WriteLine(Serialization.ToJson(record, false));
                    }
                    if (File.Exists(path)) File.Replace(staging, path, null);
                    else File.Move(staging, path);
                    foreach (var record in review.Ready) Apply(record);
                    return review;
                }
                catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
                {
                    LogManager.GetLogger().Error(error, "Could not import Cobblestone activity.");
                    return null;
                }
                finally
                {
                    try { File.Delete(staging); }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
            }
        }
    }
}
