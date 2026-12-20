using System.Text.Json;
using System.Text.Json.Serialization;

namespace VerbaFabula.Updates;

public sealed record UpdatePreferences([property: JsonRequired] bool Automatic = true, string? IgnoredVersion = null)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public static UpdatePreferences Load(string userDirectory)
    {
        var path = Path.Combine(userDirectory, "aggiornamenti.json");
        try
        {
            return JsonSerializer.Deserialize<UpdatePreferences>(File.ReadAllText(path), JsonOptions) ?? new(false);
        }
        catch (FileNotFoundException) { return new(); }
        catch (DirectoryNotFoundException) { return new(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        {
            return new(false);
        }
    }

    public bool TrySave(string userDirectory)
    {
        string? temporary = null;
        try
        {
            Directory.CreateDirectory(userDirectory);
            var path = Path.Combine(userDirectory, "aggiornamenti.json");
            temporary = Path.Combine(userDirectory, $".aggiornamenti-{Guid.NewGuid():N}.tmp");
            File.WriteAllText(temporary, JsonSerializer.Serialize(this, JsonOptions));
            File.Move(temporary, path, overwrite: true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        {
            return false;
        }
        finally
        {
            if (temporary is not null)
            {
                try { File.Delete(temporary); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
    }
}
