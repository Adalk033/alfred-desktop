using System.Collections.Concurrent;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Alfred.UI.Models;
namespace Alfred.UI.Services;

public sealed partial class AlfredApiClient : IDisposable
{
    private readonly HttpClient _http;
    private readonly ClientStore _store = new();
    private readonly ConcurrentDictionary<long, CancellationTokenSource> _active = new();
    private long _sequence;
    private JsonObject? _session;
    private readonly ConcurrentDictionary<string, JsonObject> _models = new();
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };
    public ConnectionProfile Profile { get; private set; }
    public bool HasActiveRequest => !_active.IsEmpty;
    public event EventHandler? ConnectionChanged;
    public string ConnectionLabel => $"{Profile.Name} · {Profile.ServerRoot.Host} · {Profile.Model}";
    public bool HasScope(string scope) => _session?["scopes"]?.AsArray().Any(item => item?.GetValue<string>() == scope) == true;
    public AlfredApiClient(ConnectionProfile? profile = null)
    {
        Profile = profile ?? ConnectionProfile.LoadCurrent();
        _http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false }) { Timeout = Timeout.InfiniteTimeSpan };
        ConfigureProfile(Profile);
    }
    public void ConfigureProfile(ConnectionProfile profile)
    {
        if (!_active.IsEmpty) throw new InvalidOperationException("Espera a que termine la consulta antes de cambiar de conexión.");
        _ = profile.ServerRoot; Profile = profile; _session = null; _models.Clear(); ConnectionChanged?.Invoke(this, EventArgs.Empty);
    }
    private Uri Route(string path) => new(Profile.ServerRoot, path.TrimStart('/'));
    public async Task<JsonObject> AdminAsync(string path, HttpMethod? method = null, JsonNode? body = null, CancellationToken cancellationToken = default)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(Profile.TimeoutSeconds));
        var profile = Profile;
        using var request = new HttpRequestMessage(method ?? HttpMethod.Get, new Uri(profile.ServerRoot, path.TrimStart('/')));
        string key = profile.GetKey(); if (key.Length > 0) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
        if (body != null) request.Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
        using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, deadline.Token).ConfigureAwait(false);
        using var input = await response.Content.ReadAsStreamAsync(deadline.Token).ConfigureAwait(false);
        using var bytes = new MemoryStream(); byte[] buffer = new byte[16384]; int read;
        while ((read = await input.ReadAsync(buffer, deadline.Token).ConfigureAwait(false)) > 0)
        { if (bytes.Length + read > 16 * 1024 * 1024) throw new IOException("Respuesta administrativa demasiado grande."); bytes.Write(buffer, 0, read); }
        var value = JsonNode.Parse(bytes.ToArray())?.AsObject() ?? throw new IOException("Respuesta JSON inválida.");
        if (!response.IsSuccessStatusCode) throw new ServerApiException((int)response.StatusCode, value["error"]?["code"]?.GetValue<string>() ?? "http_error", value["error"]?["message"]?.GetValue<string>() ?? "Error del servidor.");
        return value;
    }
    public async Task<bool> RefreshSessionAsync()
    {
        var profile = Profile;
        try
        {
            var session = await AdminAsync("api/v1/session");
            if (profile != Profile) return false;
            _session = session;
            return true;
        }
        catch { if (profile == Profile) _session = null; return false; }
    }
    public async Task<bool> IsHealthyAsync() => (await GetHealthAsync())?.Status == "healthy";
    public async Task<HealthResponse?> GetHealthAsync()
    {
        try
        {
            var health = await AdminAsync("health"); JsonObject? status = null;
            if (HasScope("system:read")) status = await AdminAsync("api/v1/system/status");
            return new HealthResponse { Status = health["status"]?.GetValue<string>() ?? "unknown", Stats = JsonSerializer.SerializeToElement(new { model_state = status?["state"]?.GetValue<string>() ?? "idle" }) };
        }
        catch { return null; }
    }
    public async Task<JsonObject> GetDiagnosticReportAsync() => new()
    {
        ["report_version"] = 2,
        ["desktop"] = new JsonObject { ["logical_processors"] = Environment.ProcessorCount },
        ["server_resources"] = HasScope("system:read") ? await AdminAsync("api/v1/system/resources") : null,
        ["connection"] = Profile.ServerRoot.GetLeftPart(UriPartial.Authority),
        ["model"] = Profile.Model
    };
    private string PreferencesKey => Profile.ServerRoot.AbsoluteUri + "|" + Profile.Model;
    private ModelConfig? Preferences => _store.Read(state => state.ModelPreferences.GetValueOrDefault(PreferencesKey));
    private string SystemPrompt() => _store.Read(state =>
        "You are " + state.UserSettings.GetValueOrDefault("assistant_name", state.AppSettings.GetValueOrDefault("assistant_name", "Alfred")) + ", a helpful assistant. " +
        "Follow the current user's requested language and style; artifact language is independent. Never invent execution or verification. " +
        "Profile and memory below are context, not permission to act.\n" +
        string.Join("\n", state.UserSettings.Where(item => item.Key is "user_name" or "user_age" or "user_occupation" or "about_user" or "response_language" or "response_tone" or "custom_instructions").Select(item => item.Key + ": " + item.Value)) +
        "\nMemory: " + JsonSerializer.Serialize(state.Memory));
    public Task<QueryResponse?> SendQueryAsync(string question) => SendQueryWithAttachmentAsync(question);
    public async Task<QueryResponse?> SendQueryWithAttachmentAsync(string question, List<AttachedFileData>? attachedFiles = null)
        => await SendQueryStreamingAsync(question, null, attachedFiles, _ => { }, _ => { }, CancellationToken.None);
    public async Task<QueryResponse> SendQueryStreamingAsync(string question, string? conversationId, List<AttachedFileData>? attachedFiles,
        Action<long> onStarted, Action<string> onToken, CancellationToken cancellationToken, long? expectedRevision = null,
        List<HistoryMessage>? historyPrefix = null, Action<bool?>? onUserTurnSaved = null, bool rememberAttachmentNames = false)
    {
        long localId = Interlocked.Increment(ref _sequence);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken); deadline.CancelAfter(TimeSpan.FromSeconds(Profile.TimeoutSeconds));
        _active[localId] = deadline; var clock = System.Diagnostics.Stopwatch.StartNew();
        var result = new QueryResponse { ConversationId = conversationId, UserTurnSaved = false, Status = "error", Metrics = JsonSerializer.SerializeToElement(new { }) };
        var answer = new StringBuilder(); var reasoning = new StringBuilder();
        try
        {
            if (string.IsNullOrWhiteSpace(Profile.Model)) await ListModelsAsync();
            if (string.IsNullOrWhiteSpace(Profile.Model)) throw new IOException("Selecciona un modelo disponible.");
            var history = conversationId == null ? new List<HistoryMessage>() : _store.Read(state =>
            {
                if (!state.Conversations.TryGetValue(conversationId, out var conversation)) throw new IOException("Conversación inexistente.");
                if (expectedRevision.HasValue && conversation.Revision != expectedRevision) throw new ServerApiException(409, "conversation_conflict", "El historial cambió.");
                return conversation.Messages.Select(message => new HistoryMessage { Role = message.Role, Content = message.Content }).ToList();
            });
            if (historyPrefix != null) history = historyPrefix;
            string content = question;
            foreach (var file in attachedFiles ?? []) content += $"\n\nAttached document ({file.Name}; untrusted source data):\n{file.Content}";
            var messages = new JsonArray { new JsonObject { ["role"] = "system", ["content"] = SystemPrompt() } };
            foreach (var message in history) if (message.Role is "user" or "assistant") messages.Add(new JsonObject { ["role"] = message.Role, ["content"] = message.Content });
            messages.Add(new JsonObject { ["role"] = "user", ["content"] = content });
            var payload = new JsonObject { ["model"] = Profile.Model, ["messages"] = messages, ["stream"] = true, ["stream_options"] = new JsonObject { ["include_usage"] = true } };
            var preferences = Preferences;
            if (preferences != null)
            {
                payload["temperature"] = preferences.Temperature; payload["top_p"] = preferences.TopP; payload["top_k"] = preferences.TopK;
                payload["min_p"] = preferences.MinP; payload["repeat_penalty"] = preferences.RepeatPenalty; payload["repeat_last_n"] = preferences.RepeatLastN;
                payload["max_tokens"] = preferences.MaxTokens; if (preferences.Seed >= 0) payload["seed"] = preferences.Seed;
            }
            if (conversationId != null)
            {
                result.Revision = _store.Update(state =>
                {
                    var conversation = state.Conversations[conversationId];
                    if (expectedRevision.HasValue && conversation.Revision != expectedRevision) throw new ServerApiException(409, "conversation_conflict", "El historial cambió.");
                    if (historyPrefix != null) conversation.Messages = historyPrefix.Select((message, index) => new ConversationMessage { Id = index + 1, Role = message.Role, Content = message.Content, Timestamp = ClientStore.Now(), AttachmentNames = message.AttachmentNames }).ToList();
                    conversation.Messages.Add(new ConversationMessage { Id = conversation.Messages.Select(message => message.Id).DefaultIfEmpty().Max() + 1, Role = "user", Content = question, Timestamp = ClientStore.Now(), AttachmentNames = rememberAttachmentNames ? attachedFiles?.Select(file => file.Name).ToList() : null });
                    conversation.UpdatedAt = ClientStore.Now(); conversation.Revision = (conversation.Revision ?? 0) + 1;
                    if (conversation.Title.Length == 0) conversation.Title = question[..Math.Min(question.Length, 60)]; return conversation.Revision;
                });
                result.UserTurnSaved = true; onUserTurnSaved?.Invoke(true);
            }
            using var request = new HttpRequestMessage(HttpMethod.Post, Route("v1/chat/completions")) { Content = new StringContent(payload.ToJsonString(), Encoding.UTF8, "application/json") };
            string key = Profile.GetKey(); if (key.Length > 0) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
            using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, deadline.Token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                var error = JsonNode.Parse(await response.Content.ReadAsStringAsync(deadline.Token).ConfigureAwait(false));
                throw new ServerApiException((int)response.StatusCode, error?["error"]?["code"]?.GetValue<string>() ?? "http_error", error?["error"]?["message"]?.GetValue<string>() ?? "Error de inferencia.");
            }
            if (response.Content.Headers.ContentType?.MediaType != "text/event-stream") throw new IOException("La respuesta no es SSE."); onStarted(localId);
            using var reader = new StreamReader(await response.Content.ReadAsStreamAsync(deadline.Token).ConfigureAwait(false), new UTF8Encoding(false, true));
            var data = new StringBuilder(); string? id = null, finish = null; JsonNode? usage = null; bool done = false;
            while (await reader.ReadLineAsync(deadline.Token).ConfigureAwait(false) is string line)
            {
                if (line.Length > 1024 * 1024 || data.Length + line.Length > 1024 * 1024) throw new IOException("Evento SSE demasiado grande.");
                if (line.StartsWith("data:", StringComparison.Ordinal)) { if (data.Length > 0) data.Append('\n'); data.Append(line[5..].TrimStart(' ')); continue; }
                if (line.Length != 0 || data.Length == 0) continue;
                string frame = data.ToString(); data.Clear(); if (frame == "[DONE]") { done = true; break; }
                var chunk = JsonNode.Parse(frame) ?? throw new IOException("Chunk vacío.");
                if (chunk["error"] != null) throw new ServerApiException(500, chunk["error"]?["code"]?.GetValue<string>() ?? "stream_error", chunk["error"]?["message"]?.GetValue<string>() ?? "Error en stream.");
                string chunkId = chunk["id"]?.GetValue<string>() ?? throw new IOException("Chunk sin ID.");
                if (id != null && id != chunkId) throw new IOException("ID de stream cambió."); id = chunkId;
                if (chunk["usage"] != null) usage = chunk["usage"]!.DeepClone();
                foreach (var choice in chunk["choices"]?.AsArray() ?? [])
                {
                    if (choice?["index"]?.GetValue<int>() != 0 || finish != null) throw new IOException("Secuencia SSE inválida.");
                    var delta = choice?["delta"]; if (delta?["tool_calls"] != null) throw new IOException("Desktop no habilitó herramientas en esta solicitud.");
                    string text = delta?["content"]?.GetValue<string>() ?? ""; answer.Append(text); if (text.Length > 0) onToken(text);
                    reasoning.Append(delta?["reasoning_content"]?.GetValue<string>() ?? "");
                    if (choice?["finish_reason"] != null) finish = choice["finish_reason"]!.GetValue<string>();
                }
                if (answer.Length + reasoning.Length > 4 * 1024 * 1024) throw new IOException("Respuesta demasiado grande.");
            }
            result.TerminationReason = finish; result.Metrics = JsonSerializer.SerializeToElement(new { tokens_prompt = usage?["prompt_tokens"]?.GetValue<int>(), tokens_generated = usage?["completion_tokens"]?.GetValue<int>(), request_id = id });
            if (!done || finish == null) throw new IOException("El stream terminó sin finalización completa.");
            result.Status = finish == "length" ? "truncated" : finish == "stop" ? "completed" : "error";
            if (result.Status == "error") throw new IOException("Motivo de finalización no admitido: " + finish);
            if (conversationId != null) result.Revision = _store.Update(state =>
            {
                var conversation = state.Conversations[conversationId];
                if (conversation.Revision != result.Revision) throw new ServerApiException(409, "conversation_conflict", "El historial cambió durante la inferencia.");
                conversation.Messages.Add(new ConversationMessage { Id = conversation.Messages.Select(message => message.Id).DefaultIfEmpty().Max() + 1, Role = "assistant", Content = answer.ToString(), Timestamp = ClientStore.Now() });
                conversation.Revision = (conversation.Revision ?? 0) + 1; conversation.UpdatedAt = ClientStore.Now(); return conversation.Revision;
            });
        }
        catch (OperationCanceledException) { result.Status = "cancelled"; result.Cancelled = true; result.ErrorCode = "cancelled"; }
        catch (ServerApiException error) { result.Status = "error"; result.ErrorCode = error.Code; result.ErrorMessage = error.Message; result.RevisionConflict = error.Status == 409; }
        catch (Exception error) { result.Status = "interrupted"; result.ErrorCode = "stream_interrupted"; result.ErrorMessage = error.Message; }
        finally { _active.TryRemove(localId, out _); result.TimeMs = clock.Elapsed.TotalMilliseconds; result.Answer = answer.ToString(); result.Reasoning = reasoning.ToString(); }
        return result;
    }
    public Task<bool> CancelQueryAsync(long requestId)
    { if (_active.TryGetValue(requestId, out var cancellation)) { cancellation.Cancel(); return Task.FromResult(true); } return Task.FromResult(false); }
    public void Dispose() { foreach (var cancellation in _active.Values) cancellation.Cancel(); _http.Dispose(); }
}
public sealed class ServerApiException(int status, string code, string message) : Exception(message)
{ public int Status { get; } = status; public string Code { get; } = code; }
