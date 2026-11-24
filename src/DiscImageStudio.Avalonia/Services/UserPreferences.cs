using System.Text.Json;

namespace DiscImageStudio.Avalonia.Services;

internal sealed record RecentProject(string Name, string Path)
{
    public override string ToString() => $"{Name} — {Path}";
}
internal sealed record UserPreferences(string Language, List<RecentProject> RecentProjects);

internal static class UserPreferencesStore
{
    private static readonly string PathName = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "DiscImageStudio.Avalonia", "preferences.json");
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    public static UserPreferences Load()
    {
        try
        {
            if (File.Exists(PathName))
            {
                UserPreferences? value = JsonSerializer.Deserialize<UserPreferences>(File.ReadAllText(PathName), Options);
                if (value is not null) return value with
                {
                    Language = value.Language ?? "system",
                    RecentProjects = (value.RecentProjects ?? []).Where(item => item is not null
                        && !string.IsNullOrWhiteSpace(item.Name) && !string.IsNullOrWhiteSpace(item.Path)).Take(12).ToList()
                };
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException) { }
        return new UserPreferences("system", []);
    }

    public static void Save(UserPreferences value)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(PathName)!);
        string temporary = PathName + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(value, Options));
            File.Move(temporary, PathName, overwrite: true);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }
}
