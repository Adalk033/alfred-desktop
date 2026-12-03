using System.Diagnostics;
namespace Alfred.UI.Services;

// A connection monitor. The shared Server outlives this window.
public sealed class BackendProcessManager : IDisposable
{
    private readonly AlfredApiClient api;
    private readonly SemaphoreSlim operations = new(1, 1);
    private bool disposed;
    public event EventHandler<string>? StatusChanged;
    public bool IsApiReady { get; private set; }
    public bool IsRunning => IsApiReady;
    public BackendProcessManager(AlfredApiClient client) { api = client; }
    public async Task<bool> StartAsync()
    {
        await operations.WaitAsync();
        try
        {
            if (disposed) return false;
            StatusChanged?.Invoke(this, "starting");
            if (!await api.IsHealthyAsync() && api.Profile.AutoStart)
            {
                var profile = api.Profile;
                if (!profile.IsLocal || !File.Exists(profile.ServerExecutable) || !File.Exists(profile.ServerConfig))
                    throw new IOException("Configura un Server local instalado y su archivo de configuración.");
                var info = new ProcessStartInfo(profile.ServerExecutable) { UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden };
                info.ArgumentList.Add("serve"); info.ArgumentList.Add("--config"); info.ArgumentList.Add(profile.ServerConfig);
                // Do not attach a kill-on-close job or retain redirected pipes.
                using var launched = Process.Start(info) ?? throw new IOException("No se pudo iniciar Server.");
                for (int i = 0; i < 100 && !disposed; ++i)
                { if (await api.IsHealthyAsync()) break; await Task.Delay(150); }
            }
            IsApiReady = !disposed && await api.RefreshSessionAsync() && await api.IsHealthyAsync();
            if (IsApiReady) { await api.ListModelsAsync(); StatusChanged?.Invoke(this, "running"); }
            else StatusChanged?.Invoke(this, "error: revisa URL y clave en Configuración → Conexión.");
            return IsApiReady;
        }
        catch (Exception error) { IsApiReady = false; StatusChanged?.Invoke(this, "error: " + error.Message); return false; }
        finally { operations.Release(); }
    }
    public Task StopAsync() { IsApiReady = false; StatusChanged?.Invoke(this, "stopped"); return Task.CompletedTask; }
    public void Dispose() { disposed = true; IsApiReady = false; }
}
