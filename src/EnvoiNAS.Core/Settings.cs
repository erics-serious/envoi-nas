using System.Text.Json;
using System.Text.Json.Serialization;

namespace EnvoiNAS.Core;

/// <summary>
/// Préréglages facultatifs, dans un fichier « config.json » posé à côté de l'exe.
/// Utile pour préparer l'appli pour quelqu'un d'autre (l'adresse du NAS est alors déjà connue).
/// Exemple :
/// <code>
/// {
///   "Serveur": "192.168.1.10",
///   "NomDuNas": "NAS de la famille",
///   "Destinations": [ { "Nom": "Photos", "Chemin": "\\\\192.168.1.10\\Photos" } ]
/// }
/// </code>
/// Sans fichier, l'appli demande l'adresse du NAS au premier lancement.
/// Sans « Destinations », elle affiche les partages trouvés sur le serveur.
/// </summary>
public sealed class AppConfig
{
    /// <summary>Nom ou adresse IP du NAS (« 192.168.1.10 », « NAS », « monnas.local »…). Vide : demandé à l'utilisateur.</summary>
    public string? Serveur { get; set; }

    /// <summary>Nom affiché dans l'appli (« le NAS », « le NAS de la famille »…).</summary>
    public string NomDuNas { get; set; } = "NAS";

    /// <summary>Liste imposée de destinations. Si elle est présente, l'appli ne cherche pas d'autres partages.</summary>
    public List<ConfigDestination>? Destinations { get; set; }

    public sealed class ConfigDestination
    {
        public string Nom { get; set; } = "";
        public string Chemin { get; set; } = "";
    }

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public static AppConfig Load()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "config.json");
        try
        {
            if (File.Exists(path)) return JsonSerializer.Deserialize<AppConfig>(File.ReadAllText(path), Json) ?? new();
        }
        catch { /* fichier illisible : on garde les valeurs par défaut */ }
        return new();
    }
}

/// <summary>
/// Ce dont l'appli se souvient d'une fois sur l'autre, pour chaque utilisateur Windows
/// (fichier dans %LOCALAPPDATA%\EnvoiNAS). Aucun mot de passe n'est enregistré ici :
/// les identifiants du NAS restent gérés par Windows (Gestionnaire d'identification).
/// </summary>
public sealed class UserMemory
{
    /// <summary>Adresse du NAS saisie par l'utilisateur.</summary>
    public string? Serveur { get; set; }

    /// <summary>Dernier dossier de destination choisi.</summary>
    public string? LastDestination { get; set; }

    /// <summary>Dossiers ajoutés à la main avec « Autre dossier… » (les plus récents en premier).</summary>
    public List<string> AutresDossiers { get; set; } = new();

    private static string FilePath => Path.Combine(AppFiles.DataDir, "souvenirs.json");

    public static UserMemory Load()
    {
        try
        {
            if (File.Exists(FilePath)) return JsonSerializer.Deserialize<UserMemory>(File.ReadAllText(FilePath)) ?? new();
        }
        catch { /* fichier illisible : on repart de zéro */ }
        return new();
    }

    public void Save()
    {
        try { File.WriteAllText(FilePath, JsonSerializer.Serialize(this)); } catch { /* sans gravité */ }
    }

    /// <summary>
    /// Comprend ce que l'utilisateur a tapé : « 192.168.1.10 », « \\NAS », « NAS » → un serveur ;
    /// « \\NAS\Photos » ou « Z:\ » → un dossier précis. Retourne (serveur, dossier) ; l'un des deux est null.
    /// </summary>
    public static (string? Server, string? Folder) ParseAddress(string input)
    {
        var s = input.Trim().Trim('"').Replace('/', '\\');
        if (s.Length == 0) return (null, null);
        if (s.StartsWith("smb:", StringComparison.OrdinalIgnoreCase)) s = s[4..];
        if (s.Length >= 2 && s[1] == ':') return (null, s.Length == 2 ? s + "\\" : s);
        s = s.TrimStart('\\').TrimEnd('\\');
        if (s.Length == 0) return (null, null);
        return s.Contains('\\') ? (null, @"\\" + s) : (s, null);
    }
}
