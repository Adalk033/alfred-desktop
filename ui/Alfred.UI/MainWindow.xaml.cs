using Alfred.UI.Models;
using Alfred.UI.Pages;
using Alfred.UI.Services;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using System.Text.Json;

namespace Alfred.UI;

public sealed partial class MainWindow : Window
{
    private const string RECENT_MODELS_KEY = "recent_models";
    private const int RECENT_MODELS_MAX = 5;
    private const int COMMA_VIRTUAL_KEY_CODE = 0xBC;

    private readonly BackendProcessManager _backend;
    private readonly AlfredApiClient _api;
    private readonly DispatcherTimer _healthTimer;
    private readonly DispatcherTimer _tokenTimer;
    private bool _suppressNavigation;
    private string? _currentModelPath;
    private string _modelState = "idle";   // idle|loading|processing
    private bool _hasLoadedModel;
    private bool _switchingModel;
    private bool _modelPickerOpening;
    private int _modelInfoRequest;
    private int _tokenMeterRevision;
    private DateTime _lastTokenFetch = DateTime.MinValue;
    private bool _tokenFetchInProgress;
    private int _healthFailuresConsecutive;
    private int _backendGeneration;
    private bool _windowClosed;
    private bool _restartingBackend;

    public UiPreferences Prefs => UiPreferences.Instance;

    public MainWindow()
    {
        InitializeComponent();

        // VirtualKey no declara las teclas OEM de puntuacion. Capturar KeyDown
        // permite reconocer Ctrl+, por su codigo sin asignar un valor invalido
        // a KeyboardAccelerator.Key (WinUI falla nativamente al hacerlo).
        RootGrid.AddHandler(
            UIElement.KeyDownEvent,
            new Microsoft.UI.Xaml.Input.KeyEventHandler(OnRootKeyDown),
            handledEventsToo: true);

        Title = "Alfred Desktop";
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);

        // Establecer icono de la ventana
        var iconPath = System.IO.Path.Combine(AppContext.BaseDirectory, "Assets", "icon.ico");
        if (System.IO.File.Exists(iconPath))
            AppWindow.SetIcon(iconPath);

        _api = new AlfredApiClient();
        _backend = new BackendProcessManager(_api);
        _api.ConnectionChanged += (_,_) => DispatcherQueue.TryEnqueue(async () => {
            if(_windowClosed)return;
            ++_backendGeneration;await _backend.StopAsync();
            ContentFrame.Navigate(typeof(ChatPage),_api);
            await _backend.StartAsync();
        });
        _backend.StatusChanged += OnBackendStatusChanged;
        _api.ModelDisplayNameChanged += OnModelDisplayNameChanged;

        // Suscribir al servicio global de notificaciones
        NotificationService.Instance.NotificationRequested += OnNotificationRequested;

