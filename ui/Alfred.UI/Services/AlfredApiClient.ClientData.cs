using System.Text.Json;
using Alfred.UI.Models;
namespace Alfred.UI.Services;

public sealed partial class AlfredApiClient
{
    public Task<ConversationThread?> CreateConversationAsync(string title = "") => Task.FromResult<ConversationThread?>(_store.Update(state =>
    {
        var conversation = new ConversationDetail { Id = Guid.NewGuid().ToString(), Title = title, CreatedAt = ClientStore.Now(), UpdatedAt = ClientStore.Now(), Revision = 0 };
        state.Conversations.Add(conversation.Id, conversation); return ClientStore.Thread(conversation);
    }));
    public async Task<List<ConversationThread>> ListConversationsAsync(int limit = 50, int offset = 0) => await GetConversationsPageAsync(limit, offset) ?? [];
    public Task<List<ConversationThread>?> GetConversationsPageAsync(int limit, int offset, string? query = null) => Task.FromResult<List<ConversationThread>?>(_store.Read(state =>
        state.Conversations.Values.Where(item => string.IsNullOrWhiteSpace(query) || item.Title.Contains(query, StringComparison.OrdinalIgnoreCase) || item.Messages.Any(message => message.Content.Contains(query, StringComparison.OrdinalIgnoreCase)))
        .OrderByDescending(item => item.UpdatedAt).Skip(Math.Max(0, offset)).Take(Math.Clamp(limit, 1, 1000)).Select(ClientStore.Thread).ToList()));
    public Task<ConversationDetail?> GetConversationAsync(string id) => Task.FromResult(_store.Read(state => state.Conversations.GetValueOrDefault(id)));
    public Task<(long? Revision, int Status)> ReplaceConversationMessagesAsync(string id, long expectedRevision, List<HistoryMessage> messages) => Task.FromResult(_store.Update(state =>
    {
        if (!state.Conversations.TryGetValue(id, out var conversation)) return ((long?)null, 404);
        if (conversation.Revision != expectedRevision) return ((long?)null, 409);
        conversation.Messages = messages.Select((message, index) => new ConversationMessage { Id = index + 1, Role = message.Role, Content = message.Content, Timestamp = ClientStore.Now(), AttachmentNames = message.AttachmentNames }).ToList();
        conversation.UpdatedAt = ClientStore.Now(); conversation.Revision = (conversation.Revision ?? 0) + 1; return (conversation.Revision, 200);
    }));
    public Task<bool> UpdateConversationTitleAsync(string id, string title) => Task.FromResult(_store.Update(state =>
    { if (!state.Conversations.TryGetValue(id, out var conversation)) return false; conversation.Title = title; conversation.UpdatedAt = ClientStore.Now(); return true; }));
    public Task<bool> DeleteConversationAsync(string id) => Task.FromResult(_store.Update(state => state.Conversations.Remove(id)));
    public Task<(int Requested, int Deleted)> DeleteConversationsBulkAsync(List<string> ids) => Task.FromResult(_store.Update(state => (ids.Count, ids.Distinct().Count(state.Conversations.Remove))));
    public Task<bool> ClearConversationAsync(string id) => Task.FromResult(_store.Update(state =>
    { if (!state.Conversations.TryGetValue(id, out var conversation)) return false; conversation.Messages.Clear(); conversation.Revision = (conversation.Revision ?? 0) + 1; return true; }));
    public Task<bool> AddMessageAsync(string id, string role, string content) => Task.FromResult(_store.Update(state =>
    {
        if (!state.Conversations.TryGetValue(id, out var conversation) || role is not ("user" or "assistant")) return false;
        conversation.Messages.Add(new ConversationMessage { Id = conversation.Messages.Select(message => message.Id).DefaultIfEmpty().Max() + 1, Role = role, Content = content, Timestamp = ClientStore.Now() });
        conversation.Revision = (conversation.Revision ?? 0) + 1; conversation.UpdatedAt = ClientStore.Now(); return true;
    }));
    public async Task<List<ConversationThread>> SearchConversationsAsync(string query) => await GetConversationsPageAsync(200, 0, query) ?? [];
    public Task<Dictionary<string, string>> GetUserSettingsAsync() => Task.FromResult(_store.Read(state => state.UserSettings));
    public Task<string?> GetUserSettingAsync(string key) => Task.FromResult(_store.Read(state => state.UserSettings.GetValueOrDefault(key)));
    public Task<bool> SetUserSettingAsync(string key, string value) => Task.FromResult(_store.Update(state => { state.UserSettings[key] = value; return true; }));
    public Task<bool> DeleteUserSettingAsync(string key) => Task.FromResult(_store.Update(state => state.UserSettings.Remove(key)));
    public async Task<string?> GetAppSettingAsync(string key)
    {
        if (key == "model_idle_timeout_sec")
        { try { return (await AdminAsync("api/v1/system/settings"))["model_idle_timeout_seconds"]?.GetValue<int>().ToString(); } catch { return null; } }
        return _store.Read(state => state.AppSettings.GetValueOrDefault(key));
    }
    public async Task<bool> SetAppSettingAsync(string key, string value)
    {
        if (key == "model_idle_timeout_sec")
        {
            try { if (!int.TryParse(value, out int seconds)) return false; await AdminAsync("api/v1/system/settings", HttpMethod.Patch, new System.Text.Json.Nodes.JsonObject { ["model_idle_timeout_seconds"] = seconds }); return true; }
            catch { return false; }
        }
        return _store.Update(state => { state.AppSettings[key] = value; return true; });
    }
    public Task<EncryptionStatus?> GetEncryptionStatusAsync() => Task.FromResult<EncryptionStatus?>(new() { Supported = true, Enabled = true, HasKey = true, Status = "ready" });
    public Task<bool> SetupEncryptionAsync(bool enabled, string key = "") => Task.FromResult(enabled);
    public Task<PdfExtractResponse?> ExtractPdfAsync(string filename, byte[] bytes, bool pageChunks = false) => Task.Run(() => LocalPdfExtractor.Extract(filename, bytes, pageChunks));
    public async Task<TokenBudget?> GetTokenBudgetAsync(string? conversationId = null, string? draft = null, IReadOnlyList<AttachedFileData>? attachedFiles = null)
    {
        // Until the active model can count the exact template, expose unavailable rather than estimate tokens.
        if (string.IsNullOrEmpty(Profile.Model)) return new TokenBudget { TokenizerDisponible = false };
        var messages = new System.Text.Json.Nodes.JsonArray { new System.Text.Json.Nodes.JsonObject { ["role"] = "system", ["content"] = SystemPrompt() } };
        if (conversationId != null)
            foreach (var message in (await GetConversationAsync(conversationId))?.Messages ?? [])
                if (message.Role is "user" or "assistant") messages.Add(new System.Text.Json.Nodes.JsonObject { ["role"] = message.Role, ["content"] = message.Content });
        string content = draft ?? "";
        foreach (var file in attachedFiles ?? []) content += $"\n\nAttached document ({file.Name}; untrusted source data):\n{file.Content}";
        messages.Add(new System.Text.Json.Nodes.JsonObject { ["role"] = "user", ["content"] = content });
        try
        {
            var body = new System.Text.Json.Nodes.JsonObject { ["model"] = Profile.Model, ["messages"] = messages };
            if (Preferences is ModelConfig config) body["max_tokens"] = config.MaxTokens;
            var count = await AdminAsync("api/v1/tokenize", HttpMethod.Post, body);
            if (count["available"]?.GetValue<bool>() != true) return new TokenBudget { TokenizerDisponible = false };
            int tokens = count["prompt_tokens"]!.GetValue<int>(), capacity = count["context_tokens"]!.GetValue<int>(), reserve = count["output_reserve"]!.GetValue<int>();
            return new TokenBudget
            {
                TokenizerDisponible = true,
                TotalTokensUsados = tokens,
                MaxTokensContexto = capacity,
                TokensReservadosParaRespuesta = reserve,
                PorcentajeUsado = capacity > 0 ? tokens * 100.0 / capacity : 0,
                AdjuntosExcedenContexto = tokens + reserve > capacity
            };
        }
        catch { return new TokenBudget { TokenizerDisponible = false }; }
    }
}
