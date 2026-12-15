using System.Text.Json;
using System.Text.Json.Serialization;

namespace Alfred.UI.Models;

// ============================================================================
// Respuestas del backend REST API (localhost:8000)
// ============================================================================

public sealed class HealthResponse
{
    [JsonPropertyName("status")]
    public string Status { get; set; } = "";

    [JsonPropertyName("stats")]
    public object? Stats { get; set; }
}

public sealed class QueryRequest
{
    [JsonPropertyName("history_prefix")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<HistoryMessage>? HistoryPrefix { get; set; }

    [JsonPropertyName("expected_revision")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public long? ExpectedRevision { get; set; }

    [JsonPropertyName("question")]
    public string Question { get; set; } = "";
}

/// <summary>
/// Consulta con texto de archivos adjuntos.
/// </summary>
public sealed class QueryWithAttachmentRequest
{
    [JsonPropertyName("history_prefix")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<HistoryMessage>? HistoryPrefix { get; set; }

    [JsonPropertyName("expected_revision")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public long? ExpectedRevision { get; set; }

    [JsonPropertyName("question")]
    public string Question { get; set; } = "";

    [JsonPropertyName("attached_files")]
    public List<AttachedFileData>? AttachedFiles { get; set; }

    [JsonPropertyName("remember_attachment_names")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool RememberAttachmentNames { get; set; }
}

/// <summary>
/// Nombre del archivo y texto que se incorporará a la consulta.
/// </summary>
public sealed class AttachedFileData
{
    [JsonPropertyName("name")]
    public string Name { get; set; } = "";

    [JsonPropertyName("content")]
    public string Content { get; set; } = "";
}

public sealed class QueryResponse
{
    [JsonPropertyName("termination_reason")]
    public string? TerminationReason { get; set; }

    [JsonPropertyName("prompt_format")]
    public string? PromptFormat { get; set; }

    [JsonPropertyName("reasoning")]
    public string? Reasoning { get; set; }

    [JsonPropertyName("status")]
    public string? Status { get; set; }

    [JsonPropertyName("error_code")]
    public string? ErrorCode { get; set; }

    [JsonPropertyName("error")]
    public string? ErrorMessage { get; set; }

    [JsonPropertyName("user_turn_saved")]
    public bool? UserTurnSaved { get; set; }

    [JsonPropertyName("attachment_names_saved")]
    public bool? AttachmentNamesSaved { get; set; }

    [JsonIgnore]
    public bool RevisionConflict { get; set; }

    [JsonPropertyName("revision")]
    public long? Revision { get; set; }

    [JsonPropertyName("answer")]
    public string Answer { get; set; } = "";

    [JsonPropertyName("from_cache")]
    public bool FromCache { get; set; }

    [JsonPropertyName("cancelled")]
    public bool Cancelled { get; set; }

    [JsonPropertyName("time_ms")]
    public double TimeMs { get; set; }

    [JsonPropertyName("metrics")]
    public JsonElement Metrics { get; set; }

    [JsonPropertyName("conversation_id")]
    public string? ConversationId { get; set; }
}

public sealed class ConversationThread
{
    [JsonIgnore] public string DisplayUpdatedAt => DateTimeOffset.TryParse(UpdatedAt,out var time) ? time.ToLocalTime().ToString("g") : UpdatedAt;
    [JsonPropertyName("id")]
    public string Id { get; set; } = "";

    [JsonPropertyName("title")]
    public string Title { get; set; } = "";

    [JsonPropertyName("created_at")]
    public string CreatedAt { get; set; } = "";

    [JsonPropertyName("updated_at")]
    public string UpdatedAt { get; set; } = "";
}

public sealed class ConversationMessage
{
    [JsonPropertyName("structured_response")]
    public bool StructuredResponse { get; set; }

    [JsonPropertyName("id")]
    public long Id { get; set; }

    [JsonPropertyName("role")]
    public string Role { get; set; } = "";

    [JsonPropertyName("content")]
    public string Content { get; set; } = "";

    [JsonPropertyName("timestamp")]
    public string Timestamp { get; set; } = "";

    [JsonPropertyName("attachment_names")]
    public List<string>? AttachmentNames { get; set; }
}

public sealed class ConversationDetail
{
    [JsonPropertyName("revision")]
    public long? Revision { get; set; }

    [JsonPropertyName("id")]
    public string Id { get; set; } = "";

    [JsonPropertyName("title")]
    public string Title { get; set; } = "";

    [JsonPropertyName("created_at")]
    public string CreatedAt { get; set; } = "";

    [JsonPropertyName("updated_at")]
    public string UpdatedAt { get; set; } = "";

    [JsonPropertyName("messages")]
    public List<ConversationMessage> Messages { get; set; } = [];
}

public sealed class ConversationQueryRequest
{
    [JsonPropertyName("question")]
    public string Question { get; set; } = "";

    [JsonPropertyName("attached_files")]
    public List<AttachedFileData>? AttachedFiles { get; set; }
}

public sealed class ServerAdminSnapshot
{
    public string ServerRoot { get; init; } = "";
    public string State { get; init; } = "unknown";
    public string? LoadedModelId { get; set; }
    public bool CalibrationAvailable { get; init; }
    public int CalibrationApi { get; init; }
    public bool CanCalibrate { get; init; }
    public int? ActiveRequests { get; init; }
    public int? QueuedRequests { get; init; }
    public string? EngineRevision { get; init; }
    public System.Text.Json.Nodes.JsonObject? PrivateNetwork { get; init; }
    public string? OpenSsl { get; init; }
    public string? BinarySha256 { get; init; }
    public string AllocationDetail { get; init; } = "";
    public string Backend { get; init; } = "";
    public string Version { get; init; } = "";
    public bool Offline { get; init; }
    public double UptimeSeconds { get; init; }
    public bool CanManageModels { get; init; }
    public bool CanManageSystem { get; init; }
    public int IdleTimeoutSeconds { get; init; }
    public string? GpuName { get; init; }
    public double? VramUsedMb { get; init; }
    public double? VramTotalMb { get; init; }
    public long? RamAvailableBytes { get; init; }
    public long? RamTotalBytes { get; init; }
    public List<ServerAdminModel> Models { get; } = [];
    public List<ServerDownload> Downloads { get; } = [];
    public bool IsBusy => State is "processing" or "loading" or "calibrating";
    public bool IsIdle => State is "loaded" or "idle";
    public bool CanStartCalibration => CanCalibrate && IsIdle && ActiveRequests == 0 && QueuedRequests == 0;
    public ServerAdminModel? LoadedModel => IsIdle ? Models.FirstOrDefault(model => model.Loaded == true) : null;
}

public sealed class ServerDownload
{
    public string Id { get; init; } = "";
    public string Filename { get; init; } = "";
    public string State { get; init; } = "";
    public string Detail { get; init; } = "";
    public bool CanResume => State is "failed" or "paused";
}

public sealed class ServerAdminModel
{
    public string Id { get; init; } = "";
    public string AdminId { get; init; } = "";
    public string DisplayName { get; init; } = "";
    public bool Installed { get; init; }
    public bool? Loaded { get; init; }
    public bool CanManage { get; init; }
    public bool CanLoad { get; init; }
    public bool CanUnload { get; init; }
    public string StateLabel => !Installed ? "Archivo no disponible" : Loaded == true ? "En memoria de Server" :
        Loaded == false ? "Registrado · fuera de memoria" : "Server ocupado · estado del modelo no confirmado";
}

public sealed class ModelInfo
{
    private string? displayName;
    [JsonIgnore] public string DisplayName { get => displayName ?? Name; set => displayName = value; }
    [JsonIgnore] public bool CanDelete {get;set;}
    [JsonPropertyName("name")]
    public string Name { get; set; } = "";

    [JsonPropertyName("path")]
    public string Path { get; set; } = "";

    [JsonPropertyName("size_bytes")]
    public long SizeBytes { get; set; }

    [JsonPropertyName("size_gb")]
    public double SizeGb { get; set; }

    [JsonPropertyName("estimate")]
    public ModelEstimate? Estimate { get; set; }

    [JsonIgnore]
    public string? Architecture { get; init; }
    [JsonIgnore] public string? Quantization { get; init; }
    [JsonIgnore] public string? MtpMarker { get; init; }
    [JsonIgnore] public string? SpeculativeMode { get; init; }
    [JsonIgnore] public int? FileCount { get; init; }
    [JsonIgnore] public bool? Loaded { get; init; }
    [JsonIgnore] public string ArtifactDescription => string.Join(" · ", new[] {
        Architecture, Quantization, FileCount > 1 ? $"{FileCount} fragmentos" : null,
        Loaded.HasValue ? (Loaded.Value ? "En memoria" : "En disco") : null,
        MtpMarker == "matches_2026_12_07" ? "Cabezal MTP del 7 dic verificado" : null,
        SpeculativeMode == "disabled" ? "Decodificación convencional" : null
    }.Where(value => !string.IsNullOrWhiteSpace(value)));
    [JsonIgnore]
    public string SizeDescription => SizeBytes switch
    {
        <= 0 => "Tamaño no disponible",
        < 1024 => $"{SizeBytes} B",
        < 1048576 => $"{SizeBytes / 1024.0:N2} KiB",
        < 1073741824 => $"{SizeBytes / 1048576.0:N2} MiB",
        _ => $"{SizeBytes / 1073741824.0:N2} GiB"
    };

    [JsonIgnore]
    public string EstimateDescription => ModelEstimate.Describe(Estimate);

}

public sealed class ModelEstimate
{
    [JsonPropertyName("assessment")]
    public string Assessment { get; set; } = "unknown";
    [JsonPropertyName("mode")]
    public string Mode { get; set; } = "unknown";
    [JsonPropertyName("estimated_memory_bytes")]
    public long? EstimatedMemoryBytes { get; set; }
    [JsonPropertyName("reason_codes")]
    public List<string> ReasonCodes { get; set; } = [];

    public static string Describe(ModelEstimate? estimate)
    {
        if (estimate == null) return "Estimación no disponible.";
        string assessment = estimate.Assessment switch
        {
            "likely_fits" => "probablemente compatible",
            "tight" => "recursos ajustados",
            "unlikely" => "poco probable que quepa",
            _ => "compatibilidad desconocida"
        };
        string mode = estimate.Mode switch
        {
            "gpu" => "GPU",
            "cpu" => "CPU y RAM",
            "mixed" => "GPU y RAM",
            _ => "modo desconocido"
        };
        string memory = estimate.EstimatedMemoryBytes is > 0
            ? $"; memoria estimada: {estimate.EstimatedMemoryBytes.Value / 1073741824.0:F1} GiB" : "";
        var limitations = new List<string>();
        var reasons = estimate.ReasonCodes ?? [];
        if (reasons.Contains("model_or_context_unknown")) limitations.Add("faltan datos del modelo o contexto");
        if (reasons.Contains("estimate_overflow")) limitations.Add("no se pudo calcular la memoria");
        if (reasons.Contains("ram_unknown") || reasons.Contains("ram_unknown_for_mixed")) limitations.Add("RAM disponible desconocida");
        if (reasons.Contains("gpu_memory_or_device_unknown")) limitations.Add("memoria GPU desconocida");
        string detail = limitations.Count > 0 ? " " + string.Join("; ", limitations) + "." : "";
        return $"Estimación: {assessment} ({mode}{memory}). No es una garantía.{detail}";
    }
}

public sealed class ModelEstimateResponse
{
    [JsonPropertyName("estimate")]
    public ModelEstimate? Estimate { get; set; }
    [JsonPropertyName("hardware")]
    public AutoTuneHardwareInfo? Hardware { get; set; }
}

public sealed class ModelStatus
{
    [JsonPropertyName("chat")]
    public ModelChatCapabilities? Chat { get; set; }

    [JsonPropertyName("model_configured")]
    public bool? ModelConfigured { get; set; }

    [JsonPropertyName("runtime")]
    public ModelRuntime? Runtime { get; set; }

    [JsonPropertyName("llm_loaded")]
    public bool LlmLoaded { get; set; }

    [JsonPropertyName("llm_model")]
    public string? LlmModel { get; set; }

    [JsonPropertyName("models_dir")]
    public string? ModelsDir { get; set; }
}

public sealed class ModelChatCapabilities
{
    [JsonPropertyName("architecture")]
    public string? Architecture { get; set; }

    [JsonPropertyName("prompt_format")]
    public string? PromptFormat { get; set; }

    [JsonPropertyName("tool_calls")]
    public bool ToolCalls { get; set; }

    [JsonPropertyName("reasoning")]
    public string? Reasoning { get; set; }
}

public sealed class ModelRuntime
{
    [JsonPropertyName("n_ctx")]
    public int? NCtx { get; set; }
    [JsonPropertyName("n_batch")]
    public int? NBatch { get; set; }
    [JsonPropertyName("n_ubatch")]
    public int? NUbatch { get; set; }
    [JsonPropertyName("gpu_layers_requested")]
    public int? GpuLayersRequested { get; set; }
    [JsonPropertyName("gpu_layers_estimated")]
    public int? GpuLayersEstimated { get; set; }
    [JsonPropertyName("mode")]
    public string? Mode { get; set; }
    [JsonPropertyName("fallback_reason")]
    public string? FallbackReason { get; set; }
}

public sealed class GpuStatus
{
    [JsonPropertyName("has_cuda")]
    public bool HasCuda { get; set; }

    [JsonPropertyName("device_name")]
    public string? DeviceName { get; set; }

    [JsonPropertyName("vram_total_mb")]
    public double VramTotalMb { get; set; }

    [JsonPropertyName("vram_used_mb")]
    public double VramUsedMb { get; set; }
}

public sealed class GpuReport
{
    [JsonPropertyName("report")]
    public string Report { get; set; } = "";

    [JsonPropertyName("has_cuda")]
    public bool HasCuda { get; set; }
}

public sealed class SettingItem
{
    [JsonPropertyName("key")]
    public string Key { get; set; } = "";

    [JsonPropertyName("value")]
    public string Value { get; set; } = "";
}

public sealed class EncryptionStatus
{
    [JsonPropertyName("supported")]
    public bool? Supported { get; set; }

    [JsonPropertyName("status")]
    public string? Status { get; set; }

    [JsonPropertyName("enabled")]
    public bool Enabled { get; set; }

    [JsonPropertyName("has_key")]
    public bool HasKey { get; set; }
}

public sealed class ModelConfig
{
    [JsonPropertyName("load_profile")]
    public string LoadProfile { get; set; } = "manual";
    [JsonIgnore]
    public string ContextSummary { get; set; } = "";
    [JsonIgnore]
    public int ContextLimit { get; set; } = 131072;

    [JsonPropertyName("n_ctx")]
    public int NCtx { get; set; } = 4096;

    [JsonPropertyName("n_gpu_layers")]
    public int NGpuLayers { get; set; } = 99;

    [JsonPropertyName("n_batch")]
    public int NBatch { get; set; } = 512;

    [JsonPropertyName("n_threads")]
    public int NThreads { get; set; }

    [JsonPropertyName("temperature")]
    public float Temperature { get; set; } = 0.7f;

    [JsonPropertyName("top_p")]
    public float TopP { get; set; } = 0.9f;

    [JsonPropertyName("max_tokens")]
    public int MaxTokens { get; set; } = 2048;

    [JsonPropertyName("seed")]
    public int Seed { get; set; } = -1;

    // ---- Tuning avanzado ----
    [JsonPropertyName("n_ubatch")]
    public int NUbatch { get; set; }

    [JsonPropertyName("n_threads_batch")]
    public int NThreadsBatch { get; set; }

    [JsonPropertyName("flash_attn")]
    public int FlashAttn { get; set; } = -1;

    [JsonPropertyName("offload_kqv")]
    public bool OffloadKqv { get; set; } = true;

    [JsonPropertyName("use_mmap")]
    public bool UseMmap { get; set; } = true;

    [JsonPropertyName("use_mlock")]
    public bool UseMlock { get; set; } = false;

    [JsonPropertyName("cache_type_k")]
    public string CacheTypeK { get; set; } = "f16";

    [JsonPropertyName("cache_type_v")]
    public string CacheTypeV { get; set; } = "f16";

    [JsonPropertyName("top_k")]
    public int TopK { get; set; } = 40;

    [JsonPropertyName("min_p")]
    public float MinP { get; set; } = 0.05f;

    [JsonPropertyName("repeat_penalty")]
    public float RepeatPenalty { get; set; } = 1.10f;

    [JsonPropertyName("repeat_last_n")]
    public int RepeatLastN { get; set; } = 64;

    [JsonPropertyName("thinking_enabled")]
    public bool ThinkingEnabled { get; set; } = true;
}

public sealed class ModelConfigSaveResponse
{
    [JsonPropertyName("status")]
    public string Status { get; set; } = "";

    [JsonPropertyName("needs_reload")]
    public bool NeedsReload { get; set; }
}

public sealed class VerifiedModelProfileResponse
{
    [JsonPropertyName("profile")]
    public VerifiedModelProfile? Profile { get; set; }
}

public sealed class VerifiedModelProfile
{
    [JsonPropertyName("schema_version")]
    public int SchemaVersion { get; set; }

    [JsonPropertyName("settings")]
    public ModelConfig? Settings { get; set; }
}

public sealed class AutoTuneHardwareInfo
{
    [JsonPropertyName("gpu_count")]
    public int? GpuCount { get; set; }
    [JsonPropertyName("gpu_total_bytes")]
    public long? GpuTotalBytes { get; set; }
    [JsonPropertyName("gpu_free_bytes")]
    public long? GpuFreeBytes { get; set; }
    [JsonPropertyName("ram_total_bytes")]
    public long? RamTotalBytes { get; set; }
    [JsonPropertyName("ram_available_bytes")]
    public long? RamAvailableBytes { get; set; }

    [JsonPropertyName("gpu_available")]
    public bool GpuAvailable { get; set; }

    [JsonPropertyName("vram_total_mb")]
    public long VramTotalMb { get; set; }

    [JsonPropertyName("vram_free_mb")]
    public long VramFreeMb { get; set; }

    [JsonPropertyName("cpu_cores")]
    public int CpuCores { get; set; }

    [JsonPropertyName("device_name")]
    public string DeviceName { get; set; } = "";

    [JsonPropertyName("model_size_mb")]
    public long ModelSizeMb { get; set; }
}

public sealed class AutoTuneResult
{
    [JsonPropertyName("estimate")]
    public ModelEstimate? Estimate { get; set; }

    [JsonPropertyName("n_ctx")]
    public int NCtx { get; set; }

    [JsonPropertyName("n_gpu_layers")]
    public int NGpuLayers { get; set; }

    [JsonPropertyName("n_batch")]
    public int NBatch { get; set; }

    [JsonPropertyName("n_threads")]
    public int NThreads { get; set; }

    [JsonPropertyName("max_tokens")]
    public int MaxTokens { get; set; }

    [JsonPropertyName("n_ubatch")]
    public int NUbatch { get; set; }

    [JsonPropertyName("flash_attn")]
    public int FlashAttn { get; set; } = -1;

    [JsonPropertyName("offload_kqv")]
    public bool OffloadKqv { get; set; } = true;

    [JsonPropertyName("cache_type_k")]
    public string CacheTypeK { get; set; } = "f16";

    [JsonPropertyName("cache_type_v")]
    public string CacheTypeV { get; set; } = "f16";

    [JsonPropertyName("hardware")]
    public AutoTuneHardwareInfo? Hardware { get; set; }
}

public sealed class ErrorResponse
{
    [JsonPropertyName("error")]
    public string Error { get; set; } = "";
}

// ============================================================================
// Tokens
// ============================================================================
public sealed class TokenBreakdown
{
    [JsonPropertyName("system")]
    public int System { get; set; }

    [JsonPropertyName("user_messages")]
    public int UserMessages { get; set; }

    [JsonPropertyName("assistant_messages")]
    public int AssistantMessages { get; set; }

    [JsonPropertyName("tools")]
    public int Tools { get; set; }

    [JsonPropertyName("files")]
    public int Files { get; set; }
}

public sealed class TokenBudget
{
    [JsonPropertyName("total_tokens_usados")]
    public int TotalTokensUsados { get; set; }

    [JsonPropertyName("max_tokens_contexto")]
    public int MaxTokensContexto { get; set; }

    [JsonPropertyName("tokens_reservados_para_respuesta")]
    public int TokensReservadosParaRespuesta { get; set; }

    [JsonPropertyName("tokenizer_disponible")]
    public bool? TokenizerDisponible { get; set; }

    [JsonPropertyName("porcentaje_usado")]
    public double PorcentajeUsado { get; set; }

    [JsonPropertyName("adjuntos_exceden_contexto")]
    public bool? AdjuntosExcedenContexto { get; set; }

    [JsonPropertyName("breakdown")]
    public TokenBreakdown Breakdown { get; set; } = new();
}

// ============================================================================
// PDF extraction
// ============================================================================
public sealed class PdfExtractResponse
{
    [JsonPropertyName("filename")]
    public string Filename { get; set; } = "";

    [JsonPropertyName("pages")]
    public int Pages { get; set; }

    [JsonPropertyName("total_tokens")]
    public int? TotalTokens { get; set; }

    [JsonPropertyName("text")]
    public string Text { get; set; } = "";

    [JsonPropertyName("chunks")]
    public List<PdfExtractChunk> Chunks { get; set; } = [];
}

public sealed class PdfExtractChunk
{
    [JsonPropertyName("page_start")]
    public int PageStart { get; set; }

    [JsonPropertyName("page_end")]
    public int PageEnd { get; set; }

    [JsonPropertyName("text")]
    public string Text { get; set; } = "";
}

public sealed class HistoryMessage
{
    [JsonPropertyName("role")]
    public string Role { get; set; } = "";
    [JsonPropertyName("content")]
    public string Content { get; set; } = "";

    [JsonPropertyName("attachment_names")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<string>? AttachmentNames { get; set; }
}
