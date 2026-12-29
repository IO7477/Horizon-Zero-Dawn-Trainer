namespace HzdTrainer;

/// <summary>Copies the save files to a new dated folder. Never changes the originals.</summary>
public static class Backup
{
    // Windows follows OneDrive redirection of Documents for us.
    public static string SaveFolder => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Horizon Zero Dawn Remastered");

    public static (string Target, int Count) Run(string source, string targetRoot)
    {
        try
        {
            var files = Directory.Exists(source)
                ? Directory.GetDirectories(source).SelectMany(d => Directory.GetFiles(d, "*.dat")).ToList() : [];
            if (files.Count == 0) throw new TrainerException($"No save files found in {source}");
            var target = Path.Combine(targetRoot, DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss-fff"));
            foreach (var file in files)
            {
                var copy = Path.Combine(target, Path.GetRelativePath(source, file));
                Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
                File.Copy(file, copy, overwrite: false);
                if (!File.ReadAllBytes(file).AsSpan().SequenceEqual(File.ReadAllBytes(copy)))
                    throw new TrainerException($"The copy of {Path.GetFileName(file)} does not match. Close the game and try again.");
            }
            return (target, files.Count);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new TrainerException($"Backup failed: {e.Message}"); }
    }
}
