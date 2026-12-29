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

    /// <summary>Save slots, newest first. The profile file holds settings, not a save.</summary>
    public static List<FileInfo> Saves(string source)
    {
        try
        {
            return !Directory.Exists(source) ? [] : Directory.GetDirectories(source).SelectMany(d => Directory.GetFiles(d, "*save*.dat"))
                .Select(f => new FileInfo(f)).OrderByDescending(f => f.LastWriteTime).ToList();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new TrainerException($"The save folder could not be read: {e.Message}"); }
    }

    /// <summary>
    /// Backs up every save, then replaces one of them. The new file is written beside the old one and swapped in,
    /// so a crash cannot leave half a save. Returns the backup folder.
    /// </summary>
    public static string Replace(string path, byte[] expected, byte[] bytes, string source, string targetRoot, string processName)
    {
        if (Game.IsRunning(processName)) throw new TrainerException("Close the game first. It could overwrite the save while it is being edited.");
        _ = new SaveFile(bytes); // refuses anything that does not read back as a valid save
        var temp = path + ".trainer-tmp";
        try
        {
            if (!File.ReadAllBytes(path).AsSpan().SequenceEqual(expected)) throw new TrainerException("This save changed since it was loaded. Press Refresh and make the changes again.");
            var (backup, _) = Run(source, targetRoot);
            File.WriteAllBytes(temp, bytes);
            File.Move(temp, path, overwrite: true);
            if (!File.ReadAllBytes(path).AsSpan().SequenceEqual(bytes)) throw new TrainerException($"The written save does not match. Restore it from {backup}");
            return backup;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new TrainerException($"The save was not changed: {e.Message}"); }
        finally { try { File.Delete(temp); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } }
    }
}
