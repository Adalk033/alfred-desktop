using Alfred.UI.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System.Text.Json.Nodes;
namespace Alfred.UI.Pages;

public sealed partial class SettingsPage
{
    private string? editingProfile;
    private void LoadConnection()
    {
        if(_api==null)return;
        var profiles=ConnectionProfile.LoadAll();
        if(!profiles.Any(item=>item.Id==_api.Profile.Id))profiles.Add(_api.Profile);
        ConnectionProfiles.ItemsSource=profiles;ConnectionProfiles.SelectedItem=profiles.First(item=>item.Id==_api.Profile.Id);
        FillConnection(_api.Profile);
    }
    private void FillConnection(ConnectionProfile profile)
    {
        editingProfile=profile.Id;ConnectionName.Text=profile.Name;ConnectionUrl.Text=profile.BaseUrl;
        ConnectionModel.Text=profile.Model;ConnectionTimeout.Value=profile.TimeoutSeconds;ConnectionAutoStart.IsOn=profile.AutoStart;
        ConnectionExecutable.Text=profile.ServerExecutable;ConnectionConfig.Text=profile.ServerConfig;ConnectionKey.Password="";
    }
    private void OnConnectionProfileSelected(object sender,SelectionChangedEventArgs e)
    {if(ConnectionProfiles.SelectedItem is ConnectionProfile profile)FillConnection(profile);}
    private void OnNewConnection(object sender,RoutedEventArgs e)=>FillConnection(new ConnectionProfile {Name="Nuevo perfil"});
    private void OnSaveConnection(object sender,RoutedEventArgs e)
    {
        if(_api==null)return;
        try
        {
            if(_api.HasActiveRequest)throw new InvalidOperationException("Espera a que termine la consulta antes de guardar la conexión.");
            var profile=new ConnectionProfile {Id=editingProfile ?? Guid.NewGuid().ToString("N"),Name=ConnectionName.Text.Trim(),
                BaseUrl=ConnectionUrl.Text.Trim(),Model=ConnectionModel.Text.Trim(),TimeoutSeconds=checked((int)ConnectionTimeout.Value),AutoStart=ConnectionAutoStart.IsOn,
                ServerExecutable=ConnectionExecutable.Text.Trim(),ServerConfig=ConnectionConfig.Text.Trim()};
            profile.Validate();
            if(ConnectionKey.Password.Length>0)profile.SetKey(ConnectionKey.Password);
            profile.Save();ConnectionKey.Password="";_api.ConfigureProfile(profile);ConnectionMessage.Text="Perfil guardado. Conectando…";
        }catch(Exception error){ConnectionMessage.Text=error.Message;}
    }
    public sealed record KeyRow(string Id,string Label);
    private async Task RefreshApiKeys()
    {
        if(_api==null)return;
        await _api.RefreshSessionAsync();ApiKeysPanel.Visibility=_api.HasScope("keys:manage") ? Visibility.Visible : Visibility.Collapsed;
        if(!_api.HasScope("keys:manage"))return;
        try
        {
            var result=await _api.AdminAsync("api/v1/keys");
            ApiKeysList.ItemsSource=result["data"]!.AsArray().Select(item=>new KeyRow(item!["id"]!.GetValue<string>(),
                item["name"]!.GetValue<string>()+" · "+item["id"]!.GetValue<string>()+" · "+(item["revoked_at"]?.GetValue<long>()>0 ? "revocada" : "activa")+" · "+item["scopes"]!.ToJsonString())).ToList();
        }catch(Exception error){ApiKeyMessage.Text=error.Message;}
    }
    private async void OnRefreshApiKeys(object sender,RoutedEventArgs e)=>await RefreshApiKeys();
    private static JsonArray Values(string text)=>new(text.Split(',',StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries).Select(value=>(JsonNode?)JsonValue.Create(value)).ToArray());
    private async Task ShowNewSecret(JsonObject result)
    {
        string secret=result["key"]!.GetValue<string>();
        var field=new TextBox {Text=secret,IsReadOnly=true,TextWrapping=TextWrapping.Wrap,AcceptsReturn=true};
        var dialog=new ContentDialog {XamlRoot=XamlRoot,Title="Guarda esta clave: se muestra una sola vez",Content=field,CloseButtonText="Listo"};
        await dialog.ShowAsync();field.Text="";secret="";
    }
    private async void OnCreateApiKey(object sender,RoutedEventArgs e)
    {
        if(_api==null)return;
        try {var result=await _api.AdminAsync("api/v1/keys",HttpMethod.Post,new JsonObject {["name"]=NewKeyName.Text.Trim(),["scopes"]=Values(NewKeyScopes.Text),["allowed_models"]=Values(NewKeyModels.Text)});await ShowNewSecret(result);await RefreshApiKeys();}
        catch(Exception error){ApiKeyMessage.Text=error.Message;}
    }
    private async void OnRotateApiKey(object sender,RoutedEventArgs e)
    {
        if(_api==null || sender is not Button {Tag:string id})return;
        try{await ShowNewSecret(await _api.AdminAsync("api/v1/keys/"+Uri.EscapeDataString(id)+"/rotate",HttpMethod.Post,new JsonObject()));await RefreshApiKeys();}
        catch(Exception error){ApiKeyMessage.Text=error.Message;}
    }
    private async void OnRevokeApiKey(object sender,RoutedEventArgs e)
    {
        if(_api==null || sender is not Button {Tag:string id})return;
        try{await _api.AdminAsync("api/v1/keys/"+Uri.EscapeDataString(id)+"/revoke",HttpMethod.Post,new JsonObject());await RefreshApiKeys();}
        catch(Exception error){ApiKeyMessage.Text=error.Message;}
    }
}
