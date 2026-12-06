namespace EnvoiNAS.Core;

/// <summary>État d'un fichier à envoyer, déterminé avant la copie.</summary>
public enum EntryState
{
    /// <summary>Absent de la destination : à copier.</summary>
    New,
    /// <summary>Déjà présent, même taille et même date : rien à faire.</summary>
    Identical,
    /// <summary>Un fichier (ou dossier) du même nom existe déjà mais il est différent.</summary>
    Conflict,
}

/// <summary>Ce qu'on fait des fichiers en conflit.</summary>
public enum ConflictChoice
{
    /// <summary>On envoie quand même, sous un nouveau nom (« photo (2).jpg »). Rien n'est écrasé.</summary>
    KeepBoth,
    /// <summary>On n'envoie pas ces fichiers.</summary>
    Skip,
}

public sealed class PlanEntry
{
    public required string Source { get; init; }
    public required string Dest { get; init; }
    /// <summary>Chemin relatif lisible (pour le résumé), ex. « Vacances\IMG_001.jpg ».</summary>
    public required string Display { get; init; }
    public long Size { get; init; }
    public DateTime LastWriteUtc { get; init; }
    public EntryState State { get; set; }
    /// <summary>Pour un conflit : pourquoi (taille ou date différente, dossier du même nom…).</summary>
    public string? ConflictReason { get; set; }
    /// <summary>Nom finalement utilisé quand le fichier a été renommé.</summary>
    public string? RenamedTo { get; set; }
}

/// <summary>Un appel à robocopy : un dossier source vers un dossier destination.</summary>
public sealed class CopyJob
{
    public required string SourceDir { get; init; }
    public required string DestDir { get; init; }
    /// <summary>Null : tout le dossier (récursif). Sinon : seulement ces noms de fichiers.</summary>
    public List<string>? FileNames { get; init; }
    public List<PlanEntry> Entries { get; } = new();
}

public sealed class CopyPlan
{
    public required string DestinationRoot { get; init; }
    public List<PlanEntry> Entries { get; } = new();
    public List<CopyJob> Jobs { get; } = new();
    /// <summary>Problèmes rencontrés en lisant la source (dossier illisible…).</summary>
    public List<string> SourceProblems { get; } = new();
    /// <summary>Dossiers envoyés sous un autre nom car un fichier du même nom existait déjà.</summary>
    public List<string> RenamedFolders { get; } = new();

    public IEnumerable<PlanEntry> NewEntries => Entries.Where(e => e.State == EntryState.New);
    public IEnumerable<PlanEntry> Conflicts => Entries.Where(e => e.State == EntryState.Conflict);
    public IEnumerable<PlanEntry> Identical => Entries.Where(e => e.State == EntryState.Identical);
}

public sealed record CopyProgress(
    string Phase,
    long BytesDone,
    long BytesTotal,
    int FilesDone,
    int FilesTotal,
    string? CurrentFile,
    double BytesPerSecond,
    TimeSpan? Remaining);

public sealed class FileFailure
{
    public required PlanEntry Entry { get; init; }
    public required string Reason { get; init; }
}

public sealed class CopyResult
{
    public List<PlanEntry> Copied { get; } = new();
    public List<PlanEntry> CopiedRenamed { get; } = new();
    public List<PlanEntry> SkippedIdentical { get; } = new();
    public List<PlanEntry> SkippedConflicts { get; } = new();
    public List<FileFailure> Failed { get; } = new();
    /// <summary>Pas envoyés parce que l'envoi a été annulé ou arrêté avant eux.</summary>
    public List<PlanEntry> NotSent { get; } = new();
    public List<string> SourceProblems { get; } = new();
    public bool Cancelled { get; set; }
    /// <summary>Erreur qui a arrêté tout l'envoi (NAS plein, connexion perdue…).</summary>
    public string? FatalError { get; set; }
    public TimeSpan Duration { get; set; }
    public long BytesCopied { get; set; }
    public string? LogPath { get; set; }

    public bool AllGood => !Cancelled && FatalError == null && Failed.Count == 0 && SourceProblems.Count == 0;
}
