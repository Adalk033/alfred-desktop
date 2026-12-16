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
    private string? _calibrating;
    public UiPreferences Prefs => UiPreferences.Instance;

    public ServerPage()
    {
        InitializeComponent();
        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(10) };
        _timer.Tick += async (_, _) => await RefreshAsync();
        RefreshRate.SelectionChanged += (_, _) => ConfigurePolling();
        Unloaded += (_, _) => StopMonitoring();
    }

    protected override async void OnNavigatedTo(NavigationEventArgs args)
    {
        base.OnNavigatedTo(args);
        _api = args.Parameter as AlfredApiClient;
        _lifetime = new CancellationTokenSource();
        ++_generation;
        ServerUrlText.Text = _api?.Profile.ServerRoot.AbsoluteUri ?? "Configura la conexión en Configuración.";
        ConfigurePolling();
        await RefreshAsync();
    }

    private void ConfigurePolling()
    {
        _timer.Stop();
        if (_lifetime == null || RefreshRate.SelectedItem is not ComboBoxItem item ||
            !int.TryParse(item.Tag?.ToString(), out var seconds) || seconds <= 0) return;
        _timer.Interval = TimeSpan.FromSeconds(seconds);
        _timer.Start();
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
            var network = snapshot.PrivateNetwork;
            var active = network?["active"];
            var next = network?["next_start"];
            NetworkState.Text = network == null ? "El servidor no informa compatibilidad con HTTPS nativo." :
                (active?["enabled"]?.GetValue<bool>() == true
                    ? $"TLS 1.3 · {active["host"]}:{active["port"]} · {active["allowed_clients"]?.AsArray().Count} clientes autorizados"
                    : "HTTPS nativo desactivado") + $" · {snapshot.OpenSsl}" +
                (network["restart_required"]?.GetValue<bool>() == true ? "\nCambio pendiente de reinicio" : "");
            var certificate = AlfredApiClient.DescribeCertificate(network);
            if (certificate.Length > 0) NetworkState.Text += Environment.NewLine + certificate;
            NetworkEditor.Visibility = network != null && snapshot.CanManageSystem && _api.Profile.ServerRoot.IsLoopback
                ? Visibility.Visible : Visibility.Collapsed;
            if (!_networkInitialized && network != null)
            {
                PrivateHost.Text = next?["host"]?.ToString() ?? "";
                PrivatePort.Value = next?["port"]?.GetValue<int>() ?? 8443;
                PrivatePeers.Text = string.Join(", ", next?["allowed_clients"]?.AsArray().Select(x => x!.ToString()) ?? []);
                _networkInitialized = true;
            }
            AllocationText.Text = snapshot.AllocationDetail;
            ConnectionInfoBar.IsOpen = false;
            StateText.Text = snapshot.State switch { "loaded" => "Modelo cargado", "idle" => "Motor libre · sin modelo residente", "calibrating" => "Calibración aislada en curso", "processing" or "loading" => "Server ocupado", _ => "Estado desconocido" };
            BackendText.Text = $"Server {snapshot.Version} · {snapshot.Backend} · {(snapshot.Offline ? "Modo offline" : "Red habilitada")} · {snapshot.UptimeSeconds / 60:N1} min activo";
            SchedulerText.Text = snapshot.ActiveRequests.HasValue && snapshot.QueuedRequests.HasValue
                ? $"{snapshot.ActiveRequests} solicitudes activas · {snapshot.QueuedRequests} en cola · llama.cpp {snapshot.EngineRevision}" +
                  (snapshot.BinarySha256 is { Length: 64 } hash ? $"\nSHA-256 del servidor · {hash}" : "")
                : "Cola de inferencia no disponible";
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
            CalibrationPanel.Visibility = snapshot.CalibrationAvailable ? Visibility.Visible : Visibility.Collapsed;
            string? selectedCalibration = CalibrationModel.SelectedValue as string;
            var oldChoices = CalibrationModel.ItemsSource as List<ServerAdminModel>;
            if (oldChoices == null || !oldChoices.Select(m => (m.AdminId, m.DisplayName))
                .SequenceEqual(snapshot.Models.Select(m => (m.AdminId, m.DisplayName))))
            {
                CalibrationModel.ItemsSource = snapshot.Models;
                CalibrationModel.SelectedValue = selectedCalibration;
            }
            RunCalibration.Visibility = CancelCalibration.Visibility = snapshot.CanCalibrate ? Visibility.Visible : Visibility.Collapsed;
            CalibrationHint.Text = snapshot.CalibrationApi < 3
                ? "Consulta disponible. Medir requiere Server 1.0.15 o posterior con calibración aislada."
                : "Una preparación, cinco medidas frías y una validación independiente. No cambia preferencias ni activa selección automática. Requiere Server libre y permisos de calibración.";
            ServerModelsList.ItemsSource = snapshot.Models;
            ServerDownloadsList.ItemsSource = snapshot.Downloads;
            DownloadsPanel.Visibility = snapshot.Downloads.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            UpdatedText.Text = "Última lectura: " + DateTime.Now.ToString("HH:mm:ss");
        }
        catch (Exception error)
        {
            if (!Current(generation)) return;
            _snapshot = null;
            CalibrationPanel.Visibility = Visibility.Collapsed;
            DownloadsPanel.Visibility = Visibility.Collapsed;
            SchedulerText.Text = "";
            AllocationText.Text = "";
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
        bool maintenance = _snapshot?.State == "calibrating";
        UnloadLoadedButton.Visibility = _snapshot?.CanManageModels == true ? Visibility.Visible : Visibility.Collapsed;
        PolicyEditor.Visibility = _snapshot?.CanManageSystem == true ? Visibility.Visible : Visibility.Collapsed;
        ServerDownloadsList.IsEnabled = !maintenance && !_busy && !_refreshing && _snapshot != null;
        ServerModelsList.IsEnabled = !_busy && !_refreshing && _snapshot != null;
        UnloadLoadedButton.IsEnabled = !_busy && !_refreshing && _snapshot?.LoadedModel?.CanUnload == true;
        IdleSecondsBox.IsEnabled = !maintenance && !_busy && _snapshot?.CanManageSystem == true;
        SavePolicyButton.IsEnabled = !maintenance && !_busy && !_refreshing && _snapshot?.CanManageSystem == true && _policyInitialized;
        SetCalibrationActions();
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

    private void OnCalibrationSelection(object sender, SelectionChangedEventArgs args)
    {
        CalibrationResult.Text = "";
        SetCalibrationActions();
    }

    private void SetCalibrationActions()
    {
        bool selected = CalibrationModel.SelectedValue is string;
        CalibrationModel.IsEnabled = _calibrating == null;
        CalibrationCandidate.IsEnabled=CalibrationWorkload.IsEnabled=CalibrationBudget.IsEnabled=
            _calibrating==null && _snapshot?.CanCalibrate==true && !_busy;
        RunCalibration.IsEnabled = selected && CalibrationModel.SelectedItem is ServerAdminModel { Installed: true }
            && CalibrationWorkload.SelectedItem is string && CalibrationBudget.SelectedItem is int
            && _calibrating == null && !_busy && !_refreshing && _snapshot?.CanStartCalibration == true;
        ReadCalibration.IsEnabled = selected;
        CancelCalibration.IsEnabled = selected && _snapshot?.CanCalibrate == true
            && (_calibrating != null || _snapshot.State == "calibrating");
    }

    private async Task CalibrationAction(string action)
    {
        if (_api == null || _lifetime == null || CalibrationModel.SelectedValue is not string id) return;
        int generation = _generation;
        try
        {
            if (action == "run")
            {
                if (_calibrating != null || _snapshot?.CanStartCalibration != true) return;
                _calibrating = id;
                SetCalibrationActions();
                CalibrationResult.Text = "Medición aislada en curso; preferencias conservadas…";
                if (CalibrationWorkload.SelectedItem is not string workload || CalibrationBudget.SelectedItem is not int budget) throw new InvalidOperationException("Consulta las tareas disponibles antes de medir.");
                var candidate=new System.Text.Json.Nodes.JsonObject();
                foreach(var (field,box) in new[]{("n_batch",CalibrationBatch),("n_ubatch",CalibrationUbatch),("n_threads",CalibrationThreads),("n_threads_batch",CalibrationBatchThreads)})
                {
                    if(double.IsNaN(box.Value))continue;
                    if(!double.IsFinite(box.Value) || box.Value!=Math.Truncate(box.Value))throw new InvalidOperationException("Introduce un entero o deja vacío: "+box.Header);
                    candidate[field]=(int)box.Value;
                }
                if(CalibrationCacheK.SelectedIndex>0)candidate["cache_type_k"]=(string)CalibrationCacheK.SelectedItem;
                if(CalibrationCacheV.SelectedIndex>0)candidate["cache_type_v"]=(string)CalibrationCacheV.SelectedItem;
                await _api.RunCalibrationAsync(id, workload, budget, candidate, _lifetime.Token);
            }
            else if (action == "cancel") await _api.CancelCalibrationAsync(id, _lifetime.Token);
            var result = await _api.ReadCalibrationAsync(id, _lifetime.Token);
            if (!Current(generation) || !Equals(CalibrationModel.SelectedValue, id)) return;
            string? previousTask = CalibrationWorkload.SelectedItem as string;
            CalibrationWorkload.ItemsSource = result["available_workloads"]?.AsArray().Select(v => v!.ToString()).ToList();
            CalibrationWorkload.SelectedItem = previousTask ?? result["workload"]?.ToString();
            CalibrationResult.Text = AlfredApiClient.DescribeCalibration(result);
        }
        catch (Exception error)
        {
            if (Current(generation) && Equals(CalibrationModel.SelectedValue, id)) CalibrationResult.Text = error.Message;
        }
        finally
        {
            if (action == "run") _calibrating = null;
            if (Current(generation)) SetCalibrationActions();
        }
    }

    private async void OnReadCalibration(object sender, RoutedEventArgs args) => await CalibrationAction("read");
    private async void OnRunCalibration(object sender, RoutedEventArgs args) => await CalibrationAction("run");
    private async void OnCancelCalibration(object sender, RoutedEventArgs args) => await CalibrationAction("cancel");

    private async void OnResumeDownload(object sender, RoutedEventArgs args)
    {
        if (_api == null || _busy || _refreshing || _lifetime == null ||
            sender is not Button { Tag: ServerDownload job } || !job.CanResume) return;
        int generation = _generation;
        _busy = true;
        UpdateActions();
        try
        {
            await _api.ResumeDownloadAsync(job.Id, _lifetime.Token);
        }
        catch (Exception error)
        {
            if (!Current(generation)) return;
            OperationInfoBar.Severity = InfoBarSeverity.Error;
            OperationInfoBar.Message = error.Message;
            OperationInfoBar.IsOpen = true;
        }
        finally
        {
            _busy = false;
            if (Current(generation)) await RefreshAsync();
        }
    }

    private async void OnLoadModel(object sender, RoutedEventArgs args)
    { if (sender is Button { Tag: ServerAdminModel model }) await RunModelAction(model, true); }

    private async void OnUnloadModel(object sender, RoutedEventArgs args)
    { if (sender is Button { Tag: ServerAdminModel model }) await RunModelAction(model, false); }

    private async void OnUnloadLoaded(object sender, RoutedEventArgs args)
    { if (_snapshot?.LoadedModel is ServerAdminModel model) await RunModelAction(model, false); }

    private void OnIdleDraftChanged(NumberBox sender, NumberBoxValueChangedEventArgs args)
    { if (!_loadingPolicy && _policyInitialized) _policyDirty = true; }

    private bool _networkInitialized;
    private async void OnNetworkChange(object sender, RoutedEventArgs args)
    {
        if (_api == null || _lifetime == null || _busy || _refreshing || _snapshot?.CanManageSystem != true) return;
        int generation = _generation;
        _busy = true;
        try
        {
            bool enable = sender is Button { Tag: "enable" };
            await _api.StagePrivateNetworkAsync(enable, PrivateHost.Text, PrivatePort.Value, PrivatePeers.Text, _lifetime.Token);
            if (!Current(generation)) return;
            OperationInfoBar.Severity = InfoBarSeverity.Success;
            OperationInfoBar.Message = "Configuración guardada para el próximo inicio del servidor.";
            OperationInfoBar.IsOpen = true;
            _busy = false;
            await RefreshAsync();
        }
        catch (Exception error)
        {
            if (!Current(generation)) return;
            OperationInfoBar.Severity = InfoBarSeverity.Error;
            OperationInfoBar.Message = error.Message;
            OperationInfoBar.IsOpen = true;
        }
        finally { _busy = false; }
    }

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
