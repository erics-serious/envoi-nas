using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using EnvoiNAS.Core;
using Microsoft.Win32;
using Path = System.IO.Path;

namespace EnvoiNAS;

public partial class MainWindow : Window
{
    private readonly AppConfig _config = AppConfig.Load();
    private readonly UserMemory _memory = UserMemory.Load();
    private readonly ObservableCollection<SourceItem> _sources = new();
    private readonly List<Destination> _destinations = new();
    private Destination? _share;
    private string? _currentPath;
    private bool _destOk;
    private int _navVersion;

    private CancellationTokenSource? _cts;
    private Task? _sending;
    private string? _lastLog;
    private string? _lastDest;

    public MainWindow()
    {
        InitializeComponent();
        SourcesList.ItemsSource = _sources;
        _sources.CollectionChanged += (_, _) => UpdateSourcesView();
        Drop += Window_Drop;
        DragOver += Window_DragOver;
        Loaded += OnLoaded;
        Closing += OnClosing;
        SubTitle.Text = $"Copiez vos photos et vos documents sur le {_config.NomDuNas}.";
    }

    // ———————————————————— Démarrage ————————————————————

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        AddSources(Environment.GetCommandLineArgs().Skip(1).Where(a => !a.StartsWith("--")));
        _ = Task.Run(() =>
        {
            AppFiles.PurgeOldLogs();
            var removed = InterruptedJob.CleanupLeftovers();
            if (removed.Count > 0)
                Dispatcher.Invoke(() => Dialogs.Info(this, "Envoi précédent interrompu",
                    $"Le dernier envoi a été interrompu (ordinateur éteint ou appli fermée). {Format.Files(removed.Count)} à moitié copié(s) ont été retiré(s) du NAS.\n\n" +
                    "Relancez simplement l'envoi : ce qui est déjà arrivé ne sera pas renvoyé."));
        });
        await LoadDestinationsAsync();
    }

    /// <summary>Adresse du NAS : celle saisie par l'utilisateur, sinon celle du config.json.</summary>
    private string? Server
    {
        get
        {
            var s = !string.IsNullOrWhiteSpace(_memory.Serveur) ? _memory.Serveur : _config.Serveur;
            s = s?.Trim().Trim('\\');
            return string.IsNullOrEmpty(s) ? null : s;
        }
    }

    /// <summary>Construit la liste des destinations : partages du NAS, lecteurs réseau, dossiers ajoutés à la main.</summary>
    private async Task LoadDestinationsAsync()
    {
        ShowFoldersHint("Recherche du NAS…");
        AccessProblem.Visibility = Visibility.Collapsed;
        SetupPanel.Visibility = Visibility.Collapsed;
        NavBar.Visibility = Visibility.Collapsed;
        _destinations.Clear();
        _share = null;
        _currentPath = null;
        _destOk = false;
        FoldersList.ItemsSource = null;
        Breadcrumb.ItemsSource = null;
        SharesList.ItemsSource = null;
        DestText.Text = "—";
        UpdateReady();

        var server = Server;
        bool fixedList = _config.Destinations is { Count: > 0 };
        ServerText.Text = !fixedList && server != null ? $"NAS : {server}" : "";
        ChangeServerBtn.Visibility = fixedList ? Visibility.Collapsed : Visibility.Visible;
        ChangeServerBtn.Content = server == null ? "Indiquer l'adresse du NAS" : "Changer de NAS";

        var candidates = new List<Destination>();
        if (fixedList)
        {
            candidates.AddRange(_config.Destinations!.Select(d => new Destination(d.Nom, d.Chemin, null)));
        }
        else
        {
            var mapped = Nas.MappedDrives();
            if (server != null)
            {
                var shareNames = await WithTimeout(() => Nas.ListShares(server), TimeSpan.FromSeconds(8)) ?? new List<string>();
                foreach (var n in shareNames)
                {
                    var unc = $@"\\{server}\{n}";
                    var letter = mapped.FirstOrDefault(m => m.Unc.Equals(unc, StringComparison.OrdinalIgnoreCase)).Letter;
                    candidates.Add(new Destination(n, unc, letter));
                }
            }
            foreach (var (letter, unc) in mapped)
                if (!candidates.Any(c => c.Path.Equals(unc, StringComparison.OrdinalIgnoreCase)))
                    candidates.Add(new Destination($"Lecteur {letter}", letter + "\\", unc));
        }
        foreach (var other in _memory.AutresDossiers)
            if (!candidates.Any(c => PathUtil.IsSameOrInside(other, c.Path)))
                candidates.Add(new Destination(PathUtil.FolderDisplayName(other), other, null));

        if (candidates.Count == 0)
        {
            if (server == null && !fixedList) ShowSetup();
            else ShowAccessProblem($"Aucun dossier partagé n'a été trouvé sur « {server} ». Vérifiez l'adresse du NAS, " +
                                   "ou cliquez sur « Se connecter… » si le NAS demande un nom d'utilisateur et un mot de passe.", true);
            return;
        }

        // On ne montre que les destinations qu'on peut ouvrir ; s'il n'y en a aucune, on les montre toutes
        // (le message « Se connecter » apparaîtra en choisissant l'une d'elles).
        var checks = await Task.WhenAll(candidates.Select(async c => (c, ok: await WithTimeout(() => CanOpen(c.Path), TimeSpan.FromSeconds(6)))));
        var accessible = checks.Where(x => x.ok).Select(x => x.c).ToList();
        _destinations.AddRange(accessible.Count > 0 ? accessible : candidates);

        SharesList.ItemsSource = _destinations;
        var last = _memory.LastDestination;
        var pick = _destinations.FirstOrDefault(d => last != null && PathUtil.IsSameOrInside(last, d.Path)) ?? _destinations[0];
        _share = pick;
        _pendingStartPath = last != null && PathUtil.IsSameOrInside(last, pick.Path) ? last : null;
        SharesList.SelectedItem = pick; // déclenche l'ouverture du dossier
    }

    /// <summary>Affiche la question « Quelle est l'adresse de votre NAS ? ».</summary>
    private void ShowSetup()
    {
        ShowFoldersHint(null);
        AccessProblem.Visibility = Visibility.Collapsed;
        SetupError.Visibility = Visibility.Collapsed;
        ServerBox.Text = Server ?? "";
        SetupPanel.Visibility = Visibility.Visible;
        NavBar.Visibility = Visibility.Collapsed;
        ChangeServerBtn.Visibility = Visibility.Collapsed;
        _destOk = false;
        UpdateReady();
        ServerBox.Focus();
        ServerBox.SelectAll();
    }

    private async void SetupOk_Click(object sender, RoutedEventArgs e)
    {
        var (server, folder) = UserMemory.ParseAddress(ServerBox.Text);
        if (server == null && folder == null)
        {
            SetupError.Text = "Écrivez le nom ou l'adresse du NAS.";
            SetupError.Visibility = Visibility.Visible;
            return;
        }
        if (server != null)
        {
            _memory.Serveur = server;
        }
        else
        {
            RememberOtherFolder(folder!);
            // « \\NAS\Photos » : on retient aussi le serveur, pour proposer ses autres partages.
            if (folder!.StartsWith(@"\\")) _memory.Serveur = folder.TrimStart('\\').Split('\\')[0];
        }
        _memory.Save();
        await LoadDestinationsAsync();
    }

    private void ServerBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) SetupOk_Click(sender, e);
    }

    private void ChangeServer_Click(object sender, RoutedEventArgs e)
    {
        if (_sending != null) return;
        _destinations.Clear();
        SharesList.ItemsSource = null;
        FoldersList.ItemsSource = null;
        Breadcrumb.ItemsSource = null;
        DestText.Text = "—";
        _share = null;
        _currentPath = null;
        ShowSetup();
    }

    /// <summary>« Autre dossier… » : n'importe quel dossier (autre partage, lecteur réseau, disque externe…).</summary>
    private async void OtherFolder_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog { Title = "Choisissez le dossier où envoyer les fichiers" };
        if (_currentPath != null) dlg.InitialDirectory = _currentPath;
        if (dlg.ShowDialog(this) != true) return;
        RememberOtherFolder(dlg.FolderName);
        _memory.Save();
        await LoadDestinationsAsync();
    }

    private void RememberOtherFolder(string folder)
    {
        folder = PathUtil.Normalize(folder);
        _memory.AutresDossiers.RemoveAll(f => f.Equals(folder, StringComparison.OrdinalIgnoreCase));
        _memory.AutresDossiers.Insert(0, folder);
        if (_memory.AutresDossiers.Count > 8) _memory.AutresDossiers.RemoveRange(8, _memory.AutresDossiers.Count - 8);
        _memory.LastDestination = folder;
    }
    private string? _pendingStartPath;

    private static bool CanOpen(string path)
    {
        try
        {
            using var en = new DirectoryInfo(path).EnumerateFileSystemInfos().GetEnumerator();
            en.MoveNext();
            return true;
        }
        catch { return false; }
    }

    private static async Task<T?> WithTimeout<T>(Func<T> f, TimeSpan timeout)
    {
        var t = Task.Run(f);
        return await Task.WhenAny(t, Task.Delay(timeout)) == t ? t.Result : default;
    }

    // ———————————————————— Sources ————————————————————

    private void AddSources(IEnumerable<string> paths)
    {
        foreach (var raw in paths)
        {
            string p;
            try { p = PathUtil.Normalize(raw); } catch { continue; }
            if (_sources.Any(s => s.Path.Equals(p, StringComparison.OrdinalIgnoreCase))) continue;
            bool isDir = Directory.Exists(p);
            if (!isDir && !File.Exists(p)) continue;
            var item = new SourceItem(p, isDir);
            _sources.Add(item);
            _ = item.ComputeAsync();
        }
    }

    private void UpdateSourcesView()
    {
        bool any = _sources.Count > 0;
        DropZone.Visibility = any ? Visibility.Collapsed : Visibility.Visible;
        SourcesList.Visibility = any ? Visibility.Visible : Visibility.Collapsed;
        SourcesFooter.Visibility = any ? Visibility.Visible : Visibility.Collapsed;
        RefreshTotals();
        UpdateReady();
    }

    internal void RefreshTotals()
    {
        int files = _sources.Sum(s => s.FileCount);
        long bytes = _sources.Sum(s => s.Bytes);
        bool counting = _sources.Any(s => !s.Computed);
        SourcesTotal.Text = $"{(_sources.Count == 1 ? "1 élément" : $"{_sources.Count} éléments")} · {Format.Files(files)} · {Format.Size(bytes)}{(counting ? " (calcul…)" : "")}";
    }

    private void AddFiles_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog { Multiselect = true, Title = "Choisissez les fichiers à envoyer", CheckFileExists = true };
        if (dlg.ShowDialog(this) == true) AddSources(dlg.FileNames);
    }

    private void AddFolder_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog { Multiselect = true, Title = "Choisissez le ou les dossiers à envoyer" };
        if (dlg.ShowDialog(this) == true) AddSources(dlg.FolderNames);
    }

    private void DropZone_Click(object sender, MouseButtonEventArgs e) => AddFiles_Click(sender, e);

    private void RemoveSource_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).Tag is SourceItem s) _sources.Remove(s);
    }

    private void ClearSources_Click(object sender, RoutedEventArgs e) => _sources.Clear();

    private void Window_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) && ChoosePage.Visibility == Visibility.Visible ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void Window_Drop(object sender, DragEventArgs e)
    {
        if (ChoosePage.Visibility != Visibility.Visible) return;
        if (e.Data.GetData(DataFormats.FileDrop) is string[] paths) AddSources(paths);
    }

    // ———————————————————— Destination ————————————————————

    private async void SharesList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (SharesList.SelectedItem is not Destination d) return;
        _share = d;
        var start = _pendingStartPath != null && PathUtil.IsSameOrInside(_pendingStartPath, d.Path) ? _pendingStartPath : d.Path;
        _pendingStartPath = null;
        await NavigateAsync(start);
    }

    private async Task NavigateAsync(string path)
    {
        int version = ++_navVersion;
        _destOk = false;
        UpdateReady();
        AccessProblem.Visibility = Visibility.Collapsed;
        SetupPanel.Visibility = Visibility.Collapsed;
        NavBar.Visibility = Visibility.Visible;
        FoldersList.ItemsSource = null;
        ShowFoldersHint("Ouverture…");
        _currentPath = path;
        UpdateBreadcrumb();

        List<FolderItem>? folders = null;
        Exception? error = null;
        var task = Task.Run(() =>
        {
            var di = new DirectoryInfo(path);
            return di.EnumerateDirectories()
                .Where(d => (d.Attributes & (FileAttributes.Hidden | FileAttributes.System)) == 0 && !d.Name.StartsWith('.') && !d.Name.StartsWith('#') && !d.Name.StartsWith('@'))
                .OrderBy(d => d.Name, StringComparer.CurrentCultureIgnoreCase)
                .Select(d => new FolderItem(d.Name, d.FullName))
                .ToList();
        });
        try
        {
            if (await Task.WhenAny(task, Task.Delay(TimeSpan.FromSeconds(20))) == task) folders = await task;
            else error = new IOException("délai dépassé", unchecked((int)0x80070079));
        }
        catch (Exception ex) { error = ex; }
        if (version != _navVersion) return; // l'utilisateur a déjà cliqué ailleurs

        if (error != null)
        {
            // Le dossier mémorisé n'existe plus : on revient à la racine du partage.
            if (error is DirectoryNotFoundException && _share != null && !path.Equals(_share.Path, StringComparison.OrdinalIgnoreCase))
            {
                await NavigateAsync(_share.Path);
                return;
            }
            ShowAccessProblem(Nas.Explain(error, path), Nas.NeedsCredentials(error) || ErrorMessages.CodeOf(error) is 5);
            DestText.Text = "—";
            return;
        }

        FoldersList.ItemsSource = folders;
        ShowFoldersHint(folders!.Count == 0 ? "Ce dossier ne contient pas de sous-dossier.\nVos fichiers iront directement ici, ou créez un nouveau dossier." : null);
        _destOk = true;
        _memory.LastDestination = path;
        _memory.Save();
        DestText.Text = FriendlyPath(path);
        UpdateReady();
    }

    private void ShowFoldersHint(string? text)
    {
        FoldersHint.Text = text ?? "";
        FoldersHint.Visibility = text == null ? Visibility.Collapsed : Visibility.Visible;
    }

    private void ShowAccessProblem(string text, bool offerConnect)
    {
        ShowFoldersHint(null);
        AccessProblemText.Text = text;
        ConnectBtn.Visibility = offerConnect ? Visibility.Visible : Visibility.Collapsed;
        AccessProblem.Visibility = Visibility.Visible;
        _destOk = false;
        UpdateReady();
    }

    private void UpdateBreadcrumb()
    {
        var crumbs = new List<Crumb>();
        if (_share != null && _currentPath != null && PathUtil.IsSameOrInside(_currentPath, _share.Path))
        {
            crumbs.Add(new Crumb(_share.Name, _share.Path, false));
            var rel = _currentPath.Length > _share.Path.TrimEnd('\\').Length ? _currentPath[(_share.Path.TrimEnd('\\').Length + 1)..] : "";
            var acc = _share.Path.TrimEnd('\\');
            foreach (var part in rel.Split('\\', StringSplitOptions.RemoveEmptyEntries))
            {
                acc += "\\" + part;
                crumbs.Add(new Crumb(part, acc, true));
            }
        }
        Breadcrumb.ItemsSource = crumbs;
        UpBtn.IsEnabled = crumbs.Count > 1;
    }

    private string FriendlyPath(string path)
    {
        if (_share == null) return path;
        var rel = path.Length > _share.Path.TrimEnd('\\').Length ? path[(_share.Path.TrimEnd('\\').Length + 1)..] : "";
        var parts = new[] { _share.Name }.Concat(rel.Split('\\', StringSplitOptions.RemoveEmptyEntries));
        return string.Join(" › ", parts);
    }

    private async void FoldersList_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (FoldersList.SelectedItem is FolderItem f) await NavigateAsync(f.Path);
    }

    private async void FoldersList_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && FoldersList.SelectedItem is FolderItem f) await NavigateAsync(f.Path);
        else if (e.Key == Key.Back && UpBtn.IsEnabled) Up_Click(sender, e);
    }

    private async void Crumb_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).Tag is string p) await NavigateAsync(p);
    }

    private async void Up_Click(object sender, RoutedEventArgs e)
    {
        if (_currentPath == null || _share == null) return;
        var parent = Path.GetDirectoryName(_currentPath);
        if (parent != null && PathUtil.IsSameOrInside(parent, _share.Path)) await NavigateAsync(parent);
    }

    private async void Retry_Click(object sender, RoutedEventArgs e)
    {
        if (_currentPath == null || _destinations.Count == 0) await LoadDestinationsAsync();
        else await NavigateAsync(_currentPath);
    }

    private async void Connect_Click(object sender, RoutedEventArgs e)
    {
        string target;
        if (_share != null) target = _share.Path.EndsWith(":\\") && _share.Detail != null ? _share.Detail : _share.Path.TrimEnd('\\');
        else if (Server != null) target = $@"\\{Server}\IPC$"; // pour pouvoir lister les partages
        else return;
        var hwnd = new WindowInteropHelper(this).Handle;
        var problem = await Task.Run(() => Nas.Connect(target, hwnd));
        if (problem != null && problem != "Connexion annulée.")
        {
            Dialogs.Error(this, "Connexion au NAS impossible", problem);
            return;
        }
        if (problem == null)
        {
            var keep = _share;
            if (_config.Destinations == null || keep == null) await LoadDestinationsAsync();
            var again = keep == null ? null : _destinations.FirstOrDefault(d => d.Path == keep.Path);
            if (again != null) SharesList.SelectedItem = again;
            else if (_currentPath != null) await NavigateAsync(_currentPath);
        }
    }

    private async void NewFolder_Click(object sender, RoutedEventArgs e)
    {
        if (_currentPath == null || !_destOk) return;
        var parent = _currentPath;
        var name = Dialogs.AskText(this, "Nouveau dossier", $"Nom du dossier à créer dans « {FriendlyPath(parent)} » :", "Nouveau dossier", n =>
        {
            if (n.Length == 0) return "Écrivez un nom.";
            if (n.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return "Le nom ne peut pas contenir ces caractères : \\ / : * ? \" < > |";
            if (n.EndsWith('.') || n.EndsWith(' ')) return "Le nom ne peut pas finir par un point ou une espace.";
            if (n is "." or "..") return "Ce nom n'est pas possible.";
            return null;
        });
        if (name == null) return;
        var target = Path.Combine(parent, name);
        try
        {
            if (File.Exists(target)) { Dialogs.Error(this, "Nom déjà pris", $"Un fichier « {name} » existe déjà ici. Choisissez un autre nom."); return; }
            await Task.Run(() => Directory.CreateDirectory(target));
            await NavigateAsync(target);
        }
        catch (Exception ex)
        {
            Dialogs.Error(this, "Impossible de créer le dossier", Nas.Explain(ex, target));
        }
    }

    private void UpdateReady()
    {
        bool ready = _sources.Count > 0 && _destOk && _currentPath != null;
        SendBtn.IsEnabled = ready;
        NewFolderBtn.IsEnabled = _destOk;
        ReadyText.Text = _sources.Count == 0 ? "Étape 1 : ajoutez ce que vous voulez envoyer."
            : !_destOk ? "Étape 2 : choisissez où les mettre sur le NAS."
            : $"Prêt : cliquez sur « Envoyer ». Rien de ce qui est déjà sur le NAS ne sera effacé ni remplacé.";
    }

    // ———————————————————— Envoi ————————————————————

    private async void Send_Click(object sender, RoutedEventArgs e) => await SendAsync();

    private async Task SendAsync()
    {
        if (_currentPath == null || _sources.Count == 0 || _sending != null) return;
        var dest = _currentPath;
        var sources = _sources.Select(s => s.Path).ToList();
        _cts = new CancellationTokenSource();

        // 1. Le NAS est-il là, et peut-on y écrire ?
        ShowBusy("Vérification du NAS…");
        var writable = await Task.Run(() => NetCheck.Exists(dest, TimeSpan.FromSeconds(15)) ? Nas.CheckWritable(dest) : "le NAS ne répond pas");
        if (writable != null)
        {
            HideBusy();
            Dialogs.Error(this, "Impossible d'envoyer", $"Le dossier « {FriendlyPath(dest)} » n'accepte pas l'envoi : {writable}.\n\n" +
                "Vérifiez que le NAS est allumé et que cet ordinateur est connecté au même réseau.");
            return;
        }

        // 2. Comparaison avec ce qui est déjà sur le NAS.
        CopyPlan plan;
        try
        {
            plan = await Task.Run(() => Planner.Build(sources, dest, _cts.Token, s => Dispatcher.BeginInvoke(() => BusyText.Text = s)));
        }
        catch (Exception ex)
        {
            HideBusy();
            Dialogs.Error(this, "Problème pendant la préparation", ErrorMessages.FromException(ex));
            return;
        }

        // 3. Assez de place ?
        long needed = plan.NewEntries.Sum(x => x.Size) + plan.Conflicts.Sum(x => x.Size);
        var free = await Task.Run(() => Nas.FreeSpace(dest));
        HideBusy();
        if (free is long f && needed > f)
        {
            Dialogs.Error(this, "Pas assez de place sur le NAS",
                $"Il faut {Format.Size(needed)} et il ne reste que {Format.Size(f)} sur le NAS.\n\nLibérez de la place sur le NAS, ou envoyez moins de fichiers à la fois.");
            return;
        }

        // 4. Fichiers du même nom mais différents : on demande.
        var choice = ConflictChoice.KeepBoth;
        var conflicts = plan.Conflicts.ToList();
        if (conflicts.Count > 0)
        {
            var list = conflicts.Take(200).Select(c => $"{c.Display}  —  {c.ConflictReason}").ToList();
            if (conflicts.Count > 200) list.Add($"… et {conflicts.Count - 200} autres");
            int answer = Dialogs.Ask(this, Dialogs.Kind.Question,
                conflicts.Count == 1 ? "Un fichier existe déjà, mais il est différent" : $"{conflicts.Count} fichiers existent déjà, mais sont différents",
                "Sur le NAS, il y a déjà un fichier du même nom, mais ce n'est pas le même (taille ou date différente). Rien ne sera remplacé. Que voulez-vous faire ?",
                ["Garder les deux", "Ne pas envoyer ces fichiers", "Annuler l'envoi"], list,
                ["Recommandé. Votre fichier arrive à côté, avec un nouveau nom, par exemple « photo (2).jpg ».",
                 "Le fichier du NAS reste tel quel, le vôtre n'est pas envoyé.",
                 "Ne rien envoyer pour le moment."]);
            if (answer is -1 or 2) return;
            choice = answer == 0 ? ConflictChoice.KeepBoth : ConflictChoice.Skip;
        }

        // 5. Envoi.
        ShowPage(WorkPage);
        WorkTitle.Text = "Envoi en cours…";
        WorkDest.Text = "Vers : " + FriendlyPath(dest);
        Bar.Value = 0;
        PercentText.Text = "0 %";
        CountText.Text = "";
        SpeedText.Text = "—";
        RemainingText.Text = "calcul…";
        CurrentText.Text = "—";
        CancelBtn.IsEnabled = true;
        PreventSleep(true);

        var progress = new Progress<CopyProgress>(OnProgress);
        var engine = new CopyEngine();
        CopyResult result;
        var run = engine.RunAsync(plan, choice, progress, _cts.Token);
        _sending = run;
        try
        {
            result = await run;
        }
        catch (Exception ex)
        {
            result = new CopyResult { FatalError = "Erreur inattendue : " + ex.Message };
        }
        finally
        {
            _sending = null;
            PreventSleep(false);
        }
        _lastLog = result.LogPath;
        _lastDest = dest;
        ShowDone(result, plan);
    }

    private void OnProgress(CopyProgress p)
    {
        if (p.Phase == "Vérification") { WorkTitle.Text = "Vérification des fichiers envoyés…"; CancelBtn.IsEnabled = false; }
        double frac = p.BytesTotal > 0 ? (double)p.BytesDone / p.BytesTotal : (p.FilesTotal > 0 ? (double)p.FilesDone / p.FilesTotal : 1);
        Bar.Value = Math.Round(frac * 1000);
        PercentText.Text = $"{Math.Floor(frac * 100)} %";
        CountText.Text = $"{p.FilesDone.ToString("N0", System.Globalization.CultureInfo.GetCultureInfo("fr-FR"))} sur {Format.Files(p.FilesTotal)}  ·  {Format.Size(p.BytesDone)} sur {Format.Size(p.BytesTotal)}";
        SpeedText.Text = Format.Speed(p.BytesPerSecond);
        RemainingText.Text = p.Remaining is { } r ? "environ " + Format.Duration(RoundUp(r)) : "calcul…";
        if (p.CurrentFile != null) CurrentText.Text = p.CurrentFile;
        TaskbarProgress(frac);
    }

    private static TimeSpan RoundUp(TimeSpan t) => t.TotalSeconds < 60 ? TimeSpan.FromSeconds(Math.Ceiling(t.TotalSeconds / 5) * 5)
        : TimeSpan.FromMinutes(Math.Ceiling(t.TotalMinutes));

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        if (_cts == null || _sending == null) return;
        int a = Dialogs.Ask(this, Dialogs.Kind.Warning, "Arrêter l'envoi ?",
            "Les fichiers déjà arrivés restent sur le NAS. Le fichier en cours de copie est retiré pour ne pas laisser de fichier abîmé.\n\nVous pourrez relancer l'envoi plus tard : ce qui est déjà arrivé ne sera pas renvoyé.",
            ["Continuer l'envoi", "Arrêter"]);
        if (a == 1)
        {
            CancelBtn.IsEnabled = false;
            WorkTitle.Text = "Arrêt en cours…";
            _cts.Cancel();
        }
    }

    private async void OnClosing(object? sender, CancelEventArgs e)
    {
        if (_sending == null) return;
        e.Cancel = true;
        int a = Dialogs.Ask(this, Dialogs.Kind.Warning, "Un envoi est en cours",
            "Si vous fermez maintenant, l'envoi s'arrête. Ce qui est déjà arrivé reste sur le NAS.", ["Continuer l'envoi", "Arrêter et fermer"]);
        if (a != 1) return;
        _cts?.Cancel();
        var running = _sending;
        if (running != null) { try { await running; } catch { /* rien */ } }
        Closing -= OnClosing;
        Close();
    }

    // ———————————————————— Résumé ————————————————————

    private void ShowDone(CopyResult r, CopyPlan plan)
    {
        TaskbarProgress(null);
        var lines = new List<DoneLine>();
        int sent = r.Copied.Count + r.CopiedRenamed.Count;
        if (r.Copied.Count > 0)
            lines.Add(DoneLine.Good($"{Format.Files(r.Copied.Count)} envoyé{(r.Copied.Count > 1 ? "s" : "")}", $"{Format.Size(r.BytesCopied)} en {Format.Duration(r.Duration)}"));
        if (r.CopiedRenamed.Count > 0)
            lines.Add(DoneLine.Info($"{Format.Files(r.CopiedRenamed.Count)} envoyé{(r.CopiedRenamed.Count > 1 ? "s" : "")} sous un nouveau nom",
                "Un fichier différent du même nom était déjà sur le NAS : les deux sont gardés, rien n'a été remplacé."));
        if (r.SkippedIdentical.Count > 0)
            lines.Add(DoneLine.Neutral($"{Format.Files(r.SkippedIdentical.Count)} déjà sur le NAS", "Identiques : ils n'ont pas été renvoyés."));
        if (r.SkippedConflicts.Count > 0)
            lines.Add(DoneLine.Warn($"{Format.Files(r.SkippedConflicts.Count)} pas envoyé{(r.SkippedConflicts.Count > 1 ? "s" : "")}, à votre demande",
                "Un fichier différent du même nom est déjà sur le NAS ; il n'a pas été touché."));
        if (r.FatalError != null)
            lines.Add(DoneLine.Bad(r.FatalError, "Vérifiez le NAS et le réseau, puis cliquez sur « Réessayer ce qui manque »."));
        if (r.Failed.Count > 0)
        {
            var reasons = r.Failed.GroupBy(f => f.Reason).OrderByDescending(g => g.Count()).Take(3)
                .Select(g => $"{g.Key} ({g.Count()})");
            lines.Add(DoneLine.Bad($"{Format.Files(r.Failed.Count)} n'ont pas pu être envoyés", "Raison : " + string.Join(" ; ", reasons)));
        }
        if (r.NotSent.Count > 0)
            lines.Add(DoneLine.Warn($"{Format.Files(r.NotSent.Count)} pas encore envoyé{(r.NotSent.Count > 1 ? "s" : "")}",
                "L'envoi a été arrêté avant eux. Cliquez sur « Réessayer ce qui manque » pour les envoyer."));
        foreach (var p in r.SourceProblems) lines.Add(DoneLine.Bad(p, null));
        foreach (var p in plan.RenamedFolders) lines.Add(DoneLine.Info(p, null));
        if (lines.Count == 0) lines.Add(DoneLine.Neutral("Il n'y avait rien à envoyer.", null));
        DoneLines.ItemsSource = lines;

        var details = new List<string>();
        foreach (var f in r.Failed) details.Add($"ERREUR      {f.Entry.Display}  —  {f.Reason}");
        foreach (var e in r.NotSent) details.Add($"NON ENVOYÉ  {e.Display}");
        foreach (var e in r.SkippedConflicts) details.Add($"GARDÉ TEL QUEL SUR LE NAS  {e.Display}  —  {e.ConflictReason}");
        foreach (var e in r.CopiedRenamed) details.Add($"NOUVEAU NOM {e.Display}  →  {Path.GetFileName(e.RenamedTo)}");
        ProblemsBox.Text = string.Join(Environment.NewLine, details);
        ProblemsExpander.Visibility = details.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        ProblemsExpander.IsExpanded = r.Failed.Count > 0 && r.Failed.Count <= 10;

        bool problems = r.Failed.Count > 0 || r.FatalError != null || r.SourceProblems.Count > 0;
        RetryBtn.Visibility = r.Failed.Count > 0 || r.NotSent.Count > 0 || r.FatalError != null ? Visibility.Visible : Visibility.Collapsed;
        if (r.Cancelled && !problems)
            SetBadge("\uE769", "Warn", "WarnSoft", "Envoi arrêté", $"{Format.Files(sent)} arrivé{(sent > 1 ? "s" : "")} sur le NAS avant l'arrêt.");
        else if (problems)
            SetBadge("\uE7BA", "Bad", "BadSoft", "Envoi terminé, mais il y a des problèmes", "Les fichiers ci-dessous en rouge ne sont pas sur le NAS.");
        else if (sent == 0)
            SetBadge("\uE73E", "Good", "GoodSoft", "Tout était déjà sur le NAS", "Aucun fichier n'avait besoin d'être envoyé.");
        else
            SetBadge("\uE73E", "Good", "GoodSoft", "Tout est bien arrivé !", $"Les fichiers sont vérifiés et rangés dans « {FriendlyPath(_lastDest ?? "")} ».");
        ShowPage(DonePage);
        if (!IsActive) FlashWindow();
    }

    private void SetBadge(string glyph, string brush, string soft, string title, string sub)
    {
        DoneIcon.Text = glyph;
        DoneIcon.Foreground = (Brush)FindResource(brush);
        DoneBadge.Background = (Brush)FindResource(soft);
        DoneTitle.Text = title;
        DoneSub.Text = sub;
    }

    private void NewSend_Click(object sender, RoutedEventArgs e)
    {
        _sources.Clear();
        ShowPage(ChoosePage);
        if (_currentPath != null) _ = NavigateAsync(_currentPath);
    }

    private async void RetrySend_Click(object sender, RoutedEventArgs e)
    {
        ShowPage(ChoosePage);
        if (_lastDest != null && _currentPath != _lastDest) await NavigateAsync(_lastDest);
        await SendAsync();
    }

    private void OpenDest_Click(object sender, RoutedEventArgs e) => OpenShell(_lastDest);
    private void OpenLog_Click(object sender, RoutedEventArgs e) => OpenShell(_lastLog);
    private void OpenLogs_Click(object sender, RoutedEventArgs e) => OpenShell(AppFiles.LogDir);

    private void OpenShell(string? path)
    {
        if (string.IsNullOrEmpty(path)) return;
        try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); }
        catch (Exception ex) { Dialogs.Error(this, "Impossible d'ouvrir", ex.Message); }
    }

    // ———————————————————— Divers ————————————————————

    private void ShowPage(FrameworkElement page)
    {
        ChoosePage.Visibility = page == ChoosePage ? Visibility.Visible : Visibility.Collapsed;
        WorkPage.Visibility = page == WorkPage ? Visibility.Visible : Visibility.Collapsed;
        DonePage.Visibility = page == DonePage ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ShowBusy(string text)
    {
        BusyText.Text = text;
        BusyOverlay.Visibility = Visibility.Visible;
    }

    private void HideBusy() => BusyOverlay.Visibility = Visibility.Collapsed;

    private void TaskbarProgress(double? frac)
    {
        TaskbarItemInfo ??= new System.Windows.Shell.TaskbarItemInfo();
        TaskbarItemInfo.ProgressState = frac == null ? System.Windows.Shell.TaskbarItemProgressState.None : System.Windows.Shell.TaskbarItemProgressState.Normal;
        TaskbarItemInfo.ProgressValue = frac ?? 0;
    }

    private void FlashWindow()
    {
        var info = new FLASHWINFO { cbSize = (uint)Marshal.SizeOf<FLASHWINFO>(), hwnd = new WindowInteropHelper(this).Handle, dwFlags = 3 | 12, uCount = 5 };
        FlashWindowEx(ref info);
    }

    /// <summary>Empêche la mise en veille de l'ordinateur pendant l'envoi.</summary>
    private static void PreventSleep(bool on) => SetThreadExecutionState(on ? 0x80000001u : 0x80000000u);

    [DllImport("kernel32.dll")]
    private static extern uint SetThreadExecutionState(uint flags);

    [StructLayout(LayoutKind.Sequential)]
    private struct FLASHWINFO { public uint cbSize; public IntPtr hwnd; public uint dwFlags; public uint uCount; public uint dwTimeout; }

    [DllImport("user32.dll")]
    private static extern bool FlashWindowEx(ref FLASHWINFO info);
}

