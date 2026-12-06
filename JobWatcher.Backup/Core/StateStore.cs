using System.Text.Json;
using System.Text.Json.Serialization;

namespace JobWatcher.Backup.Core;

/// <summary>Loads/saves the watcher's memory as a JSON file (committed to a separate git branch by the workflow).</summary>
public static class StateStore
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    public static (WatcherState State, bool IsNew) Load(string path)
    {
        if (!File.Exists(path)) return (new WatcherState(), true);
        var state = JsonSerializer.Deserialize<WatcherState>(File.ReadAllText(path), Options) ?? new WatcherState();
        return (state, false);
    }

    public static void Save(string path, WatcherState state)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(state, Options));
        File.Move(tmp, path, overwrite: true);
    }
}
