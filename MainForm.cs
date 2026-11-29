using System.Diagnostics;
using System.IO.Compression;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace EliteModManager;

internal sealed class MainForm : Form
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true, PropertyNameCaseInsensitive = true };
    private static readonly HttpClient Http = CreateHttpClient();
    private readonly string _root = AppContext.BaseDirectory;
    private readonly string _catalogPath;
    private readonly string _statePath;
    private readonly string _logPath;
    private readonly BindingSource _catalogBinding = new();
    private readonly BindingSource _installBinding = new();
    private readonly DataGridView _catalogGrid = new();
    private readonly DataGridView _installGrid = new();
    private readonly TextBox _gamePath = new();
    private readonly TextBox _log = new();
    private readonly Label _status = new();
    private readonly Button _checkButton = new();
    private readonly Button _installButton = new();
    private List<ModEntry> _catalog = [];
    private List<InstalledMod> _installed = [];
    private readonly System.Windows.Forms.Timer _updateTimer = new() { Interval = 60 * 60 * 1000 };

    public MainForm()
    {
        _catalogPath = Path.Combine(_root, "catalog.json");
        _statePath = Path.Combine(_root, "state", "installed.json");
        _logPath = Path.Combine(_root, "logs", "manager.log");
        Text = "Elite Mod Manager";
        MinimumSize = new Size(1000, 650);
        Size = new Size(1180, 780);
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Color.FromArgb(18, 23, 31);
        ForeColor = Color.FromArgb(230, 235, 242);
        Font = new Font("Segoe UI", 9.5f);

        LoadLocalData();
        BuildUi();
        RefreshTables();
        _updateTimer.Tick += async (_, _) => await CheckUpdatesAsync(quiet: true);
        _updateTimer.Start();
        Shown += async (_, _) => await CheckUpdatesAsync(quiet: true);
    }

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("EliteModManager", "0.1"));
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        return client;
    }

    private void BuildUi()
    {
        var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4, Padding = new Padding(18) };
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 74));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 54));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 67));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 33));
        Controls.Add(root);

        var header = new Panel { Dock = DockStyle.Fill };
        var title = new Label { Text = "ELITE MOD MANAGER", Font = new Font("Segoe UI", 18, FontStyle.Bold), AutoSize = true, Location = new Point(0, 2) };
        var subtitle = new Label { Text = "Curated GitHub catalog · update checks · managed deployments", ForeColor = Color.FromArgb(160, 174, 192), AutoSize = true, Location = new Point(2, 40) };
        header.Controls.Add(title);
        header.Controls.Add(subtitle);
        root.Controls.Add(header, 0, 0);

        var settings = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 4, RowCount = 1 };
        settings.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 122));
        settings.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        settings.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 130));
        settings.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 138));
        settings.Controls.Add(MakeLabel("Game folder"), 0, 0);
        _gamePath.Dock = DockStyle.Fill;
        _gamePath.ReadOnly = true;
        _gamePath.BackColor = Color.FromArgb(12, 16, 22);
        _gamePath.ForeColor = Color.FromArgb(230, 235, 242);
        settings.Controls.Add(_gamePath, 1, 0);
        settings.Controls.Add(MakeButton("Choose folder…", ChooseGameFolder), 2, 0);
        _status.Text = "Select the folder containing EliteDangerous64.exe";
        _status.ForeColor = Color.FromArgb(184, 196, 211);
        _status.TextAlign = ContentAlignment.MiddleRight;
        _status.Dock = DockStyle.Fill;
        _status.AutoEllipsis = true;
        _status.Text = "Choose game folder";
        settings.Controls.Add(_status, 3, 0);
        root.Controls.Add(settings, 0, 1);

        var tabs = new TabControl { Dock = DockStyle.Fill };
        var catalogTab = new TabPage("Mod catalog") { BackColor = BackColor, ForeColor = ForeColor };
        var deployedTab = new TabPage("Installed mods") { BackColor = BackColor, ForeColor = ForeColor };
        ConfigureGrid(_catalogGrid);
        _catalogGrid.DataSource = _catalogBinding;
        _catalogGrid.Columns.Add(TextColumn("Name", "Name", 160));
        _catalogGrid.Columns.Add(TextColumn("Repository", "GitHub repository", 230));
        _catalogGrid.Columns.Add(TextColumn("Target", "Install folder", 150));
        _catalogGrid.Columns.Add(TextColumn("LoadOrder", "Order", 58));
        _catalogGrid.Columns.Add(TextColumn("LatestVersion", "Latest", 105));
        _catalogGrid.Columns.Add(TextColumn("InstalledVersion", "Installed", 105));
        _catalogGrid.Columns.Add(TextColumn("UpdateState", "Update", 100));
        catalogTab.Controls.Add(_catalogGrid);
        var catalogButtons = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 48, Padding = new Padding(0, 6, 0, 0), WrapContents = false };
        catalogButtons.Controls.Add(MakeButton("Register GitHub mod…", AddMod));
        _checkButton.Text = "Check updates";
        _checkButton.AutoSize = true;
        StyleButton(_checkButton);
        _checkButton.Click += async (_, _) => await CheckUpdatesAsync(quiet: false);
        catalogButtons.Controls.Add(_checkButton);
        catalogButtons.Controls.Add(MakeButton("Edit catalog JSON", OpenCatalogFile));
        catalogButtons.Controls.Add(MakeButton("Remove from catalog", RemoveMod));
        catalogTab.Controls.Add(catalogButtons);
        tabs.TabPages.Add(catalogTab);

        ConfigureGrid(_installGrid);
        _installGrid.DataSource = _installBinding;
        _installGrid.Columns.Add(TextColumn("Name", "Mod", 175));
        _installGrid.Columns.Add(TextColumn("Version", "Installed version", 120));
        _installGrid.Columns.Add(TextColumn("LoadOrder", "Load order", 90));
        _installGrid.Columns.Add(TextColumn("InstalledAt", "Installed", 160));
        _installGrid.Columns.Add(TextColumn("Compatibility", "Compatibility notes", 400));
        deployedTab.Controls.Add(_installGrid);
        var installButtons = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 48, Padding = new Padding(0, 6, 0, 0), WrapContents = false };
        _installButton.Text = "Install / update selected…";
        _installButton.AutoSize = true;
        StyleButton(_installButton);
        _installButton.Click += async (_, _) => await InstallSelectedAsync();
        installButtons.Controls.Add(_installButton);
        installButtons.Controls.Add(MakeButton("Uninstall selected…", UninstallSelected));
        installButtons.Controls.Add(MakeButton("Open install folder", OpenGameFolder));
        deployedTab.Controls.Add(installButtons);
        tabs.TabPages.Add(deployedTab);
        root.Controls.Add(tabs, 0, 2);

        var diagnostics = new GroupBox { Text = "Diagnostics and activity", Dock = DockStyle.Fill, ForeColor = ForeColor, Padding = new Padding(10) };
        _log.Multiline = true;
        _log.ReadOnly = true;
        _log.ScrollBars = ScrollBars.Vertical;
        _log.Dock = DockStyle.Fill;
        _log.BackColor = Color.FromArgb(12, 16, 22);
        _log.ForeColor = Color.FromArgb(188, 204, 221);
        _log.Font = new Font("Consolas", 9f);
        diagnostics.Controls.Add(_log);
        root.Controls.Add(diagnostics, 0, 3);
        foreach (var entry in ReadLogTail()) _log.AppendText(entry + Environment.NewLine);
    }

    private void LoadLocalData()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_statePath)!);
        Directory.CreateDirectory(Path.GetDirectoryName(_logPath)!);
        if (!File.Exists(_catalogPath)) SaveJson(_catalogPath, _catalog);
        _catalog = ReadJson<List<ModEntry>>(_catalogPath) ?? [];
        _installed = ReadJson<List<InstalledMod>>(_statePath) ?? [];
    }

    private void RefreshTables()
    {
        var rows = _catalog.Select(m => new CatalogRow
        {
            Id = m.Id,
            Name = m.Name,
            Repository = m.Repository,
            Target = m.TargetDirectory,
            LoadOrder = m.LoadOrder,
            LatestVersion = m.LatestVersion ?? "—",
            InstalledVersion = _installed.FirstOrDefault(i => i.Id == m.Id)?.Version ?? "—",
            UpdateState = m.UpdateAvailable ? "Update available" : (m.CheckedAt is null ? "Not checked" : "Up to date")
        }).OrderBy(x => x.LoadOrder).ThenBy(x => x.Name).ToList();
        _catalogBinding.DataSource = rows;
        _installBinding.DataSource = _installed.OrderBy(x => x.LoadOrder).Select(i => new InstalledRow
        {
            Id = i.Id,
            Name = i.Name,
            Version = i.Version,
            LoadOrder = i.LoadOrder,
            InstalledAt = i.InstalledAt.ToLocalTime().ToString("g"),
            Compatibility = string.IsNullOrWhiteSpace(i.CompatibilityNotes) ? "No compatibility notes registered" : i.CompatibilityNotes
        }).ToList();
        _gamePath.Text = Properties.GameDirectory ?? "";
    }

    private async Task CheckUpdatesAsync(bool quiet)
    {
        if (_catalog.Count == 0)
        {
            if (!quiet) MessageBox.Show(this, "Add a GitHub mod repository to start the catalog.", "No mods registered", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        SetBusy(true, "Checking GitHub releases…");
        var available = 0;
        foreach (var mod in _catalog)
        {
            try
            {
                var (owner, repo) = ParseRepository(mod.Repository);
                using var response = await Http.GetAsync($"https://api.github.com/repos/{Uri.EscapeDataString(owner)}/{Uri.EscapeDataString(repo)}/releases/latest");
                if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
                {
                    mod.LastError = "No GitHub release found";
                    Log($"{mod.Name}: no GitHub release found; use the catalog manifest to register a specific release or asset.");
                    continue;
                }
                response.EnsureSuccessStatusCode();
                using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
                var release = document.RootElement;
                mod.LatestVersion = release.GetProperty("tag_name").GetString() ?? release.GetProperty("name").GetString() ?? "unknown";
                mod.LatestReleaseUrl = release.GetProperty("html_url").GetString();
                mod.LatestAssetUrl = SelectAsset(release, mod.AssetName);
                mod.CheckedAt = DateTimeOffset.UtcNow;
                mod.LastError = mod.LatestAssetUrl is null ? "Latest release has no matching ZIP asset" : null;
                mod.UpdateAvailable = mod.LatestAssetUrl is not null && !string.Equals(_installed.FirstOrDefault(i => i.Id == mod.Id)?.Version, mod.LatestVersion, StringComparison.OrdinalIgnoreCase);
                if (mod.UpdateAvailable) available++;
                Log($"{mod.Name}: latest {mod.LatestVersion}; {(mod.UpdateAvailable ? "update available" : "current")}{(mod.LastError is null ? "" : $" ({mod.LastError})")}.");
            }
            catch (Exception ex)
            {
                mod.LastError = ex.Message;
                Log($"Update check failed for {mod.Name}: {ex.Message}");
            }
        }
        SaveCatalog();
        RefreshTables();
        SetBusy(false, available > 0 ? $"{available} update(s) ready for confirmation" : "Update check complete");
        if (!quiet) MessageBox.Show(this, available > 0 ? $"Found {available} update(s). Review the release and confirm each installation." : "No updates found.", "Update check", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    private async Task InstallSelectedAsync()
    {
        var row = _catalogGrid.CurrentRow?.DataBoundItem as CatalogRow;
        var mod = row is null ? null : _catalog.FirstOrDefault(m => m.Id == row.Id);
        if (mod is null) { MessageBox.Show(this, "Select a mod from the catalog first."); return; }
        if (!ValidateGameDirectory(out var gameRoot)) return;
        if (mod.LatestAssetUrl is null || mod.LatestVersion is null)
        {
            await CheckUpdatesAsync(quiet: true);
            mod = _catalog.FirstOrDefault(m => m.Id == row!.Id);
        }
        if (mod?.LatestAssetUrl is null || mod.LatestVersion is null)
        {
            MessageBox.Show(this, mod?.LastError ?? "No downloadable ZIP asset is registered for this mod.", "Cannot install", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        var installed = _installed.FirstOrDefault(x => x.Id == mod.Id);
        var answer = MessageBox.Show(this, $"Download {mod.Name} {mod.LatestVersion} from GitHub and copy its ZIP contents to:\n{Path.Combine(gameRoot, mod.TargetDirectory)}\n\nExisting files will be backed up in this project folder. The game must be closed. Packages that overwrite files owned by another registered mod are blocked; a developer-provided combined package or adapter is needed to share loader files.\n\nContinue?", "Confirm mod deployment", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
        if (answer != DialogResult.Yes) return;
        if (Process.GetProcessesByName("EliteDangerous64").Any())
        {
            MessageBox.Show(this, "Close Elite Dangerous before installing or updating mods.", "Game is running", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        SetBusy(true, $"Downloading {mod.Name}…");
        var staging = Path.Combine(_root, "work", Guid.NewGuid().ToString("N"));
        var backupRoot = Path.Combine(_root, "backups", mod.Id);
        var newFiles = new List<string>();
        var rollbackCopies = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        try
        {
            Directory.CreateDirectory(staging);
            Directory.CreateDirectory(backupRoot);
            using var response = await Http.GetAsync(mod.LatestAssetUrl, HttpCompletionOption.ResponseHeadersRead);
            response.EnsureSuccessStatusCode();
            await using (var output = File.Create(Path.Combine(staging, "package.zip"))) await response.Content.CopyToAsync(output);
            var extracted = Path.Combine(staging, "extract");
            Directory.CreateDirectory(extracted);
            ExtractZipSafely(Path.Combine(staging, "package.zip"), extracted);
            var oldState = installed?.Files ?? [];
            var packageFiles = Directory.EnumerateFiles(extracted, "*", SearchOption.AllDirectories)
                .Select(source => (Source: source, Relative: Path.Combine(mod.TargetDirectory, Path.GetRelativePath(extracted, source))))
                .ToList();
            var ownedByOther = _installed.Where(x => x.Id != mod.Id)
                .SelectMany(x => x.Files.Select(f => (Mod: x.Name, File: f.RelativePath)))
                .Join(packageFiles, other => other.File, incoming => incoming.Relative, (other, incoming) => other.Mod, StringComparer.OrdinalIgnoreCase)
                .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (ownedByOther.Count > 0)
                throw new InvalidOperationException("This package would replace files installed by " + string.Join(", ", ownedByOther) + ". Deployment stopped. Ask the developers for a supported combined package or loader chain first.");

            void CaptureForRollback(string destination)
            {
                if (rollbackCopies.ContainsKey(destination)) return;
                if (!File.Exists(destination)) { rollbackCopies[destination] = null; return; }
                var rollbackPath = Path.Combine(staging, "rollback", rollbackCopies.Count.ToString("D5") + ".bak");
                Directory.CreateDirectory(Path.GetDirectoryName(rollbackPath)!);
                File.Copy(destination, rollbackPath);
                rollbackCopies[destination] = rollbackPath;
            }
            foreach (var oldFile in oldState)
            {
                var oldDestination = SafeCombine(gameRoot, oldFile.RelativePath);
                CaptureForRollback(oldDestination);
                if (File.Exists(oldDestination)) File.Delete(oldDestination);
                if (oldFile.BackupPath is not null && File.Exists(oldFile.BackupPath))
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(oldDestination)!);
                    File.Copy(oldFile.BackupPath, oldDestination, overwrite: true);
                }
            }
            var newStateFiles = new List<InstalledFile>();
            foreach (var (source, targetRelative) in packageFiles)
            {
                var destination = SafeCombine(gameRoot, targetRelative);
                CaptureForRollback(destination);
                var backup = Path.Combine(backupRoot, Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(targetRelative))) + ".bak");
                if (File.Exists(destination) && !File.Exists(backup)) File.Copy(destination, backup);
                Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                File.Copy(source, destination, overwrite: true);
                newFiles.Add(destination);
                newStateFiles.Add(new InstalledFile { RelativePath = targetRelative, BackupPath = File.Exists(backup) ? backup : null });
            }
            _installed.RemoveAll(x => x.Id == mod.Id);
            _installed.Add(new InstalledMod { Id = mod.Id, Name = mod.Name, Version = mod.LatestVersion, LoadOrder = mod.LoadOrder, InstalledAt = DateTimeOffset.UtcNow, CompatibilityNotes = mod.CompatibilityNotes, Files = newStateFiles });
            mod.UpdateAvailable = false;
            SaveInstalled();
            SaveCatalog();
            Log($"Installed {mod.Name} {mod.LatestVersion}: {newFiles.Count} file(s) deployed.");
            RefreshTables();
            SetBusy(false, $"Installed {mod.Name} {mod.LatestVersion}");
        }
        catch (Exception ex)
        {
            foreach (var (destination, backupPath) in rollbackCopies)
            {
                try
                {
                    if (backupPath is null) { if (File.Exists(destination)) File.Delete(destination); }
                    else { Directory.CreateDirectory(Path.GetDirectoryName(destination)!); File.Copy(backupPath, destination, overwrite: true); }
                }
                catch (Exception rollbackError) { Log($"Rollback failed for {destination}: {rollbackError.Message}"); }
            }
            Log($"Install failed for {mod.Name}: {ex}");
            SetBusy(false, "Install failed; see diagnostics");
            MessageBox.Show(this, $"The installation did not complete. Review diagnostics.\n\n{ex.Message}", "Install failed", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            try { if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true); } catch { }
        }
    }

    private void UninstallSelected()
    {
        var row = _installGrid.CurrentRow?.DataBoundItem as InstalledRow;
        var item = row is null ? null : _installed.FirstOrDefault(i => i.Id == row.Id);
        if (item is null) { MessageBox.Show(this, "Select an installed mod first."); return; }
        if (!ValidateGameDirectory(out var gameRoot)) return;
        if (Process.GetProcessesByName("EliteDangerous64").Any()) { MessageBox.Show(this, "Close Elite Dangerous before uninstalling mods."); return; }
        if (MessageBox.Show(this, $"Remove {item.Name} {item.Version} and restore any files that were there before installation?", "Confirm uninstall", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
        try
        {
            foreach (var file in item.Files)
            {
                var destination = SafeCombine(gameRoot, file.RelativePath);
                if (File.Exists(destination)) File.Delete(destination);
                if (file.BackupPath is not null && File.Exists(file.BackupPath))
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                    File.Copy(file.BackupPath, destination, overwrite: true);
                }
            }
            _installed.Remove(item);
            SaveInstalled();
            RefreshTables();
            Log($"Uninstalled {item.Name}; restored backups where available.");
        }
        catch (Exception ex) { Log($"Uninstall failed for {item.Name}: {ex}"); MessageBox.Show(this, ex.Message, "Uninstall failed"); }
    }

    private static string? SelectAsset(JsonElement release, string? assetName)
    {
        if (!release.TryGetProperty("assets", out var assets)) return null;
        var candidates = assets.EnumerateArray().Where(a => a.TryGetProperty("name", out var name) && name.GetString()?.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) == true);
        if (!string.IsNullOrWhiteSpace(assetName)) candidates = candidates.Where(a => string.Equals(a.GetProperty("name").GetString(), assetName, StringComparison.OrdinalIgnoreCase));
        return candidates.Select(a => a.GetProperty("browser_download_url").GetString()).FirstOrDefault();
    }

    private static (string Owner, string Repo) ParseRepository(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || !uri.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("Repository must be a public github.com owner/repository URL.");
        var parts = uri.AbsolutePath.Trim('/').Split('/');
        if (parts.Length < 2) throw new InvalidOperationException("GitHub URL must include owner and repository.");
        return (parts[0], parts[1].EndsWith(".git", StringComparison.OrdinalIgnoreCase) ? parts[1][..^4] : parts[1]);
    }

    private static void ExtractZipSafely(string zipPath, string destination)
    {
        var basePath = Path.GetFullPath(destination) + Path.DirectorySeparatorChar;
        using var archive = ZipFile.OpenRead(zipPath);
        foreach (var entry in archive.Entries)
        {
            if (string.IsNullOrEmpty(entry.Name)) continue;
            var target = Path.GetFullPath(Path.Combine(destination, entry.FullName));
            if (!target.StartsWith(basePath, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("The ZIP contains a path outside its extraction folder.");
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            entry.ExtractToFile(target, overwrite: true);
        }
    }

    private static string SafeCombine(string root, string relative)
    {
        if (Path.IsPathRooted(relative)) throw new InvalidOperationException("Manifest paths must be relative.");
        var fullRoot = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var full = Path.GetFullPath(Path.Combine(root, relative));
        if (!full.StartsWith(fullRoot, StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("A manifest path points outside the game folder.");
        return full;
    }

    private void AddMod()
    {
        using var dialog = new RegisterModDialog();
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        if (string.IsNullOrWhiteSpace(dialog.ModName) || string.IsNullOrWhiteSpace(dialog.Repository) || string.IsNullOrWhiteSpace(dialog.TargetDirectory))
        { MessageBox.Show(this, "Display name, GitHub repository, and install folder are required.", "Missing details"); return; }
        try { _ = ParseRepository(dialog.Repository); }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "Invalid GitHub URL"); return; }
        var id = Guid.NewGuid().ToString("N");
        _catalog.Add(new ModEntry { Id = id, Name = dialog.ModName.Trim(), Repository = dialog.Repository.Trim(), TargetDirectory = dialog.TargetDirectory.Trim().Replace('/', Path.DirectorySeparatorChar), AssetName = string.IsNullOrWhiteSpace(dialog.AssetName) ? null : dialog.AssetName.Trim(), LoadOrder = (int)dialog.LoadOrder, CompatibilityNotes = dialog.CompatibilityNotes.Trim() });
        SaveCatalog();
        RefreshTables();
        Log($"Registered {dialog.ModName} from {dialog.Repository}.");
    }

    private void RemoveMod()
    {
        var row = _catalogGrid.CurrentRow?.DataBoundItem as CatalogRow;
        if (row is null) { MessageBox.Show(this, "Select a catalog entry first."); return; }
        if (_installed.Any(x => x.Id == row.Id)) { MessageBox.Show(this, "Uninstall this mod before removing its catalog entry."); return; }
        if (MessageBox.Show(this, $"Remove {row.Name} from your local catalog?", "Remove catalog entry", MessageBoxButtons.YesNo) != DialogResult.Yes) return;
        _catalog.RemoveAll(m => m.Id == row.Id);
        SaveCatalog();
        RefreshTables();
        Log($"Removed {row.Name} from catalog.");
    }

    private void ChooseGameFolder()
    {
        using var dialog = new FolderBrowserDialog { Description = "Choose the game folder containing EliteDangerous64.exe", UseDescriptionForTitle = true };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        if (!File.Exists(Path.Combine(dialog.SelectedPath, "EliteDangerous64.exe"))) { MessageBox.Show(this, "That folder does not contain EliteDangerous64.exe."); return; }
        Properties.GameDirectory = dialog.SelectedPath;
        RefreshTables();
        Log($"Game folder set to {dialog.SelectedPath}.");
    }

    private bool ValidateGameDirectory(out string path)
    {
        path = Properties.GameDirectory ?? "";
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(Path.Combine(path, "EliteDangerous64.exe")))
        {
            MessageBox.Show(this, "Choose the Elite Dangerous game folder first.", "Game folder required", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return false;
        }
        return true;
    }

    private void OpenCatalogFile() => OpenPath(_catalogPath);
    private void OpenGameFolder() { if (ValidateGameDirectory(out var path)) OpenPath(path); }
    private void OpenPath(string path)
    {
        try { if (File.Exists(path)) Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); else if (Directory.Exists(path)) Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); }
        catch (Exception ex) { MessageBox.Show(this, ex.Message); }
    }

    private void SaveCatalog() => SaveJson(_catalogPath, _catalog);
    private void SaveInstalled() => SaveJson(_statePath, _installed);
    private static void SaveJson<T>(string path, T value)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, JsonSerializer.Serialize(value, JsonOptions));
    }
    private static T? ReadJson<T>(string path) => File.Exists(path) ? JsonSerializer.Deserialize<T>(File.ReadAllText(path), JsonOptions) : default;
    private static List<string> ReadLogTail() => File.Exists(Path.Combine(AppContext.BaseDirectory, "logs", "manager.log")) ? File.ReadAllLines(Path.Combine(AppContext.BaseDirectory, "logs", "manager.log")).TakeLast(300).ToList() : [];

    private void Log(string message)
    {
        var line = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {message}";
        try { Directory.CreateDirectory(Path.GetDirectoryName(_logPath)!); File.AppendAllText(_logPath, line + Environment.NewLine); } catch { }
        if (_log.IsHandleCreated) _log.AppendText(line + Environment.NewLine);
    }
    private void SetBusy(bool busy, string text)
    {
        _checkButton.Enabled = !busy;
        _installButton.Enabled = !busy;
        _status.Text = text;
        UseWaitCursor = busy;
        Application.DoEvents();
    }

    private static DataGridViewTextBoxColumn TextColumn(string property, string header, int width) => new() { DataPropertyName = property, HeaderText = header, Width = width, ReadOnly = true, SortMode = DataGridViewColumnSortMode.Automatic };
    private static Label MakeLabel(string text) => new() { Text = text, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, ForeColor = Color.FromArgb(192, 204, 220) };
    private Button MakeButton(string text, Action action)
    {
        var button = new Button { Text = text, AutoSize = true };
        StyleButton(button);
        button.Click += (_, _) => action();
        return button;
    }
    private static void StyleButton(Button button)
    {
        button.BackColor = Color.FromArgb(35, 46, 61);
        button.ForeColor = Color.FromArgb(235, 240, 246);
        button.FlatStyle = FlatStyle.Flat;
        button.FlatAppearance.BorderColor = Color.FromArgb(62, 78, 98);
        button.Padding = new Padding(10, 4, 10, 4);
        button.Margin = new Padding(0, 0, 8, 0);
        button.Cursor = Cursors.Hand;
    }
    private static void ConfigureGrid(DataGridView grid)
    {
        grid.Dock = DockStyle.Fill;
        grid.BackgroundColor = Color.FromArgb(18, 23, 31);
        grid.ForeColor = Color.FromArgb(222, 230, 238);
        grid.GridColor = Color.FromArgb(44, 55, 69);
        grid.EnableHeadersVisualStyles = false;
        grid.ColumnHeadersDefaultCellStyle.BackColor = Color.FromArgb(30, 39, 52);
        grid.ColumnHeadersDefaultCellStyle.ForeColor = Color.FromArgb(210, 222, 236);
        grid.DefaultCellStyle.BackColor = Color.FromArgb(22, 29, 39);
        grid.DefaultCellStyle.ForeColor = Color.FromArgb(222, 230, 238);
        grid.DefaultCellStyle.SelectionBackColor = Color.FromArgb(45, 79, 108);
        grid.DefaultCellStyle.SelectionForeColor = Color.White;
        grid.RowHeadersVisible = false;
        grid.AllowUserToAddRows = false;
        grid.AllowUserToDeleteRows = false;
        grid.ReadOnly = true;
        grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        grid.AutoGenerateColumns = false;
        grid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
    }

    private sealed class CatalogRow { public CatalogRow() { } public string Id { get; set; } = ""; public string Name { get; set; } = ""; public string Repository { get; set; } = ""; public string Target { get; set; } = ""; public int LoadOrder { get; set; } public string LatestVersion { get; set; } = ""; public string InstalledVersion { get; set; } = ""; public string UpdateState { get; set; } = ""; }
    private sealed class InstalledRow { public InstalledRow() { } public string Id { get; set; } = ""; public string Name { get; set; } = ""; public string Version { get; set; } = ""; public int LoadOrder { get; set; } public string InstalledAt { get; set; } = ""; public string Compatibility { get; set; } = ""; }
    private sealed class ModEntry { public ModEntry() { } public string Id { get; set; } = ""; public string Name { get; set; } = ""; public string Repository { get; set; } = ""; public string TargetDirectory { get; set; } = ""; public string? AssetName { get; set; } public int LoadOrder { get; set; } public string CompatibilityNotes { get; set; } = ""; public List<string> LoadAfter { get; set; } = []; public List<string> LoadBefore { get; set; } = []; public List<string> ConflictsWith { get; set; } = []; public string? LatestVersion { get; set; } public string? LatestReleaseUrl { get; set; } public string? LatestAssetUrl { get; set; } public DateTimeOffset? CheckedAt { get; set; } public string? LastError { get; set; } public bool UpdateAvailable { get; set; } }
    private sealed class InstalledMod { public InstalledMod() { } public string Id { get; set; } = ""; public string Name { get; set; } = ""; public string Version { get; set; } = ""; public int LoadOrder { get; set; } public DateTimeOffset InstalledAt { get; set; } public string CompatibilityNotes { get; set; } = ""; public List<InstalledFile> Files { get; set; } = []; }
    private sealed class InstalledFile { public InstalledFile() { } public string RelativePath { get; set; } = ""; public string? BackupPath { get; set; } }
    private sealed class Properties { private static readonly string FilePath = Path.Combine(AppContext.BaseDirectory, "settings.json"); public static string? GameDirectory { get { try { return ReadJson<Settings>(FilePath)?.GameDirectory; } catch { return null; } } set => SaveJson(FilePath, new Settings { GameDirectory = value }); } private sealed class Settings { public Settings() { } public string? GameDirectory { get; set; } } }
}

internal sealed class RegisterModDialog : Form
{
    private readonly TextBox _name = new();
    private readonly TextBox _repo = new();
    private readonly TextBox _target = new();
    private readonly TextBox _asset = new();
    private readonly NumericUpDown _order = new() { Minimum = -1000, Maximum = 1000, Value = 100 };
    private readonly TextBox _notes = new();
    public string ModName => _name.Text;
    public string Repository => _repo.Text;
    public string TargetDirectory => _target.Text;
    public string AssetName => _asset.Text;
    public decimal LoadOrder => _order.Value;
    public string CompatibilityNotes => _notes.Text;

    public RegisterModDialog()
    {
        Text = "Register a GitHub mod";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        MinimizeBox = false; MaximizeBox = false; ShowInTaskbar = false;
        ClientSize = new Size(560, 360);
        BackColor = Color.FromArgb(18, 23, 31); ForeColor = Color.FromArgb(230, 235, 242); Font = new Font("Segoe UI", 9.5f);
        var table = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(16), ColumnCount = 2, RowCount = 7 };
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 145)); table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        for (var i = 0; i < 6; i++) table.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
        table.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        AddField(table, 0, "Display name", _name);
        AddField(table, 1, "GitHub repository", _repo, "https://github.com/owner/repo");
        AddField(table, 2, "Install folder", _target, "relative to game root, e.g. . or EDHM-ini");
        AddField(table, 3, "ZIP asset name", _asset, "blank = first ZIP in latest release");
        table.Controls.Add(new Label { Text = "Load order", Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft }, 0, 4); _order.Dock = DockStyle.Left; table.Controls.Add(_order, 1, 4);
        AddField(table, 5, "Compatibility notes", _notes, "developer-provided load/chain requirements");
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft };
        var ok = new Button { Text = "Register", DialogResult = DialogResult.OK, AutoSize = true };
        var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, AutoSize = true };
        buttons.Controls.Add(ok); buttons.Controls.Add(cancel); table.Controls.Add(buttons, 1, 6);
        Controls.Add(table); AcceptButton = ok; CancelButton = cancel;
    }
    private static void AddField(TableLayoutPanel table, int row, string label, TextBox box, string placeholder = "")
    {
        table.Controls.Add(new Label { Text = label, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft }, 0, row);
        box.Dock = DockStyle.Fill; box.BackColor = Color.FromArgb(12, 16, 22); box.ForeColor = Color.FromArgb(230, 235, 242); box.PlaceholderText = placeholder;
        table.Controls.Add(box, 1, row);
    }
}
