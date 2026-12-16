using Alfred.UI.Models;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Alfred.UI.Services;

public sealed partial class AlfredApiClient
{
    private static string DescribeMeasuredResources(JsonNode? resources)
    {
        if (resources is not JsonObject values) return "sin recursos seleccionados";
        var labels = new[] { ("n_batch", "Lote"), ("n_ubatch", "Microlote"),
            ("cache_type_k", "KV K"), ("cache_type_v", "KV V"),
            ("n_threads", "Hilos"), ("n_threads_batch", "Hilos lote") };
        return string.Join(" · ", labels.Where(field => values[field.Item1] != null)
            .Select(field => field.Item2 + " " + values[field.Item1]));
    }

    internal static string DescribeCertificate(JsonNode? network)
    {
        if (network?["active"]?["enabled"]?.GetValue<bool>() != true) return "";
        if (network["certificate"] is not JsonObject cert) return "Certificado sin datos";
        string Date(string field) => cert[field] is JsonValue node && node.TryGetValue<long>(out var seconds)
            && seconds is >= 0 and <= 253402300799
            ? DateTimeOffset.FromUnixTimeSeconds(seconds).ToString("yyyy-MM-dd HH:mm 'UTC'") : "sin datos";
        string state = cert["state"]?.ToString() switch
        {
            "valid" => "vigente", "expired" => "vencido", "not_yet_valid" => "aún no vigente", _ => "sin datos"
        };
        string renewal = cert["renewal_due"]?.GetValue<bool>() == true ? " · renovar pronto" : "";
        return $"Certificado {state}{renewal} · SAN verificado {cert["verified_ip_san"] ?? "sin datos"}" +
            $"\nDesde {Date("not_before_unix")} hasta {Date("not_after_unix")}\nSHA-256 {cert["sha256"] ?? "sin datos"}";
    }

    internal static string DescribeAllocation(JsonObject status)
    {
        if (status["state"]?.ToString() != "loaded" || status["resource_plan"] is not JsonObject plan ||
            plan["allocation_verified"]?.GetValue<bool>() != true || plan["effective"] is not JsonObject effective)
            return "";
        var lines = new List<string>();
        if (plan["effective_context_per_slot"] != null)
            lines.Add($"Contexto por sesión · {plan["effective_context_per_slot"]} tokens · KV {effective["cache_type_k"]}/{effective["cache_type_v"]} · batch {effective["n_batch"]}/{effective["n_ubatch"]}");
        if (plan["context_selection_reason"] is JsonNode decision)
        {
            string Tokens(string key) => plan[key]?.ToString() ?? "sin datos";
            string explanation = decision.ToString() switch
            {
                "explicit_request" => "Se respetó la solicitud explícita",
                "measured_profile_fit" => "El perfil priorizó una asignación calibrada que aún cabe en memoria",
                "larger_current_fit" => "La memoria actual permite estimar una ventana mayor que la calibrada",
                "native_fit" => "La ventana nativa cabe según la estimación",
                "memory_and_placement" => "El ajuste depende de la memoria libre, la reserva y la distribución de capas",
                _ => "Motivo sin identificar"
            };
            lines.Add($"{plan["profile"]} · {explanation}");
            lines.Add($"Nativo {Tokens("native_context_length")} · máximo del runtime {Tokens("runtime_max_context_length")} · mayor candidato estimado {Tokens("largest_estimated_candidate_length")} · contexto de calibración {Tokens("validated_max_context_length")}");
            lines.Add($"Solicitado {(plan["requested_context_length"]?.ToString() == "0" ? "automático" : Tokens("requested_context_length"))} · recomendado {Tokens("recommended_context_length")} · disponibles para entrada y generación {Tokens("available_context_tokens")}");
            lines.Add($"Usados {Tokens("used_context_tokens")} · hilos {effective["n_threads"] ?? "sin datos"}/{effective["n_threads_batch"] ?? "sin datos"} · Flash Attention activa {plan["flash_attention_active"]?.ToString() ?? "desconocida"}");
            if (plan["prefix_checkpoint_bytes"] is JsonNode bytes)
                lines.Add($"Checkpoint · {bytes} bytes · {Tokens("prefix_checkpoint_tokens")} tokens");
            if (plan["prefix_checkpoint_capture_ms"] != null || plan["prefix_checkpoint_restore_ms"] != null)
                lines.Add($"Checkpoint · captura {Tokens("prefix_checkpoint_capture_ms")} ms · restauración {Tokens("prefix_checkpoint_restore_ms")} ms (incluye sincronía)");
            if (plan["calibration_evidence"] is JsonObject evidence)
                lines.Add($"Selección medida · {evidence["workload"] ?? "tarea sin datos"} · {DescribeMeasuredResources(evidence["selected_resources"])} · solo el alcance de la prueba");
            if (plan["calibration_candidate"] is JsonObject calibration)
                lines.Add($"Asignación calibrada · {calibration["allocated_context_length"]} tokens; no implica calidad validada en toda la ventana");
        }
        if (plan["speculative_mode_effective"]?.ToString() == "mtp")
        {
            lines.Add($"MTP activo · profundidad {effective["mtp_draft_tokens"]}");
            if (plan["speculative_metrics"] is JsonObject metrics && metrics["draft_acceptance_rate"] != null)
                lines.Add($"Última generación · {metrics["draft_tokens_accepted"]} de {metrics["draft_tokens_generated"]} candidatos aceptados ({metrics["draft_acceptance_rate"]!.GetValue<double>():P1})");
        }
        else if (plan["speculative_mode_effective"]?.ToString() == "disabled")
            lines.Add(plan["speculative_fallback_reason"] is JsonNode reason
                ? $"Generación convencional · {reason}" : "Generación convencional");
        return string.Join(Environment.NewLine, lines);
    }

