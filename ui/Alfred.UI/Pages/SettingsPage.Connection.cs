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
}
