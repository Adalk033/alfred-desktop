using Alfred.UI.Models;
using Alfred.UI.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;

namespace Alfred.UI.Pages;

public sealed partial class ServerPage : Page
{
    private AlfredApiClient? _api;
    private ServerAdminSnapshot? _snapshot;
    private CancellationTokenSource? _lifetime;
    private readonly DispatcherTimer _timer;
    private bool _refreshing, _busy, _policyInitialized, _policyDirty, _loadingPolicy;
    private int _generation;
    public UiPreferences Prefs => UiPreferences.Instance;

    public ServerPage()
    {
        InitializeComponent();
        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(10) };
        _timer.Tick += async (_, _) => await RefreshAsync();
        Unloaded += (_, _) => StopMonitoring();
    }

    protected override async void OnNavigatedTo(NavigationEventArgs args)
    {
        base.OnNavigatedTo(args);
        _api = args.Parameter as AlfredApiClient;
        _lifetime = new CancellationTokenSource();
        ++_generation;
        ServerUrlText.Text = _api?.Profile.ServerRoot.AbsoluteUri ?? "Configura la conexión en Configuración.";
        _timer.Start();
        await RefreshAsync();
    }

    protected override void OnNavigatedFrom(NavigationEventArgs args)
    {
        StopMonitoring();
        base.OnNavigatedFrom(args);
    }

    private void StopMonitoring()
    {
        ++_generation;
        _timer.Stop();
        _lifetime?.Cancel();
        _lifetime?.Dispose();
        _lifetime = null;
    }

    private bool Current(int generation) => generation == _generation && _lifetime is { IsCancellationRequested: false };

    private async Task RefreshAsync()
    {
        if (_refreshing || _busy || _api == null || _lifetime == null) return;
        _refreshing = true;
        UpdateActions();
        int generation = _generation;
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        deadline.CancelAfter(TimeSpan.FromSeconds(10));
        try
        {
            var snapshot = await _api.GetServerAdminSnapshotAsync(deadline.Token);
            if (!Current(generation)) return;
            _snapshot = snapshot;
            ConnectionInfoBar.IsOpen = false;
            StateText.Text = snapshot.State switch { "loaded" => "Modelo cargado", "idle" => "Motor libre · sin modelo residente", "processing" or "loading" => "Server ocupado", _ => "Estado desconocido" };
            BackendText.Text = $"Server {snapshot.Version} · {snapshot.Backend} · {(snapshot.Offline ? "Modo offline" : "Red habilitada")} · {snapshot.UptimeSeconds / 60:N1} min activo";
            BusyHintText.Visibility = snapshot.IsBusy ? Visibility.Visible : Visibility.Collapsed;
            LoadedNameText.Text = snapshot.IsBusy ? "Modelo en ejecución no informado" : snapshot.LoadedModelId == null ? "Ningún modelo en memoria" :
                snapshot.LoadedModel?.DisplayName ?? _api.GetModelDisplayName(snapshot.LoadedModelId);
            LoadedIdText.Text = snapshot.LoadedModelId ?? "";
            GpuText.Text = string.IsNullOrWhiteSpace(snapshot.GpuName) ? "GPU: sin lectura" : "GPU: " + snapshot.GpuName;
            VramText.Text = snapshot.VramTotalMb is > 0 && snapshot.VramUsedMb is >= 0 ?
                $"VRAM del dispositivo: {snapshot.VramUsedMb / 1024:N2} / {snapshot.VramTotalMb / 1024:N2} GiB" : "VRAM: sin lectura";
            RamText.Text = snapshot.RamAvailableBytes is >= 0 && snapshot.RamTotalBytes is > 0 ?
                $"RAM disponible del sistema: {snapshot.RamAvailableBytes / 1073741824.0:N2} / {snapshot.RamTotalBytes / 1073741824.0:N2} GiB" : "RAM: sin lectura";
            SavedPolicyText.Text = snapshot.IdleTimeoutSeconds == 0 ? "Política actual: mantener el modelo cargado." :
                $"Política actual: liberar tras {snapshot.IdleTimeoutSeconds} segundos sin consultas.";
            if (!_policyInitialized || !_policyDirty)
            {
                _loadingPolicy = true;
                try { IdleSecondsBox.Value = snapshot.IdleTimeoutSeconds; _policyInitialized = true; }
                finally { _loadingPolicy = false; }
            }
            ServerModelsList.ItemsSource = snapshot.Models;
            UpdatedText.Text = "Última lectura: " + DateTime.Now.ToString("HH:mm:ss");
        }
        catch (Exception error)
        {
            if (!Current(generation)) return;
            _snapshot = null;
            StateText.Text = "Estado no disponible";
            LoadedNameText.Text = "No se pudo consultar el estado global";
            LoadedIdText.Text = "";
            GpuText.Text = "GPU: lectura no disponible";
            VramText.Text = "VRAM: lectura no disponible";
            RamText.Text = "RAM: lectura no disponible";
            SavedPolicyText.Text = "Política no disponible";
            BusyHintText.Visibility = Visibility.Collapsed;
            ConnectionInfoBar.Title = "No se pudo consultar Server";
            ConnectionInfoBar.Message = error switch
            {
                UnauthorizedAccessException => error.Message,
                ServerApiException { Status: 401 or 403 } => "Revisa la clave y sus permisos system:read y models:read en Configuración → Conexión.",
                OperationCanceledException => "La consulta excedió el tiempo de espera o cambió la conexión.",
                _ => "Revisa la conexión con Server. " + error.Message
            };
            ConnectionInfoBar.IsOpen = true;
        }
        finally
        {
            _refreshing = false;
            if (Current(generation)) UpdateActions();
        }
    }

    private void UpdateActions()
    {
        UnloadLoadedButton.Visibility = _snapshot?.CanManageModels == true ? Visibility.Visible : Visibility.Collapsed;
        PolicyEditor.Visibility = _snapshot?.CanManageSystem == true ? Visibility.Visible : Visibility.Collapsed;
        ServerModelsList.IsEnabled = !_busy && !_refreshing && _snapshot != null;
        UnloadLoadedButton.IsEnabled = !_busy && !_refreshing && _snapshot?.LoadedModel?.CanUnload == true;
        IdleSecondsBox.IsEnabled = !_busy && _snapshot?.CanManageSystem == true;
        SavePolicyButton.IsEnabled = !_busy && !_refreshing && _snapshot?.CanManageSystem == true && _policyInitialized;
    }

    private async void OnRefresh(object sender, RoutedEventArgs args) => await RefreshAsync();

    private async Task RunModelAction(ServerAdminModel model, bool load)
    {
        if (_api == null || _busy || _refreshing || _snapshot == null || !_snapshot.IsIdle || _lifetime == null) return;
        if (load ? !model.CanLoad : !model.CanUnload) return;
        int generation = _generation;
        _busy = true;
        UpdateActions();
        OperationInfoBar.Severity = InfoBarSeverity.Informational;
        OperationInfoBar.Message = (load ? "Cargando " : "Liberando ") + model.DisplayName + " en Server…";
        OperationInfoBar.IsOpen = true;
        try
        {
            if (load) await _api.LoadServerModelAsync(model.AdminId, _lifetime.Token);
            else await _api.UnloadServerModelAsync(model.AdminId, _lifetime.Token);
            if (!Current(generation)) return;
            _busy = false;
            await RefreshAsync();
            if (!Current(generation)) return;
            OperationInfoBar.Severity = InfoBarSeverity.Success;
            OperationInfoBar.Message = "Operación completada. El estado mostrado corresponde al Server; tu selección de chat se conserva.";
        }
        catch (Exception error)
        {
            if (!Current(generation)) return;
            OperationInfoBar.Severity = InfoBarSeverity.Error;
            OperationInfoBar.Message = "No se confirmó la operación. Actualiza el estado del Server. " + error.Message;
        }
        finally { _busy = false; if (Current(generation)) UpdateActions(); }
    }

    private async void OnLoadModel(object sender, RoutedEventArgs args)
    { if (sender is Button { Tag: ServerAdminModel model }) await RunModelAction(model, true); }

    private async void OnUnloadModel(object sender, RoutedEventArgs args)
    { if (sender is Button { Tag: ServerAdminModel model }) await RunModelAction(model, false); }

    private async void OnUnloadLoaded(object sender, RoutedEventArgs args)
    { if (_snapshot?.LoadedModel is ServerAdminModel model) await RunModelAction(model, false); }

    private void OnIdleDraftChanged(NumberBox sender, NumberBoxValueChangedEventArgs args)
    { if (!_loadingPolicy && _policyInitialized) _policyDirty = true; }

    private async void OnSavePolicy(object sender, RoutedEventArgs args)
    {
        if (_api == null || _busy || _refreshing || _snapshot?.CanManageSystem != true || _lifetime == null) return;
        int generation = _generation;
        _busy = true;
        UpdateActions();
        try
        {
            double value = IdleSecondsBox.Value;
            if (!double.IsFinite(value) || value != Math.Floor(value) || value is < 0 or > 86400)
                throw new ArgumentException("Escribe un número entero entre 0 y 86400.");
            await _api.SetServerIdleTimeoutAsync((int)value, _lifetime.Token);
            if (!Current(generation)) return;
            _policyDirty = false;
            _busy = false;
            await RefreshAsync();
            if (!Current(generation)) return;
            OperationInfoBar.Severity = InfoBarSeverity.Success;
            OperationInfoBar.Message = "Política de inactividad guardada en Server para todos los clientes.";
            OperationInfoBar.IsOpen = true;
        }
        catch (Exception error)
        {
            if (!Current(generation)) return;
            OperationInfoBar.Severity = InfoBarSeverity.Error;
            OperationInfoBar.Message = error.Message;
            OperationInfoBar.IsOpen = true;
        }
        finally { _busy = false; if (Current(generation)) UpdateActions(); }
    }
}