    internal static string DescribeCalibration(JsonObject result)
    {
        var lines = new List<string> { $"Registro {result["state"] ?? "sin datos"} · selección {result["workload"] ?? "sin datos"} · presupuesto {result["generation_budget"] ?? "sin datos"}" };
        if(result["selection_criterion"] is JsonNode criterion)
            lines.Add($"Criterio de Server: {criterion} · candidatos elegibles {result["eligible_candidates"]} · frontera {result["frontier_candidates"]}. Solo cambian los campos declarados automáticos.");
        if (result["last_run"] is JsonObject last)
        {
            // The server's completed counter includes the warmup; held-out
            // validation has a separate counter and must not inflate measures.
            int measured = Math.Max(0, (last["completed"]?.GetValue<int>() ?? 0)
                - (last["warmups"]?.GetValue<int>() ?? 0));
            lines.Add($"Ejecución {last["state"]} · tarea {last["workload"] ?? "sin datos"} · presupuesto {last["generation_budget"] ?? "sin datos"} · {last["stage"] ?? "sin etapa"} · {measured}/{last["repetitions"] ?? 5} medidas · validación independiente {last["validation_status"] ?? "pendiente"}");
            if (last["isolation"]?.ToString() == "ephemeral_resources") lines.Add("Candidatos aislados; preferencias conservadas.");
            if (last["reason"] is JsonNode reason) lines.Add("Resultado · " + reason);
        }
        if (result["record"] is JsonObject record)
        {
            lines.Add($"Contexto asignado {record["allocated_context"]} · {record["verified_repetitions"]} medidas verificadas · {record["validation_status"]}");
            var occupancies = record["samples"]?.AsArray().OfType<JsonObject>()
                .Select(sample => sample["prompt_occupancy"]?.GetValue<double>()).OfType<double>().ToArray() ?? [];
            if (occupancies.Length > 0) lines.Add($"Ocupación medida {occupancies.Min():P1}–{occupancies.Max():P1}");
            if (record["resource_inputs"] != null) lines.Add("Recursos medidos · " + DescribeMeasuredResources(record["resource_inputs"]));
        }
        else lines.Add("Sin registro compatible: se conserva la configuración de respaldo.");
        lines.Add("La calidad corresponde a la tarea y ocupación medidas; no valida toda la ventana.");
        return string.Join(Environment.NewLine, lines);
    }

