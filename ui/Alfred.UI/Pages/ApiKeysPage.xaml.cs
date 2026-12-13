using Alfred.UI.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using System.Text.Json.Nodes;

namespace Alfred.UI.Pages;

public sealed partial class ApiKeysPage : Page
{
    private AlfredApiClient api = null!;
    private ConnectionProfile? server;
    private int generation;
    private bool writable;
    private string manager = "";
    private long clockOffset;
    private readonly Dictionary<string, JsonObject> keys = new();
    private readonly string[] states = ["Todas", "Activa", "Por vencer", "Suspendida", "Expirada", "Revocada"];
    private static readonly Dictionary<string, string> Permissions = new()
    {
        ["inference:execute"]="Generar respuestas", ["models:read"]="Consultar modelos",
        ["models:manage"]="Cargar y configurar modelos", ["models:download"]="Descargar pesos",
        ["models:delete"]="Eliminar modelos", ["usage:read"]="Consultar consumo",
        ["system:read"]="Leer diagnósticos", ["system:manage"]="Administrar el servidor",
        ["calibration:manage"]="Ejecutar calibraciones", ["keys:manage"]="Consultar claves y auditoría"
    };
    public ApiKeysPage()
    {
        InitializeComponent();
        StateFilter.ItemsSource = states;
        StateFilter.SelectedIndex = 0;
        Order.ItemsSource = new[] {"Más recientes", "Nombre", "Último uso"};
        Order.SelectedIndex = 0;
    }
    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        api = (AlfredApiClient)e.Parameter;
        api.ConnectionChanged += Changed;
        await Refresh();
    }
    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        api.ConnectionChanged -= Changed;
        Clear();
        base.OnNavigatedFrom(e);
    }
    private async void Changed(object? sender, EventArgs e) => await Refresh();
    private void Clear()
    {
        generation++;
        server = null;
        keys.Clear();
        Catalog.ItemsSource = null;
        Summary.Text = Message.Text = "";
        Create.IsEnabled = writable = false;
    }
    private async void Reload(object sender, RoutedEventArgs e) => await Refresh();
    private async Task Refresh()
    {
        Clear();
        var current = generation;
        var profile = api.Profile;
        ServerLabel.Text = profile.Name + " · " + profile.BaseUrl;
        Message.Text = "Consultando permisos…";
        try
        {
            var session = await api.AdminAsync("api/v1/session");
            if (generation != current || profile != api.Profile) return;
            var scopes = session["scopes"]!.AsArray().Select(s => s!.ToString()).ToHashSet();
            if (!scopes.Contains("keys:manage"))
            {
                Message.Text = "Para consultar las claves necesitas el permiso de administración de credenciales.";
                return;
            }
            var result = await api.AdminAsync("api/v1/keys");
            if (generation != current || profile != api.Profile) return;
            foreach (var node in result["data"]!.AsArray())
                keys.Add(node!["id"]!.ToString(), node.AsObject());
            server = profile;
            manager = session["id"]!.ToString();
            var me = keys[manager];
            clockOffset = session["server_time"] == null ? 0 : Number(session,"server_time") - DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            Create.IsEnabled = writable = Permissions.Keys.All(scopes.Contains) &&
                Number(me,"expires_at")==0 && Join(me,"allowed_models")=="*";
            Summary.Text = $"{keys.Count} en total   ·   " + string.Join("   ·   ",
                states.Skip(1).Select(s => $"{s}  {keys.Values.Count(k => State(k)==s)}"));
            Render();
            if (scopes.Contains("usage:read"))
            {
                var since=DateTimeOffset.UtcNow.ToUnixTimeSeconds()+clockOffset-86400;
                try
                {
                    var totals=(await api.AdminAsync($"api/v1/usage?view=all&from={since}&limit=1"))["summary"]!;
                    if (generation==current)
                        Summary.Text+=$"\nÚltimas 24 h  ·  {totals["requests"]} solicitudes  ·  {totals["charged_tokens"]} tokens contabilizados";
                }
                catch { if (generation==current) Summary.Text+="\nConsumo no disponible."; }
            }
        }
        catch { if (generation == current) { Clear(); Message.Text = "No se pudo leer el catálogo. Comprueba la conexión y la clave del perfil."; } }
    }
    private static long Number(JsonObject item, string name) => item[name]?.GetValue<long>() ?? 0;
    private static string Join(JsonObject item, string name) =>
        string.Join(", ", item[name]!.AsArray().Select(v => v!.ToString()));
    private static string Date(long seconds) => seconds == 0 ? "—" :
        DateTimeOffset.FromUnixTimeSeconds(seconds).ToLocalTime().ToString("g");
    private string State(JsonObject key)
    {
        if (Number(key,"revoked_at")>0) return "Revocada";
        var left = Number(key,"expires_at") - clockOffset - DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        if (Number(key,"expires_at")>0 && left<=0) return "Expirada";
        if (key["suspended"]?.GetValue<bool>()==true) return "Suspendida";
        return left>0 && left<=604800 ? "Por vencer" : "Activa";
    }
    public sealed record Row(string Id, string Title, string Info, bool Editable, string Toggle);
    private void Filter(object sender, RoutedEventArgs e) { if (server != null) Render(); }
    private void Render()
    {
        var items = keys.Values.Where(k => (StateFilter.SelectedIndex<=0 || State(k)==StateFilter.SelectedItem?.ToString())
            && k.ToJsonString().Contains(Search.Text.Trim(),StringComparison.OrdinalIgnoreCase));
        items = Order.SelectedIndex switch {
            1 => items.OrderBy(k=>k["name"]!.ToString()),
            2 => items.OrderByDescending(k=>Number(k,"last_used_at")),
            _ => items.OrderByDescending(k=>Number(k,"created_at"))
        };
        var rows = items.Select(k => new Row(k["id"]!.ToString(), $"{k["name"]}  ·  {State(k)}",
            $"{k["application"]}  {k["prefix"]}_••••   ·   {k["description"]}  {k["tags"]}\n" +
            $"Creación {Date(Number(k,"created_at"))}   ·   Último uso {Date(Number(k,"last_used_at"))}   ·   Vence {Date(Number(k,"expires_at"))}\n" +
            string.Join(" · ", k["scopes"]!.AsArray().Select(s=>Permissions.GetValueOrDefault(s!.ToString(),s.ToString()))) +
            $"\nModelos {(k["allowed_models"]!.AsArray().Count==0?"ninguno":Join(k,"allowed_models"))}   ·   {k["rpm"]} solicitudes/min   ·   {k["concurrency"]} simultáneas   ·   Tokens/día {(Number(k,"tokens_per_day")==0?"sin límite":k["tokens_per_day"]!.ToString())}",
            writable && k["id"]!.ToString()!=manager && State(k)!="Revocada", State(k)=="Suspendida"?"Reactivar":"Suspender")).ToList();
        Catalog.ItemsSource = rows;
        Message.Text = (writable ? "" : "Solo lectura. Se requiere administración completa para realizar cambios. ") +
            (rows.Count==0 ? "Sin claves para esta selección." : $"{rows.Count} resultados · Por vencer indica los próximos 7 días.");
    }
    private ContentDialog Dialog(string title, UIElement content, string action="") =>
        new() { XamlRoot=XamlRoot, RequestedTheme=ActualTheme, Title=title, Content=new ScrollViewer { Content=content, MaxHeight=440 },
            PrimaryButtonText=action, CloseButtonText=action==""?"Cerrar":"Cancelar", DefaultButton=ContentDialogButton.Close };
    private static TextBlock Note(string text) => new() {Text=text,TextWrapping=TextWrapping.Wrap,IsTextSelectionEnabled=true};
    private static void AddClientGuide(StackPanel panel, ConnectionProfile profile, JsonObject key)
    {
        var models = (key["allowed_models"] as JsonArray ?? new JsonArray()).Select(x => x!.ToString()).ToArray();
        var model = models.Contains("*") ? profile.Model : models.FirstOrDefault();
        bool inference = key["scopes"]!.AsArray().Any(s => s?.ToString() == "inference:execute");
        var examples = new Dictionary<string, string>
        {
            ["Aplicación externa"] = "Elige un proveedor compatible con OpenAI y configura la autenticación Bearer.",
            ["Alfred CLI"] = "Configura ALFRED_BASE_URL y ALFRED_API_KEY en el entorno de la terminal.\nalfred-cli.cmd status",
            ["Unsloth Studio"] = "Si tu versión admite proveedores externos, introduce la URL base y la clave en el campo de autenticación del proveedor OpenAI compatible.",
            ["OpenAI SDK · Python"] = """
                import os
                from openai import OpenAI
                api = OpenAI(base_url=os.environ["ALFRED_BASE_URL"], api_key=os.environ["ALFRED_API_KEY"])
                """,
            ["OpenAI SDK · JavaScript"] = """
                import OpenAI from "openai"
                const api = new OpenAI({baseURL: process.env.ALFRED_BASE_URL, apiKey: process.env.ALFRED_API_KEY})
                """,
            ["PowerShell"] = """
                Invoke-RestMethod "$env:ALFRED_BASE_URL/../api/v1/session" -Headers @{Authorization="Bearer $env:ALFRED_API_KEY"}
                """,
            ["curl · POSIX"] = """
                printf 'Authorization: Bearer %s\n' "$ALFRED_API_KEY" | curl --fail-with-body --header @- "$ALFRED_BASE_URL/../api/v1/session"
                """
        };
        var picker = new ComboBox { Header="Conectar un cliente", ItemsSource=examples.Keys.ToArray() };
        var sample = Note("");
        picker.SelectionChanged += (_,_) => {
            if (picker.SelectedItem is string client) sample.Text = examples[client];
        };
        picker.SelectedIndex=0;
        panel.Children.Add(picker);
        panel.Children.Add(Note($"ALFRED_BASE_URL = {profile.BaseUrl.TrimEnd('/')}\n" +
            (inference && models.Length>0 ? $"POST /v1/chat/completions · Modelo sugerido {model}" :
            "Sin acceso a inferencia con estos permisos o modelos.")));
        panel.Children.Add(sample);
        panel.Children.Add(Note("Define ALFRED_API_KEY en un entorno privado. En remoto usa HTTPS y configura la CA privada en el almacén de confianza del cliente. Mantén activa la verificación TLS."));
    }
    private async Task Save(string route, HttpMethod method, JsonObject body)
    {
        var current = generation;
        if (server!=api.Profile || !writable) return;
        try
        {
            var result = await api.AdminAsync(route,method,body);
            if (current!=generation) return;
            if (result["key"] != null)
            {
                var field = new TextBox {Text=result["key"]!.ToString(),IsReadOnly=true,TextWrapping=TextWrapping.Wrap};
                result.Remove("key");
                var panel = new StackPanel {Spacing=12};
                panel.Children.Add(Note($"Guárdala ahora. No se puede volver a consultar.\n{server.BaseUrl} · {server.Model}"));
                panel.Children.Add(field);
                panel.Children.Add(Note($"{result["name"]} · {result["id"]} · Vence {Date(Number(result,"expires_at"))}\n{Join(result,"scopes")}"));
                var copy=new Button {Content="Copiar clave"};
                var test=new Button {Content="Comprobar conexión"};
                var feedback=Note("");
                copy.Click+=(_,_)=>{
                    try {
                        var data=new Windows.ApplicationModel.DataTransfer.DataPackage();
                        data.SetText(field.Text);
                        var options=new Windows.ApplicationModel.DataTransfer.ClipboardContentOptions {
                            IsAllowedInHistory=false, IsRoamable=false
                        };
                        feedback.Text=Windows.ApplicationModel.DataTransfer.Clipboard.SetContentWithOptions(data,options)
                            ? "Copiada. Sustituye el contenido del portapapeles después de usarla." : "No se pudo copiar.";
                    } catch { feedback.Text="Portapapeles no disponible."; }
                };
                var endpoint=new Uri(server.ServerRoot,"api/v1/session");
                test.Click+=async (_,_)=>{
                    if(current!=generation || field.Text.Length==0) return;
                    test.IsEnabled=false;
                    try {
                        using var http=new HttpClient(new HttpClientHandler {AllowAutoRedirect=false,UseCookies=false}) {Timeout=TimeSpan.FromSeconds(10)};
                        using var request=new HttpRequestMessage(HttpMethod.Get,endpoint);
                        request.Headers.Authorization=new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer",field.Text);
                        using var response=await http.SendAsync(request);
                        feedback.Text=(int)response.StatusCode switch {
                            200 when JsonNode.Parse(await response.Content.ReadAsStringAsync())?["id"]?.ToString()==result["id"]?.ToString() => "Autenticación correcta.",
                            401=>"Clave inválida o expirada.", 403=>"Permiso insuficiente.", 429=>"Cuota agotada.",
                            _=>"No se pudo verificar la identidad."
                        };
                    } catch { feedback.Text="Comprueba la conexión y la confianza TLS."; }
                    finally { test.IsEnabled=true; }
                };
                panel.Children.Add(copy);
                panel.Children.Add(test);
                panel.Children.Add(feedback);
                AddClientGuide(panel,server,result);
                try { await Dialog("Guarda esta clave una sola vez",panel).ShowAsync(); }
                finally { field.Text=""; }
            }
            await Refresh();
        }
        catch (ServerApiException ex) { if (current==generation) Message.Text=ex.Message; }
        catch { if (current==generation) Message.Text="Resultado desconocido. Actualiza antes de repetir la operación."; }
    }
    private async void ToggleState(object sender,RoutedEventArgs e) => await Manage(sender,"");
    private async void Rotate(object sender,RoutedEventArgs e) => await Manage(sender,"Rotar");
    private async void Revoke(object sender,RoutedEventArgs e) => await Manage(sender,"Revocar");
    private async Task Manage(object sender,string action)
    {
        if (sender is not FrameworkElement {Tag:string id} || !keys.TryGetValue(id,out var key)) return;
        var current=generation;
        var toggle=action=="";
        var suspend=key["suspended"]?.GetValue<bool>()!=true;
        if (toggle) action=suspend?"Suspender":"Reactivar";
        var warning=toggle?"Cambia el acceso de nuevas solicitudes.":"La clave actual dejará de funcionar de forma permanente.";
        if (await Dialog(action+" · "+key["name"],Note($"{ServerLabel.Text}\n{id}\n{warning}"),action).ShowAsync()!=ContentDialogResult.Primary || generation!=current) return;
        if (toggle) await Save("api/v1/keys/"+id,HttpMethod.Patch,new JsonObject {["revision"]=Number(key,"revision"),["suspended"]=suspend});
        else await Save($"api/v1/keys/{id}/"+(action=="Rotar"?"rotate":"revoke"),HttpMethod.Post,new());
    }
    private async void Activity(object sender,RoutedEventArgs e)
    {
        if (sender is not Button {Tag:string id} || !keys.TryGetValue(id,out var key) || server!=api.Profile) return;
        var current=generation;
        var panel=new StackPanel {Spacing=10};
        try
        {
            var audit=await api.AdminAsync($"api/v1/keys/{id}/audit");
            if (generation!=current) return;
            var period=new ComboBox {Header="Consumo",ItemsSource=new[]{"24 horas","7 días","30 días","Personalizado"}};
            var start=new CalendarDatePicker {PlaceholderText="Selecciona una fecha",Header="Desde (hora local)"};
            var end=new CalendarDatePicker {PlaceholderText="Selecciona una fecha",Header="Hasta (inclusive)"};
            var dates=new StackPanel {Spacing=8,Visibility=Visibility.Collapsed};
            dates.Children.Add(start);
            dates.Children.Add(end);
            var usage=Note("");
            long now=DateTimeOffset.UtcNow.ToUnixTimeSeconds()+clockOffset;
            if (new[]{"tokens_per_minute","tokens_per_day","tokens_per_month"}.Any(field=>Number(key,field)>0))
            {
                try
                {
                    var charges=await api.AdminAsync($"api/v1/keys/{id}/quota");
                    if (generation!=current) return;
                    var at=DateTimeOffset.FromUnixTimeSeconds(Number(charges,"as_of"));
                    var month=new DateTimeOffset(at.Year,at.Month,1,0,0,0,TimeSpan.Zero);
                    foreach (var (window,label,renewal) in new[] {
                        ("minute","Minuto",at.ToUnixTimeSeconds()/60*60+60),
                        ("day","Día",at.ToUnixTimeSeconds()/86400*86400+86400),
                        ("month","Mes",month.AddMonths(1).ToUnixTimeSeconds())
                    })
                    {
                        var quota=Number(key,"tokens_per_"+window);
                        if (quota==0) continue;
                        var charged=Number(charges,window);
                        panel.Children.Add(Note($"{label} UTC · {charged} de {quota} tokens · {Math.Max(0,quota-charged)} disponibles\nRenovación {Date(renewal)}"));
                    }
                }
                catch { panel.Children.Add(Note("Cuota actual no disponible.")); }
            }
            if (generation!=current) return;
            int sequence=0;
            async Task LoadPeriod()
            {
                if (current!=generation || period.SelectedIndex<0) return;
                int request=++sequence;
                int choice=period.SelectedIndex;
                dates.Visibility=choice==3?Visibility.Visible:Visibility.Collapsed;
                long from, to=now;
                if (choice==3)
                {
                    if (start.Date is not { } first || end.Date is not { } last || last.Date<first.Date)
                    {
                        usage.Text="Selecciona un intervalo válido.";
                        return;
                    }
                    from=new DateTimeOffset(first.Date).ToUnixTimeSeconds();
                    to=new DateTimeOffset(last.Date.AddDays(1)).ToUnixTimeSeconds()-1;
                }
                else from=now-new[]{1,7,30}[choice]*86400;
                usage.Text="Consultando consumo…";
                try
                {
                    var report=await api.AdminAsync($"api/v1/usage?key_id={id}&from={from}&to={to}&limit=30");
                    if (generation!=current || request!=sequence) return;
                    var summary=report["summary"]!;
                    usage.Text=$"{summary["requests"]} solicitudes · {summary["charged_tokens"]} tokens contabilizados\n"+
                        string.Join("\n",report["data"]!.AsArray().Select(r=>{
                            var metrics=r!["metrics"];
                            return $"{Date(Number(r.AsObject(),"created_at"))} · {r["model"]} · {r["state"]} · {r["charged_tokens"]} tokens\n"+
                                $"Entrada {metrics?["prompt_tokens"]?.ToString()??"—"} · Salida {metrics?["completion_tokens"]?.ToString()??"—"} · Reutilizados {metrics?["cached_prompt_tokens"]?.ToString()??"—"}";
                        }));
                }
                catch { if (request==sequence) usage.Text="Consumo no disponible. Comprueba el permiso usage:read."; }
            }
            period.SelectionChanged+=async (_,_)=>await LoadPeriod();
            start.DateChanged+=async (_,_)=>await LoadPeriod();
            end.DateChanged+=async (_,_)=>await LoadPeriod();
            panel.Children.Add(period);
            panel.Children.Add(dates);
            panel.Children.Add(usage);
            period.SelectedIndex=0;
            panel.Children.Add(Note("Auditoría · últimas 100 operaciones"));
            foreach (var row in audit["data"]!.AsArray())
                panel.Children.Add(Note($"{Date(Number(row!.AsObject(),"created_at"))} · {row["event"]} · {row["actor"]}"));
            await Dialog("Actividad · "+key["name"],panel).ShowAsync();
        } catch { if(current==generation) Message.Text="No se pudo obtener la auditoría."; }
    }
}
