using System.Text.Json;
using System.Text.Json.Nodes;
using System.Security.Cryptography;
using System.Text;
using Alfred.UI.Models;
namespace Alfred.UI.Services;

public sealed partial class AlfredApiClient
{
    public event EventHandler? ModelDisplayNameChanged;

    private string DisplayNameKey(string modelId) => Profile.ServerRoot.AbsoluteUri + "|" + modelId;

    public string? GetModelDisplayNameOverride(string modelId)
    {
        var entry = _models.GetValueOrDefault(modelId);
        string primary = DisplayNameKey(entry?["public_id"]?.GetValue<string>() ?? modelId);
        string previous = DisplayNameKey(entry?["id"]?.GetValue<string>() ?? modelId);
        return _store.Read(state => state.ModelDisplayNames.GetValueOrDefault(primary)
            ?? state.ModelDisplayNames.GetValueOrDefault(previous));
    }

    public string GetModelDisplayName(string modelId, string? filename = null)
    {
        string? saved = GetModelDisplayNameOverride(modelId);
        if (!string.IsNullOrWhiteSpace(saved)) return saved;
        var manifest = _models.GetValueOrDefault(modelId);
        filename ??= manifest?["display_name"]?.GetValue<string>() ?? manifest?["filename"]?.GetValue<string>();
        if (string.IsNullOrWhiteSpace(filename)) return modelId;
        return filename.EndsWith(".gguf", StringComparison.OrdinalIgnoreCase) ? filename[..^5] : filename;
    }

