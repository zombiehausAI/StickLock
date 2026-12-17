namespace StickLock.Services;

/// <summary>File and folder pickers backed by kdialog (KDE) or zenity (GTK), whichever is installed.</summary>
public class LinuxFileDialogService : IFileDialogService {
    private readonly IActivityLogService _logService;

    public LinuxFileDialogService(IActivityLogService logService) {
        _logService = logService;
    }

    public Task<string?> PickActionMapsXmlFileAsync(string? initialDirectory = null) =>
        OpenFileAsync("Select Star Citizen actionmaps.xml", "XML Files", "*.xml", initialDirectory);

    public Task<string?> PickStarCitizenFolderAsync(string? initialDirectory = null) =>
        PickFolderAsync("Select game directory", initialDirectory);

    public Task<string?> SaveActionMapsXmlFileAsync(string defaultFileName, string? initialDirectory = null) =>
        SaveFileAsync("Export Star Citizen Control Profile XML", defaultFileName, "XML Files", "*.xml", initialDirectory);

    public Task<string?> PickXmlFileToImportAsync(string? initialDirectory = null) =>
        OpenFileAsync("Select Star Citizen Control Profile XML to Import", "XML Files", "*.xml", initialDirectory);

    public Task<string?> SaveJsonConfigFileAsync(string defaultFileName, string? initialDirectory = null) =>
        SaveFileAsync("Export StickLock settings", defaultFileName, "JSON Files", "*.json", initialDirectory);

    public Task<string?> PickJsonConfigFileAsync(string? initialDirectory = null) =>
        OpenFileAsync("Import StickLock settings", "JSON Files", "*.json", initialDirectory);

    private enum Kind { Open, Save, Folder }

    private Task<string?> OpenFileAsync(string title, string filterName, string pattern, string? dir) =>
        RunDialogAsync(Kind.Open, title, null, filterName, pattern, dir);

    private Task<string?> SaveFileAsync(string title, string defaultName, string filterName, string pattern, string? dir) =>
        RunDialogAsync(Kind.Save, title, defaultName, filterName, pattern, dir);

    private Task<string?> PickFolderAsync(string title, string? dir) =>
        RunDialogAsync(Kind.Folder, title, null, null, null, dir);

    private async Task<string?> RunDialogAsync(Kind kind, string title, string? defaultName, string? filterName, string? pattern, string? dir) {
        var start = !string.IsNullOrWhiteSpace(dir) && Directory.Exists(dir)
            ? dir
            : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

        var kde = (Environment.GetEnvironmentVariable("XDG_CURRENT_DESKTOP") ?? string.Empty).Contains("KDE", StringComparison.OrdinalIgnoreCase);
        var tool = kde && LinuxTools.IsOnPath("kdialog") ? "kdialog"
                 : LinuxTools.IsOnPath("zenity") ? "zenity"
                 : LinuxTools.IsOnPath("kdialog") ? "kdialog"
                 : null;

        if (tool == null) {
            _logService.LogWarning("No file dialog available.", "Install 'zenity' or 'kdialog', or type the path into the field manually.");
            return null;
        }

        var args = new List<string>();
        if (tool == "kdialog") {
            args.Add("--title");
            args.Add(title);
            switch (kind) {
                case Kind.Folder:
                    args.Add("--getexistingdirectory");
                    args.Add(start);
                    break;
                case Kind.Open:
                    args.Add("--getopenfilename");
                    args.Add(start);
                    args.Add($"{pattern}|{filterName} ({pattern})");
                    break;
                default:
                    args.Add("--getsavefilename");
                    args.Add(Path.Combine(start, defaultName ?? string.Empty));
                    args.Add($"{pattern}|{filterName} ({pattern})");
                    break;
            }
        } else {
            args.Add("--file-selection");
            args.Add($"--title={title}");
            switch (kind) {
                case Kind.Folder:
                    args.Add("--directory");
                    args.Add($"--filename={start.TrimEnd('/')}/");
                    break;
                case Kind.Open:
                    args.Add($"--filename={start.TrimEnd('/')}/");
                    args.Add($"--file-filter={filterName} | {pattern}");
                    break;
                default:
                    args.Add("--save");
                    args.Add("--confirm-overwrite");
                    args.Add($"--filename={Path.Combine(start, defaultName ?? string.Empty)}");
                    args.Add($"--file-filter={filterName} | {pattern}");
                    break;
            }
        }

        try {
            var (code, output) = await LinuxTools.RunAsync(tool, args);
            return code == 0 && !string.IsNullOrWhiteSpace(output) ? output : null;
        } catch (Exception ex) {
            _logService.LogWarning($"File dialog failed: {ex.Message}");
            return null;
        }
    }
}
