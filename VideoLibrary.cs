using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

internal sealed class SubtitleFile
{
    public readonly string FilePath;
    public readonly string Language;

    public SubtitleFile(string filePath, string language) { FilePath = filePath; Language = language; }
}

internal sealed class VideoItem
{
    private static readonly Regex EpisodePrefix = new Regex(@"^(\d+) - ");
    private static readonly Regex VideoId = new Regex(@" \[[A-Za-z0-9_-]{11}\]$");

    public readonly string FilePath;
    public readonly string Title;
    public readonly List<SubtitleFile> Subtitles = new List<SubtitleFile>();

    public VideoItem(string filePath, IEnumerable<string> subtitlePaths)
    {
        FilePath = filePath;
        string stem = Path.GetFileNameWithoutExtension(filePath);
        Title = VideoId.Replace(EpisodePrefix.Replace(stem, String.Empty), String.Empty);
        Match episode = EpisodePrefix.Match(stem);
        foreach (string subtitle in subtitlePaths)
        {
            string subtitleStem = Path.GetFileNameWithoutExtension(subtitle);
            if (String.Equals(stem, subtitleStem, StringComparison.OrdinalIgnoreCase))
            {
                Subtitles.Add(new SubtitleFile(subtitle, null));
                continue;
            }
            string language = null;
            if (subtitleStem.StartsWith(stem + ".", StringComparison.OrdinalIgnoreCase))
                language = subtitleStem.Substring(stem.Length + 1);
            else if (episode.Success && subtitleStem.StartsWith(episode.Value, StringComparison.OrdinalIgnoreCase))
            {
                int separator = subtitleStem.IndexOf(" - ", episode.Length, StringComparison.Ordinal);
                if (separator >= 0 && String.Equals(subtitleStem.Substring(separator + 3), stem.Substring(episode.Length), StringComparison.OrdinalIgnoreCase))
                    language = subtitleStem.Substring(episode.Length, separator - episode.Length);
            }
            if (language != null && Regex.IsMatch(language, @"^[a-z]{2,3}(?:[-_][a-z0-9]+)*$", RegexOptions.IgnoreCase))
                Subtitles.Add(new SubtitleFile(subtitle, language));
        }
    }

    public override string ToString() { return Title; }
}

internal sealed class VideoFolder
{
    public readonly string Name;
    public readonly List<VideoItem> Videos;
    public readonly List<VideoFolder> Subfolders = new List<VideoFolder>();

    public VideoFolder(string name, List<VideoItem> videos)
    {
        Name = name;
        Videos = videos;
    }
}

internal static class VideoLibrary
{
    public const string VideoFilter = "视频文件|*.mp4;*.mkv;*.mov;*.avi;*.webm;*.m4v;*.wmv;*.ts|所有文件|*.*";
    private static readonly HashSet<string> VideoExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        { ".mp4", ".mkv", ".mov", ".avi", ".webm", ".m4v", ".wmv", ".ts" };
    private static readonly HashSet<string> SubtitleExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        { ".srt", ".ass", ".ssa", ".vtt" };

    public static string DefaultFolder()
    {
        string cloud = Environment.GetEnvironmentVariable("OneDriveConsumer") ?? Environment.GetEnvironmentVariable("OneDrive");
        string profileCloud = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "OneDrive");
        return new[] { cloud, profileCloud }.Where(root => !String.IsNullOrEmpty(root))
            .Select(root => Path.Combine(root, "Videos")).FirstOrDefault(Directory.Exists);
    }

    public static VideoFolder Read(string folder, string selectedFile)
    {
        return ReadFolder(new DirectoryInfo(folder), selectedFile, selectedFile == null);
    }

    private static VideoFolder ReadFolder(DirectoryInfo folder, string selectedFile, bool includeSubfolders)
    {
        string[] files = Directory.GetFiles(folder.FullName);
        string[] subtitles = files.Where(file => SubtitleExtensions.Contains(Path.GetExtension(file)))
            .OrderBy(file => file, StringComparer.OrdinalIgnoreCase).ToArray();
        var videos = files.Where(file => VideoExtensions.Contains(Path.GetExtension(file))).ToList();
        if (selectedFile != null && !videos.Contains(selectedFile, StringComparer.OrdinalIgnoreCase)) videos.Add(selectedFile);
        videos.Sort((a, b) => StrCmpLogicalW(Path.GetFileName(a), Path.GetFileName(b)));
        var result = new VideoFolder(folder.Name, videos.Select(file => new VideoItem(file, subtitles)).ToList());
        if (!includeSubfolders) return result;

        DirectoryInfo[] children = folder.GetDirectories();
        Array.Sort(children, (a, b) => StrCmpLogicalW(a.Name, b.Name));
        foreach (DirectoryInfo child in children)
        {
            try
            {
                if (CanScan(child)) result.Subfolders.Add(ReadFolder(child, null, true));
            }
            // A disappearing or inaccessible subfolder should leave the rest of the list usable.
            catch (UnauthorizedAccessException) { }
            catch (IOException) { }
        }
        return result;
    }

    private static bool CanScan(DirectoryInfo folder)
    {
        if ((folder.Attributes & FileAttributes.ReparsePoint) == 0) return true;
        FindData data;
        IntPtr search = FindFirstFileW(folder.FullName, out data);
        if (search == new IntPtr(-1)) return false;
        FindClose(search);
        // OneDrive placeholders are valid folders. Name surrogates can point outside the library or create cycles.
        const uint nameSurrogate = 0x20000000;
        return (data.ReparseTag & nameSurrogate) == 0;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct FindData
    {
        public uint Attributes;
        public System.Runtime.InteropServices.ComTypes.FILETIME Creation, LastAccess, LastWrite;
        public uint SizeHigh, SizeLow, ReparseTag, Reserved;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string Name;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 14)] public string AlternateName;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern IntPtr FindFirstFileW(string path, out FindData data);
    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern bool FindClose(IntPtr search);
    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int StrCmpLogicalW(string left, string right);
}
