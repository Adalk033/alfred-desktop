using Alfred.UI.Models;
using Alfred.UI.Services;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using Windows.System;
using Windows.Storage.Pickers;
using System.Runtime.InteropServices.WindowsRuntime;

namespace Alfred.UI.Pages;

public sealed partial class ModelsPage : Page
{
    private AlfredApiClient? _api;
    private readonly ModelDownloadService _downloader = new();
    private readonly HuggingFaceService _hf = new();
    private const string StarterChoiceSetting = "starter_model_choice";
    private bool _profileBusy;
    private bool _configLoaded;
    private bool _loadingIdleTimeout;
    private bool _isAutoTuned;          // true cuando los valores mostrados son del auto-tune
    private bool _modelTransferActive;
    private int _starterSelectionGeneration;
    private int _modelTransferGeneration;
    private int _configDraftRevision;
    private bool _suppressConfigChange = true; // también durante InitializeComponent
    private bool _catalogAvailable;

    public UiPreferences Prefs => UiPreferences.Instance;

    public ModelsPage()
    {
        InitializeComponent();
        _suppressConfigChange = false;
        StarterModelCombo.ItemsSource = StarterModelCatalog.Models;
        Unloaded += (_, _) =>
        {
            _resourceLifetime.Cancel();
            _downloader.Dispose();
            _hf.Dispose();
        };

        // Marcar config como "Custom" cuando el usuario toca cualquier NumberBox
        NCtxBox.ValueChanged += OnConfigValueChanged;
        NGpuLayersBox.ValueChanged += OnConfigValueChanged;
        NBatchBox.ValueChanged += OnConfigValueChanged;
        NThreadsBox.ValueChanged += OnConfigValueChanged;
        TemperatureBox.ValueChanged += OnConfigValueChanged;
        TopPBox.ValueChanged += OnConfigValueChanged;
        MaxTokensBox.ValueChanged += OnConfigValueChanged;
        SeedBox.ValueChanged += OnConfigValueChanged;

        // Tuning avanzado: NumberBoxes
        NUbatchBox.ValueChanged += OnConfigValueChanged;
        NThreadsBatchBox.ValueChanged += OnConfigValueChanged;
        TopKBox.ValueChanged += OnConfigValueChanged;
        MinPBox.ValueChanged += OnConfigValueChanged;
        RepeatPenaltyBox.ValueChanged += OnConfigValueChanged;
        RepeatLastNBox.ValueChanged += OnConfigValueChanged;
    }

