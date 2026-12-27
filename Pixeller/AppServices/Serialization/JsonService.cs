using Pixeller.AppServices.Settings;
using Pixeller.AppServices.Theme;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace Pixeller.AppServices.Serialization;

public static class JsonService
{
    public static T? Load<T>(string filePath, JsonTypeInfo<T> typeInfo)
    {
        if (!File.Exists(filePath)) return default;

        var jsonString = File.ReadAllText(filePath);
        return string.IsNullOrWhiteSpace(jsonString) ? default : JsonSerializer.Deserialize(jsonString, typeInfo);
    }

    public static void Save<T>(T data, string filePath, JsonTypeInfo<T> typeInfo)
    {
        var jsonString = JsonSerializer.Serialize(data, typeInfo);

        var fullPath = Path.GetFullPath(filePath);
        var directory = Path.GetDirectoryName(fullPath);

        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        var tmp = fullPath + ".tmp";
        File.WriteAllText(tmp, jsonString);
        File.Move(tmp, fullPath, overwrite: true);
    }
}

[JsonSerializable(typeof(SettingsData))]
[JsonSerializable(typeof(ThemeData[]))]
[JsonSourceGenerationOptions(WriteIndented = true, IgnoreReadOnlyProperties = false)]
public partial class AppJsonContext : JsonSerializerContext;