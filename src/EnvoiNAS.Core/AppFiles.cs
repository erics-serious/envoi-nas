using System.Text;
using System.Text.Json;

namespace EnvoiNAS.Core;

public static class AppFiles
{
    public static string DataDir
    {
        get
        {
            var d = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "EnvoiNAS");
            Directory.CreateDirectory(d);
            return d;
        }
    }

    public static string LogDir
    {
        get
        {
            var d = Path.Combine(DataDir, "Journaux");
            Directory.CreateDirectory(d);
            return d;
        }
    }

    public static string StateFile => Path.Combine(DataDir, "envoi-en-cours.json");

    /// <summary>Supprime les journaux de plus de 6 mois (fichiers créés par l'appli uniquement).</summary>
    public static void PurgeOldLogs()
    {
        try
        {
            foreach (var f in new DirectoryInfo(LogDir).EnumerateFiles("envoi-*.txt"))
                if (f.LastWriteTimeUtc < DateTime.UtcNow.AddDays(-180)) f.Delete();
        }
        catch { /* sans importance */ }
    }
}

public sealed class Logger : IDisposable
{
    private readonly StreamWriter _w;
    public string Path { get; }

    public Logger()
    {
        Path = System.IO.Path.Combine(AppFiles.LogDir, $"envoi-{DateTime.Now:yyyy-MM-dd_HH-mm-ss}.txt");
        _w = new StreamWriter(Path, append: true, new UTF8Encoding(true)) { AutoFlush = true };
    }

    public void Line(string text)
    {
        lock (_w) _w.WriteLine($"{DateTime.Now:HH:mm:ss}  {text}");
    }

    public void Raw(string text)
    {
        lock (_w) _w.WriteLine(text);
    }

    public void Dispose() => _w.Dispose();
}

/// <summary>
/// Trace d'un envoi en cours, pour nettoyer les fichiers à moitié copiés si l'ordinateur s'éteint
/// ou si l'appli est fermée de force pendant un envoi.
/// </summary>
public sealed class InterruptedJob
{
    public DateTime StartUtc { get; set; }
    public string? LogPath { get; set; }
    public List<JobFile> Files { get; set; } = new();
    /// <summary>Gros fichier en cours d'envoi (sa copie inachevée peut déjà avoir la bonne taille et la bonne date).</summary>
    public string? InProgress { get; set; }

    public sealed class JobFile
    {
        public string Source { get; set; } = "";
        public string Dest { get; set; } = "";
        public long Size { get; set; }
        public DateTime LastWriteUtc { get; set; }
    }

    public void Save() => File.WriteAllText(AppFiles.StateFile, JsonSerializer.Serialize(this));

    public static void Clear()
    {
        try { File.Delete(AppFiles.StateFile); } catch { /* rien */ }
    }

    /// <summary>
    /// Un fichier est un reste d'envoi interrompu s'il a été créé ET modifié pendant l'envoi
    /// et qu'il ne correspond pas à l'original. Un fichier déposé par quelqu'un d'autre garde
    /// en général sa date d'origine, il n'est donc jamais visé.
    /// </summary>
    public static bool IsOurPartialCopy(string dest, long srcSize, DateTime srcWriteUtc, DateTime jobStartUtc)
    {
        var fi = new FileInfo(dest);
        if (!fi.Exists) return false;
        if (Planner.SameFile(fi.Length, fi.LastWriteTimeUtc, srcSize, srcWriteUtc)) return false;
        var limit = jobStartUtc.AddSeconds(-5);
        // robocopy date ses copies inachevées soit du moment de la copie, soit du 2 janvier 1980 (mode /Z).
        var unfinishedMark = fi.LastWriteTimeUtc < new DateTime(1980, 1, 3, 0, 0, 0, DateTimeKind.Utc);
        return fi.CreationTimeUtc >= limit && (fi.LastWriteTimeUtc >= limit || unfinishedMark);
    }

    /// <summary>Au démarrage : s'il reste la trace d'un envoi interrompu, on retire ses copies incomplètes.</summary>
    public static List<string> CleanupLeftovers()
    {
        var removed = new List<string>();
        if (!File.Exists(AppFiles.StateFile)) return removed;
        InterruptedJob? job;
        try { job = JsonSerializer.Deserialize<InterruptedJob>(File.ReadAllText(AppFiles.StateFile)); }
        catch { Clear(); return removed; }
        if (job == null) { Clear(); return removed; }

        var reachable = true;
        if (job.InProgress != null)
        {
            try
            {
                var fi = new FileInfo(job.InProgress);
                if (fi.Exists && fi.CreationTimeUtc >= job.StartUtc.AddSeconds(-5)) { fi.Delete(); removed.Add(fi.FullName); }
            }
            catch { reachable = false; }
        }
        foreach (var f in job.Files)
        {
            try
            {
                var dir = System.IO.Path.GetDirectoryName(f.Dest)!;
                if (!NetCheck.Exists(dir, TimeSpan.FromSeconds(5)))
                {
                    if (!NetCheck.Exists(System.IO.Path.GetPathRoot(f.Dest)!, TimeSpan.FromSeconds(5))) { reachable = false; break; }
                    continue;
                }
                if (IsOurPartialCopy(f.Dest, f.Size, f.LastWriteUtc, job.StartUtc))
                {
                    File.Delete(f.Dest);
                    removed.Add(f.Dest);
                }
            }
            catch { /* on réessaiera au prochain démarrage */ }
        }
        if (job.LogPath != null && removed.Count > 0)
        {
            try
            {
                File.AppendAllLines(job.LogPath, new[] { "", $"{DateTime.Now:HH:mm:ss}  Envoi interrompu : copies incomplètes retirées au redémarrage :" }
                    .Concat(removed.Select(r => "    " + r)));
            }
            catch { /* rien */ }
        }
        if (reachable) Clear();
        return removed;
    }
}

public static class NetCheck
{
    /// <summary>Directory.Exists avec délai maximum (un NAS éteint peut bloquer de longues secondes).</summary>
    public static bool Exists(string dir, TimeSpan timeout)
    {
        var t = Task.Run(() => Directory.Exists(dir));
        return t.Wait(timeout) && t.Result;
    }
}
