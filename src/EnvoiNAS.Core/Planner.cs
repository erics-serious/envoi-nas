namespace EnvoiNAS.Core;

/// <summary>
/// Compare ce qu'on veut envoyer avec ce qui existe déjà sur le NAS, avant de copier quoi que ce soit.
/// Règle : un fichier est « identique » si même taille et même date de modification (à 2 secondes près,
/// comme robocopy /FFT). Sinon, s'il existe déjà, c'est un conflit : il ne sera jamais écrasé.
/// </summary>
public static class Planner
{
    /// <summary>Fichiers système sans intérêt, jamais envoyés (doit correspondre aux /XF de robocopy).</summary>
    public static readonly string[] ExcludedNames = ["Thumbs.db", "desktop.ini", ".DS_Store", "~$*"];

    public static readonly TimeSpan TimeTolerance = TimeSpan.FromSeconds(2);

    public static bool IsExcluded(string name) =>
        name.Equals("Thumbs.db", StringComparison.OrdinalIgnoreCase)
        || name.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase)
        || name.Equals(".DS_Store", StringComparison.OrdinalIgnoreCase)
        || name.StartsWith("~$", StringComparison.Ordinal);

    public static bool SameFile(long size1, DateTime utc1, long size2, DateTime utc2) =>
        size1 == size2 && (utc1 - utc2).Duration() <= TimeTolerance;

    public static CopyPlan Build(IEnumerable<string> sources, string destinationRoot, CancellationToken ct,
        Action<string>? status = null)
    {
        destinationRoot = PathUtil.Normalize(destinationRoot);
        var plan = new CopyPlan { DestinationRoot = destinationRoot };
        var destCache = new DestIndex();
        var looseFiles = new Dictionary<string, List<FileInfo>>(StringComparer.OrdinalIgnoreCase);
        var seenSources = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var raw in sources)
        {
            ct.ThrowIfCancellationRequested();
            var src = PathUtil.Normalize(raw);
            if (!seenSources.Add(src)) continue;

            if (Directory.Exists(src))
            {
                if (PathUtil.IsSameOrInside(destinationRoot, src) || PathUtil.IsSameOrInside(src, destinationRoot))
                {
                    plan.SourceProblems.Add($"« {src} » ne peut pas être envoyé dans lui-même.");
                    continue;
                }
                var name = PathUtil.FolderDisplayName(src);
                var destDir = Path.Combine(destinationRoot, name);
                // Un fichier (pas un dossier) porte déjà ce nom sur le NAS : on prend un autre nom.
                if (File.Exists(destDir))
                {
                    destDir = PathUtil.UniqueName(destDir, isFolder: true);
                    plan.RenamedFolders.Add($"Le dossier « {name} » a été envoyé sous le nom « {Path.GetFileName(destDir)} » (un fichier « {name} » existait déjà).");
                }
                var job = new CopyJob { SourceDir = src, DestDir = destDir, FileNames = null };
                status?.Invoke($"Analyse de « {name} »…");
                WalkFolder(new DirectoryInfo(src), destDir, Path.GetFileName(destDir), job, plan, destCache, ct, status);
                plan.Jobs.Add(job);
            }
            else if (File.Exists(src))
            {
                var fi = new FileInfo(src);
                if (IsExcluded(fi.Name)) continue;
                var parent = fi.DirectoryName!;
                if (!looseFiles.TryGetValue(parent, out var list)) looseFiles[parent] = list = new();
                list.Add(fi);
            }
            else
            {
                plan.SourceProblems.Add($"« {src} » est introuvable (déplacé ou supprimé ?).");
            }
        }

        foreach (var (parent, files) in looseFiles)
        {
            // Les noms de fichiers passent sur la ligne de commande de robocopy : on découpe par paquets.
            foreach (var chunk in ChunkByLength(files, 20000))
            {
                var job = new CopyJob { SourceDir = parent, DestDir = destinationRoot, FileNames = chunk.Select(f => f.Name).ToList() };
                foreach (var fi in chunk)
                {
                    var entry = MakeEntry(fi, Path.Combine(destinationRoot, fi.Name), fi.Name, destCache);
                    plan.Entries.Add(entry);
                    job.Entries.Add(entry);
                }
                plan.Jobs.Add(job);
            }
        }
        return plan;
    }

    private static IEnumerable<List<FileInfo>> ChunkByLength(List<FileInfo> files, int maxChars)
    {
        var cur = new List<FileInfo>();
        int len = 0;
        foreach (var f in files)
        {
            if (cur.Count > 0 && len + f.Name.Length + 3 > maxChars)
            {
                yield return cur;
                cur = new();
                len = 0;
            }
            cur.Add(f);
            len += f.Name.Length + 3;
        }
        if (cur.Count > 0) yield return cur;
    }

    private static void WalkFolder(DirectoryInfo dir, string destDir, string display, CopyJob job, CopyPlan plan,
        DestIndex destCache, CancellationToken ct, Action<string>? status)
    {
        ct.ThrowIfCancellationRequested();
        FileSystemInfo[] children;
        try
        {
            children = dir.GetFileSystemInfos();
        }
        catch (Exception ex)
        {
            plan.SourceProblems.Add($"Impossible de lire le dossier « {dir.FullName} » : {ErrorMessages.FromException(ex)}");
            return;
        }

        foreach (var child in children.OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase))
        {
            if (child is FileInfo fi)
            {
                if (IsExcluded(fi.Name)) continue;
                var entry = MakeEntry(fi, Path.Combine(destDir, fi.Name), Path.Combine(display, fi.Name), destCache);
                plan.Entries.Add(entry);
                job.Entries.Add(entry);
                if (plan.Entries.Count % 500 == 0) status?.Invoke($"Analyse… {plan.Entries.Count} fichiers");
            }
            else if (child is DirectoryInfo di)
            {
                // Les jonctions et liens symboliques ne sont pas suivis (robocopy /XJD), pour éviter les boucles.
                if (di.LinkTarget != null) continue;
                WalkFolder(di, Path.Combine(destDir, di.Name), Path.Combine(display, di.Name), job, plan, destCache, ct, status);
            }
        }
    }

    private static PlanEntry MakeEntry(FileInfo fi, string dest, string display, DestIndex destCache)
    {
        var entry = new PlanEntry
        {
            Source = fi.FullName,
            Dest = dest,
            Display = display,
            Size = fi.Length,
            LastWriteUtc = fi.LastWriteTimeUtc,
            State = EntryState.New,
        };
        var existing = destCache.Find(dest);
        if (existing is FileInfo df)
        {
            if (SameFile(fi.Length, fi.LastWriteTimeUtc, df.Length, df.LastWriteTimeUtc))
                entry.State = EntryState.Identical;
            else if (destCache.FindSentVariant(dest, fi.Length, fi.LastWriteTimeUtc) is { } variant)
            {
                // Déjà envoyé lors d'un envoi précédent sous un nouveau nom (« photo (2).jpg ») : on ne refait pas de doublon.
                entry.State = EntryState.Identical;
                entry.RenamedTo = variant;
            }
            else
            {
                entry.State = EntryState.Conflict;
                entry.ConflictReason = df.Length != fi.Length
                    ? $"taille différente ({Format.SizePair(df.Length, fi.Length)})"
                    : $"date différente ({df.LastWriteTime:dd.MM.yyyy HH:mm} sur le NAS, {fi.LastWriteTime:dd.MM.yyyy HH:mm} ici)";
            }
        }
        else if (existing is DirectoryInfo && destCache.FindSentVariant(dest, fi.Length, fi.LastWriteTimeUtc) is { } v2)
        {
            entry.State = EntryState.Identical;
            entry.RenamedTo = v2;
        }
        else if (existing is DirectoryInfo)
        {
            entry.State = EntryState.Conflict;
            entry.ConflictReason = "un dossier porte déjà ce nom sur le NAS";
        }
        return entry;
    }

    /// <summary>Contenu des dossiers de destination, lu une seule fois par dossier.</summary>
    private sealed class DestIndex
    {
        /// <summary>Cherche « nom (2).ext », « nom (3).ext »… identique (taille et date) au fichier à envoyer.</summary>
        public string? FindSentVariant(string path, long size, DateTime writeUtc)
        {
            Find(path);
            var dir = Path.GetDirectoryName(path)!;
            if (_dirs[dir] is not { } map) return null;
            var stem = Path.GetFileNameWithoutExtension(path);
            var ext = Path.GetExtension(path);
            foreach (var (name, info) in map)
            {
                if (info is not FileInfo f || !name.StartsWith(stem + " (", StringComparison.OrdinalIgnoreCase)
                    || !name.EndsWith(")" + ext, StringComparison.OrdinalIgnoreCase)) continue;
                var middle = name.Substring(stem.Length + 2, name.Length - stem.Length - 3 - ext.Length);
                if (middle.Length > 0 && middle.All(char.IsAsciiDigit) && SameFile(f.Length, f.LastWriteTimeUtc, size, writeUtc))
                    return f.FullName;
            }
            return null;
        }

        private readonly Dictionary<string, Dictionary<string, FileSystemInfo>?> _dirs = new(StringComparer.OrdinalIgnoreCase);

        public FileSystemInfo? Find(string path)
        {
            var dir = Path.GetDirectoryName(path)!;
            if (!_dirs.TryGetValue(dir, out var map))
            {
                map = null;
                try
                {
                    var di = new DirectoryInfo(dir);
                    if (di.Exists)
                    {
                        map = new Dictionary<string, FileSystemInfo>(StringComparer.OrdinalIgnoreCase);
                        foreach (var e in di.EnumerateFileSystemInfos()) map[e.Name] = e;
                    }
                }
                catch
                {
                    // Dossier illisible : on le considère vide ; robocopy n'écrasera rien de toute façon (/XC /XN /XO).
                }
                _dirs[dir] = map;
            }
            return map != null && map.TryGetValue(Path.GetFileName(path), out var info) ? info : null;
        }
    }
}