        _healthTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(15) };
        _healthTimer.Tick += async (_, _) => await CheckHealth();

        // Refresca los cambios del borrador en el próximo tick.
        _tokenTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };
        _tokenTimer.Tick += async (_, _) => await RefreshTokenMeter();
        ChatContext.Changed += InvalidateTokenMeter;

        Closed += OnWindowClosed;
        _ = _backend.StartAsync();

        NavView.SelectedItem = NavView.MenuItems[0];
        ContentFrame.Navigate(typeof(ChatPage), _api);
    }

    private async Task LoadModelInfo()
    {
        if (_windowClosed || !_backend.IsApiReady || _switchingModel) return;
        int generation = _backendGeneration;
        int request = ++_modelInfoRequest;
        try
        {
            var status = await _api.GetModelStatusAsync();
            var health = await _api.GetHealthAsync();
            // El estado PROCESSING / LOADING lo expone get_stats() dentro de HealthResponse.
            string state = "idle";
            if (health?.Stats is JsonElement stats && stats.TryGetProperty("model_state", out var st))
                state = st.GetString() ?? "idle";

            DispatcherQueue.TryEnqueue(() =>
            {
                if (_windowClosed || generation != _backendGeneration || request != _modelInfoRequest
                    || !_backend.IsApiReady || _switchingModel) return;
                if (status == null)
                {
                    ResetModelInfo();
                    return;
                }
                bool loaded = status.LlmLoaded;
                if (ContentFrame.Content is ChatPage chat)
                    chat.UpdateModelAvailability(status.ModelConfigured);
                _currentModelPath = status.ModelConfigured == true ? status.LlmModel : null;
                string modelName = !string.IsNullOrWhiteSpace(_currentModelPath)
                    ? _api.GetModelDisplayName(_currentModelPath)
                    : loaded ? "Modelo en uso" : "Cargar modelo";
                bool modelChanged = loaded != _hasLoadedModel || modelName != ModelName.Text || state != _modelState;
                _hasLoadedModel = loaded;
                ModelName.Text = modelName;
                UnloadModelButton.Visibility = loaded && _api.HasScope("models:manage") ? Visibility.Visible : Visibility.Collapsed;
                _modelState = state;
                UpdateModelStateDot(loaded, state);
                UpdateTokenMeterVisibility();
                if (modelChanged) InvalidateTokenMeter();
            });
        }
        catch { /* ignorar */ }
    }

    private void OnModelDisplayNameChanged(object? sender, EventArgs args)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            if (_windowClosed || !_backend.IsApiReady || string.IsNullOrWhiteSpace(_currentModelPath)) return;
            try { ModelName.Text = _api.GetModelDisplayName(_currentModelPath); }
            catch (Exception error) { App.LogCrash("ModelDisplayName", error); }
        });
    }

    private void ResetModelInfo()
    {
        _currentModelPath = null;
        _hasLoadedModel = false;
        _modelState = "idle";
        ModelName.Text = "Modelo no disponible";
        UnloadModelButton.Visibility = Visibility.Collapsed;
        UpdateTokenMeterVisibility();
        UpdateModelStateDot(false, _modelState);
        if (ContentFrame.Content is ChatPage chat)
            chat.UpdateModelAvailability(null);
    }

    private void UpdateModelStateDot(bool loaded, string state)
    {
        Windows.UI.Color color = (loaded, state) switch
        {
            (false, _)          => Colors.Gray,
            (true, "loading")   => Colors.Orange,
            (true, "processing")=> Colors.DodgerBlue,
            _                   => Colors.LimeGreen,   // idle + loaded
        };
        ModelStateDot.Background = new SolidColorBrush(color);
    }

    // ========================================================================
    // Selector de modelo en la barra superior
    // ========================================================================
    private async void OnModelPickerOpening(object sender, RoutedEventArgs e)
    {
        if (_modelPickerOpening || _windowClosed) return;
        _modelPickerOpening = true;
        try
        {
        ModelFlyout.Items.Clear();
        ModelFlyout.Items.Add(new MenuFlyoutItem { Text = "Consultando modelos…", IsEnabled = false });

        // Cargar primero los modelos locales reales para filtrar recientes obsoletos.
        var localModels = ModelListHelpers.Deduplicate(await _api.ListModelsAsync());
        var localPaths = new HashSet<string>(
            localModels.Select(m => ModelListHelpers.NormalizePath(m.Path, m.Name)),
            StringComparer.Ordinal);

        // Paths ya renderizados (normalizados) para evitar duplicados entre
        // "Recientes" y "Locales" o dentro de una misma seccion.
        var seenPaths = new HashSet<string>(StringComparer.Ordinal);

        // Recientes (persistidos en user_settings). Una sola lectura: filtrar
        // los que ya no existen en disco y, si cambio, re-persistir.
        var persistedRecents = ModelListHelpers.Deduplicate(await LoadRecentModelsAsync());
        var recents = persistedRecents
            .Where(r => localPaths.Contains(ModelListHelpers.NormalizePath(r.Path, r.Name)))
            .ToList();

        if (recents.Count != persistedRecents.Count)
            await SaveRecentModelsAsync(recents);

        var recentsToShow = recents
            .Where(r => seenPaths.Add(ModelListHelpers.NormalizePath(r.Path, r.Name)))
            .Take(RECENT_MODELS_MAX)
            .ToList();

        if (_windowClosed) return;
        ModelFlyout.Items.Clear();
        if (recentsToShow.Count > 0)
        {
            var recentHeader = new MenuFlyoutItem
            {
                Text = "Recientes",
                IsEnabled = false,
                FontSize = 10,
            };
            ModelFlyout.Items.Add(recentHeader);
            foreach (var r in recentsToShow)
            {
                ModelFlyout.Items.Add(CreateModelMenuItem(r.Name, r.Path));
            }
            ModelFlyout.Items.Add(new MenuFlyoutSeparator());
        }

        // Modelos locales (dedup por path y excluyendo los ya mostrados en recientes)
        var models = localModels
            .Where(m => seenPaths.Add(ModelListHelpers.NormalizePath(m.Path, m.Name)))
            .ToList();

        if (models.Count == 0 && recentsToShow.Count == 0)
        {
            var empty = new MenuFlyoutItem { Text = "Sin modelos locales", IsEnabled = false };
            ModelFlyout.Items.Add(empty);
        }
        else
        {
            foreach (var m in models)
            {
                ModelFlyout.Items.Add(CreateModelMenuItem(m.Name, m.Path));
            }
        }

        ModelFlyout.Items.Add(new MenuFlyoutSeparator());
        var manage = new MenuFlyoutItem { Text = "Administrar modelos…" };
        manage.Click += (_, _) =>
        {
            foreach (var item in NavView.MenuItems.OfType<NavigationViewItem>())
            {
                if ((item.Tag?.ToString() ?? "") == "models")
                {
                    NavView.SelectedItem = item;
                    break;
                }
            }
        };
        ModelFlyout.Items.Add(manage);

        // DropDownButton owns opening its flyout; do not open it a second time
        // after awaiting the catalog request.
        }
        catch (Exception error)
        {
            App.LogCrash("ModelPicker", error);
            if (_windowClosed) return;
            ModelFlyout.Items.Clear();
            ModelFlyout.Items.Add(new MenuFlyoutItem { Text = "Modelos no disponibles", IsEnabled = false });
            var connection = new MenuFlyoutItem { Text = "Configurar conexión…" };
            connection.Click += (_, _) => ContentFrame.Navigate(typeof(SettingsPage), _api);
            ModelFlyout.Items.Add(connection);
            NotificationService.Instance.ShowWarning(ModelConnectionError.Describe(error), "Modelos");
        }
        finally { _modelPickerOpening = false; }
    }

    private MenuFlyoutItem CreateModelMenuItem(string name, string path)
    {
        string displayName = _api.GetModelDisplayName(path);
        var item = new MenuFlyoutItem
        {
            Text = displayName,
            Icon = new FontIcon { Glyph = path == _currentModelPath ? "" : "" },
        };
        item.Click += async (_, _) => await SwitchModelAsync(displayName, path);
        return item;
    }

    private async Task SwitchModelAsync(string name, string path)
    {
        if (_switchingModel) return;
        _switchingModel = true;
        ++_modelInfoRequest;
        ModelName.Text = "Cargando…";
        _modelState = "loading";
        UpdateModelStateDot(loaded: true, "loading");
        InvalidateTokenMeter();

        try
        {
            var (ok, err, warning) = await _api.ChangeModelAsync(path);
            if (ok)
            {
                _currentModelPath = path;
                await SaveRecentModelAsync(name, path);
                if (!string.IsNullOrEmpty(warning))
                    NotificationService.Instance.ShowWarning(warning, "Modelo cargado");
                else
                    NotificationService.Instance.ShowSuccess($"Modelo '{name}' listo.", "Listo");
            }
            else
            {
                NotificationService.Instance.ShowError(err, "Error cambiando modelo");
            }
        }
        catch (Exception error)
        {
            App.LogCrash("SwitchModel", error);
            if (!_windowClosed) NotificationService.Instance.ShowWarning(ModelConnectionError.Describe(error), "Modelos");
        }
        finally
        {
            _switchingModel = false;
            await LoadModelInfo();
        }
    }

    private async Task<List<ModelInfo>> LoadRecentModelsAsync()
    {
        try
        {
            var raw = await _api.GetUserSettingAsync(RECENT_MODELS_KEY);
            if (string.IsNullOrEmpty(raw)) return new();
            var list = JsonSerializer.Deserialize<List<ModelInfo>>(raw);
            return ModelListHelpers.Deduplicate(list);
        }
        catch { return new(); }
    }

    private async Task SaveRecentModelAsync(string name, string path)
    {
        var list = await LoadRecentModelsAsync();
        string key = ModelListHelpers.NormalizePath(path, name);
        list.RemoveAll(m => ModelListHelpers.NormalizePath(m.Path, m.Name) == key);
        list.Insert(0, new ModelInfo { Name = name, Path = path });
        if (list.Count > RECENT_MODELS_MAX) list = list.Take(RECENT_MODELS_MAX).ToList();
        await SaveRecentModelsAsync(list);
    }

    private async Task SaveRecentModelsAsync(List<ModelInfo> list)
    {
        try
        {
            var serialized = JsonSerializer.Serialize(list);
            await _api.SetUserSettingAsync(RECENT_MODELS_KEY, serialized);
        }
        catch { /* best effort */ }
    }

    // ========================================================================
    // Token meter
    // ========================================================================
    private void UpdateTokenMeterVisibility()
    {
        var visibility = _api.Profile.Model.Length > 0 && ContentFrame.Content is ChatPage
            ? Visibility.Visible : Visibility.Collapsed;
        if (TokenMeterPanel.Visibility == visibility) return;

        TokenMeterPanel.Visibility = visibility;
        InvalidateTokenMeter();
        if (visibility == Visibility.Visible) _tokenTimer.Start();
        else _tokenTimer.Stop();
    }

    private void InvalidateTokenMeter()
    {
        ++_tokenMeterRevision;
        _lastTokenFetch = DateTime.MinValue;
        if (TokenMeterPanel.Visibility != Visibility.Visible) return;

        ResetTokenMeter(ContentFrame.Content is ChatPage { IsGenerating: true }
            ? "Generando…" : "Calculando…");
    }

    private void ResetTokenMeter(string status)
    {
        TokenMeterBar.Value = 0;
        TokenMeterText.Text = status;
        ToolTipService.SetToolTip(TokenMeterPanel, status);
        AutomationProperties.SetHelpText(TokenMeterBar, status);
    }

    private async Task RefreshTokenMeter()
    {
        // Evita esperar por el tokenizador mientras se genera una respuesta.
        if (_windowClosed || !_backend.IsApiReady || _tokenFetchInProgress || _modelState == "loading"
            || TokenMeterPanel.Visibility != Visibility.Visible
            || ContentFrame.Content is not ChatPage { IsGenerating: false } chat)
            return;

        // Reconsulta periódicamente si hay cambios externos, sin reenviar
        // los adjuntos en cada tick con el borrador sin cambios.
        if ((DateTime.UtcNow - _lastTokenFetch) < TimeSpan.FromSeconds(15))
            return;
        _lastTokenFetch = DateTime.UtcNow;

        _tokenFetchInProgress = true;
        int generation = _backendGeneration;
        int revision = _tokenMeterRevision;
        try
        {
            var budget = await chat.GetDraftTokenBudgetAsync();

            DispatcherQueue.TryEnqueue(() =>
            {
                if (_windowClosed || generation != _backendGeneration || revision != _tokenMeterRevision
                    || !_backend.IsApiReady || !ReferenceEquals(ContentFrame.Content, chat)) return;
                if (budget is not { MaxTokensContexto: > 0, TotalTokensUsados: >= 0 }
                    || budget.TokenizerDisponible == false
                    || (budget.TokenizerDisponible == null && budget.TotalTokensUsados == 0))
                {
                    ResetTokenMeter("Conteo no disponible");
                    return;
                }

                int used = budget.TotalTokensUsados;
                int capacity = budget.MaxTokensContexto;
                int reserved = Math.Max(0, budget.TokensReservadosParaRespuesta);
                double percent = 100.0 * used / capacity;
                TokenMeterBar.Maximum = capacity;
                TokenMeterBar.Value = Math.Min(used, capacity);
                TokenMeterText.Text = $"{used:N0} / {capacity:N0}";

                var description = $"Conteo del borrador con el tokenizer del servidor: {used:N0} de {capacity:N0} tokens ({percent:0.#} %).\n"
                    + $"Reserva configurada para la respuesta: {reserved:N0} tokens.";
                if ((long)used + reserved > capacity)
                    description += "\nEl uso del borrador y la reserva superan el límite del contexto.";
                ToolTipService.SetToolTip(TokenMeterPanel, description);
                AutomationProperties.SetHelpText(TokenMeterBar, description);

                var color = percent switch
                {
                    >= 90 => Colors.OrangeRed,
                    >= 70 => Colors.Goldenrod,
                    _     => Colors.MediumSeaGreen,
                };
                TokenMeterBar.Foreground = new SolidColorBrush(color);
            });
        }
        finally
        {
            _tokenFetchInProgress = false;
        }
    }

    private async Task CheckHealth()
    {
        if (_windowClosed || !_backend.IsApiReady) return;
        int generation = _backendGeneration;
        bool healthy = await _api.IsHealthyAsync();
        if (_windowClosed || generation != _backendGeneration || !_backend.IsApiReady) return;
        if (healthy)
        {
            _healthFailuresConsecutive = 0;
            UpdateStatus(_api.ConnectionLabel, Colors.LimeGreen);
            await LoadModelInfo();
        }
        else if (++_healthFailuresConsecutive >= 2)
        {
            UpdateStatus("API sin respuesta", Colors.Red);
            ResetModelInfo();
        }
    }

    private void UpdateStatus(string text, Windows.UI.Color color)
    {
        StatusDot.Background = new SolidColorBrush(color);
        if (StatusText.Text == text) return;
        StatusText.Text = text;
        if (AutomationPeer.ListenerExists(AutomationEvents.LiveRegionChanged))
            FrameworkElementAutomationPeer.CreatePeerForElement(StatusText)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    private void OnBackendStatusChanged(object? sender, string status)
    {
        DispatcherQueue.TryEnqueue(async () =>
        {
            if (_windowClosed) return;
            if (_backend.IsApiReady)
            {
                if (status != "running" && _healthTimer.IsEnabled) return;
                _healthFailuresConsecutive = 0;
                UpdateStatus(_api.ConnectionLabel, Colors.LimeGreen);
                _healthTimer.Start();
                await LoadModelInfo();
                return;
            }
            if (status == "running") return;
            ++_backendGeneration;
            _healthTimer.Stop();
            ResetModelInfo();
            if (status == "starting")
                UpdateStatus("Backend iniciando", Colors.Orange);
            else if (status == "stopped")
                UpdateStatus("Backend detenido", Colors.Red);
            else if (status.StartsWith("error:", StringComparison.OrdinalIgnoreCase))
                UpdateStatus(status, Colors.Red);
            else
                UpdateStatus(status, Colors.Orange);
        });
    }

    /// <summary>
    /// Maneja las notificaciones globales del NotificationService.
    /// </summary>
    private void OnNotificationRequested(InfoBarSeverity severity, string message, string? title, int durationMs)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            GlobalNotificationBar.Severity = severity;
            GlobalNotificationBar.Message = message;
            GlobalNotificationBar.Title = title ?? "";
            GlobalNotificationBar.IsOpen = true;

            if (durationMs > 0)
            {
                var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(durationMs) };
                timer.Tick += (_, _) =>
                {
                    GlobalNotificationBar.IsOpen = false;
                    timer.Stop();
                };
                timer.Start();
            }
        });
    }

    // Ctrl+, abre Configuracion.
    private void OnRootKeyDown(object sender, Microsoft.UI.Xaml.Input.KeyRoutedEventArgs args)
    {
        if ((int)args.Key != COMMA_VIRTUAL_KEY_CODE)
            return;

        var controlState = Microsoft.UI.Input.InputKeyboardSource
            .GetKeyStateForCurrentThread(Windows.System.VirtualKey.Control);
        if ((controlState & Windows.UI.Core.CoreVirtualKeyStates.Down) == 0)
            return;

        args.Handled = true;
        foreach (var item in NavView.FooterMenuItems.OfType<NavigationViewItem>())
        {
            if ((item.Tag?.ToString() ?? "") == "settings")
            {
                NavView.SelectedItem = item;
                break;
            }
        }
    }

    private void OnNavigationChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (_suppressNavigation) return;

        if (args.SelectedItem is NavigationViewItem item)
        {
            string tag = item.Tag?.ToString() ?? "chat";
            Type pageType = tag switch
            {
                "chat" => typeof(ChatPage),
                "conversations" => typeof(ConversationsPage),
                "models" => typeof(ModelsPage),
                "server" => typeof(ServerPage),
                "keys" => typeof(ApiKeysPage),
                "settings" => typeof(SettingsPage),
                _ => typeof(ChatPage)
            };
            ContentFrame.Navigate(pageType, _api);
        }
    }

    /// <summary>
    /// Sincroniza la seleccion del NavigationView cuando una pagina navega internamente.
    /// </summary>
    private void OnContentFrameNavigated(object sender, NavigationEventArgs e)
    {
        UpdateTokenMeterVisibility();
        InvalidateTokenMeter();
        string? tag = e.SourcePageType switch
        {
            Type t when t == typeof(ChatPage) => "chat",
            Type t when t == typeof(ConversationsPage) => "conversations",
            Type t when t == typeof(ModelsPage) => "models",
            Type t when t == typeof(ServerPage) => "server",
            Type t when t == typeof(ApiKeysPage) => "keys",
            Type t when t == typeof(SettingsPage) => "settings",
            _ => null
        };

        if (tag == null) return;

        // Buscar el item en MenuItems y FooterMenuItems
        NavigationViewItem? targetItem = null;

        foreach (var item in NavView.MenuItems.OfType<NavigationViewItem>())
        {
            if (item.Tag?.ToString() == tag) { targetItem = item; break; }
        }
        if (targetItem == null)
        {
            foreach (var item in NavView.FooterMenuItems.OfType<NavigationViewItem>())
            {
                if (item.Tag?.ToString() == tag) { targetItem = item; break; }
            }
        }

        if (targetItem != null && !ReferenceEquals(NavView.SelectedItem, targetItem))
        {
            _suppressNavigation = true;
            NavView.SelectedItem = targetItem;
            _suppressNavigation = false;
        }
    }

    private async void OnUnloadModel(object sender, RoutedEventArgs e)
    {
        UnloadModelButton.IsEnabled = false;
        try
        {
            var result = await _api.UnloadModelAsync();
            if (result.Success)
            {
                await LoadModelInfo();
                NotificationService.Instance.ShowSuccess(
                    result.Message,
                    "Modelo detenido");
            }
            else if (result.Busy)
            {
                NotificationService.Instance.ShowWarning(
                    result.Message,
                    "Modelo en uso");
            }
            else
            {
                NotificationService.Instance.ShowError(
                    result.Message);
            }
        }
        finally
        {
            UnloadModelButton.IsEnabled = true;
        }
    }

    private async void OnRestartBackend(object sender, RoutedEventArgs e)
    {
        if (_windowClosed || _restartingBackend) return;
        _restartingBackend = true;
        try
        {
            UpdateStatus("Reiniciando backend", Colors.Orange);
            await _backend.StopAsync();
            if (!_windowClosed) await _backend.StartAsync();
        }
        finally { _restartingBackend = false; }
    }

    private async void OnNewConversationFromSidebar(object sender, RoutedEventArgs e)
    {
        NewConversationButton.IsEnabled = false;
        try
        {
            var created = await _api.CreateConversationAsync("");
            if (created == null)
            {
                NotificationService.Instance.ShowError(
                    "No se pudo crear la conversacion. Verifica que el backend este activo.");
                return;
            }

            foreach (var item in NavView.MenuItems.OfType<NavigationViewItem>())
            {
                if ((item.Tag?.ToString() ?? "") == "chat")
                {
                    _suppressNavigation = true;
                    NavView.SelectedItem = item;
                    _suppressNavigation = false;
                    break;
                }
            }

            ContentFrame.Navigate(typeof(ChatPage), _api);
            if (ContentFrame.Content is ChatPage chatPage)
            {
                await chatPage.LoadConversationAsync(created.Id);
            }
        }
        finally
        {
            NewConversationButton.IsEnabled = true;
        }
    }

    private void OnWindowClosed(object sender, WindowEventArgs args)
    {
        _windowClosed = true;
        _healthTimer.Stop();
        _tokenTimer.Stop();
        ChatContext.Changed -= InvalidateTokenMeter;
        _backend.StatusChanged -= OnBackendStatusChanged;
        _api.ModelDisplayNameChanged -= OnModelDisplayNameChanged;
        NotificationService.Instance.NotificationRequested -= OnNotificationRequested;
        _backend.Dispose();
        _api.Dispose();
    }
}
