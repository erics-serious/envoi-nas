using System.Diagnostics;
using System.Text;

namespace EnvoiNAS.Core;

/// <summary>
/// Fait l'envoi : robocopy multithread pour les petits fichiers, un par un avec pourcentage pour les gros,
/// puis vérification fichier par fichier. Garanties :
///  - rien n'est jamais supprimé ni écrasé sur le NAS (pas de /MIR ni /PURGE, et /XC /XN /XO) ;
///  - un fichier en conflit n'est envoyé que sous un nouveau nom, si on l'a demandé ;
///  - seules les copies incomplètes créées par cet envoi sont retirées en cas d'arrêt.
/// </summary>
public sealed class CopyEngine
{
    /// <summary>Au-delà de cette taille, un fichier est envoyé seul, avec son pourcentage.
    /// (Pas de /Z : mesuré 30 fois plus lent. La reprise se fait en renvoyant : ce qui est déjà là est sauté.)</summary>
    public const long LargeFile = 64L * 1024 * 1024;
    public const int Threads = 16;

    private readonly object _lock = new();
    private RobocopyRunner? _current;
    private string? _fatal;

    public async Task<CopyResult> RunAsync(CopyPlan plan, ConflictChoice conflictChoice, IProgress<CopyProgress>? progress,
        CancellationToken ct)
    {
        var result = new CopyResult();
        result.SourceProblems.AddRange(plan.SourceProblems);
        var sw = Stopwatch.StartNew();
        var startUtc = DateTime.UtcNow;
        using var log = new Logger();
        result.LogPath = log.Path;

        var toCopy = plan.NewEntries.ToList();
        var toRename = conflictChoice == ConflictChoice.KeepBoth ? plan.Conflicts.ToList() : new List<PlanEntry>();
        result.SkippedIdentical.AddRange(plan.Identical);
        if (conflictChoice == ConflictChoice.Skip) result.SkippedConflicts.AddRange(plan.Conflicts);

        long bytesTotal = toCopy.Sum(e => e.Size) + toRename.Sum(e => e.Size);
        int filesTotal = toCopy.Count + toRename.Count;

        log.Line($"Envoi vers {plan.DestinationRoot}");
        log.Line($"Ordinateur : {Environment.MachineName}, utilisateur : {Environment.UserName}");
        foreach (var j in plan.Jobs) log.Line($"  Source : {j.SourceDir}{(j.FileNames != null ? $" ({j.FileNames.Count} fichier(s) choisi(s))" : "")}");
        log.Line($"À envoyer : {Format.Files(toCopy.Count)} ({Format.Size(toCopy.Sum(e => e.Size))}), déjà présents : {plan.Identical.Count()}, " +
                 $"en conflit : {plan.Conflicts.Count()} → {(conflictChoice == ConflictChoice.KeepBoth ? "envoyés sous un nouveau nom" : "pas envoyés")}");
        foreach (var p in plan.SourceProblems) log.Line("Problème source : " + p);
        foreach (var p in plan.RenamedFolders) log.Line(p);

        // Trace de l'envoi en cours (pour nettoyer si l'ordinateur s'éteint en plein envoi).
        var state = new InterruptedJob
        {
            StartUtc = startUtc,
            LogPath = log.Path,
            Files = toCopy.Select(e => new InterruptedJob.JobFile { Source = e.Source, Dest = e.Dest, Size = e.Size, LastWriteUtc = e.LastWriteUtc }).ToList(),
        };
        try { state.Save(); } catch (Exception ex) { log.Line("Impossible d'écrire la trace d'envoi : " + ex.Message); }

        var bySource = new Dictionary<string, PlanEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var e in toCopy) bySource[e.Source] = e;
        var started = new HashSet<PlanEntry>();
        var lastError = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        PlanEntry? inProgress = null;
        long bytesDone = 0, currentLargeSize = 0;
        double currentPct = 0;
        int filesDone = 0;
        string? currentFile = null;
        string phase = "Envoi en cours";
        var speed = new SpeedMeter();

        void Report()
        {
            long done = bytesDone + (long)(currentLargeSize * currentPct / 100.0);
            var bps = speed.Sample(done);
            TimeSpan? remaining = bps > 0 && done > 0 ? TimeSpan.FromSeconds((bytesTotal - done) / bps) : null;
            progress?.Report(new CopyProgress(phase, Math.Min(done, bytesTotal), bytesTotal, Math.Min(filesDone, filesTotal), filesTotal, currentFile, bps, remaining));
        }

