using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System.Text.Json.Nodes;

namespace Alfred.UI.Pages;

public sealed partial class ApiKeysPage
{
    private bool editing;
    private async void Edit(object sender, RoutedEventArgs e)
    {
        if (editing) return;
        editing=true;
        try { await EditKey(sender); }
        catch { Message.Text="No se pudo abrir el editor. Actualiza y vuelve a intentarlo."; }
        finally { editing=false; }
    }
    private async Task EditKey(object sender)
    {
        if (!writable || server!=api.Profile) return;
        var current=generation;
        var id=(sender as Button)?.Tag as string;
        JsonObject? old=null;
        if (id!=null && !keys.TryGetValue(id,out old)) return;
        var form=new StackPanel {Spacing=10};
        TextBox TextField(string title,string value="",string hint="") {
            var field=new TextBox {Header=title, Text=value, PlaceholderText=hint, MaxLength=512};
            form.Children.Add(field);
            return field;
        }
        var name=TextField("Nombre",old?["name"]?.ToString()??"");
        var app=TextField("Aplicación",old?["application"]?.ToString()??"","Alfred CLI, Studio, servicio externo…");
        var description=TextField("Descripción",old?["description"]?.ToString()??"");
        var tags=TextField("Etiquetas",old?["tags"]?.ToString()??"");
        var presets=new Dictionary<string,string[]> {
            ["Solo inferencia"]=["inference:execute"],
            ["Inferencia y catálogo"]=["inference:execute","models:read"],
            ["Monitorización"]=["system:read","usage:read"],
            ["Gestión de modelos"]=["models:read","models:manage","models:download","models:delete"],
            ["Administrador"]=Permissions.Keys.ToArray(),
            ["Personalizado"]=old==null?[]:old["scopes"]!.AsArray().Select(s=>s!.ToString()).ToArray()
        };
        var profile=new ComboBox {Header="Perfil de permisos",ItemsSource=presets.Keys.ToList()};
        form.Children.Add(profile);
        var checks=new Dictionary<string,CheckBox>();
        foreach(var pair in Permissions)
        {
            var check=new CheckBox {Content=Note(pair.Value+" · "+pair.Key)};
            checks.Add(pair.Key,check);
            form.Children.Add(check);
        }
        profile.SelectionChanged+=(_,_)=>{
            if(profile.SelectedItem is string selected)
                foreach(var pair in checks) pair.Value.IsChecked=presets[selected].Contains(pair.Key);
        };
        profile.SelectedItem=old==null?"Inferencia y catálogo":"Personalizado";
        form.Children.Add(Note("Para administrar claves se requieren todos los permisos, todos los modelos y vigencia indefinida."));
        var models=TextField("Modelos · * para todos o IDs separados por coma",old==null?"*":Join(old,"allowed_models"),"local/modelo");
        models.MaxLength=0;
        var noModels=new CheckBox {Content="Sin acceso a modelos",IsChecked=old?["allowed_models"]?.AsArray().Count==0};
        form.Children.Add(noModels);
        var picker=new ComboBox {Header="Agregar desde el catálogo",PlaceholderText="Selecciona un modelo",HorizontalAlignment=HorizontalAlignment.Stretch};
        form.Children.Add(picker);
        bool catalogReady=false;
        void SetModelState()
        {
            models.IsEnabled=noModels.IsChecked!=true;
            picker.IsEnabled=catalogReady && models.IsEnabled;
        }
        noModels.Checked+=(_,_)=>SetModelState();
        noModels.Unchecked+=(_,_)=>SetModelState();
        try
        {
            var catalog=await api.AdminAsync("v1/models");
            if (generation!=current) return;
            catalogReady=true;
            picker.ItemsSource=catalog["data"]!.AsArray().Select(m=>m!["id"]!.ToString()).ToList();
            picker.SelectionChanged+=(_,_)=>{
                if(picker.SelectedItem is not string selected) return;
                var ids=models.Text.Split(',',StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries);
                models.Text=string.Join(", ",ids.Where(v=>v!="*").Append(selected).Distinct());
            };
        }
        catch
        {
            if (generation!=current) return;
            picker.IsEnabled=false;
            picker.PlaceholderText="Catálogo no disponible. Introduce el ID.";
        }
        SetModelState();
        var rpm=TextField("Solicitudes por minuto",old?["rpm"]?.ToString()??"60");
        var parallel=TextField("Solicitudes simultáneas",old?["concurrency"]?.ToString()??"2");
        var daily=TextField("Tokens al día · 0 sin límite",old?["tokens_per_day"]?.ToString()??"0");
        var extraLimits=new Dictionary<string,TextBox>();
        foreach (var (property,title) in new[] {
            ("tokens_per_minute","Tokens por minuto"),
            ("tokens_per_month","Tokens por mes UTC"),
            ("tokens_per_request","Tokens por solicitud (entrada + salida reservada)"),
            ("max_generation_tokens","Presupuesto máximo de generación")
        })
            extraLimits[property]=TextField(title+" · 0 sin límite",old?[property]?.ToString()??"0");
        var validity=new ComboBox {Header="Vigencia",ItemsSource=new[]{"Conservar","7 días","30 días","90 días","Sin vencimiento","Personalizada","Un año"},SelectedIndex=old==null?2:0};
        form.Children.Add(validity);
        var custom=new CalendarDatePicker {Header="Vencimiento al inicio del día local",Visibility=Visibility.Collapsed};
        validity.SelectionChanged+=(_,_)=>custom.Visibility=validity.SelectedIndex==5?Visibility.Visible:Visibility.Collapsed;
        form.Children.Add(custom);
        form.Children.Add(Note("Sin vencimiento, la clave seguirá activa hasta que se suspenda, se rote o se revoque."));
        var error=Note("");
        form.Children.Add(error);
        var dialog=Dialog(id==null?"Nueva clave":"Editar clave",form,"Revisar");
        JsonObject body=new();
        dialog.PrimaryButtonClick+=(_,args)=>{
            var grants=checks.Where(c=>c.Value.IsChecked==true).Select(c=>c.Key).ToArray();
            var allowed=noModels.IsChecked==true?Array.Empty<string>():models.Text.Split(',',StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries);
            var expires=validity.SelectedIndex switch {
                0 when old!=null=>Number(old,"expires_at"),
                1 or 2 or 3=>DateTimeOffset.UtcNow.AddSeconds(clockOffset).AddDays(new[]{0,7,30,90}[validity.SelectedIndex]).ToUnixTimeSeconds(),
                6=>DateTimeOffset.UtcNow.AddSeconds(clockOffset).AddYears(1).ToUnixTimeSeconds(),
                5=>custom.Date is { } date?new DateTimeOffset(date.Date).ToUnixTimeSeconds():-1,
                _=>0
            };
            if (name.Text.Trim().Length==0 || System.Text.Encoding.UTF8.GetByteCount(name.Text.Trim())>128 ||
                grants.Length==0 || (allowed.Length==0 && noModels.IsChecked!=true) || (allowed.Length>1 && allowed.Contains("*")) || allowed.Any(m=>m!="*" && !m.StartsWith("local/",StringComparison.Ordinal)) ||
                !int.TryParse(rpm.Text,out var rate) || rate is <1 or >100000 ||
                !int.TryParse(parallel.Text,out var count) || count is <1 or >128 ||
                !long.TryParse(daily.Text,out var tokens) || tokens is <0 or >1000000000000 ||
                expires!=0 && expires<=DateTimeOffset.UtcNow.ToUnixTimeSeconds()+clockOffset)
            {
                error.Text="Revisa nombre, permisos, modelos y fecha futura. Usa 1–100000 solicitudes/min, 1–128 simultáneas y tokens no negativos.";
                args.Cancel=true;
                return;
            }
            body=new JsonObject {
                ["name"]=name.Text.Trim(), ["application"]=app.Text, ["tags"]=tags.Text, ["description"]=description.Text,
                ["scopes"]=new JsonArray(grants.Select(s=>(JsonNode?)JsonValue.Create(s)).ToArray()),
                ["allowed_models"]=new JsonArray(allowed.Select(s=>(JsonNode?)JsonValue.Create(s)).ToArray()),
                ["rpm"]=rate, ["concurrency"]=count, ["tokens_per_day"]=tokens, ["expires_at"]=expires
            };
            foreach (var (property,field) in extraLimits)
            {
                if (!long.TryParse(field.Text,out var value) || value is <0 or >1000000000000)
                {
                    error.Text=$"{field.Header}. Usa un entero de 0 a 1 000 000 000 000.";
                    args.Cancel=true;
                    return;
                }
                body[property]=value;
            }
            if(old!=null) body["revision"]=Number(old,"revision");
        };
        if (generation!=current || XamlRoot==null) return;
        while (await dialog.ShowAsync()==ContentDialogResult.Primary && generation==current)
        {
            var review=Note($"{ServerLabel.Text}\n{name.Text} · {app.Text}\n"+
                string.Join("\n",checks.Where(c=>c.Value.IsChecked==true).Select(c=>Permissions[c.Key]))+
                $"\nModelos {(noModels.IsChecked==true?"ninguno":models.Text)}\n{rpm.Text} solicitudes/min · {parallel.Text} simultáneas · {daily.Text} tokens/día (0 sin límite)\n"+
                string.Join("\n",extraLimits.Values.Select(f=>$"{f.Header} → {f.Text}"))+$"\nVence {Date(Number(body,"expires_at"))}");
            var confirmation=Dialog("Confirmar permisos",review,id==null?"Crear":"Guardar");
            confirmation.SecondaryButtonText="Volver";
            var choice=await confirmation.ShowAsync();
            if (generation!=current) return;
            if (choice==ContentDialogResult.Secondary) continue;
            if (choice!=ContentDialogResult.Primary) return;
            await Save(id==null?"api/v1/keys":"api/v1/keys/"+id,id==null?HttpMethod.Post:HttpMethod.Patch,body);
            return;
        }
    }
}
