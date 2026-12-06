using System.Globalization;

namespace EnvoiNAS.Core;

public static class PathUtil
{
    public static string Normalize(string path)
    {
        var full = Path.GetFullPath(path.Trim());
        // On garde « D:\ » tel quel, on retire le « \ » final ailleurs.
        if (full.Length > 3 && full.EndsWith('\\')) full = full.TrimEnd('\\');
        return full;
    }

    public static bool IsSameOrInside(string path, string folder)
    {
        var p = path.TrimEnd('\\') + "\\";
        var f = folder.TrimEnd('\\') + "\\";
        return p.StartsWith(f, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Nom du dossier envoyé ; pour une clé USB entière (« E:\ ») on prend son nom de volume.</summary>
    public static string FolderDisplayName(string dir)
    {
        var name = Path.GetFileName(dir.TrimEnd('\\'));
        if (!string.IsNullOrEmpty(name)) return name;
        try
        {
            var drive = new DriveInfo(dir);
            var label = drive.VolumeLabel;
            var letter = drive.Name.TrimEnd('\\', ':');
            return string.IsNullOrWhiteSpace(label) ? $"Lecteur {letter}" : $"{label} ({letter})";
        }
        catch
        {
            return "Lecteur";
        }
    }

    /// <summary>« photo.jpg » → « photo (2).jpg », « photo (3).jpg »… jusqu'à trouver un nom libre.</summary>
    public static string UniqueName(string path, bool isFolder = false)
    {
        var dir = Path.GetDirectoryName(path)!;
        var stem = isFolder ? Path.GetFileName(path) : Path.GetFileNameWithoutExtension(path);
        var ext = isFolder ? "" : Path.GetExtension(path);
        for (int i = 2; i < 10000; i++)
        {
            var candidate = Path.Combine(dir, $"{stem} ({i}){ext}");
            if (!File.Exists(candidate) && !Directory.Exists(candidate)) return candidate;
        }
        return Path.Combine(dir, $"{stem} ({Guid.NewGuid():N}){ext}");
    }

    /// <summary>Chemin pour la ligne de commande de robocopy (pas de « \ » juste avant le guillemet).</summary>
    public static string Quote(string path)
    {
        if (path.EndsWith('\\')) path += ".";
        return "\"" + path + "\"";
    }
}

public static class Format
{
    private static readonly CultureInfo Fr = CultureInfo.GetCultureInfo("fr-FR");

    public static string Size(long bytes)
    {
        string[] units = ["octets", "Ko", "Mo", "Go", "To"];
        double v = bytes;
        int u = 0;
        while (v >= 1024 && u < units.Length - 1) { v /= 1024; u++; }
        return u == 0 ? $"{bytes} octets" : v.ToString(v < 10 ? "0.0" : "0", Fr) + " " + units[u];
    }

    /// <summary>« 751 Ko sur le NAS, 820 Ko ici » ; en octets exacts si l'arrondi les rend identiques.</summary>
    public static string SizePair(long onNas, long here)
    {
        var (a, b) = (Size(onNas), Size(here));
        if (a == b) (a, b) = ($"{onNas.ToString("N0", Fr)} octets", $"{here.ToString("N0", Fr)} octets");
        return $"{a} sur le NAS, {b} ici";
    }

    public static string Speed(double bytesPerSecond) => bytesPerSecond <= 0 ? "—" : Size((long)bytesPerSecond) + "/s";

    public static string Duration(TimeSpan t)
    {
        if (t.TotalSeconds < 1) return "moins d'une seconde";
        if (t.TotalSeconds < 60) return $"{(int)t.TotalSeconds} s";
        if (t.TotalMinutes < 60) return $"{(int)t.TotalMinutes} min {t.Seconds:00} s";
        return $"{(int)t.TotalHours} h {t.Minutes:00} min";
    }

    public static string Files(int n) => n <= 1 ? $"{n} fichier" : $"{n.ToString("N0", Fr)} fichiers";
}