        using var timer = new Timer(_ => { lock (_lock) Report(); }, null, 250, 250);

        try
        {
            foreach (var job in plan.Jobs)
            {
                var jobNew = job.Entries.Where(e => e.State == EntryState.New).ToList();
                if (jobNew.Count == 0) continue;
                foreach (var large in new[] { false, true })
                {
                    if (!jobNew.Any(e => (e.Size > LargeFile) == large)) continue;
                    ct.ThrowIfCancellationRequested();
                    var runner = new RobocopyRunner();
                    runner.FileStarted += (size, path) =>
                    {
                        lock (_lock)
                        {
                            // Gros fichier : il ne compte comme fait qu'une fois terminé (au suivant, ou à la fin de robocopy).
                            if (large) { if (currentLargeSize > 0) filesDone++; bytesDone += currentLargeSize; currentLargeSize = size; currentPct = 0; }
                            else { bytesDone += size; filesDone++; }
                            if (bySource.TryGetValue(path, out var entry)) { started.Add(entry); currentFile = entry.Display; }
                            else currentFile = Path.GetFileName(path);
                            if (large)
                            {
                                // On note le gros fichier en cours : s'il est interrompu, on saura lequel retirer.
                                inProgress = entry;
                                state.InProgress = entry?.Dest;
                                try { state.Save(); } catch { /* rien */ }
                            }
                        }
                    };
                    runner.Percent += pct => { lock (_lock) currentPct = pct; };
                    runner.Error += (code, path, text) => OnError(code, path, text, plan.DestinationRoot, lastError, log);
                    lock (_lock) _current = runner;

                    var args = BuildArgs(job, large);
                    int exit;
                    try
                    {
                        exit = await runner.RunAsync(args, ct);
                        lock (_lock)
                        {
                            if (large && exit >= 0 && currentLargeSize > 0) { bytesDone += currentLargeSize; filesDone++; }
                            if (exit >= 0 && exit < 8) { inProgress = null; state.InProgress = null; }
                        }
                    }
                    finally
                    {
                        lock (_lock) { _current = null; currentLargeSize = 0; currentPct = 0; }
                        log.Raw(runner.RawLog.ToString().TrimEnd());
                    }
                    log.Line($"robocopy terminé, code {exit}");
                    if (_fatal != null) throw new FatalCopyException(_fatal);
                    if (exit >= 16)
                    {
                        var why = lastError.Count > 0 ? lastError.Values.Last() : "robocopy n'a pas pu démarrer la copie";
                        throw new FatalCopyException(why);
                    }
                }
            }

            // Fichiers en conflit : envoyés sous un nouveau nom, sans jamais écraser.
            foreach (var e in toRename)
            {
                ct.ThrowIfCancellationRequested();
                lock (_lock) { currentFile = e.Display; }
                var target = PathUtil.UniqueName(e.Dest);
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    await Task.Run(() => File.Copy(e.Source, target, overwrite: false), CancellationToken.None);
                    e.RenamedTo = target;
                    result.CopiedRenamed.Add(e);
                    log.Line($"Conflit, envoyé sous un nouveau nom : {e.Display} → {Path.GetFileName(target)}");
                }
                catch (Exception ex)
                {
                    var reason = ErrorMessages.FromException(ex);
                    result.Failed.Add(new FileFailure { Entry = e, Reason = reason });
                    log.Line($"ERREUR {e.Display} : {reason}");
                    TryDeleteOurCopy(target, e, startUtc, log);
                    if (ErrorMessages.CodeOf(ex) is int c && (c == ErrorMessages.DiskFull || c == ErrorMessages.DiskFull2 || ErrorMessages.NetworkCodes.Contains(c)))
                        throw new FatalCopyException(ErrorMessages.FromCode(c));
                }
                lock (_lock) { bytesDone += e.Size; filesDone++; }
            }
        }
        catch (OperationCanceledException)
        {
            result.Cancelled = true;
            log.Line("Envoi annulé par l'utilisateur.");
        }
        catch (FatalCopyException fx)
        {
            result.FatalError = fx.Message;
            log.Line("ARRÊT : " + fx.Message);
        }

        // Gros fichier interrompu en plein milieu : robocopy lui a parfois déjà donné sa taille finale ; on le retire.
        if (inProgress != null && (result.Cancelled || result.FatalError != null))
        {
            try
            {
                var fi = new FileInfo(inProgress.Dest);
                if (fi.Exists && fi.CreationTimeUtc >= startUtc.AddSeconds(-5))
                {
                    fi.Delete();
                    log.Line($"Copie incomplète retirée : {inProgress.Dest}");
                }
            }
            catch (Exception ex) { log.Line($"Impossible de retirer la copie incomplète {inProgress.Dest} : {ex.Message}"); }
        }

        // Vérification : chaque fichier doit être sur le NAS, même taille, même date.
        lock (_lock) { phase = "Vérification"; currentFile = null; }
        log.Line("Vérification des fichiers envoyés…");
        var interrupted = result.Cancelled || result.FatalError != null;
        foreach (var e in toCopy)
        {
            bool ok;
            try
            {
                var fi = new FileInfo(e.Dest);
                ok = fi.Exists && Planner.SameFile(fi.Length, fi.LastWriteTimeUtc, e.Size, e.LastWriteUtc);
                // Original modifié juste avant l'envoi : la date ne suffit pas à distinguer une copie complète
                // d'une copie interrompue, on compare alors le contenu.
                if (ok && e.LastWriteUtc >= startUtc.AddSeconds(-10) && (interrupted || lastError.ContainsKey(e.Source) || lastError.ContainsKey(e.Dest)))
                    ok = await Task.Run(() => SameContent(e.Source, e.Dest));
            }
            catch { ok = false; }
            if (!ok && interrupted) TryDeleteFreshCopy(e, startUtc, log);
            if (ok) { result.Copied.Add(e); result.BytesCopied += e.Size; continue; }

            TryDeleteOurCopy(e.Dest, e, startUtc, log);
            if (lastError.TryGetValue(e.Source, out var reason) || lastError.TryGetValue(e.Dest, out reason))
                result.Failed.Add(new FileFailure { Entry = e, Reason = reason });
            else if (result.Cancelled || result.FatalError != null)
                result.NotSent.Add(e);
            else
                result.Failed.Add(new FileFailure { Entry = e, Reason = SourceStillThere(e) });
        }
        result.BytesCopied += result.CopiedRenamed.Sum(e => e.Size);
        foreach (var e in toRename.Where(e => e.RenamedTo == null && result.Failed.All(f => f.Entry != e))) result.NotSent.Add(e);

        InterruptedJob.Clear();
        result.Duration = sw.Elapsed;
        WriteSummary(log, result);
        lock (_lock) { phase = "Terminé"; Report(); }
        return result;
    }

    private static bool SameContent(string a, string b)
    {
        using var fa = new FileStream(a, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 1 << 20);
        using var fb = new FileStream(b, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 1 << 20);
        if (fa.Length != fb.Length) return false;
        var ba = new byte[1 << 20];
        var bb = new byte[1 << 20];
        int n;
        while ((n = fa.ReadAtLeast(ba, ba.Length, throwOnEndOfStream: false)) > 0)
        {
            if (fb.ReadAtLeast(bb, n, throwOnEndOfStream: false) != n) return false;
            if (!ba.AsSpan(0, n).SequenceEqual(bb.AsSpan(0, n))) return false;
        }
        return true;
    }

    /// <summary>Copie interrompue d'un original tout récent : créée par cet envoi et différente → retirée.</summary>
    private static void TryDeleteFreshCopy(PlanEntry e, DateTime startUtc, Logger log)
    {
        try
        {
            var fi = new FileInfo(e.Dest);
            if (fi.Exists && fi.CreationTimeUtc >= startUtc.AddSeconds(-5) && e.LastWriteUtc >= startUtc.AddSeconds(-10))
            {
                fi.Delete();
                log.Line($"Copie incomplète retirée : {e.Dest}");
            }
        }
        catch (Exception ex) { log.Line($"Impossible de retirer {e.Dest} : {ex.Message}"); }
    }

    private static string SourceStillThere(PlanEntry e)
    {
        try
        {
            var fi = new FileInfo(e.Source);
            if (!fi.Exists) return "le fichier a disparu de cet ordinateur pendant l'envoi";
            if (fi.Length != e.Size || fi.LastWriteTimeUtc != e.LastWriteUtc) return "le fichier a été modifié pendant l'envoi ; réessayez";
        }
        catch { /* rien */ }
        if (File.Exists(e.Dest) || Directory.Exists(e.Dest)) return "un fichier du même nom est apparu sur le NAS pendant l'envoi (rien n'a été écrasé)";
        return "le fichier n'a pas été copié (raison inconnue, voir le journal)";
    }

    private static void TryDeleteOurCopy(string dest, PlanEntry e, DateTime startUtc, Logger log)
    {
        try
        {
            if (InterruptedJob.IsOurPartialCopy(dest, e.Size, e.LastWriteUtc, startUtc))
            {
                File.Delete(dest);
                log.Line($"Copie incomplète retirée : {dest}");
            }
        }
        catch (Exception ex)
        {
            log.Line($"Impossible de retirer la copie incomplète {dest} : {ex.Message}");
        }
    }

    private void OnError(int code, string path, string text, string destRoot, Dictionary<string, string> lastError, Logger log)
    {
        var reason = ErrorMessages.FromCode(code);
        lock (_lock)
        {
            if (!string.IsNullOrEmpty(path)) lastError[path] = reason;
            else lastError["*"] = reason;
        }
        string? fatal = null;
        if (code == ErrorMessages.DiskFull || code == ErrorMessages.DiskFull2)
            fatal = "Le NAS est plein : il n'y a plus de place pour envoyer les fichiers.";
        else if (ErrorMessages.CredentialCodes.Contains(code))
            fatal = "Le NAS refuse le nom d'utilisateur ou le mot de passe.";
        else if (ErrorMessages.NetworkCodes.Contains(code) && !NetCheck.Exists(destRoot, TimeSpan.FromSeconds(10)))
            fatal = "La connexion avec le NAS a été perdue (NAS éteint, câble ou Wi-Fi coupé ?).";
        if (fatal != null)
        {
            lock (_lock)
            {
                _fatal ??= fatal;
                _current?.Kill();
            }
        }
    }

    private static string BuildArgs(CopyJob job, bool large)
    {
        var sb = new StringBuilder();
        sb.Append(PathUtil.Quote(job.SourceDir)).Append(' ').Append(PathUtil.Quote(job.DestDir));
        if (job.FileNames != null)
            foreach (var n in job.FileNames) sb.Append(' ').Append(PathUtil.Quote(n));
        else
            sb.Append(" /E");
        // Jamais d'écrasement : fichiers existants modifiés / plus récents / plus anciens exclus.
        sb.Append(" /XC /XN /XO /FFT /R:2 /W:3 /XJD /DCOPY:T /COPY:DAT /NC /BYTES /FP /NDL /NJH /NJS");
        sb.Append(" /XF");
        foreach (var x in Planner.ExcludedNames) sb.Append(' ').Append(PathUtil.Quote(x));
        if (large) sb.Append($" /MIN:{LargeFile + 1}");
        else sb.Append($" /MAX:{LargeFile} /MT:{Threads} /NP");
        return sb.ToString();
    }

    private static void WriteSummary(Logger log, CopyResult r)
    {
        log.Line("—— Résumé ——");
        log.Line($"Envoyés : {r.Copied.Count}, envoyés sous un nouveau nom : {r.CopiedRenamed.Count}, déjà présents : {r.SkippedIdentical.Count}, " +
                 $"conflits non envoyés : {r.SkippedConflicts.Count}, en erreur : {r.Failed.Count}, non envoyés : {r.NotSent.Count}");
        log.Line($"Volume : {Format.Size(r.BytesCopied)} en {Format.Duration(r.Duration)}");
        foreach (var f in r.Failed) log.Line($"  ERREUR  {f.Entry.Display} : {f.Reason}");
        foreach (var e in r.SkippedConflicts) log.Line($"  CONFLIT (non envoyé)  {e.Display} : {e.ConflictReason}");
        foreach (var e in r.NotSent) log.Line($"  NON ENVOYÉ  {e.Display}");
        if (r.FatalError != null) log.Line("Arrêt : " + r.FatalError);
    }

    private sealed class FatalCopyException(string message) : Exception(message);

    /// <summary>Vitesse moyenne sur les 8 dernières secondes.</summary>
    private sealed class SpeedMeter
    {
        private readonly Queue<(DateTime t, long b)> _samples = new();

        public double Sample(long bytes)
        {
            var now = DateTime.UtcNow;
            _samples.Enqueue((now, bytes));
            while (_samples.Count > 2 && (now - _samples.Peek().t).TotalSeconds > 8) _samples.Dequeue();
            var (t0, b0) = _samples.Peek();
            var dt = (now - t0).TotalSeconds;
            return dt >= 1 ? (bytes - b0) / dt : 0;
        }
    }
}
