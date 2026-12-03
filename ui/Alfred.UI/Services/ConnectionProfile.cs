using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Alfred.UI.Services;

public sealed class ConnectionProfile
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "Local";
    public string BaseUrl { get; set; } = "http://127.0.0.1:8080/v1";
    public string Model { get; set; } = "";
    public int TimeoutSeconds { get; set; } = 180;
    public bool AutoStart { get; set; }
    public string ServerExecutable { get; set; } = "";
    public string ServerConfig { get; set; } = "";
    [JsonIgnore] public string? EphemeralKey { get; set; }
    public static string DataDirectory
    {
        get
        {
            string path = Environment.GetEnvironmentVariable("ALFRED_DESKTOP_DATA_DIR") ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "AlfredDesktop");
            if (!Path.IsPathFullyQualified(path)) throw new ArgumentException("ALFRED_DESKTOP_DATA_DIR debe ser absoluto.");
            return Path.GetFullPath(path);
        }
    }
    public Uri ServerRoot
    {
        get
        {
            var uri = new Uri(BaseUrl, UriKind.Absolute);
            if (uri.UserInfo.Length != 0 || uri.Query.Length != 0 || uri.Fragment.Length != 0 ||
                (uri.Scheme != "https" && (uri.Scheme != "http" || !uri.IsLoopback)))
                throw new ArgumentException("Usa HTTPS confiable para conexiones remotas, sin credenciales en la URL.");
            string path = uri.AbsolutePath.TrimEnd('/');
            if (path.EndsWith("/v1", StringComparison.Ordinal)) path = path[..^3];
            return new UriBuilder(uri) { Path = path.TrimEnd('/') + "/" }.Uri;
        }
    }
    public bool IsLocal => ServerRoot.IsLoopback;
    private string SecretPath => Path.Combine(DataDirectory, "credentials", ValidId() + ".dpapi");
    private string ValidId() => Guid.TryParseExact(Id, "N", out _) ? Id : throw new ArgumentException("ID de perfil inválido.");
    public string GetKey()
    {
        string key = EphemeralKey ?? "";
        if (EphemeralKey == null && File.Exists(SecretPath))
        {
            SecretEnvelope? stored;
            try { stored = JsonSerializer.Deserialize<SecretEnvelope>(OsSecrets.Unprotect(File.ReadAllBytes(SecretPath))); }
            catch (JsonException) { throw new ArgumentException("Vuelve a guardar la clave de este perfil."); }
            if (stored == null || stored.ServerRoot != ServerRoot.AbsoluteUri) throw new ArgumentException("La clave guardada corresponde a otra conexión. Introduce una clave para este servidor.");
            key = stored.Key;
        }
        if (key.Length > 4096 || key.Any(char.IsWhiteSpace) || key.Any(char.IsControl)) throw new ArgumentException("Clave API inválida.");
        return key;
    }
    public void SetKey(string key)
    {
        Validate();
        if (string.IsNullOrWhiteSpace(key) || key.Length > 4096 || key.Any(char.IsWhiteSpace) || key.Any(char.IsControl)) throw new ArgumentException("Clave API inválida.");
        OsSecrets.Write(SecretPath, JsonSerializer.SerializeToUtf8Bytes(new SecretEnvelope(ServerRoot.AbsoluteUri, key)));
    }
    private sealed record SecretEnvelope(string ServerRoot, string Key);
    public static List<ConnectionProfile> LoadAll()
    {
        string path = Path.Combine(DataDirectory, "profiles.json");
        return File.Exists(path) ? JsonSerializer.Deserialize<List<ConnectionProfile>>(File.ReadAllText(path)) ?? [] : [];
    }
    public static ConnectionProfile LoadCurrent()
    {
        var profiles = LoadAll();
        string selectedPath = Path.Combine(DataDirectory, "active-profile.txt");
        string selected = File.Exists(selectedPath) ? File.ReadAllText(selectedPath).Trim() : "";
        var profile = profiles.FirstOrDefault(item => item.Id == selected) ?? profiles.FirstOrDefault() ?? new ConnectionProfile();
        profile.BaseUrl = Environment.GetEnvironmentVariable("ALFRED_BASE_URL") ?? profile.BaseUrl;
        profile.Model = Environment.GetEnvironmentVariable("ALFRED_MODEL") ?? profile.Model;
        profile.EphemeralKey = Environment.GetEnvironmentVariable("ALFRED_API_KEY");
        _ = profile.ServerRoot;
        return profile;
    }
    public void Validate()
    {
        _ = ServerRoot; _ = ValidId();
        if (TimeoutSeconds < 1 || TimeoutSeconds > 3600 || Name.Length is < 1 or > 80) throw new ArgumentException("Perfil inválido.");
        if (AutoStart && (!IsLocal || !Path.IsPathFullyQualified(ServerExecutable) || !Path.IsPathFullyQualified(ServerConfig)))
            throw new ArgumentException("Arranque opcional: ejecutable y configuración absolutos, solo en localhost.");
    }
    public void Save(bool activate = true)
    {
        Validate();
        OsSecrets.SecureDirectory(DataDirectory);
        var profiles = LoadAll(); profiles.RemoveAll(item => item.Id == Id); profiles.Add(this);
        string path = Path.Combine(DataDirectory, "profiles.json"), temporary = path + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(profiles, new JsonSerializerOptions { WriteIndented = true }));
        File.Move(temporary, path, true);
        if (activate) File.WriteAllText(Path.Combine(DataDirectory, "active-profile.txt"), Id);
    }
}