    public async Task<ServerAdminSnapshot> GetServerAdminSnapshotAsync(CancellationToken cancellationToken = default)
    {
        var profile = Profile;
        string root = profile.ServerRoot.AbsoluteUri;
        var session = _session ?? await AdminAsync("api/v1/session", cancellationToken: cancellationToken);
        bool scope(string name) => session["scopes"]?.AsArray().Any(item => item?.GetValue<string>() == name) == true;
        if (!scope("system:read")) throw new UnauthorizedAccessException("La sección Servidor requiere el permiso system:read.");
        var statusTask = AdminAsync("api/v1/system/status", cancellationToken: cancellationToken);
        var modelsTask = scope("models:read")
            ? AdminAsync("api/v1/models", cancellationToken: cancellationToken)
            : Task.FromResult(new JsonObject());
        var resourcesTask = AdminAsync("api/v1/system/resources", cancellationToken: cancellationToken);
        var policyTask = AdminAsync("api/v1/system/settings", cancellationToken: cancellationToken);
        var downloadsTask = scope("models:download")
            ? AdminAsync("api/v1/downloads", cancellationToken: cancellationToken)
            : Task.FromResult(new JsonObject());
        await Task.WhenAll(statusTask, modelsTask, resourcesTask, policyTask, downloadsTask);
        if (!ReferenceEquals(profile, Profile) || Profile.ServerRoot.AbsoluteUri != root)
            throw new OperationCanceledException("La conexión cambió durante la consulta.", cancellationToken);
        _session = session;
        var status = await statusTask;
        var resources = await resourcesTask;
        var result = new ServerAdminSnapshot
        {
            ServerRoot = root, State = status["state"]?.GetValue<string>() ?? "unknown",
            LoadedModelId = status["loaded_model"]?.GetValue<string>(),
            CalibrationApi = status["calibration_api"]?.GetValue<int>() ?? 0,
            CalibrationAvailable = status["calibration_api"]?.GetValue<int>() >= 1 && scope("models:read"),
            CanCalibrate = status["calibration_api"]?.GetValue<int>() >= 3 && scope("calibration:manage") && scope("models:manage") && scope("inference:execute"),
            ActiveRequests = status["scheduler"]?["active"]?.GetValue<int>(),
            QueuedRequests = status["scheduler"]?["queued"]?.GetValue<int>(),
            EngineRevision = status["llama_commit"]?.GetValue<string>(),
            PrivateNetwork = status["private_network"] as JsonObject,
            OpenSsl = status["openssl"]?.GetValue<string>(),
            BinarySha256 = status["binary_sha256"]?.GetValue<string>(),
            AllocationDetail = DescribeAllocation(status),
            Backend = status["backend"]?.GetValue<string>() ?? "unknown",
            Version = status["version"]?.GetValue<string>() ?? "unknown",
            Offline = status["offline"]?.GetValue<bool>() ?? false,
            UptimeSeconds = status["uptime_seconds"]?.GetValue<double>() ?? 0,
            CanManageModels = scope("models:manage"), CanManageSystem = scope("system:manage"),
            IdleTimeoutSeconds = (await policyTask)["model_idle_timeout_seconds"]!.GetValue<int>(),
            GpuName = resources["gpu"]?["device_name"]?.GetValue<string>(),
            VramUsedMb = resources["gpu"]?["vram_used_mb"]?.GetValue<double>(),
            VramTotalMb = resources["gpu"]?["vram_total_mb"]?.GetValue<double>(),
            RamAvailableBytes = resources["ram_available_bytes"]?.GetValue<long>(),
            RamTotalBytes = resources["ram_total_bytes"]?.GetValue<long>()
        };
        foreach (var entry in (await modelsTask)["data"]?.AsArray() ?? [])
        {
            if (entry == null) continue;
            string id = entry["id"]!.GetValue<string>();
            string publicId = entry["public_id"]?.GetValue<string>() ?? id;
            bool loaded = !result.IsBusy && (result.LoadedModelId == id || result.LoadedModelId == publicId);
            bool installed = entry["installed"]?.GetValue<bool>() ?? false;
            result.Models.Add(new ServerAdminModel
            {
                Id = publicId, AdminId = entry["admin_id"]!.GetValue<string>(),
                DisplayName = GetModelDisplayName(publicId, entry["display_name"]?.GetValue<string>() ?? entry["filename"]?.GetValue<string>()),
                Installed = installed, Loaded = result.IsBusy ? null : loaded,
                CanManage = result.CanManageModels,
                CanLoad = result.CanManageModels && result.IsIdle && installed && !loaded,
                CanUnload = result.CanManageModels && result.IsIdle && loaded
            });
        }
        foreach (var job in (await downloadsTask)["data"]?.AsArray() ?? [])
        {
            if (job == null) continue;
            string state = job["state"]!.GetValue<string>();
            if (state is "completed" or "cancelled") continue;
            var files = job["files"]?.AsArray() ?? [];
            var lines = files.OfType<JsonObject>().Select(file =>
                $"{file["filename"]} · {file["downloaded"]?.GetValue<long>() ?? 0:N0} / {file["size_bytes"]?.GetValue<long>() ?? 0:N0} bytes");
            string phase = state == "downloading" ? job["phase"]?.GetValue<string>() ?? state : state;
            result.Downloads.Add(new ServerDownload
            {
                Id = job["id"]!.GetValue<string>(), Filename = job["filename"]?.ToString() ?? "",
                State = state, Detail = string.Join(Environment.NewLine,
                    new[] { phase, job["error_message"]?.ToString() }.Concat(lines).Where(line => !string.IsNullOrEmpty(line)))
            });
        }
        if (result.LoadedModel is ServerAdminModel loadedModel) result.LoadedModelId = loadedModel.Id;
        return result;
    }

