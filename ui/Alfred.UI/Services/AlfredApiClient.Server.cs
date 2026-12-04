using Alfred.UI.Models;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Alfred.UI.Services;

public sealed partial class AlfredApiClient
{
    public async Task<ServerAdminSnapshot> GetServerAdminSnapshotAsync(CancellationToken cancellationToken = default)
    {
        var profile = Profile;
        string root = profile.ServerRoot.AbsoluteUri;
        var session = _session ?? await AdminAsync("api/v1/session", cancellationToken: cancellationToken);
        bool scope(string name) => session["scopes"]?.AsArray().Any(item => item?.GetValue<string>() == name) == true;
        if (!scope("system:read")) throw new UnauthorizedAccessException("La sección Servidor requiere el permiso system:read.");
        var statusTask = AdminAsync("api/v1/system/status", cancellationToken: cancellationToken);
        var modelsTask = AdminAsync("api/v1/models", cancellationToken: cancellationToken);
        var resourcesTask = AdminAsync("api/v1/system/resources", cancellationToken: cancellationToken);
        var policyTask = AdminAsync("api/v1/system/settings", cancellationToken: cancellationToken);
        await Task.WhenAll(statusTask, modelsTask, resourcesTask, policyTask);
        if (!ReferenceEquals(profile, Profile) || Profile.ServerRoot.AbsoluteUri != root)
            throw new OperationCanceledException("La conexión cambió durante la consulta.", cancellationToken);
        _session = session;
        var status = await statusTask;
        var resources = await resourcesTask;
        var result = new ServerAdminSnapshot
        {
            ServerRoot = root, State = status["state"]?.GetValue<string>() ?? "unknown",
            LoadedModelId = status["loaded_model"]?.GetValue<string>(),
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
            bool loaded = !result.IsBusy && result.LoadedModelId == id;
            bool installed = entry["installed"]?.GetValue<bool>() ?? false;
            result.Models.Add(new ServerAdminModel
            {
                Id = id, AdminId = entry["admin_id"]!.GetValue<string>(),
                DisplayName = GetModelDisplayName(id, entry["filename"]?.GetValue<string>()),
                Installed = installed, Loaded = result.IsBusy ? null : loaded,
                CanManage = result.CanManageModels,
                CanLoad = result.CanManageModels && result.IsIdle && installed && !loaded,
                CanUnload = result.CanManageModels && result.IsIdle && loaded
            });
        }
        return result;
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

    public Task<JsonObject> SetServerIdleTimeoutAsync(int seconds, CancellationToken cancellationToken = default)
    {
        if (seconds is < 0 or > 86400) throw new ArgumentOutOfRangeException(nameof(seconds), "Usa entre 0 y 86400 segundos.");
        return AdminAsync("api/v1/system/settings", HttpMethod.Patch,
            new JsonObject { ["model_idle_timeout_seconds"] = seconds }, cancellationToken);
    }
}
