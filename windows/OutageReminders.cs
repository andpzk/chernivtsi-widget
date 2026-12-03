using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

internal sealed class OutageReminders
{
    private readonly string path;
    private readonly HashSet<string> sent = new HashSet<string>(StringComparer.Ordinal);

    internal OutageReminders(string path)
    {
        this.path = path;
        try { sent.UnionWith(File.ReadLines(path)); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    internal bool TryRecord(string selectionKey, DateTime start)
    {
        var key = selectionKey + " " + start.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
        if (!sent.Add(key)) return false;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.AppendAllText(path, key + Environment.NewLine);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        return true;
    }
}
