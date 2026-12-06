using System.ComponentModel;

namespace EnvoiNAS.Core;

/// <summary>Traduit les codes d'erreur Windows en phrases compréhensibles.</summary>
public static class ErrorMessages
{
    public static readonly HashSet<int> NetworkCodes = [51, 53, 54, 59, 64, 65, 67, 121, 1231, 1232, 1236, 1240, 2250, 6118];
    public static readonly HashSet<int> CredentialCodes = [86, 1219, 1326, 1311, 1327, 1330, 1331, 1385, 1909, 2202];
    public const int DiskFull = 112;
    public const int DiskFull2 = 39;

    public static string FromCode(int code) => code switch
    {
        2 => "le fichier a disparu pendant l'envoi",
        3 => "le dossier est introuvable",
        5 => "accès refusé (droits insuffisants sur le NAS, ou fichier en lecture seule)",
        32 or 33 => "le fichier est ouvert dans un autre programme ; fermez-le et réessayez",
        DiskFull or DiskFull2 => "le NAS est plein",
        23 or 1117 or 483 => "le fichier est illisible sur cet ordinateur (disque ou clé USB abîmé ?)",
        206 or 111 => "le nom ou le chemin du fichier est trop long",
        123 => "le nom du fichier contient des caractères refusés",
        1920 or 1921 => "le fichier n'est pas accessible (lien ou fichier en ligne non téléchargé)",
        362 or 389 or 392 or 395 or 396 or 397 or 398 => "fichier OneDrive non téléchargé sur cet ordinateur",
        _ when NetworkCodes.Contains(code) => "la connexion avec le NAS a été coupée",
        _ when CredentialCodes.Contains(code) => "le NAS refuse le nom d'utilisateur ou le mot de passe",
        _ => $"erreur Windows {code} ({new Win32Exception(code).Message.TrimEnd('.', ' ')})",
    };

    public static string FromException(Exception ex) => ex switch
    {
        UnauthorizedAccessException => "accès refusé",
        PathTooLongException => FromCode(206),
        FileNotFoundException => FromCode(2),
        DirectoryNotFoundException => FromCode(3),
        IOException io when (io.HResult & 0xFFFF0000) == 0x80070000 => FromCode(io.HResult & 0xFFFF),
        _ => ex.Message,
    };

    public static int? CodeOf(Exception ex) =>
        ex is UnauthorizedAccessException ? 5 :
        (ex.HResult & 0xFFFF0000) == 0x80070000 ? ex.HResult & 0xFFFF : null;
}
