using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Alfred.UI.Models;

namespace Alfred.UI.Services;

public sealed class ClientState
{
    public int SchemaVersion { get; set; } = 1;
    public Dictionary<string, ConversationDetail> Conversations { get; set; } = [];
    public Dictionary<string, string> UserSettings { get; set; } = [];
    public Dictionary<string, string> AppSettings { get; set; } = [];
    public Dictionary<string, string> Memory { get; set; } = [];
    public Dictionary<string, ModelConfig> ModelPreferences { get; set; } = [];
    public Dictionary<string, string> ModelDisplayNames { get; set; } = [];
    public Dictionary<string, JsonNode> LegacySnapshots { get; set; } = [];
    public HashSet<string> Imported { get; set; } = [];
}
public sealed class ClientStore
{
    private readonly string path = Path.Combine(ConnectionProfile.DataDirectory, "client-store.dpapi");
    private readonly Mutex mutex;
    private static readonly JsonSerializerOptions Options = new() { PropertyNameCaseInsensitive = true };
    public ClientStore()
    {
        OsSecrets.SecureDirectory(ConnectionProfile.DataDirectory);
        mutex = new Mutex(false, "Local\\AlfredDesktopStore-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(path)))[..24]);
        ImportLegacy();
    }
    public T Read<T>(Func<ClientState, T> action) => WithState(action, false);
    public T Update<T>(Func<ClientState, T> action) => WithState(action, true);
    private T WithState<T>(Func<ClientState, T> action, bool write)
    {
        bool locked;
        try { locked = mutex.WaitOne(TimeSpan.FromSeconds(15)); } catch (AbandonedMutexException) { locked = true; }
        if (!locked) throw new IOException("El almacén del cliente está ocupado.");
        try
        {
            var state = File.Exists(path) ? JsonSerializer.Deserialize<ClientState>(OsSecrets.Unprotect(File.ReadAllBytes(path)), Options)
                ?? throw new IOException("Almacén vacío o inválido.") : new ClientState();
            if (state.SchemaVersion != 1) throw new IOException("Versión del almacén no compatible.");
            T result = action(state);
            if (write) OsSecrets.Write(path, JsonSerializer.SerializeToUtf8Bytes(state));
            return result;
        }
        finally { mutex.ReleaseMutex(); }
    }
    private static string Text(JsonNode row, string field) => row[field]?.GetValue<string>() ?? "";
    private static string Decode(JsonNode row, string field, string formatField, byte[]? key)
    {
        string value = Text(row, field); int format = row[formatField]?.GetValue<int>() ?? 1;
        if (format == 1 || value.Length == 0) return value;
        byte[] envelope;
        try { envelope = Convert.FromBase64String(value); }
        catch (FormatException) { if (format == 0) return value; throw new IOException("Registro cifrado inválido."); }
        if (envelope.Length < 28) { if (format == 0) return value; throw new IOException("Registro cifrado incompleto."); }
        if (key == null) throw new IOException("Falta la clave legacy protegida. El origen permanece intacto.");
        try
        {
            byte[] plaintext = new byte[envelope.Length - 28];
            using var aes = new AesGcm(key, 16);
            aes.Decrypt(envelope.AsSpan(0, 12), envelope.AsSpan(12, envelope.Length - 28), envelope.AsSpan(envelope.Length - 16), plaintext);
            return Encoding.UTF8.GetString(plaintext);
        }
        catch (CryptographicException) { if (format == 0) return value; throw; }
    }
    private void ImportLegacy()
    {
        string legacy = Path.Combine(ConnectionProfile.DataDirectory, "legacy");
        if (!Directory.Exists(legacy)) return;
        foreach (string file in Directory.EnumerateFiles(legacy, "import-*.dpapi"))
        {
            string identity = Path.GetFileNameWithoutExtension(file)[7..];
            if (Read(state => state.Imported.Contains(identity))) continue;
            var import = JsonNode.Parse(OsSecrets.Unprotect(File.ReadAllBytes(file))) ?? throw new IOException("Import legacy inválido.");
            var tables = import["tables"]!;
            string keyPath = Path.Combine(legacy, identity + ".key.dpapi");
            byte[]? key = File.Exists(keyPath) ? OsSecrets.Unprotect(File.ReadAllBytes(keyPath)) : null;
            string backup = path + ".before-import-" + identity + ".bak";
            if (File.Exists(path) && !File.Exists(backup)) File.Copy(path, backup, false);
            try
            {
                Update(state =>
                {
                    if (state.Imported.Contains(identity)) return false;
                    foreach (var row in tables["conversation_threads"]?.AsArray() ?? [])
                    {
                        if (row == null) continue; string id = Text(row, "id");
                        if (!state.Conversations.ContainsKey(id)) state.Conversations[id] = new ConversationDetail
                        {
                            Id = id,
                            Title = Text(row, "title"),
                            CreatedAt = Text(row, "created_at"),
                            UpdatedAt = Text(row, "updated_at"),
                            Revision = row["revision"]?.GetValue<long>() ?? 0
                        };
                    }
                    foreach (var row in tables["conversation_messages"]?.AsArray() ?? [])
                    {
                        if (row == null || !state.Conversations.TryGetValue(Text(row, "conversation_id"), out var conversation)) continue;
                        long id = row["id"]?.GetValue<long>() ?? 0;
                        if (conversation.Messages.Any(message => message.Id == id)) continue;
                        string names = Decode(row, "attachment_names", "attachment_names_format", key);
                        conversation.Messages.Add(new ConversationMessage
                        {
                            Id = id,
                            Role = Text(row, "role"),
                            Content = Decode(row, "content", "content_format", key),
                            Timestamp = Text(row, "timestamp"),
                            AttachmentNames = names.Length > 0 ? JsonSerializer.Deserialize<List<string>>(names) : null
                        });
                    }
                    foreach (var table in new[] { "memory", "user_settings", "app_settings" })
                        foreach (var row in tables[table]?.AsArray() ?? [])
                        {
                            if (row == null) continue;
                            var target = table == "memory" ? state.Memory : table == "user_settings" ? state.UserSettings : state.AppSettings;
                            target.TryAdd(Text(row, "key"), Decode(row, "value", "value_format", key));
                        }
                    state.LegacySnapshots[identity] = import.DeepClone(); // Preserve documents/transcripts/settings not yet transformed.
                    state.Imported.Add(identity); return true;
                });
            }
            finally { if (key != null) CryptographicOperations.ZeroMemory(key); }
        }
    }
    public static ConversationThread Thread(ConversationDetail detail) => new() { Id = detail.Id, Title = detail.Title, CreatedAt = detail.CreatedAt, UpdatedAt = detail.UpdatedAt };
    public static string Now() => DateTimeOffset.UtcNow.ToString("O");
}
