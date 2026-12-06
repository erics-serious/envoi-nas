using System.Runtime.InteropServices;
using System.Text;

namespace EnvoiNAS.Core;

public sealed record Destination(string Name, string Path, string? Detail);

/// <summary>Accès au NAS : partages, lecteurs réseau, connexion avec identifiants, place libre.</summary>
public static partial class Nas
{
    /// <summary>Partages disque visibles sur le serveur (sans les partages cachés « $ »).</summary>
    public static List<string> ListShares(string server)
    {
        var result = new List<string>();
        int res = NetShareEnum(server, 1, out var buf, -1, out var read, out _, IntPtr.Zero);
        try
        {
            if (res != 0) return result;
            int size = Marshal.SizeOf<SHARE_INFO_1>();
            for (int i = 0; i < read; i++)
            {
                var info = Marshal.PtrToStructure<SHARE_INFO_1>(buf + i * size);
                // type 0 = disque ; les partages spéciaux ont le bit 0x80000000.
                if ((info.shi1_type & 0xFF) == 0 && (info.shi1_type & 0x80000000) == 0 && !info.shi1_netname.EndsWith('$'))
                    result.Add(info.shi1_netname);
            }
        }
        finally
        {
            if (buf != IntPtr.Zero) NetApiBufferFree(buf);
        }
        result.Sort(StringComparer.CurrentCultureIgnoreCase);
        return result;
    }

    /// <summary>Lecteurs réseau (Z:, Y:…) avec le chemin \\serveur\partage correspondant.</summary>
    public static List<(string Letter, string Unc)> MappedDrives()
    {
        var list = new List<(string, string)>();
        foreach (var d in DriveInfo.GetDrives())
        {
            if (d.DriveType != DriveType.Network) continue;
            var letter = d.Name.TrimEnd('\\');
            var sb = new StringBuilder(512);
            int len = sb.Capacity;
            if (WNetGetConnection(letter, sb, ref len) == 0) list.Add((letter, sb.ToString()));
            else list.Add((letter, ""));
        }
        return list;
    }

    /// <summary>
    /// Ouvre la fenêtre Windows standard « Entrer les informations d'identification » pour ce partage.
    /// La case « Mémoriser » de Windows permet de ne plus avoir à le refaire.
    /// Retourne null si tout va bien, sinon un message d'erreur.
    /// </summary>
    public static string? Connect(string uncShare, IntPtr ownerWindow)
    {
        var nr = new NETRESOURCE { dwType = RESOURCETYPE_DISK, lpRemoteName = uncShare };
        int res = WNetAddConnection3(ownerWindow, ref nr, null, null,
            CONNECT_INTERACTIVE | CONNECT_PROMPT | CONNECT_SAVECRED);
        return res switch
        {
            0 => null,
            1223 => "Connexion annulée.",
            1219 => "Windows est déjà connecté à ce NAS avec un autre nom d'utilisateur. Redémarrez l'ordinateur puis réessayez.",
            _ => "Connexion impossible : " + ErrorMessages.FromCode(res) + ".",
        };
    }

    public static long? FreeSpace(string path)
    {
        if (!path.EndsWith('\\')) path += "\\";
        return GetDiskFreeSpaceEx(path, out var free, out _, out _) ? (long)free : null;
    }

    /// <summary>Peut-on écrire dans ce dossier ? (on crée puis retire un petit fichier à nous.)</summary>
    public static string? CheckWritable(string dir)
    {
        var probe = System.IO.Path.Combine(dir, $".envoinas-test-{Guid.NewGuid():N}.tmp");
        try
        {
            using (File.Create(probe, 1, FileOptions.DeleteOnClose)) { }
            return null;
        }
        catch (Exception ex)
        {
            return ErrorMessages.FromException(ex);
        }
    }

    /// <summary>Texte clair pour un dossier du NAS qu'on n'arrive pas à ouvrir.</summary>
    public static string Explain(Exception ex, string path) => ErrorMessages.CodeOf(ex) switch
    {
        5 or 1326 or 86 or 1311 or 1385 or 1909 => "Le NAS demande un nom d'utilisateur et un mot de passe (ou ce compte n'a pas le droit d'y écrire).",
        53 or 67 or 64 or 1231 or 121 or 51 => "Le NAS ne répond pas. Est-il allumé ? Cet ordinateur est-il bien relié au même réseau ?",
        3 => "Ce dossier n'existe plus sur le NAS.",
        _ => ErrorMessages.FromException(ex),
    };

    public static bool NeedsCredentials(Exception ex) => ErrorMessages.CodeOf(ex) is 5 or 1326 or 86 or 1311 or 1385 or 1909 or 1244;

    // ——— Windows ———

    private const int RESOURCETYPE_DISK = 1;
    private const int CONNECT_INTERACTIVE = 0x08;
    private const int CONNECT_PROMPT = 0x10;
    private const int CONNECT_SAVECRED = 0x1000;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHARE_INFO_1
    {
        public string shi1_netname;
        public uint shi1_type;
        public string shi1_remark;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NETRESOURCE
    {
        public int dwScope;
        public int dwType;
        public int dwDisplayType;
        public int dwUsage;
        public string? lpLocalName;
        public string? lpRemoteName;
        public string? lpComment;
        public string? lpProvider;
    }

    [DllImport("netapi32.dll", CharSet = CharSet.Unicode)]
    private static extern int NetShareEnum(string server, int level, out IntPtr buf, int prefmaxlen, out int entriesread, out int totalentries, IntPtr resumeHandle);

    [DllImport("netapi32.dll")]
    private static extern int NetApiBufferFree(IntPtr buf);

    [DllImport("mpr.dll", CharSet = CharSet.Unicode)]
    private static extern int WNetGetConnection(string localName, StringBuilder remoteName, ref int length);

    [DllImport("mpr.dll", CharSet = CharSet.Unicode)]
    private static extern int WNetAddConnection3(IntPtr hwnd, ref NETRESOURCE nr, string? password, string? user, int flags);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetDiskFreeSpaceEx(string dir, out ulong freeForUser, out ulong total, out ulong totalFree);
}
