using System.Diagnostics;
using System.Security.Cryptography;
using EnvoiNAS.Core;

// Tests du moteur de copie.
// Utilisation : EnvoiNAS.Tests [dossier de travail] [dossier « NAS »] [partage interdit]
//   dossier de travail : où créer les données de test (défaut : dossier temporaire) ; il est vidé au début ;
//   dossier « NAS »     : destination, idéalement un chemin réseau \\serveur\partage\... pour tester le vrai SMB
//                         (défaut : un sous-dossier local du dossier de travail) ;
//   partage interdit    : facultatif, un partage sans droit d'écriture, pour tester les messages d'erreur.
var root = args.Length > 0 ? args[0] : Path.Combine(Path.GetTempPath(), "EnvoiNAS-tests");
var nasUnc = args.Length > 1 ? args[1] : Path.Combine(root, "nas");
var forbidden = args.Length > 2 ? args[2] : null;
var src = Path.Combine(root, "source");
int failures = 0;

void Check(bool cond, string what)
{
    Console.WriteLine((cond ? "  OK    " : "  ÉCHEC ") + what);
    if (!cond) failures++;
}

string Hash(string p) { using var s = File.OpenRead(p); return Convert.ToHexString(SHA256.HashData(s)); }

async Task<CopyResult> Send(IEnumerable<string> items, ConflictChoice choice, CancellationToken ct = default, Action<CopyProgress>? onProgress = null)
{
    var plan = Planner.Build(items, nasUnc, ct);
    var engine = new CopyEngine();
    var last = DateTime.MinValue;
    var prog = new Progress<CopyProgress>(p =>
    {
        onProgress?.Invoke(p);
        if ((DateTime.Now - last).TotalSeconds > 1)
        {
            last = DateTime.Now;
            Console.WriteLine($"     … {p.Phase} {p.FilesDone}/{p.FilesTotal} {Format.Size(p.BytesDone)}/{Format.Size(p.BytesTotal)} {Format.Speed(p.BytesPerSecond)} reste {(p.Remaining is { } r ? Format.Duration(r) : "?")}");
        }
    });
    var sw = Stopwatch.StartNew();
    var r = await engine.RunAsync(plan, choice, prog, ct);
    Console.WriteLine($"     → {sw.Elapsed.TotalSeconds:0.0} s : copiés {r.Copied.Count}, renommés {r.CopiedRenamed.Count}, identiques {r.SkippedIdentical.Count}, " +
                      $"conflits ignorés {r.SkippedConflicts.Count}, erreurs {r.Failed.Count}, non envoyés {r.NotSent.Count}, annulé {r.Cancelled}, fatal {r.FatalError ?? "-"}");
    foreach (var f in r.Failed.Take(5)) Console.WriteLine($"       erreur : {f.Entry.Display} : {f.Reason}");
    return r;
}

// ——— Préparation ———
Console.WriteLine("Préparation des données de test…");
if (Directory.Exists(root)) Directory.Delete(root, true); // dossier de test créé par ces tests uniquement
var album = Path.Combine(src, "Vacances été 2026");
var rnd = new Random(42);
int nSmall = 0;
for (int d = 0; d < 10; d++)
{
    var dir = Path.Combine(album, d % 2 == 0 ? $"Jour {d + 1} – plage" : $"Jour {d + 1}\\Sous-dossier ñ é ü");
    Directory.CreateDirectory(dir);
    for (int i = 0; i < 150; i++)
    {
        var data = new byte[rnd.Next(2_000, 60_000)];
        rnd.NextBytes(data);
        File.WriteAllBytes(Path.Combine(dir, $"IMG_{d:00}{i:000}.jpg"), data);
        nSmall++;
    }
}
Directory.CreateDirectory(Path.Combine(album, "Dossier vide"));
File.WriteAllText(Path.Combine(album, "Thumbs.db"), "à ignorer");
var big = Path.Combine(album, "Vidéo.mp4");
using (var fs = File.Create(big))
{
    var chunk = new byte[1024 * 1024];
    for (int i = 0; i < 300; i++) { rnd.NextBytes(chunk); fs.Write(chunk); }
}
var loose1 = Path.Combine(src, "Lettre à Mamie.txt");
var loose2 = Path.Combine(src, "Recette [gâteau].txt");
File.WriteAllText(loose1, "Bonjour Mamie");
File.WriteAllText(loose2, "Farine, sucre");
Directory.CreateDirectory(nasUnc);
int expected = nSmall + 1 + 2;
var items = new[] { album, loose1, loose2 };

