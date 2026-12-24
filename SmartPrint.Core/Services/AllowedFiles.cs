using SmartPrint.Core.Resources;

namespace SmartPrint.Core.Services;

/// <summary>Local roots are configured by the user, never supplied by an external request.</summary>
public sealed class AllowedFiles
{
    private readonly string[] roots;
    private readonly HashSet<string> selectedFiles = new(StringComparer.OrdinalIgnoreCase);
    public AllowedFiles(IEnumerable<string> roots) => this.roots = roots.Select(Path.GetFullPath).ToArray();
    // Called only by the manual file picker/drop adapter; never exposed by the protocol.
    public void AuthorizeSelectedFile(string path) => selectedFiles.Add(Path.GetFullPath(path));

    public IReadOnlyList<string> Search(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length < 3 || name.Length > 200)
            throw new ArgumentException("Search requires 3 to 200 characters.");
        var result = new List<string>();
        var pending = new Queue<string>(roots);
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var inspected = 0;
        while (pending.Count > 0 && inspected < 10000 && result.Count < 100)
        {
            var directory = pending.Dequeue();
            if (!visited.Add(directory) || !Directory.Exists(directory)) continue;
            if ((File.GetAttributes(directory) & FileAttributes.ReparsePoint) != 0) continue;
            try
            {
                foreach (var entry in Directory.EnumerateFileSystemEntries(directory))
                {
                    if (++inspected > 10000 || result.Count == 100) break;
                    var attributes = File.GetAttributes(entry);
                    if ((attributes & FileAttributes.ReparsePoint) != 0) continue;
                    if ((attributes & FileAttributes.Directory) != 0) pending.Enqueue(entry);
                    else if (Path.GetFileName(entry).Contains(name, StringComparison.OrdinalIgnoreCase))
                    {
                        try { result.Add(Validate(entry)); } catch (UnauthorizedAccessException) { }
                    }
                }
            }
            catch (UnauthorizedAccessException) { }
        }
        return result;
    }

    public string Validate(string path)
    {
        // The user picked this exact file, wherever it lives: network share, NAS,
        // or a OneDrive placeholder (which is a reparse point).
        if (Path.IsPathFullyQualified(path) && selectedFiles.Contains(Path.GetFullPath(path)))
        {
            var selected = Path.GetFullPath(path);
            return File.Exists(selected) ? selected : throw new FileNotFoundException(Strings.SourceFileMissing);
        }
        if (!Path.IsPathFullyQualified(path) || path.StartsWith(@"\\") || path.IndexOf(':', 2) >= 0)
            throw new ArgumentException("A local absolute file path is required.");
        var full = Path.GetFullPath(path);
        if (!roots.Any(root => full.StartsWith(Path.TrimEndingDirectorySeparator(root) + Path.DirectorySeparatorChar,
                StringComparison.OrdinalIgnoreCase)))
            throw new UnauthorizedAccessException("File is outside the authorized folders.");
        if (!File.Exists(full)) throw new FileNotFoundException(Strings.SourceFileMissing);
        for (FileSystemInfo? item = new FileInfo(full); item != null;
             item = item is FileInfo file ? file.Directory : ((DirectoryInfo)item).Parent)
            if ((item.Attributes & FileAttributes.ReparsePoint) != 0)
                throw new UnauthorizedAccessException("Links and junctions are not accepted.");
        return full;
    }
}
