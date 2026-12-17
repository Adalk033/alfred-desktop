using Alfred.UI.Models;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System.Text.Json.Nodes;
namespace Alfred.UI.Pages;
public sealed partial class ModelsPage
{
    private ResourceDraft? _resourceDraft;
    private readonly CancellationTokenSource _resourceLifetime=new();
    private async Task LoadResourceEditor()
    {
        if(_api==null)return;
        _resourceDraft=null;
        EstimateDraftResourcesButton.Visibility=Visibility.Collapsed;
        ResourceEstimate.Text="";
        ResourceFields.Children.Clear();
        ApplyServerResourcesButton.IsEnabled=false;
        try
        {
            var draft=await _api.ReadResourceDraftAsync(_resourceLifetime.Token);
            if(_resourceLifetime.IsCancellationRequested)return;
            bool wasSuppressed=_suppressConfigChange;
            _suppressConfigChange=true;
            try{ResourceProfile.SelectedIndex=0;}finally{_suppressConfigChange=wasSuppressed;}
            _resourceDraft=draft;
            EstimateDraftResourcesButton.Visibility=draft?.Snapshot["draft_preview_api"]?.GetValue<int>() is >=1?Visibility.Visible:Visibility.Collapsed;
            EstimateDraftResourcesButton.IsEnabled=_api.HasScope("models:manage") && _api.HasScope("system:read");
            ModernResources.Visibility=draft==null?Visibility.Collapsed:Visibility.Visible;
            foreach(var field in new FrameworkElement[]{NCtxBox,NGpuLayersBox,NBatchBox,NThreadsBox,NUbatchBox,NThreadsBatchBox,FlashAttnCombo,CacheKCombo,CacheVCombo,UseMmapToggle,UseMlockToggle,OffloadKqvToggle})
                if(field.Parent is Grid parent)parent.Visibility=draft==null?Visibility.Visible:Visibility.Collapsed;
            LoadResourceHeading.Visibility=GpuResourceHeading.Visibility=BatchResourceHeading.Visibility=draft==null?Visibility.Visible:Visibility.Collapsed;
            AutoTuneButton.Visibility=LowMemoryButton.Visibility=draft==null?Visibility.Visible:Visibility.Collapsed;
            if(draft==null){RefreshProfileFields();return;}
            ResourceSummary.Text=$"Modelo {draft.BoundModel} · revisión {draft.Snapshot["revision"]} · perfil {draft.Snapshot["resources"]?["load_profile"] ?? draft.Defaults["load_profile"]}\nValores efectivos solo para la revisión cargada. Performance conserva su política GPU; Manual requiere contexto y capas resueltos explícitos y usa valores de respaldo sin selección del Registry.";
            var context=draft.Snapshot["discovery_context"];
            ResourceSummary.Text+=$"\nTecho administrativo: {context?["administrative_limit"]?.ToString() ?? "desconocido"} · Declarado por el modelo: {draft.Snapshot["native_context"]?.ToString() ?? "desconocido"}\nAnunciado: {context?["advertised"]?.ToString() ?? "desconocido"} · Histórico asignado: {context?["previously_allocated"]?.ToString() ?? "sin datos"} · Máximo estimado: {context?["estimated_max"]?.ToString() ?? "sin estimación"}\nEfectivo de esta revisión: {draft.Trace["n_ctx"]?["effective"]?.ToString() ?? "desconocido"} · Ventana con calidad certificada: {context?["validated_max"]?.ToString() ?? "sin evidencia"}. Anunciar o asignar contexto no certifica toda la ventana.";
            ResourceFields.Children.Clear();
            foreach(var spec in draft.Schema.OfType<JsonObject>())AddResourceField(draft,spec);
            RefreshProfileFields();
        }
        catch(OperationCanceledException){}
        catch(Exception e){ResourceSummary.Text=e.Message;ApplyServerResourcesButton.IsEnabled=false;}
    }
    private void AddResourceField(ResourceDraft draft,JsonObject spec)
    {
        string name=spec["name"]!.ToString(),kind=spec["kind"]!.ToString();
        var row=new StackPanel{Spacing=6,Margin=new Thickness(0,0,0,12)};
        row.Children.Add(new TextBlock{Text=spec["label"]!.ToString(),FontWeight=Microsoft.UI.Text.FontWeights.SemiBold,TextWrapping=TextWrapping.Wrap});
        var mode=new ComboBox{Header="Modo",HorizontalAlignment=HorizontalAlignment.Stretch};
        var modes=spec["modes"]!.AsArray().Select(n=>n!.ToString()).ToList();
        foreach(var m in modes)mode.Items.Add(new ComboBoxItem{Tag=m,Content=m switch{"default"=>"Predeterminado · heredar","automatic"=>"Automático · planificador o evidencia",_=>"Manual · valor explícito"}});
        mode.SelectedIndex=modes.IndexOf(draft.Mode(name));row.Children.Add(mode);
        JsonNode? initial=draft.Value(name);
        Control editor=null!;Func<JsonNode?> value=()=>null;
        if(kind=="integer")
        {
            double min=double.Parse(spec["minimum"]!.ToString(),System.Globalization.CultureInfo.InvariantCulture),max=double.Parse(spec["maximum"]!.ToString(),System.Globalization.CultureInfo.InvariantCulture);
            double number=initial==null?double.NaN:double.Parse(initial.ToString(),System.Globalization.CultureInfo.InvariantCulture);
            var box=new NumberBox{Header="Valor explícito",Minimum=min,Maximum=max,Value=number>=min && number<=max?number:double.NaN,SpinButtonPlacementMode=NumberBoxSpinButtonPlacementMode.Inline,HorizontalAlignment=HorizontalAlignment.Stretch};
            editor=box;value=()=>double.IsFinite(box.Value)&&box.Value==Math.Truncate(box.Value)?JsonValue.Create((long)box.Value):null;
            box.ValueChanged+=(_,_)=>Changed();
        }
        else if(kind=="boolean")
        {
            var box=new CheckBox{Content="Habilitado",IsThreeState=true,IsChecked=initial==null?null:initial.GetValue<bool>()};editor=box;value=()=>box.IsChecked.HasValue?JsonValue.Create(box.IsChecked.Value):null;
            box.Checked+=(_,_)=>Changed();box.Unchecked+=(_,_)=>Changed();box.Indeterminate+=(_,_)=>Changed();
        }
        else
        {
            var box=new ComboBox{Header="Valor explícito",HorizontalAlignment=HorizontalAlignment.Stretch};
            foreach(var v in spec["values"]!.AsArray())box.Items.Add(new ComboBoxItem{Tag=v?.DeepClone(),Content=name=="flash_attn"?v?.ToString() switch{"-1"=>"Auto nativo (activo desconocido)","0"=>"Deshabilitado",_=>"Habilitado"}:v?.ToString()});
            box.SelectedItem=box.Items.Cast<ComboBoxItem>().FirstOrDefault(i=>JsonNode.DeepEquals(i.Tag as JsonNode,initial));editor=box;value=()=>((box.SelectedItem as ComboBoxItem)?.Tag as JsonNode)?.DeepClone();box.SelectionChanged+=(_,_)=>Changed();
        }
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetAutomationId(mode,"resource_mode_"+name);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetAutomationId(editor,"resource_value_"+name);
        row.Children.Add(editor);
        var trace=draft.Trace[name];
        row.Children.Add(new TextBlock{Text=$"Guardado: {trace?["configured"]?.ToString() ?? "desconocido"} · Recomendado: {trace?["recommended"]?.ToString() ?? "sin evidencia"} · Efectivo: {trace?["effective"]?.ToString() ?? "desconocido"}\nOrigen: {trace?["source"]} / {trace?["selection_source"]}\n{trace?["reason"]} · Aplicación: próxima carga",TextWrapping=TextWrapping.Wrap,FontSize=12});
        if(name=="n_ctx")
        {
            var presets=new ComboBox{Header="Contextos habituales (requieren memoria suficiente)",IsEnabled=_api?.HasScope("models:manage")==true};
            foreach(var n in new[]{4096,8192,16384,32768,65536,98304,131072}.Where(n=>n<=spec["maximum"]!.GetValue<int>()))presets.Items.Add(n);
            presets.SelectionChanged+=(_,_)=>{if(presets.SelectedItem is int n){mode.SelectedIndex=modes.IndexOf("manual");((NumberBox)editor).Value=n;Changed();}};
            row.Children.Add(presets);
        }
        void Changed()
        {
            string m=(mode.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "default";
            editor.IsEnabled=m=="manual" && _api?.HasScope("models:manage")==true;
            draft.Set(name,m,value());ApplyServerResourcesButton.IsEnabled=_api?.HasScope("models:manage")==true && draft.HasChanges;
            ResourceEstimate.Text="Borrador modificado. Solicita una nueva estimación antes de aplicar.";
        }
        editor.IsEnabled=draft.Mode(name)=="manual" && _api?.HasScope("models:manage")==true;
        mode.IsEnabled=_api?.HasScope("models:manage")==true;
        mode.SelectionChanged+=(_,_)=>Changed();ResourceFields.Children.Add(row);
    }
    private async void OnRefreshResources(object sender,RoutedEventArgs e)=>await LoadResourceEditor();
    private void OnResetResources(object sender,RoutedEventArgs e)
    {
        if(_resourceDraft==null || _api?.HasScope("models:manage")!=true)return;_resourceDraft.ResetAll();
        SelectComboByTag(ResourceProfile,_resourceDraft.Profile!);
        ResourceFields.Children.Clear();foreach(var f in _resourceDraft.Schema.OfType<JsonObject>())AddResourceField(_resourceDraft,f);
        ApplyServerResourcesButton.IsEnabled=_api?.HasScope("models:manage")==true;
        ResourceEstimate.Text="Borrador de restauración preparado. Aplicar vuelve a los defaults reales del servidor, incluido el perfil.";
    }
    private async void OnEstimateSavedResources(object sender,RoutedEventArgs e)
        =>await EstimateResources(false);
    private async void OnEstimateDraftResources(object sender,RoutedEventArgs e)
        =>await EstimateResources(true);
    private async Task EstimateResources(bool preview)
    {
        if(_api==null)return;
        var draft=_resourceDraft;
        if(preview && draft==null)return;
        ResourceEstimate.Text=preview?"Estimando el borrador sin guardar. Descarga el modelo antes de estimar; no se modifican preferencias…":"Estimando la configuración guardada; el borrador pendiente no se aplica…";
        try
        {
            var p=preview?await _api.PreviewResourceDraftAsync(draft!,_resourceLifetime.Token):await _api.ReadSavedResourcePlanAsync(_resourceLifetime.Token);
            if(preview && !ReferenceEquals(draft,_resourceDraft))return;
            var lines=new List<string>{preview?$"Estimación del borrador · revisión guardada {p["saved_revision"]} · sin guardar":"Estimación de configuración guardada",$"Estado {p["status"]} · solicitado {p["requested_context_length"]} · estimado {p["estimated_fit_context_length"]} · reserva {p["reserve_bytes_per_device"]} bytes. No garantiza carga ni calidad."};
            if(p["reason"] is JsonNode reason)lines.Add("Motivo del planificador: "+reason);
            if(p["status"]?.ToString() is not ("estimated_fit" or "allocated"))
                lines.Add("Alternativas para preparar otro intento: liberar RAM/VRAM, elegir explícitamente otro contexto, un formato KV compatible o una colocación diferente. Los cambios requieren Aplicar y una próxima carga.");
            foreach(var mem in p["estimated_memory"]?.AsArray().OfType<JsonObject>() ?? [])lines.Add($"{mem["name"]}: pesos {mem["model_bytes"]} · KV/estado {mem["context_bytes"]} · cómputo {mem["compute_bytes"]} bytes");
            ResourceEstimate.Text=string.Join(Environment.NewLine,lines);
        }catch(Exception error){ResourceEstimate.Text=error.Message;}
    }
}