// ——— 1. Premier envoi ———
Console.WriteLine("\n1. Premier envoi");
var r1 = await Send(items, ConflictChoice.KeepBoth);
Check(r1.Copied.Count == expected && r1.Failed.Count == 0, $"{expected} fichiers copiés sans erreur");
Check(!File.Exists(Path.Combine(nasUnc, "Vacances été 2026", "Thumbs.db")), "Thumbs.db non envoyé");
Check(Directory.Exists(Path.Combine(nasUnc, "Vacances été 2026", "Dossier vide")), "dossier vide recréé");
Check(Hash(big) == Hash(Path.Combine(nasUnc, "Vacances été 2026", "Vidéo.mp4")), "gros fichier identique (SHA-256)");
Check(File.ReadAllText(Path.Combine(nasUnc, "Recette [gâteau].txt")) == "Farine, sucre", "fichier isolé au nom spécial copié");

// ——— 2. Renvoi : tout est déjà là ———
Console.WriteLine("\n2. Deuxième envoi identique");
var r2 = await Send(items, ConflictChoice.KeepBoth);
Check(r2.Copied.Count == 0 && r2.SkippedIdentical.Count == expected, "rien recopié, tout reconnu comme déjà présent");

// ——— 3. Conflit : garder les deux ———
Console.WriteLine("\n3. Fichier modifié des deux côtés → garder les deux");
var nasLetter = Path.Combine(nasUnc, "Lettre à Mamie.txt");
var nasHashBefore = Hash(nasLetter);
File.WriteAllText(loose1, "Bonjour Mamie, version 2 plus longue");
var plan3 = Planner.Build(items, nasUnc, default);
Check(plan3.Conflicts.Count() == 1, "le conflit est détecté avant la copie : " + plan3.Conflicts.FirstOrDefault()?.ConflictReason);
var r3 = await Send(items, ConflictChoice.KeepBoth);
Check(Hash(nasLetter) == nasHashBefore, "le fichier du NAS n'a pas été écrasé");
Check(File.ReadAllText(Path.Combine(nasUnc, "Lettre à Mamie (2).txt")).Contains("version 2"), "la nouvelle version est envoyée sous « Lettre à Mamie (2).txt »");

// ——— 4. Conflit : ne pas envoyer ———
Console.WriteLine("\n4. Conflit → ne pas envoyer");
File.WriteAllText(loose1, "version 3");
var r4 = await Send(items, ConflictChoice.Skip);
Check(r4.SkippedConflicts.Count == 1 && Hash(nasLetter) == nasHashBefore && !File.Exists(Path.Combine(nasUnc, "Lettre à Mamie (3).txt")), "rien envoyé, rien écrasé");

