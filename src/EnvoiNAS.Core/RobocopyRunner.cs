using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;

namespace EnvoiNAS.Core;

/// <summary>
/// Lance robocopy et lit son journal Unicode (/UNILOG) au fil de l'eau.
/// Le journal Unicode évite tout souci de page de code ou de langue de Windows : on n'y lit que
/// des nombres (tailles, pourcentages, codes d'erreur) et des chemins.
/// </summary>
public sealed partial class RobocopyRunner
{
    [GeneratedRegex(@"^[\t ]*(\d+)\t(.+)$")]
    private static partial Regex FileLine();

    [GeneratedRegex(@"^\s*(\d+(?:[.,]\d+)?)%\s*$")]
    private static partial Regex PercentLine();

    [GeneratedRegex(@"^\d{4}/\d{2}/\d{2} \d{2}:\d{2}:\d{2} \S+ (\d+) \(0x[0-9A-Fa-f]{8}\)(.*)$")]
    private static partial Regex ErrorLine();

    [GeneratedRegex(@"(?:[A-Za-z]:\\|\\\\).*$")]
    private static partial Regex PathPart();

    public event Action<long, string>? FileStarted;
    public event Action<double>? Percent;
    /// <summary>Code d'erreur Windows, chemin concerné (peut être vide), texte de robocopy.</summary>
    public event Action<int, string, string>? Error;

    public StringBuilder RawLog { get; } = new();

    private Process? _process;
    private volatile bool _killed;

    public static string RobocopyPath => Path.Combine(Environment.SystemDirectory, "robocopy.exe");

    public async Task<int> RunAsync(string arguments, CancellationToken ct)
    {
        var logFile = Path.Combine(Path.GetTempPath(), $"EnvoiNAS-{Guid.NewGuid():N}.log");
        var psi = new ProcessStartInfo(RobocopyPath, arguments + $" /UNILOG:{PathUtil.Quote(logFile)}")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        RawLog.AppendLine($"> robocopy {arguments}");

        using var proc = new Process { StartInfo = psi };
        proc.OutputDataReceived += (_, _) => { };
        proc.ErrorDataReceived += (_, _) => { };
        proc.Start();
        _process = proc;
        proc.BeginOutputReadLine();
        proc.BeginErrorReadLine();

        using var reg = ct.Register(Kill);
        var tail = new LogTail(logFile, ProcessLine);
        try
        {
            while (!proc.HasExited)
            {
                tail.ReadAvailable();
                await Task.Delay(200, CancellationToken.None);
            }
            await proc.WaitForExitAsync(CancellationToken.None);
            // Le journal peut encore contenir quelques lignes.
            await Task.Delay(100, CancellationToken.None);
            tail.ReadAvailable();
            tail.Flush();
            FlushPendingError(null);
        }
        finally
        {
            tail.Dispose();
            try { File.Delete(logFile); } catch { /* fichier temporaire créé par nous */ }
            _process = null;
        }
        ct.ThrowIfCancellationRequested();
        return _killed ? -1 : proc.ExitCode;
    }

    /// <summary>Arrête robocopy (bouton Annuler ou erreur grave).</summary>
    public void Kill()
    {
        _killed = true;
        try { _process?.Kill(entireProcessTree: true); } catch { /* déjà terminé */ }
    }

    private string? _pendingErrorPath;
    private int _pendingErrorCode;
    private string _pendingErrorText = "";

    private void ProcessLine(string line)
    {
        if (string.IsNullOrWhiteSpace(line)) return;
        if (PercentLine().Match(line) is { Success: true } pm)
        {
            if (double.TryParse(pm.Groups[1].Value.Replace(',', '.'), System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out var pct))
                Percent?.Invoke(pct);
            return;
        }
        FlushPendingError(line);
        RawLog.AppendLine(line);
        if (ErrorLine().Match(line) is { Success: true } em)
        {
            _pendingErrorCode = int.Parse(em.Groups[1].Value);
            _pendingErrorPath = PathPart().Match(em.Groups[2].Value) is { Success: true } p ? p.Value.Trim() : "";
            _pendingErrorText = em.Groups[2].Value.Trim();
            return;
        }
        if (FileLine().Match(line) is { Success: true } fm && long.TryParse(fm.Groups[1].Value, out var size))
            FileStarted?.Invoke(size, fm.Groups[2].Value.Trim());
    }

    /// <summary>La ligne qui suit une erreur contient son explication ; on publie l'erreur après l'avoir lue.</summary>
    private void FlushPendingError(string? nextLine)
    {
        if (_pendingErrorPath == null) return;
        var text = _pendingErrorText + (nextLine != null && !ErrorLine().IsMatch(nextLine) && !FileLine().IsMatch(nextLine) ? " — " + nextLine.Trim() : "");
        var (code, path) = (_pendingErrorCode, _pendingErrorPath);
        _pendingErrorPath = null;
        Error?.Invoke(code, path, text);
    }

    private sealed class LogTail(string path, Action<string> onLine) : IDisposable
    {
        private FileStream? _fs;
        private readonly Decoder _decoder = Encoding.Unicode.GetDecoder();
        private readonly StringBuilder _partial = new();
        private readonly byte[] _buf = new byte[64 * 1024];
        private readonly char[] _chars = new char[64 * 1024];

        public void ReadAvailable()
        {
            if (_fs == null)
            {
                if (!File.Exists(path)) return;
                try { _fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete); }
                catch (IOException) { return; }
            }
            int n;
            while ((n = _fs.Read(_buf, 0, _buf.Length)) > 0)
            {
                int c = _decoder.GetChars(_buf, 0, n, _chars, 0);
                for (int i = 0; i < c; i++)
                {
                    char ch = _chars[i];
                    if (ch == '﻿') continue;
                    if (ch == '\r' || ch == '\n')
                    {
                        if (_partial.Length > 0) { onLine(_partial.ToString()); _partial.Clear(); }
                    }
                    else _partial.Append(ch);
                }
            }
        }

        public void Flush()
        {
            if (_partial.Length > 0) { onLine(_partial.ToString()); _partial.Clear(); }
        }

        public void Dispose() => _fs?.Dispose();
    }

}