// ———————————————————— Petits modèles d'affichage ————————————————————

public sealed record FolderItem(string Name, string Path);

public sealed record Crumb(string Name, string Path, bool HasSeparator)
{
    public Visibility SepVisibility => HasSeparator ? Visibility.Visible : Visibility.Collapsed;
}

public sealed class DoneLine
{
    public required string Glyph { get; init; }
    public required Brush Brush { get; init; }
    public required Brush Soft { get; init; }
    public required string Text { get; init; }
    public string? Detail { get; init; }
    public Visibility DetailVisibility => string.IsNullOrEmpty(Detail) ? Visibility.Collapsed : Visibility.Visible;

    private static Brush R(string key) => (Brush)Application.Current.FindResource(key);
    public static DoneLine Good(string t, string? d) => new() { Glyph = "\uE73E", Brush = R("Good"), Soft = R("GoodSoft"), Text = t, Detail = d };
    public static DoneLine Info(string t, string? d) => new() { Glyph = "\uE8C8", Brush = R("Accent"), Soft = R("AccentSoft"), Text = t, Detail = d };
    public static DoneLine Neutral(string t, string? d) => new() { Glyph = "\uE8FB", Brush = R("Muted"), Soft = new SolidColorBrush(Color.FromRgb(0xF3, 0xF5, 0xF9)), Text = t, Detail = d };
    public static DoneLine Warn(string t, string? d) => new() { Glyph = "\uE7BA", Brush = R("Warn"), Soft = R("WarnSoft"), Text = t, Detail = d };
    public static DoneLine Bad(string t, string? d) => new() { Glyph = "\uEA39", Brush = R("Bad"), Soft = R("BadSoft"), Text = t, Detail = d };
}