// ——— 5. Fichier ouvert / verrouillé ———
Console.WriteLine("\n5. Fichier verrouillé par un autre programme");
var locked = Path.Combine(album, "Fichier ouvert.docx");
File.WriteAllText(locked, "en cours d'édition");
using (new FileStream(locked, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
{
    var r5 = await Send(items, ConflictChoice.KeepBoth);
    Check(r5.Failed.Count == 1 && r5.Failed[0].Reason.Contains("ouvert"), "erreur claire : " + (r5.Failed.FirstOrDefault()?.Reason ?? "aucune"));
}
var r5b = await Send(items, ConflictChoice.KeepBoth);
Check(r5b.Copied.Count == 1, "une fois fermé, il est envoyé au renvoi (reprise)");

// ——— 6. Annulation pendant le gros fichier ———
Console.WriteLine("\n6. Annulation en plein envoi d'un gros fichier");
var big2 = Path.Combine(src, "Film.mkv");
using (var fs = File.Create(big2))
{
    var chunk = new byte[1024 * 1024];
    for (int i = 0; i < 4000; i++) { rnd.NextBytes(chunk); fs.Write(chunk); }
}
using (var cts = new CancellationTokenSource())
{
    double maxPct = 0;
    var r6 = await Send([big2], ConflictChoice.KeepBoth, cts.Token, p =>
    {
        if (p.BytesTotal > 0) maxPct = Math.Max(maxPct, 100.0 * p.BytesDone / p.BytesTotal);
        if (p.BytesDone > 0 && !cts.IsCancellationRequested) cts.Cancel();
    });
    Check(r6.Cancelled && r6.Copied.Count == 0, $"annulé avant la fin (progression vue jusqu'à {maxPct:0} %)");
    Check(!File.Exists(Path.Combine(nasUnc, "Film.mkv")), "aucune copie incomplète laissée sur le NAS");
}
var r6b = await Send([big2], ConflictChoice.KeepBoth);
Check(r6b.Copied.Count == 1 && Hash(big2) == Hash(Path.Combine(nasUnc, "Film.mkv")), "renvoi complet et identique");

// ——— 7. Reprise après coupure brutale (trace d'envoi) ———
Console.WriteLine("\n7. Nettoyage après arrêt brutal de l'appli");
var partial = Path.Combine(nasUnc, "Coupure.bin");
var oldFile = Path.Combine(nasUnc, "Ancien fichier de quelqu'un.bin");
File.WriteAllText(oldFile, "ancien");
File.SetLastWriteTimeUtc(oldFile, new DateTime(2024, 1, 1));
var srcPartial = Path.Combine(src, "Coupure.bin");
File.WriteAllBytes(srcPartial, new byte[5000]);
File.SetLastWriteTimeUtc(srcPartial, new DateTime(2025, 1, 1));
var job = new InterruptedJob { StartUtc = DateTime.UtcNow };
File.WriteAllBytes(partial, new byte[5000]); // même taille, date du jour : copie à moitié faite
job.Files.Add(new() { Source = srcPartial, Dest = partial, Size = 5000, LastWriteUtc = new DateTime(2025, 1, 1) });
job.Files.Add(new() { Source = "x", Dest = oldFile, Size = 99, LastWriteUtc = new DateTime(2025, 1, 1) });
job.Save();
var removed = InterruptedJob.CleanupLeftovers();
Check(removed.Count == 1 && !File.Exists(partial), "copie incomplète retirée");
Check(File.Exists(oldFile), "le fichier ancien d'une autre personne n'est pas touché");
Check(!File.Exists(AppFiles.StateFile), "trace effacée");

// ——— 8. Contrôles de destination ———
Console.WriteLine("\n8. Contrôles de destination");
Check(Nas.CheckWritable(nasUnc) == null, "le dossier « NAS » de test est accessible en écriture");
Check(Nas.FreeSpace(nasUnc) > 0, "place libre lue : " + Format.Size(Nas.FreeSpace(nasUnc) ?? 0));
Check(UserMemory.ParseAddress(@"\\NAS\Photos\") == (null, @"\\NAS\Photos") && UserMemory.ParseAddress(" 192.168.1.10 ") == ("192.168.1.10", null)
      && UserMemory.ParseAddress(@"\\nas") == ("nas", null) && UserMemory.ParseAddress("Z:") == (null, @"Z:\"), "adresses saisies bien comprises");
if (forbidden != null)
{
    var w = Nas.CheckWritable(forbidden);
    Check(w != null, "partage sans droits : " + w);
    try { Directory.GetDirectories(forbidden); Check(false, "accès refusé attendu"); }
    catch (Exception ex) { Check(Nas.NeedsCredentials(ex), "message : " + Nas.Explain(ex, "")); }
}

Console.WriteLine(failures == 0 ? "\nTOUS LES TESTS SONT PASSÉS" : $"\n{failures} ÉCHEC(S)");
return failures;