    public Task<JsonObject> ReadCalibrationAsync(string adminId, CancellationToken token)
        => AdminAsync(ServerModelRoute(adminId) + "/calibration", cancellationToken: token);
    public Task<JsonObject> RunCalibrationAsync(string adminId, CancellationToken token) => RunCalibrationAsync(adminId,"short_chat",96,token);
    public Task<JsonObject> RunCalibrationAsync(string adminId, string workload, int budget, CancellationToken token)
        => RunCalibrationAsync(adminId,workload,budget,new JsonObject(),token);
    public async Task<JsonObject> RunCalibrationAsync(string adminId, string workload, int budget, JsonObject resources, CancellationToken token)
    {
        var profile = Profile;
        var status = await AdminAsync("api/v1/system/status", cancellationToken: token);
        if (!ReferenceEquals(profile, Profile)) throw new OperationCanceledException("La conexión cambió.", token);
        if (status["calibration_api"]?.GetValue<int>() is not >= 3)
            throw new InvalidOperationException("Medir requiere Server 1.0.15 o posterior con calibración aislada.");
        // The explicit private-candidate field also makes API 1 reject the
        // request if an older server replaces this process after the probe.
        var manifest=await AdminAsync(ServerModelRoute(adminId),cancellationToken:token);
        if (!ReferenceEquals(profile, Profile)) throw new OperationCanceledException("La conexión cambió.", token);
        return await AdminAsync(ServerModelRoute(adminId) + "/calibration/run", HttpMethod.Post,
            new JsonObject { ["resources"] = resources.DeepClone(), ["expected_revision"]=manifest["revision"]!.DeepClone(), ["workload"] = workload, ["max_completion_tokens"] = budget }, token);
    }
    public Task<JsonObject> CancelCalibrationAsync(string adminId, CancellationToken token)
        => AdminAsync(ServerModelRoute(adminId) + "/calibration/cancel", HttpMethod.Post, new JsonObject(), token);

    public Task<JsonObject> ResumeDownloadAsync(string id, CancellationToken token)
    {
        if (!Regex.IsMatch(id, "^dl_[a-f0-9]{16}$")) throw new ArgumentException("ID de descarga inválido.");
        return AdminAsync("api/v1/downloads/" + id + "/resume", HttpMethod.Post, new JsonObject(), token);
    }

    private static string ServerModelRoute(string adminId)
    {
        if (adminId == null || !Regex.IsMatch(adminId, "^mdl_[a-f0-9]{16}$", RegexOptions.CultureInvariant))
            throw new ArgumentException("ID administrativo de modelo inválido.", nameof(adminId));
        return "api/v1/models/" + adminId;
    }

    public Task<JsonObject> LoadServerModelAsync(string adminId, CancellationToken cancellationToken = default)
        => AdminAsync(ServerModelRoute(adminId) + "/load", HttpMethod.Post, new JsonObject(), cancellationToken);

    public Task<JsonObject> UnloadServerModelAsync(string adminId, CancellationToken cancellationToken = default)
        => AdminAsync(ServerModelRoute(adminId) + "/unload", HttpMethod.Post, new JsonObject(), cancellationToken);

    public Task<JsonObject> StagePrivateNetworkAsync(bool enable, string host, double port, string allowed, CancellationToken token)
    {
        if (!Profile.ServerRoot.IsLoopback) throw new InvalidOperationException("Usa una conexión local directa.");
        var body = new JsonObject { ["enabled"] = enable };
        if (enable)
        {
            if (!double.IsFinite(port) || port != Math.Truncate(port) || port is < 1 or > 65535)
                throw new ArgumentException("El puerto debe estar entre 1 y 65535.");
            body["host"] = host.Trim();
            body["port"] = (int)port;
            var clients = new JsonArray();
            foreach (string ip in allowed.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
                clients.Add(ip);
            body["allowed_clients"] = clients;
        }
        return AdminAsync("api/v1/system/private-network", HttpMethod.Patch, body, token);
    }

    public Task<JsonObject> SetServerIdleTimeoutAsync(int seconds, CancellationToken cancellationToken = default)
    {
        if (seconds is < 0 or > 86400) throw new ArgumentOutOfRangeException(nameof(seconds), "Usa entre 0 y 86400 segundos.");
        return AdminAsync("api/v1/system/settings", HttpMethod.Patch,
            new JsonObject { ["model_idle_timeout_seconds"] = seconds }, cancellationToken);
    }
}