    public void SetModelDisplayName(string modelId, string? displayName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modelId);
        string name = displayName?.Trim() ?? "";
        if (name.Length > 80 || name.Any(char.IsControl))
            throw new ArgumentException("Usa hasta 80 caracteres, sin saltos de línea ni caracteres de control.");
        var entry = _models.GetValueOrDefault(modelId);
        string key = DisplayNameKey(entry?["public_id"]?.GetValue<string>() ?? modelId);
        string previous = DisplayNameKey(entry?["id"]?.GetValue<string>() ?? modelId);
        _store.Update(state =>
        {
            state.ModelDisplayNames.Remove(previous);
            if (name.Length == 0) state.ModelDisplayNames.Remove(key);
            else state.ModelDisplayNames[key] = name;
            return true;
        });
        ModelDisplayNameChanged?.Invoke(this, EventArgs.Empty);
    }

    public Task<JsonObject> ImportServerModelAsync(string serverPath, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(serverPath);
        string path = serverPath.Trim();
        // This is a path on Server. Do not resolve or case-fold it using the
        // Desktop filesystem; remote hosts can use different path semantics.
        string id = "local/desktop-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(path)))[..24].ToLowerInvariant();
        return AdminAsync("api/v1/models/import", HttpMethod.Post,
            new JsonObject { ["id"] = id, ["path"] = path }, cancellationToken);
    }

    public async Task<List<ModelInfo>> ListModelsAsync(bool includeEstimates = false)
    {
        var catalog = await AdminAsync("v1/models");
        var result = new List<ModelInfo>();
        _models.Clear();
        try
        {
            var installed = await AdminAsync("api/v1/models");
            foreach (var item in (installed["data"]?.AsArray() ?? []).OfType<JsonObject>())
            {
                string internalId = item["id"]!.GetValue<string>();
                _models[internalId] = item;
                if (item["public_id"]?.GetValue<string>() is string publicId)
                    _models[publicId] = item;
            }
        }
        catch (ServerApiException error) when (error.Status is 403 or 404) { }
        foreach (var model in catalog["data"]?.AsArray() ?? [])
        {
            string id = model!["id"]!.GetValue<string>();
            var manifest = _models.GetValueOrDefault(id);
            long size = manifest?["total_size_bytes"]?.GetValue<long>() ?? 0;
            var estimate = includeEstimates && size > 0 && HasScope("system:read")
                ? await EstimateModelAsync(size) : null;
            result.Add(new ModelInfo
            {
                Name = id, Path = id, DisplayName = GetModelDisplayName(id, model["display_name"]?.GetValue<string>()),
                Architecture = manifest?["metadata"]?["architecture"]?.GetValue<string>(),
                Quantization = manifest?["metadata"]?["quantization"]?.GetValue<string>(),
                MtpMarker = manifest?["metadata"]?["mtp_head_marker"]?["status"]?.GetValue<string>(),
                SpeculativeMode = manifest?["metadata"]?["speculative_decoding"]?["mode"]?.GetValue<string>(),
                FileCount = manifest?["files"]?.AsArray().Count,
                Loaded = manifest?["loaded"]?.GetValue<bool>(),
                SizeBytes = size, SizeGb = Math.Round(size / 1073741824.0, 2),
                Estimate = estimate?.Estimate, CanDelete = _models.ContainsKey(id) && HasScope("models:delete")
            });
        }
        if (Profile.Model.Length == 0 && result.Count > 0) Profile.Model = result[0].Name;
        return result;
    }
    public async Task<ModelStatus?> GetModelStatusAsync()
    {
        try
        {
            await ListModelsAsync();
            if (Profile.Model.Length == 0) return new ModelStatus { ModelConfigured = false };
            var model = await AdminAsync("v1/models/" + string.Join('/', Profile.Model.Split('/').Select(Uri.EscapeDataString)));
            var metadata = _models.GetValueOrDefault(Profile.Model);
            var capabilities = model["alfred"]?["capabilities"];
            return new ModelStatus
            {
                ModelConfigured = true,
                LlmModel = Profile.Model,
                LlmLoaded = metadata?["loaded"]?.GetValue<bool>() ?? false,
                Chat = capabilities?.Deserialize<ModelChatCapabilities>(JsonOptions),
                Runtime = metadata?["resources"]?.Deserialize<ModelRuntime>(JsonOptions)
            };
        }
        catch { return null; }
    }
    private async Task<JsonObject> Installed(string model)
    {
        if (!_models.ContainsKey(model)) await ListModelsAsync();
        if (_models.TryGetValue(model, out var result)) return result;
        throw new IOException("El modelo no tiene registro administrativo local.");
    }
    public async Task<(bool Success, string Error)> DeleteModelAsync(string modelName)
    {
        try { var model = await Installed(modelName); await AdminAsync("api/v1/models/" + model["admin_id"]!.GetValue<string>(), HttpMethod.Delete); _models.TryRemove(modelName, out _); return (true, ""); }
        catch (Exception error) { return (false, error.Message); }
    }
    public async Task<(bool Success, string Error, string Warning)> ChangeModelAsync(string modelPath)
    {
        try
        {
            if (!modelPath.StartsWith("local/", StringComparison.Ordinal))
                throw new IOException("Selecciona un ID del catálogo del servidor; importa archivos mediante su API administrativa.");
            await AdminAsync("v1/models/" + string.Join('/', modelPath.Split('/').Select(Uri.EscapeDataString)));
            if (HasScope("models:manage")) { var model = await Installed(modelPath); await AdminAsync("api/v1/models/" + model["admin_id"]!.GetValue<string>() + "/load", HttpMethod.Post, new JsonObject()); }
            Profile.Model = modelPath; return (true, "", HasScope("models:manage") ? "" : "Carga por demanda al enviar la primera consulta.");
        }
        catch (Exception error) { return (false, error.Message, ""); }
    }
    public async Task<(bool Success, bool Busy, string Message)> UnloadModelAsync()
    {
        try { var model = await Installed(Profile.Model); await AdminAsync("api/v1/models/" + model["admin_id"]!.GetValue<string>() + "/unload", HttpMethod.Post, new JsonObject()); return (true, false, "Modelo descargado del servidor."); }
        catch (Exception error) { return (false, false, error.Message); }
    }
    public async Task<ModelConfig?> GetModelConfigAsync()
    {
        var config = new ModelConfig { MaxTokens = 512, ThinkingEnabled = false };
        try
        {
            var publicModel = await AdminAsync("v1/models/" + string.Join('/', Profile.Model.Split('/').Select(Uri.EscapeDataString)));
            var values = JsonSerializer.SerializeToNode(config)!.AsObject();
            if (publicModel["alfred"]?["defaults"] is JsonObject defaults)
                foreach (var item in defaults) if (item.Key != "seed" || item.Value != null) values[item.Key] = item.Value?.DeepClone();
            if (publicModel["alfred"]?["configured_resources"] is JsonObject configured)
                foreach (var item in configured) values[item.Key] = item.Value?.DeepClone();
            config = values.Deserialize<ModelConfig>(JsonOptions) ?? config;
            if (_models.TryGetValue(Profile.Model, out var model) && model["resources"] is JsonObject resources)
            {
                var combined = JsonSerializer.SerializeToNode(config)!.AsObject();
                foreach (var item in resources) combined[item.Key] = item.Value?.DeepClone();
                config = combined.Deserialize<ModelConfig>(JsonOptions) ?? config;
            }
            var context = publicModel["alfred"]?["context"];
            config.ContextLimit = context?["administrative_limit"]?.GetValue<int>() ?? 131072;
            config.ContextSummary = $"Perfil guardado · {config.LoadProfile}   Configurado · {(config.NCtx == 0 ? "Auto" : config.NCtx.ToString("N0"))}" +
                $"   Recomendado · {context?["recommended"]?.ToString() ?? "pendiente"}   Asignado · {context?["effective"]?.ToString() ?? "sin cargar"}";
        }
        catch { }
        if (Preferences is ModelConfig preferences)
        {
            config.Temperature = preferences.Temperature; config.TopP = preferences.TopP; config.TopK = preferences.TopK;
            config.MinP = preferences.MinP; config.RepeatPenalty = preferences.RepeatPenalty; config.RepeatLastN = preferences.RepeatLastN;
            config.MaxTokens = preferences.MaxTokens; config.Seed = preferences.Seed;
        }
        return config;
    }
    public Task<VerifiedModelProfileResponse?> GetVerifiedModelProfileAsync(string modelName)
    {
        var saved = _store.Read(state => state.ModelPreferences.GetValueOrDefault(Profile.ServerRoot.AbsoluteUri + "|" + modelName));
        return Task.FromResult<VerifiedModelProfileResponse?>(new() { Profile = saved == null ? null : new VerifiedModelProfile { SchemaVersion = 1, Settings = saved } });
    }
    public Task<(bool Success, bool NeedsReload, string? Error)> SetModelConfigAsync(ModelConfig config)
    {
        if (Profile.Model.Length == 0) return Task.FromResult((false, false, (string?)"Selecciona un modelo disponible."));
        if (!float.IsFinite(config.Temperature) || !float.IsFinite(config.TopP) || !float.IsFinite(config.MinP) || !float.IsFinite(config.RepeatPenalty)
            || config.Temperature is < 0 or > 2 || config.TopP is < 0 or > 1 || config.MinP is < 0 or > 1 || config.TopK is < 0 or > 100000
            || config.RepeatLastN is < -1 or > 131072 || config.MaxTokens is < 1 or > 8192 || config.Seed < -1 || config.RepeatPenalty is < 0.5f or > 2)
            return Task.FromResult((false, false, (string?)"Parámetros de sampling inválidos."));
        _store.Update(state => { state.ModelPreferences[PreferencesKey] = config; return true; }); return Task.FromResult((true, false, (string?)null));
    }
    public async Task SetServerResourcesAsync(ModelConfig config)
    {
        var model = await Installed(Profile.Model);
        var settings = new JsonObject
        {
            ["n_batch"] = config.NBatch,
            ["n_ubatch"] = config.NUbatch,
            ["n_threads"] = config.NThreads,
            ["n_threads_batch"] = config.NThreadsBatch,
            ["flash_attn"] = config.FlashAttn,
            ["offload_kqv"] = config.OffloadKqv,
            ["cache_type_k"] = config.CacheTypeK,
            ["cache_type_v"] = config.CacheTypeV,
            ["use_mmap"] = config.UseMmap,
            ["use_mlock"] = config.UseMlock
        };
        if (config.LoadProfile != "keep") settings["load_profile"] = config.LoadProfile;
        if (config.LoadProfile == "manual")
        {
            settings["n_ctx"] = config.NCtx;
            settings["n_gpu_layers"] = config.NGpuLayers;
        }
        var saved = await AdminAsync("api/v1/models/" + model["admin_id"]!.GetValue<string>() + "/settings", HttpMethod.Patch, settings);
        if (saved["resources"] is JsonObject resources) model["resources"] = resources.DeepClone();
    }
    public async Task<ModelEstimateResponse?> EstimateModelAsync(long? modelSizeBytes = null, int? nCtx = null)
    { try { return (await AdminAsync("api/v1/models/estimate", HttpMethod.Post, new JsonObject { ["model_size_bytes"] = modelSizeBytes, ["n_ctx"] = nCtx })).Deserialize<ModelEstimateResponse>(JsonOptions); } catch { return null; } }
    public async Task<AutoTuneResult?> GetAutoTuneAsync(string? modelPath = null)
    { try { return (await AdminAsync("api/v1/models/estimate", HttpMethod.Post, new JsonObject { ["model_id"] = modelPath ?? Profile.Model }))["recommendation"]?.Deserialize<AutoTuneResult>(JsonOptions); } catch { return null; } }
    public async Task<GpuStatus?> GetGpuStatusAsync()
    { try { return (await AdminAsync("api/v1/system/resources"))["gpu"]?.Deserialize<GpuStatus>(JsonOptions); } catch { return null; } }
    public async Task<GpuReport?> GetGpuReportAsync()
    { var gpu = await GetGpuStatusAsync(); return gpu == null ? null : new GpuReport { HasCuda = gpu.HasCuda, Report = JsonSerializer.Serialize(gpu, new JsonSerializerOptions { WriteIndented = true }) }; }
}