    private void OnAdvancedSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressConfigChange) return;
        SetConfigMode(isAutoTuned: false);
    }

    private void OnAdvancedToggled(object sender, RoutedEventArgs e)
    {
        if (_suppressConfigChange) return;
        SetConfigMode(isAutoTuned: false);
    }

    private void OnConfigValueChanged(NumberBox sender, NumberBoxValueChangedEventArgs args)
    {
        if (_suppressConfigChange) return;
        SetConfigMode(isAutoTuned: false);
    }

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        if (e.Parameter is AlfredApiClient api)
            _api = api;
        try
        {
        if(_api!=null){_downloader.Configure(_api);_hf.Configure(_api);}

        ModelsDirText.Text = $"Directorio de modelos: {_downloader.ModelsDirectory}";
        await LoadData();
        if (!_catalogAvailable) return;
        await LoadConfig();
        await LoadResourceEditor();
        ApplyServerPermissions();
        await RefreshServerJobs();
        if (_api != null && StarterModelCombo.SelectedItem == null)
        {
            var savedChoice = await _api.GetUserSettingAsync(StarterChoiceSetting);
            if (ReferenceEquals(Frame?.Content, this) && StarterModelCombo.SelectedItem == null)
                StarterModelCombo.SelectedItem = StarterModelCatalog.Models.FirstOrDefault(option =>
                    string.Equals(option.FileName, savedChoice, StringComparison.Ordinal));
        }
        }
        catch (Exception error) { ShowModelConnectionError(error); }
        finally { ApplyServerPermissions(); }
    }

    // ========================================================================
    // Busqueda de GGUF en HuggingFace
    // ========================================================================

    private async void OnSearchClick(object sender, RoutedEventArgs e)
    {
        await SearchGgufModels();
    }

    private async void OnSearchKeyDown(object sender, Microsoft.UI.Xaml.Input.KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Enter)
        {
            e.Handled = true;
            await SearchGgufModels();
        }
    }

    private async Task SearchGgufModels()
    {
        string query = SearchBox.Text.Trim();
        if (string.IsNullOrEmpty(query)) return;

        // Reset UI
        SearchButton.IsEnabled = false;
        SearchProgress.Visibility = Visibility.Visible;
        SearchStatusText.Text = "Buscando versiones GGUF...";
        SearchStatusText.Visibility = Visibility.Visible;
        RepoResultsPanel.Visibility = Visibility.Collapsed;
        FileResultsPanel.Visibility = Visibility.Collapsed;

        try
        {
            if (Uri.TryCreate(query, UriKind.Absolute, out _))
            {
                await LoadGgufFiles(query);
                return;
            }
            var repos = await _hf.SearchGgufReposAsync(query);

            if (repos.Count == 0)
            {
                SearchStatusText.Text = "No se encontraron repositorios GGUF para este modelo.";
                SearchProgress.Visibility = Visibility.Collapsed;
                return;
            }

            if (repos.Count == 1)
            {
                // Si solo hay un repo, mostrar archivos directamente
                SearchStatusText.Text = $"Repositorio: {repos[0].Id}";
                await LoadGgufFiles(repos[0].Id);
            }
            else
            {
                // Mostrar lista de repos para elegir
                SearchStatusText.Text = $"{repos.Count} repositorios encontrados. Selecciona uno:";
                var items = repos.Select(r =>
                {
                    string label = r.Id;
                    if (r.Downloads > 0)
                        label += $"  ({FormatDownloads(r.Downloads)} descargas)";
                    return label;
                }).ToList();

                RepoListView.ItemsSource = items;
                RepoResultsPanel.Visibility = Visibility.Visible;

                // Guardar los IDs para referencia
                RepoListView.Tag = repos;
            }
        }
        catch (Exception ex)
        {
            SearchStatusText.Text = $"Error en la busqueda: {ex.Message}";
        }
        finally
        {
            SearchProgress.Visibility = Visibility.Collapsed;
            SearchButton.IsEnabled = true;
        }
    }

    private async void OnRepoSelected(object sender, SelectionChangedEventArgs e)
    {
        if (RepoListView.SelectedIndex < 0) return;
        if (RepoListView.Tag is not List<HfRepoResult> repos) return;

        var selected = repos[RepoListView.SelectedIndex];
        SearchStatusText.Text = $"Cargando archivos de {selected.Id}...";
        SearchProgress.Visibility = Visibility.Visible;

        await LoadGgufFiles(selected.Id);

        SearchProgress.Visibility = Visibility.Collapsed;
    }

    private async Task LoadGgufFiles(string repoId)
    {
        var files = await _hf.ListGgufFilesAsync(repoId);
        repoId = HuggingFaceService.ParseModelId(repoId);

        if (files.Count == 0)
        {
            SearchStatusText.Text = $"No se encontraron archivos .gguf en {repoId}";
            FileResultsPanel.Visibility = Visibility.Collapsed;
            return;
        }

        SearchStatusText.Text = $"{files.Count} archivos GGUF en {repoId}";
        FileResultsHeader.Text = $"Archivos en {repoId}:";
        FileListView.ItemsSource = files;
        FileResultsPanel.Visibility = Visibility.Visible;
    }

    private void OnFileRowPointerEntered(object sender, PointerRoutedEventArgs e)
    {
        if (e.Pointer.PointerDeviceType == Microsoft.UI.Input.PointerDeviceType.Mouse)
            SetFileRowHighlight((FrameworkElement)sender, true);
    }

    private void OnFileRowPointerExited(object sender, PointerRoutedEventArgs e)
    {
        if (e.Pointer.PointerDeviceType == Microsoft.UI.Input.PointerDeviceType.Mouse)
            SetFileRowHighlight((FrameworkElement)sender, false);
    }

    private void OnFileRowDataContextChanged(FrameworkElement sender, DataContextChangedEventArgs e) =>
        SetFileRowHighlight(sender, false);

    private static void SetFileRowHighlight(FrameworkElement row, bool visible)
    {
        if (row.FindName("FileRowHighlight") is Border highlight)
            highlight.Opacity = visible ? 1 : 0;
    }

    // ========================================================================
    // Descarga de archivo GGUF
    // ========================================================================

    private async void OnStarterModelSelected(object sender, SelectionChangedEventArgs e)
    {
        int generation = ++_starterSelectionGeneration;
        if (StarterModelCombo.SelectedItem is not StarterModelOption option)
        {
            StarterDownloadButton.IsEnabled = false;
            StarterDetails.Text = "";
            return;
        }
        StarterDetails.Text = $"{option.Label} · Tamaño aproximado: {FormatBytes(option.EstimatedBytes)}\nOrigen: Hugging Face / {option.RepoId}\nLicencia: {option.License}\nCalculando compatibilidad...";
        StarterDownloadButton.IsEnabled = !_modelTransferActive;
        if (_api == null) return;
        var estimate = await _api.EstimateModelAsync(option.EstimatedBytes);
        if (generation != _starterSelectionGeneration || !ReferenceEquals(StarterModelCombo.SelectedItem, option)) return;
        StarterDetails.Text = $"{option.Label} · Tamaño aproximado: {FormatBytes(option.EstimatedBytes)}\nOrigen: Hugging Face / {option.RepoId}\nLicencia: {option.License}\n{ModelEstimate.Describe(estimate?.Estimate)}";
    }

    private async void OnStarterDownload(object sender, RoutedEventArgs e)
    {
        if (_modelTransferActive || _downloader.IsDownloading || StarterModelCombo.SelectedItem is not StarterModelOption option) return;
        _modelTransferActive = true;
        StarterDownloadButton.IsEnabled = false;
        try
        {
            if (_api != null && !await _api.SetUserSettingAsync(StarterChoiceSetting, option.FileName))
                NotificationService.Instance.ShowWarning(
                    "No se pudo guardar tu elección. Si cierras Alfred, selecciona el mismo modelo para reanudar la descarga.",
                    "Modelos");
            DownloadProgressText.Visibility = Visibility.Visible;
            DownloadProgressText.Text = "Consultando el archivo elegido en Hugging Face...";
            var file = await StarterModelCatalog.ResolveAsync(option, _hf);
            if (file == null)
            {
                DownloadProgressText.Text = "No se pudo encontrar el archivo elegido. Comprueba tu conexión o elige otro modelo.";
                return;
            }
            bool success = await RunModelTransferAsync(StarterDownloadButton, "Descargar y usar", file.FileName, "Descargando",
                progress => _downloader.DownloadModelAsync(file, progress), alreadyReserved: true);
            if (success) await SelectImportedModelAsync(file.FileName);
        }
        catch
        {
            DownloadProgressText.Text = "No se pudo consultar el modelo. Comprueba tu conexión y vuelve a intentarlo.";
        }
        finally
        {
            _modelTransferActive = false;
            ImportModelButton.IsEnabled = true;
            StarterDownloadButton.IsEnabled = StarterModelCombo.SelectedItem != null;
        }
    }

    private async Task SelectImportedModelAsync(string fileName)
    {
        if (_api == null) return;
        DownloadProgressText.Text = "Cargando modelo...";
        var (success, error, warning) = await _api.ChangeModelAsync(await _downloader.ResolveModelIdAsync(fileName));
        DownloadProgressText.Text = success
            ? "Modelo listo. Ya puedes volver al chat."
            : $"El modelo está disponible, pero no se pudo cargar. Puedes intentarlo desde la lista. {error}";
        if (success && !string.IsNullOrEmpty(warning)) DownloadProgressText.Text += " " + warning;
        await LoadData();
    }

    private void OnGoToChat(object sender, RoutedEventArgs e)
    {
        if (_api != null) Frame.Navigate(typeof(ChatPage), _api);
    }

    private async void OnDownloadGgufFile(object sender, RoutedEventArgs e)
    {
        if (sender is not Button btn || btn.Tag is not HfGgufFile file) return;
        if (_modelTransferActive || _downloader.IsDownloading)
        {
            NotificationService.Instance.ShowWarning("Ya hay una operación de modelos en curso.", "Modelos");
            return;
        }
        await RunModelTransferAsync(btn, "Descargar", file.FileName, "Descargando",
            progress => _downloader.DownloadModelAsync(file, progress));
    }

    private async void OnImportGgufFile(object sender, RoutedEventArgs e)
    {
        if (_modelTransferActive || _downloader.IsDownloading) return;
        // Reservar durante el selector para evitar dos operaciones simultáneas.
        _modelTransferActive = true;
        ImportModelButton.IsEnabled = false;
        try
        {
            var picker = new FileOpenPicker();
            picker.FileTypeFilter.Add(".gguf");
            if (App.CurrentWindow is null) return;
            var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(App.CurrentWindow);
            WinRT.Interop.InitializeWithWindow.Initialize(picker, hwnd);
            var file = await picker.PickSingleFileAsync();
            if (file == null) return;
            bool success = await RunModelTransferAsync(ImportModelButton, "Importar GGUF", file.Name, "Importando",
                progress => _downloader.ImportModelAsync(file.Path, progress),
                alreadyReserved: true);
            if (success) await SelectImportedModelAsync(file.Name);
        }
        catch
        {
            DownloadProgressText.Text = "No se pudo abrir el archivo seleccionado.";
            DownloadProgressText.Visibility = Visibility.Visible;
        }
        finally
        {
            _modelTransferActive = false;
            ImportModelButton.IsEnabled = true;
            StarterDownloadButton.IsEnabled = StarterModelCombo.SelectedItem != null;
        }
    }

    private async Task<bool> RunModelTransferAsync(Button button, string originalLabel, string fileName,
        string action, Func<Action<DownloadProgress>, Task<bool>> transfer, bool alreadyReserved = false)
    {
        if (!alreadyReserved && (_modelTransferActive || _downloader.IsDownloading)) return false;
        _modelTransferActive = true;
        int generation = ++_modelTransferGeneration;
        button.IsEnabled = false;
        button.Content = action + "...";
        ImportModelButton.IsEnabled = false;
        DownloadProgressBar.Visibility = Visibility.Visible;
        DownloadProgressBar.Value = 0;
        DownloadProgressText.Visibility = Visibility.Visible;
        DownloadProgressText.Text = $"{action}: {fileName}...";
        CancelDownloadButton.IsEnabled = true;
        CancelDownloadButton.Visibility = Visibility.Visible;
        string? finalMessage = null;
        try
        {
            bool success = await transfer(progress =>
            {
                // El servicio puede reutilizar el objeto de progreso: copiar valores
                // antes de despachar para no mostrar estados posteriores como anteriores.
                string? error = progress.Error;
                bool cancelled = progress.IsCancelled;
                bool completed = progress.IsCompleted;
                long current = progress.BytesDownloaded;
                long total = progress.TotalBytes;
                double percent = progress.Percentage;
                if (error != null) finalMessage = $"No se pudo completar la operación: {error}";
                else if (cancelled) finalMessage = "Operación cancelada.";
                else if (completed) finalMessage = $"{fileName} disponible en modelos.";
                DispatcherQueue.TryEnqueue(() =>
                {
                    if (generation != _modelTransferGeneration || !CancelDownloadButton.IsEnabled) return;
                    if (error != null || cancelled || completed) return;
                    DownloadProgressBar.Value = Math.Clamp(percent, 0, 100);
                    DownloadProgressBar.IsIndeterminate = total <= 0;
                    string operation = progress.Phase switch
                    {
                        "verifying" => "Verificando", "finalizing" => "Finalizando",
                        "registering" => "Registrando", _ => action
                    };
                    DownloadProgressText.Text = total>0 ? $"{operation} {fileName}: {FormatBytes(current)} / {FormatBytes(total)} ({percent:F1}%)" : $"{operation} {fileName}: {FormatBytes(current)} / total desconocido";
                });
            });
            DownloadProgressText.Text = finalMessage ?? (success
                ? $"{fileName} disponible en modelos."
                : "No se pudo completar la operación. Vuelve a intentarlo.");
            if (success) await LoadData();
            return success;
        }
        catch
        {
            DownloadProgressText.Text = "No se pudo completar la operación. Vuelve a intentarlo.";
            return false;
        }
        finally
        {
            _modelTransferGeneration++;
            if (!alreadyReserved) _modelTransferActive = false;
            CancelDownloadButton.Visibility = Visibility.Collapsed;
            DownloadProgressBar.Visibility = Visibility.Collapsed;
            button.IsEnabled = !alreadyReserved;
            button.Content = originalLabel;
            ImportModelButton.IsEnabled = !alreadyReserved;
        }
    }

    private void OnCancelDownload(object sender, RoutedEventArgs e)
    {
        CancelDownloadButton.IsEnabled = false;
        DownloadProgressText.Text = "Cancelando operación...";
        _downloader.CancelDownload();
    }

    // ========================================================================
    // Estado y lista de modelos en disco
    // ========================================================================

    private async Task LoadData()
    {
        if (_api == null) return;
        _catalogAvailable = false;
        ModelConnectionInfoBar.IsOpen = false;
        try
        {
        try { await _downloader.RefreshInstalledAsync(); }
        catch (ServerApiException error) when (error.Status is 403 or 404) { }

        var status = await _api.GetModelStatusAsync();
        RuntimeStatus.Visibility = Visibility.Collapsed;
        ThinkingEnabledToggle.IsEnabled = false;
        ThinkingEnabledToggle.Header = status?.Chat?.Reasoning switch
        {
            "effort" => "Esfuerzo de razonamiento predeterminado",
            "always_on" => "Razonamiento obligatorio del modelo",
            "unavailable" => "Razonamiento no identificado",
            _ => "Razonamiento"
        };
        if (status != null)
        {
            LlmStatus.Text = status.LlmLoaded
                ? (status.LlmModel == null ? "Cargado" : _api.GetModelDisplayName(status.LlmModel))
                : "No cargado";

            if (status.LlmLoaded && status.Runtime is { } runtime)
            {
                var parts = new List<string>();
                if (status.Chat is { } chat)
                {
                    if (!string.IsNullOrEmpty(chat.Architecture)) parts.Add(chat.Architecture);
                    parts.Add(chat.PromptFormat == "gguf_jinja" ? "Plantilla GGUF" : "Modo completado");
                    if (chat.ToolCalls) parts.Add("Herramientas nativas");
                }
                if (runtime.Mode == "cpu") parts.Add("Modo CPU");
                else if (runtime.Mode == "gpu_requested") parts.Add("Se solicitó aceleración GPU");
                if (runtime.NCtx is > 0) parts.Add($"Contexto aplicado: {runtime.NCtx.Value:N0} tokens");
                string? fallback = runtime.FallbackReason switch
                {
                    "gpu_unavailable" => "GPU no disponible; se usó una alternativa de carga",
                    "reduced_gpu_layers" => "Se redujeron las capas solicitadas para GPU",
                    "cpu_after_gpu_selection" => "Se usó CPU después de seleccionar GPU",
                    null or "" => null,
                    _ => "Se usó una alternativa de carga"
                };
                if (fallback != null) parts.Add(fallback);
                if (parts.Count > 0)
                {
                    RuntimeStatus.Text = string.Join(" · ", parts);
                    RuntimeStatus.Visibility = Visibility.Visible;
                }
            }
            if (!string.IsNullOrEmpty(status.ModelsDir))
                ModelsDirText.Text = $"Directorio de modelos: {status.ModelsDir}";
        }

        else LlmStatus.Text = "Estado no disponible";

        var models = ModelListHelpers.Deduplicate(await _api.ListModelsAsync(includeEstimates: true));
        ModelListView.ItemsSource = models;
        string? preferredName = (VerifiedProfileModelCombo.SelectedItem as ModelInfo)?.Name
            ?? status?.LlmModel;
        VerifiedProfileModelCombo.ItemsSource = models;
        VerifiedProfileModelCombo.SelectedItem = models.FirstOrDefault(model =>
            string.Equals(model.Name, preferredName, StringComparison.OrdinalIgnoreCase));
        EmptyText.Visibility = models.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        _catalogAvailable = true;
        }
        catch (Exception error) { ShowModelConnectionError(error); }
    }

    private void ShowModelConnectionError(Exception error)
    {
        App.LogCrash("ModelsPage", error);
        ModelListView.ItemsSource = null;
        VerifiedProfileModelCombo.ItemsSource = null;
        EmptyText.Visibility = Visibility.Collapsed;
        LlmStatus.Text = "Modelos no disponibles";
        RuntimeStatus.Visibility = Visibility.Collapsed;
        _configLoaded = false;
        SaveConfigButton.IsEnabled = false;
        ModelConnectionInfoBar.Message = ModelConnectionError.Describe(error);
        ModelConnectionInfoBar.IsOpen = true;
    }

    private void OnConfigureModelConnection(object sender, RoutedEventArgs e)
        => Frame?.Navigate(typeof(SettingsPage), _api);

    private async void OnRenameModel(object sender, RoutedEventArgs e)
    {
        if (_api == null || sender is not Button { Tag: ModelInfo model } button) return;
        string serverRoot = _api.Profile.ServerRoot.AbsoluteUri;
        button.IsEnabled = false;
        try
        {
            var input = new TextBox
            {
                Header = "Nombre visible", Text = model.DisplayName, MaxLength = 80,
                Description = "Solo se muestra en este Desktop. Déjalo vacío para restaurar el nombre del GGUF."
            };
            var content = new StackPanel { Spacing = 12 };
            content.Children.Add(input);
            content.Children.Add(new TextBlock { Text = "ID: " + model.Name, TextWrapping = TextWrapping.Wrap });
            var dialog = new ContentDialog
            {
                Title = "Renombrar modelo", Content = content, PrimaryButtonText = "Guardar",
                CloseButtonText = "Cancelar", DefaultButton = ContentDialogButton.Primary, XamlRoot = XamlRoot
            };
            if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
            if (_api.Profile.ServerRoot.AbsoluteUri != serverRoot)
                throw new InvalidOperationException("La conexión cambió. Vuelve a abrir el modelo para renombrarlo.");
            _api.SetModelDisplayName(model.Name, input.Text);
            await LoadData();
            NotificationService.Instance.ShowSuccess("Nombre actualizado en Desktop.", "Modelos");
        }
        catch (Exception error)
        {
            App.LogCrash("RenameModel", error);
            NotificationService.Instance.ShowWarning(error.Message, "No se pudo cambiar el nombre");
        }
        finally { button.IsEnabled = true; }
    }

    private async void OnChangeModel(object sender, RoutedEventArgs e)
    {
        if (_api == null) return;
        if (sender is not Button btn || btn.Tag is not string modelPath) return;

        btn.IsEnabled = false;
        btn.Content = "Cargando...";

        try
        {
            var (success, error, warning) = await _api.ChangeModelAsync(modelPath);
            if (success)
            {
                await LoadData();
                if (!string.IsNullOrEmpty(warning))
                    await ShowWarning(warning);
            }
            else
            {
                await ShowError($"No se pudo cargar el modelo LLM.\n\n{error}");
            }
        }
        catch (Exception error) { ShowModelConnectionError(error); }
        finally
        {
            btn.IsEnabled = true;
            btn.Content = "Usar como LLM";
        }
    }

    // ========================================================================
    // Eliminar modelo
    // ========================================================================

    private async void OnDeleteModel(object sender, RoutedEventArgs e)
    {
        if (_api == null) return;
        if (sender is not Button btn || btn.Tag is not string modelName) return;

        // Dialogo de confirmacion
        var dialog = new ContentDialog
        {
            Title = "Eliminar modelo",
            Content = $"¿Estas seguro de que deseas eliminar \"{modelName}\"?\n\nEsta accion no se puede deshacer.",
            PrimaryButtonText = "Eliminar",
            CloseButtonText = "Cancelar",
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = this.XamlRoot
        };

        var result = await dialog.ShowAsync();
        if (result != ContentDialogResult.Primary) return;

        btn.IsEnabled = false;
        btn.Content = "Eliminando...";

        try
        {
            var (success, error) = await _api.DeleteModelAsync(modelName);
            if (success)
            {
                await LoadData();
            }
            else
            {
                await ShowError($"No se pudo eliminar el modelo.\n\n{error}");
            }
        }
        finally
        {
            btn.IsEnabled = true;
            btn.Content = "Eliminar";
        }
    }

    // ========================================================================
    // Configuracion del modelo LLM
    // ========================================================================

    private async Task LoadConfig()
    {
        if (_api == null) return;

        _configLoaded = false;
        SaveConfigButton.IsEnabled = false;
        var config = await _api.GetModelConfigAsync();
        if (config != null)
        {
            DisplayModelConfig(config, includeThinking: true);
            _configLoaded = true;
            SaveConfigButton.IsEnabled = true;
        }
        else
        {
            ConfigInfoBar.Severity = InfoBarSeverity.Warning;
            ConfigInfoBar.Message = "No se pudo leer la configuración del modelo. Vuelve a abrir esta pantalla para intentarlo de nuevo.";
            ConfigInfoBar.IsOpen = true;
        }

        _loadingIdleTimeout = true;
        try
        {
            var timeoutStr = await _api.GetAppSettingAsync("model_idle_timeout_sec");
            if (int.TryParse(timeoutStr, out int idleTimeout))
            {
                IdleTimeoutBox.Value = idleTimeout;
                UpdateIdleTimeoutHint(idleTimeout);
            }
            else
            {
                IdleTimeoutBox.Value = double.NaN;
                IdleTimeoutHint.Text = "Política de inactividad no disponible con esta conexión.";
            }
        }
        finally { _loadingIdleTimeout = false; }
    }

    private void DisplayModelConfig(ModelConfig config, bool includeThinking)
    {
        _suppressConfigChange = true;
        try
        {
            if (includeThinking)
            {
                ResourceSummary.Text = config.ContextSummary;
                NCtxBox.Maximum = config.ContextLimit;
                ResourceProfile.SelectedIndex = 0;
                RefreshProfileFields();
            }
            NCtxBox.Value = config.NCtx > 0 ? config.NCtx : Math.Min(4096,config.ContextLimit);
            NGpuLayersBox.Value = Math.Max(0,config.NGpuLayers);
            NBatchBox.Value = config.NBatch;
            NThreadsBox.Value = config.NThreads;
            TemperatureBox.Value = Math.Round(config.Temperature, 4);
            TopPBox.Value = Math.Round(config.TopP, 4);
            MaxTokensBox.Value = config.MaxTokens;
            SeedBox.Value = config.Seed;
            NUbatchBox.Value = config.NUbatch;
            NThreadsBatchBox.Value = config.NThreadsBatch;
            TopKBox.Value = config.TopK;
            MinPBox.Value = Math.Round(config.MinP, 4);
            RepeatPenaltyBox.Value = Math.Round(config.RepeatPenalty, 4);
            RepeatLastNBox.Value = config.RepeatLastN;
            if (includeThinking) ThinkingEnabledToggle.IsOn = config.ThinkingEnabled;
            OffloadKqvToggle.IsOn = config.OffloadKqv;
            UseMmapToggle.IsOn = config.UseMmap;
            UseMlockToggle.IsOn = config.UseMlock;
            SelectComboByTag(FlashAttnCombo, config.FlashAttn.ToString());
            SelectComboByTag(CacheKCombo, config.CacheTypeK);
            SelectComboByTag(CacheVCombo, config.CacheTypeV);
        }
        finally { _suppressConfigChange = false; }
    }

    private async void OnRestoreVerifiedProfile(object sender, RoutedEventArgs e)
    {
        if (_api == null || sender is not Button button || _profileBusy) return;
        if (!_configLoaded || VerifiedProfileModelCombo.SelectedItem is not ModelInfo model)
        {
            NotificationService.Instance.ShowInfo("Elige un modelo y espera a que carguen los ajustes.");
            return;
        }

        button.IsEnabled = false;
        int revision = _configDraftRevision;
        try
        {
            var response = await _api.GetVerifiedModelProfileAsync(model.Name);
            if (!IsLoaded || _profileBusy || revision != _configDraftRevision ||
                !ReferenceEquals(model, VerifiedProfileModelCombo.SelectedItem)) return;
            var profile = response?.Profile;
            if (profile is { SchemaVersion: 1, Settings: { } settings })
            {
                DisplayModelConfig(settings, includeThinking: false);
                SetConfigMode(isAutoTuned: false);
                AdvancedSettingsExpander.IsExpanded = true;
                ConfigInfoBar.Severity = InfoBarSeverity.Informational;
                ConfigInfoBar.Message = "Revisa los valores del perfil y pulsa Guardar configuración para aplicarlos.";
            }
            else
            {
                ConfigInfoBar.Severity = InfoBarSeverity.Warning;
                ConfigInfoBar.Message = response == null
                    ? "No se pudo consultar el perfil. Comprueba la conexión y vuelve a intentarlo."
                    : "No hay preferencias guardadas para este modelo y conexión.";
            }
            ConfigInfoBar.IsOpen = true;
        }
        finally
        {
            button.IsEnabled = true;
            if (button.IsLoaded) button.Focus(FocusState.Programmatic);
        }
    }

    private static void SelectComboByTag(ComboBox combo, string tag)
    {
        for (int i = 0; i < combo.Items.Count; i++)
        {
            if (combo.Items[i] is ComboBoxItem item && item.Tag?.ToString() == tag)
            {
                combo.SelectedIndex = i;
                return;
            }
        }
        combo.SelectedIndex = 0;
    }

    private static int GetIntTag(ComboBox combo, int fallback)
    {
        if (combo.SelectedItem is ComboBoxItem item &&
            int.TryParse(item.Tag?.ToString(), out int v))
            return v;
        return fallback;
    }

    private static string GetStringTag(ComboBox combo, string fallback)
    {
        if (combo.SelectedItem is ComboBoxItem item)
            return item.Tag?.ToString() ?? fallback;
        return fallback;
    }

    private void UpdateIdleTimeoutHint(int secs)
    {
        IdleTimeoutHint.Text = secs == 0
            ? "Sin descarga automática por inactividad en Server."
            : $"Server descargará el modelo tras {secs} segundos sin consultas.";
    }

    private async void OnIdleTimeoutChanged(NumberBox sender, NumberBoxValueChangedEventArgs args)
    {
        if (_api == null || _loadingIdleTimeout || !_api.HasScope("system:manage") || double.IsNaN(args.NewValue)) return;
        int secs = (int)args.NewValue;
        if(await _api.SetAppSettingAsync("model_idle_timeout_sec", secs.ToString()))UpdateIdleTimeoutHint(secs);
        else NotificationService.Instance.ShowWarning("No se pudo actualizar la política del servidor.","Modelos");
    }

    private async void OnSaveConfig(object sender, RoutedEventArgs e)
    {
        if (_api == null || _profileBusy || !_configLoaded) return;
        _profileBusy = true;
        AutoTuneButton.IsEnabled = false;
        LowMemoryButton.IsEnabled = false;
        SaveConfigButton.IsEnabled = false;

        var config = new ModelConfig
        {
            NCtx = (int)NCtxBox.Value,
            NGpuLayers = (int)NGpuLayersBox.Value,
            NBatch = (int)NBatchBox.Value,
            NThreads = (int)NThreadsBox.Value,
            Temperature = (float)TemperatureBox.Value,
            TopP = (float)TopPBox.Value,
            MaxTokens = (int)MaxTokensBox.Value,
            Seed = (int)SeedBox.Value,

            // Tuning avanzado
            NUbatch = (int)NUbatchBox.Value,
            NThreadsBatch = (int)NThreadsBatchBox.Value,
            FlashAttn = GetIntTag(FlashAttnCombo, -1),
            OffloadKqv = OffloadKqvToggle.IsOn,
            UseMmap = UseMmapToggle.IsOn,
            UseMlock = UseMlockToggle.IsOn,
            CacheTypeK = GetStringTag(CacheKCombo, "f16"),
            CacheTypeV = GetStringTag(CacheVCombo, "f16"),
            TopK = (int)TopKBox.Value,
            MinP = (float)MinPBox.Value,
            RepeatPenalty = (float)RepeatPenaltyBox.Value,
            RepeatLastN = (int)RepeatLastNBox.Value,
            ThinkingEnabled = ThinkingEnabledToggle.IsOn
        };

        var (success, needsReload, error) = await _api.SetModelConfigAsync(config);

        if (success)
        {
            SetConfigMode(isAutoTuned: false);
            if (needsReload)
            {
                ConfigInfoBar.Severity = Microsoft.UI.Xaml.Controls.InfoBarSeverity.Warning;
                ConfigInfoBar.Message = "Configuracion guardada. Los cambios de carga se aplicaran la proxima vez que se cargue el modelo. Detene el modelo y vuelve a cargarlo para aplicar los cambios.";
            }
            else
            {
                ConfigInfoBar.Severity = Microsoft.UI.Xaml.Controls.InfoBarSeverity.Success;
                ConfigInfoBar.Message = "Configuracion guardada correctamente.";
            }
            ConfigInfoBar.IsOpen = true;
        }
        else
        {
            ConfigInfoBar.Severity = Microsoft.UI.Xaml.Controls.InfoBarSeverity.Error;
            ConfigInfoBar.Message = error ?? "No se pudo guardar la configuración.";
            ConfigInfoBar.IsOpen = true;
        }

        SaveConfigButton.IsEnabled = true;
        AutoTuneButton.IsEnabled = true;
        LowMemoryButton.IsEnabled = true;
        _profileBusy = false;
    }

    private void OnResetConfig(object sender, RoutedEventArgs e)
    {
        _suppressConfigChange = true;
        NCtxBox.Value = 4096;
        NGpuLayersBox.Value = 99;
        NBatchBox.Value = 512;
        NThreadsBox.Value = 0;
        TemperatureBox.Value = 0.7;
        TopPBox.Value = 0.9;
        MaxTokensBox.Value = 2048;
        SeedBox.Value = -1;

        // Tuning avanzado: defaults
        NUbatchBox.Value = 0;
        NThreadsBatchBox.Value = 0;
        TopKBox.Value = 40;
        MinPBox.Value = 0.05;
        RepeatPenaltyBox.Value = 1.10;
        RepeatLastNBox.Value = 64;
        ThinkingEnabledToggle.IsOn = true;
        OffloadKqvToggle.IsOn = true;
        UseMmapToggle.IsOn = true;
        UseMlockToggle.IsOn = false;
        SelectComboByTag(FlashAttnCombo, "-1");
        SelectComboByTag(CacheKCombo, "f16");
        SelectComboByTag(CacheVCombo, "f16");
        _suppressConfigChange = false;

        SetConfigMode(isAutoTuned: false);
        HardwareInfoText.Visibility = Visibility.Collapsed;

        ConfigInfoBar.Severity = Microsoft.UI.Xaml.Controls.InfoBarSeverity.Informational;
        ConfigInfoBar.Message = "Valores restablecidos a los predeterminados. Presiona 'Guardar' para aplicar.";
        ConfigInfoBar.IsOpen = true;
    }

    private async void OnAutoTune(object sender, RoutedEventArgs e) => await ApplyBasicProfileAsync(false);

    private async void OnLowMemory(object sender, RoutedEventArgs e) => await ApplyBasicProfileAsync(true);

    private async Task ApplyBasicProfileAsync(bool lowMemory)
    {
        if (_api == null || _profileBusy) return;
        _profileBusy = true;
        AutoTuneButton.IsEnabled = false;
        LowMemoryButton.IsEnabled = false;
        AdvancedSettingsExpander.IsEnabled = false;
        try
        {
            var config = await _api.GetModelConfigAsync();
            var tuned = await _api.GetAutoTuneAsync();
            if (config == null || tuned == null)
                throw new IOException("No se pudo obtener la estimación de Server; comprueba conexión y permiso system:read.");
            config.NCtx = lowMemory ? Math.Min(tuned.NCtx, 2048) : tuned.NCtx;
            config.NBatch = lowMemory ? Math.Min(tuned.NBatch, 128) : tuned.NBatch;
            config.NUbatch = lowMemory ? Math.Min(tuned.NUbatch > 0 ? tuned.NUbatch : config.NBatch, config.NBatch) : tuned.NUbatch;
            config.MaxTokens = lowMemory ? Math.Min(tuned.MaxTokens, Math.Min(512, config.NCtx)) : tuned.MaxTokens;
            config.NGpuLayers = tuned.NGpuLayers;
            config.NThreads = tuned.NThreads;
            config.FlashAttn = tuned.FlashAttn;
            config.OffloadKqv = tuned.OffloadKqv;
            config.CacheTypeK = tuned.CacheTypeK;
            config.CacheTypeV = tuned.CacheTypeV;
            DisplayModelConfig(config, includeThinking: false);
            _isAutoTuned = false;
            ConfigModeText.Text = lowMemory ? "Sugerencia de menor consumo" : "Sugerencia aproximada";
            HardwareInfoText.Text = "Estimación aproximada del servidor; no garantiza que el modelo quepa en memoria.";
            HardwareInfoText.Visibility = Visibility.Visible;
            ConfigInfoBar.Severity = InfoBarSeverity.Informational;
            ConfigInfoBar.Message = "Sugerencia preparada. Guarda los parámetros por solicitud y, con permisos administrativos, aplica los recursos en Server.";
        }
        catch (Exception error)
        {
            ConfigInfoBar.Severity = InfoBarSeverity.Error;
            ConfigInfoBar.Message = error.Message;
        }
        finally
        {
            ConfigInfoBar.IsOpen = true;
            _profileBusy = false;
            AutoTuneButton.IsEnabled = true;
            LowMemoryButton.IsEnabled = true;
            AdvancedSettingsExpander.IsEnabled = true;
        }
    }

    // ========================================================================
    // Presets rapidos (Velocidad / Balanceado / Calidad)
    // ========================================================================

    private void OnPresetSpeed(object sender, RoutedEventArgs e)
    {
        _suppressConfigChange = true;
        // Velocidad: contexto reducido, sampling barato, KV quant agresivo
        NCtxBox.Value = 2048;
        NBatchBox.Value = 512;
        NUbatchBox.Value = 512;
        MaxTokensBox.Value = 512;
        TopKBox.Value = 20;
        MinPBox.Value = 0.1;
        RepeatPenaltyBox.Value = 1.0;
        RepeatLastNBox.Value = 0;
        TemperatureBox.Value = 0.7;
        TopPBox.Value = 0.9;
        OffloadKqvToggle.IsOn = true;
        SelectComboByTag(FlashAttnCombo, "1");
        SelectComboByTag(CacheKCombo, "q4_0");
        SelectComboByTag(CacheVCombo, "q4_0");
        _suppressConfigChange = false;

        SetConfigMode(isAutoTuned: false);
        ConfigInfoBar.Severity = InfoBarSeverity.Informational;
        ConfigInfoBar.Message = "Preset 'Velocidad' aplicado. Pulsa 'Guardar' para confirmar.";
        ConfigInfoBar.IsOpen = true;
    }

    private void OnPresetBalanced(object sender, RoutedEventArgs e)
    {
        _suppressConfigChange = true;
        // Balanceado: defaults razonables
        NCtxBox.Value = 4096;
        NBatchBox.Value = 512;
        NUbatchBox.Value = 0;
        MaxTokensBox.Value = 2048;
        TopKBox.Value = 40;
        MinPBox.Value = 0.05;
        RepeatPenaltyBox.Value = 1.10;
        RepeatLastNBox.Value = 64;
        TemperatureBox.Value = 0.7;
        TopPBox.Value = 0.9;
        OffloadKqvToggle.IsOn = true;
        SelectComboByTag(FlashAttnCombo, "-1");
        SelectComboByTag(CacheKCombo, "f16");
        SelectComboByTag(CacheVCombo, "f16");
        _suppressConfigChange = false;

        SetConfigMode(isAutoTuned: false);
        ConfigInfoBar.Severity = InfoBarSeverity.Informational;
        ConfigInfoBar.Message = "Preset 'Balanceado' aplicado. Pulsa 'Guardar' para confirmar.";
        ConfigInfoBar.IsOpen = true;
    }

    private void OnPresetQuality(object sender, RoutedEventArgs e)
    {
        _suppressConfigChange = true;
        // Calidad: contexto amplio, KV f16, sampling mas estricto
        NCtxBox.Value = 8192;
        NBatchBox.Value = 1024;
        NUbatchBox.Value = 512;
        MaxTokensBox.Value = 4096;
        TopKBox.Value = 64;
        MinPBox.Value = 0.02;
        RepeatPenaltyBox.Value = 1.15;
        RepeatLastNBox.Value = 128;
        TemperatureBox.Value = 0.7;
        TopPBox.Value = 0.9;
        OffloadKqvToggle.IsOn = true;
        SelectComboByTag(FlashAttnCombo, "1");
        SelectComboByTag(CacheKCombo, "f16");
        SelectComboByTag(CacheVCombo, "f16");
        _suppressConfigChange = false;

        SetConfigMode(isAutoTuned: false);
        ConfigInfoBar.Severity = InfoBarSeverity.Informational;
        ConfigInfoBar.Message = "Preset 'Calidad' aplicado. Pulsa 'Guardar' para confirmar.";
        ConfigInfoBar.IsOpen = true;
    }

    private void SetConfigMode(bool isAutoTuned)
    {
        ++_configDraftRevision;
        _isAutoTuned = isAutoTuned;
        ConfigModeText.Text = isAutoTuned ? "Automático" : "Personalizado";
        ConfigModeBadge.Background = isAutoTuned
            ? new SolidColorBrush(Windows.UI.Color.FromArgb(40, 0, 180, 80))
            : new SolidColorBrush(Windows.UI.Color.FromArgb(30, 128, 128, 128));
    }

    // ========================================================================
    // Helpers
    // ========================================================================

    private async Task ShowError(string message)
    {
        var dialog = new ContentDialog
        {
            Title = "Error",
            Content = message,
            CloseButtonText = "Aceptar",
            XamlRoot = this.XamlRoot
        };
        await dialog.ShowAsync();
    }

    private async Task ShowWarning(string message)
    {
        var dialog = new ContentDialog
        {
            Title = "Advertencia",
            Content = message,
            CloseButtonText = "Entendido",
            XamlRoot = this.XamlRoot
        };
        await dialog.ShowAsync();
    }

    private static string FormatBytes(long bytes)
    {
        return bytes switch
        {
            >= 1073741824L => $"{bytes / 1073741824.0:F2} GB",
            >= 1048576L => $"{bytes / 1048576.0:F1} MB",
            >= 1024L => $"{bytes / 1024.0:F0} KB",
            _ => $"{bytes} B"
        };
    }

    private static string FormatDownloads(int downloads)
    {
        return downloads switch
        {
            >= 1000000 => $"{downloads / 1000000.0:F1}M",
            >= 1000 => $"{downloads / 1000.0:F1}k",
            _ => downloads.ToString()
        };
    }
}
