using System.IO;

namespace Lunyx.App;

public static class SafeFileWalker
{
    /// <summary>Percorre arquivos sem seguir reparse points e sem estourar em pastas sem acesso.</summary>
    public static IEnumerable<string> EnumerateFiles(string root)
    {
        if (!Directory.Exists(root)) yield break;
        var pending = new Stack<string>();
        pending.Push(root);
        while (pending.Count > 0)
        {
            var current = pending.Pop();
            string[] files;
            try { files = Directory.GetFiles(current); } catch { files = Array.Empty<string>(); }
            foreach (var file in files) yield return file;

            string[] dirs;
            try { dirs = Directory.GetDirectories(current); } catch { dirs = Array.Empty<string>(); }
            foreach (var dir in dirs)
            {
                try
                {
                    if ((File.GetAttributes(dir) & FileAttributes.ReparsePoint) == 0) pending.Push(dir);
                }
                catch { }
            }
        }
    }
}