public sealed class SourceItem : INotifyPropertyChanged
{
    public SourceItem(string path, bool isFolder)
    {
        Path = path;
        IsFolder = isFolder;
        Name = isFolder ? PathUtil.FolderDisplayName(path) : System.IO.Path.GetFileName(path);
        Detail = isFolder ? "Dossier · calcul…" : "";
        if (!isFolder)
        {
            try { Bytes = new FileInfo(path).Length; } catch { /* rien */ }
            FileCount = 1;
            Computed = true;
            Detail = $"{Format.Size(Bytes)} · {System.IO.Path.GetDirectoryName(path)}";
        }
    }

    public string Path { get; }
    public bool IsFolder { get; }
    public string Name { get; }
    public string Glyph => IsFolder ? "\uE8B7" : "\uE8A5";
    public Brush GlyphBrush => IsFolder ? new SolidColorBrush(Color.FromRgb(0xE0, 0xA5, 0x26)) : (Brush)Application.Current.FindResource("Accent");
    public int FileCount { get; private set; }
    public long Bytes { get; private set; }
    public bool Computed { get; private set; }

    private string _detail = "";
    public string Detail
    {
        get => _detail;
        private set { _detail = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Detail))); }
    }

    public async Task ComputeAsync()
    {
        if (!IsFolder) return;
        var (n, b) = await Task.Run(() =>
        {
            int count = 0;
            long bytes = 0;
            var opts = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = 0 };
            try
            {
                foreach (var f in new DirectoryInfo(Path).EnumerateFiles("*", opts))
                {
                    if (Planner.IsExcluded(f.Name)) continue;
                    count++;
                    bytes += f.Length;
                }
            }
            catch { /* rien */ }
            return (count, bytes);
        });
        FileCount = n;
        Bytes = b;
        Computed = true;
        Detail = $"Dossier · {Format.Files(n)} · {Format.Size(b)}";
        (Application.Current.MainWindow as MainWindow)?.RefreshTotals();
    }

    public event PropertyChangedEventHandler? PropertyChanged;
}
