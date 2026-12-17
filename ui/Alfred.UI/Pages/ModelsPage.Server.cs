using Alfred.UI.Models;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System.Text.Json.Nodes;
namespace Alfred.UI.Pages;

public sealed partial class ModelsPage
{
    private void ResourceProfileChanged(object sender, SelectionChangedEventArgs e)
    {
        RefreshProfileFields();
        if(!_suppressConfigChange && _resourceDraft!=null)ResourceEstimate.Text="Perfil del borrador modificado. Solicita una nueva estimación.";
    }
    private void RefreshProfileFields()
    {
        if (NCtxBox == null || NGpuLayersBox == null) return;
        if(_resourceDraft!=null)
        {
            if(!_suppressConfigChange)_resourceDraft.Profile=GetStringTag(ResourceProfile,"keep") is string choice && choice!="keep"?choice:null;
            ApplyServerResourcesButton.IsEnabled=_api?.HasScope("models:manage")==true && _resourceDraft.HasChanges;
            return;
        }
        var manual = _api?.HasScope("models:manage")==true && GetStringTag(ResourceProfile,"keep")=="manual";
        NCtxBox.IsEnabled = NGpuLayersBox.IsEnabled = manual;
        NCtxBox.Visibility = NGpuLayersBox.Visibility = manual ? Visibility.Visible : Visibility.Collapsed;
    }
    private void ApplyServerPermissions()
    {
        bool manage=_api?.HasScope("models:manage")==true,download=_api?.HasScope("models:download")==true;
        ModelAdministrationPanel.Visibility=manage || download ? Visibility.Visible : Visibility.Collapsed;
        SearchButton.Visibility=download ? Visibility.Visible : Visibility.Collapsed;
        StarterDownloadButton.Visibility=download ? Visibility.Visible : Visibility.Collapsed;
        ImportModelButton.Visibility=manage && _api?.Profile.IsLocal==true ? Visibility.Visible : Visibility.Collapsed;
        StarterImportButton.Visibility=ImportModelButton.Visibility;
        ServerImportButton.Visibility=manage ? Visibility.Visible : Visibility.Collapsed;ServerImportPath.Visibility=ServerImportButton.Visibility;
        ApplyServerResourcesButton.Visibility=manage ? Visibility.Visible : Visibility.Collapsed;
        foreach(var box in new[]{NCtxBox,NGpuLayersBox,NBatchBox,NUbatchBox,NThreadsBox,NThreadsBatchBox})box.IsEnabled=manage;
        ResourceProfile.IsEnabled=manage;
        RefreshProfileFields();
        FlashAttnCombo.IsEnabled=manage;CacheKCombo.IsEnabled=manage;CacheVCombo.IsEnabled=manage;
        UseMmapToggle.IsEnabled=manage;UseMlockToggle.IsEnabled=manage;OffloadKqvToggle.IsEnabled=manage;
        IdleTimeoutBox.IsEnabled=_api?.HasScope("system:manage")==true;
        ThinkingEnabledToggle.IsEnabled=false;ThinkingEnabledToggle.Header="Razonamiento del modelo (sin override en este contrato)";
        ServerJobsPanel.Visibility=download ? Visibility.Visible : Visibility.Collapsed;
    }
    private async void OnApplyServerResources(object sender,RoutedEventArgs e)
    {
        if(_api==null)return;ApplyServerResourcesButton.IsEnabled=false;
        try
        {
            if(_resourceDraft!=null)
            {
                await _api.SaveResourceDraftAsync(_resourceDraft,_resourceLifetime.Token);
                await LoadResourceEditor();ResourceProfile.SelectedIndex=0;
                ConfigInfoBar.Severity=InfoBarSeverity.Success;ConfigInfoBar.Message="Cambios guardados para la próxima carga; los demás parámetros se conservan.";return;
            }
            await _api.SetServerResourcesAsync(new ModelConfig {LoadProfile=GetStringTag(ResourceProfile,"keep"),NCtx=(int)NCtxBox.Value,NGpuLayers=(int)NGpuLayersBox.Value,NBatch=(int)NBatchBox.Value,
                NUbatch=(int)NUbatchBox.Value,NThreads=(int)NThreadsBox.Value,NThreadsBatch=(int)NThreadsBatchBox.Value,
                FlashAttn=GetIntTag(FlashAttnCombo,-1),OffloadKqv=OffloadKqvToggle.IsOn,UseMmap=UseMmapToggle.IsOn,UseMlock=UseMlockToggle.IsOn,
                CacheTypeK=GetStringTag(CacheKCombo,"f16"),CacheTypeV=GetStringTag(CacheVCombo,"f16")});
            if (await _api.GetModelConfigAsync() is ModelConfig updated)
            {
                ResourceSummary.Text = updated.ContextSummary;
                ResourceProfile.SelectedIndex = 0;
            }
            ConfigInfoBar.Severity=InfoBarSeverity.Success;ConfigInfoBar.Message="Recursos guardados en Server. Se aplican en la próxima carga del modelo.";
        }
        catch(Exception error){ConfigInfoBar.Severity=InfoBarSeverity.Error;ConfigInfoBar.Message=error.Message;}
        finally{ConfigInfoBar.IsOpen=true;ApplyServerResourcesButton.IsEnabled=_resourceDraft?.HasChanges ?? true;}
    }
    private async void OnServerImport(object sender,RoutedEventArgs e)
    {
        if(_api==null)return;ServerImportButton.IsEnabled=false;
        try
        {
            var result=await _api.ImportServerModelAsync(ServerImportPath.Text);
            await LoadData();DownloadProgressText.Visibility=Visibility.Visible;DownloadProgressText.Text="Registrado: "+result["id"]?.GetValue<string>();
        }
        catch(Exception error){DownloadProgressText.Visibility=Visibility.Visible;DownloadProgressText.Text=error.Message;}
        finally{ServerImportButton.IsEnabled=true;}
    }
    public sealed record ServerJobRow(string Id,string Label);
    private async Task RefreshServerJobs()
    {
        if(_api?.HasScope("models:download")!=true)return;
        try
        {
            var result=await _api.AdminAsync("api/v1/downloads");
            ServerJobsList.ItemsSource=result["data"]!.AsArray().Select(row=>new ServerJobRow(row!["id"]!.GetValue<string>(),
                row["filename"]!.GetValue<string>()+" · "+row["state"]!.GetValue<string>()+" · "+
                FormatBytes(row["bytes_downloaded"]?.GetValue<long>() ?? 0)+" / "+(row["total_bytes"]==null ? "?" : FormatBytes(row["total_bytes"]!.GetValue<long>())))).ToList();
        }catch(Exception error){ServerJobMessage.Text=error.Message;}
    }
    private async void OnRefreshServerJobs(object sender,RoutedEventArgs e)=>await RefreshServerJobs();
    private async Task ServerJobAction(object sender,string action)
    {
        if(_api==null || sender is not Button {Tag:string id})return;
        try{await _api.AdminAsync("api/v1/downloads/"+Uri.EscapeDataString(id)+"/"+action,HttpMethod.Post,new JsonObject());await RefreshServerJobs();}
        catch(Exception error){ServerJobMessage.Text=error.Message;}
    }
    private async void OnPauseServerJob(object sender,RoutedEventArgs e)=>await ServerJobAction(sender,"pause");
    private async void OnResumeServerJob(object sender,RoutedEventArgs e)=>await ServerJobAction(sender,"resume");
    private async void OnCancelServerJob(object sender,RoutedEventArgs e)=>await ServerJobAction(sender,"cancel");
}
