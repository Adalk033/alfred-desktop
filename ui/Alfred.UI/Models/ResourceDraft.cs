using System.Text.Json.Nodes;
namespace Alfred.UI.Models;

// A draft contains only deliberate edits. It never fills missing preferences
// from presentation defaults and never retries a revision conflict silently.
public sealed class ResourceDraft
{
    public static readonly string[] Measured = ["n_batch","n_ubatch","cache_type_k","cache_type_v","n_threads","n_threads_batch"];
    public JsonObject Snapshot { get; }
    public JsonArray Schema { get; }
    public JsonObject Trace { get; }
    public JsonObject Defaults { get; }
    private readonly Dictionary<string,(string Mode,JsonNode? Value)> edits = [];
    public string? Profile { get; set; }
    public string BoundModel { get; set; } = "";
    public string BoundServer { get; set; } = "";
    public bool HasChanges => edits.Count>0 || Profile!=null;
    public ResourceDraft(JsonObject snapshot,JsonObject status)
    {
        Snapshot=(JsonObject)snapshot.DeepClone();
        Schema=(JsonArray)(status["resource_parameters"]?.DeepClone() ?? new JsonArray());
        Trace=(JsonObject)(snapshot["configuration"]?.DeepClone() ?? new JsonObject());
        Defaults=(JsonObject)(status["resource_defaults"]?.DeepClone() ?? new JsonObject());
    }
    public string Mode(string name)
    {
        if(edits.TryGetValue(name,out var e))return e.Mode;
        var resources=Snapshot["resources"]!.AsObject();
        if(resources["automatic_parameters"]?.AsArray().Any(v=>v?.ToString()==name)==true)return "automatic";
        if(!resources.ContainsKey(name))return "default";
        if((name=="n_ctx" && resources[name]?.ToString()=="0") || (name=="n_gpu_layers" && resources[name]?.ToString()=="-1"))return "automatic";
        return "manual";
    }
    public JsonNode? Value(string name)=>edits.TryGetValue(name,out var e)?e.Value?.DeepClone():Snapshot["resources"]?[name]?.DeepClone() ?? Trace[name]?["configured"]?.DeepClone();
    public void Set(string name,string mode,JsonNode? value)
    {
        var spec=Schema.OfType<JsonObject>().Single(s=>s["name"]!.ToString()==name);
        if(!spec["modes"]!.AsArray().Any(m=>m!.ToString()==mode))throw new ArgumentException("Modo no compatible con "+name);
        edits[name]=(mode,value?.DeepClone());
    }
    public void ResetAll()
    {
        foreach(var f in Schema.OfType<JsonObject>())Set(f["name"]!.ToString(),"default",null);
        Profile=Defaults["load_profile"]?.ToString() ?? throw new InvalidOperationException("Perfil heredado desconocido");
    }
    public JsonObject Patch()
    {
        var result=new JsonObject {["if_revision"]=Snapshot["revision"]!.DeepClone(),["preserve_resource_overrides"]=true};
        var automatic=Snapshot["resources"]?["automatic_parameters"]?.AsArray().Select(v=>v!.ToString()).ToHashSet() ?? [];
        if(Profile!=null)result["load_profile"]=Profile;
        foreach(var (name,edit) in edits)
        {
            automatic.Remove(name);
            var spec=Schema.OfType<JsonObject>().Single(s=>s["name"]!.ToString()==name);
            if(edit.Mode=="default")result[name]=null;
            else if(edit.Mode=="automatic")
            {
                if(Measured.Contains(name))automatic.Add(name);
                else result[name]=spec["automatic_value"]!.DeepClone();
            }
            else
            {
                if(edit.Value==null)throw new ArgumentException("Introduce un valor para "+name);
                if(spec["kind"]!.ToString()=="integer")
                {
                    if(!long.TryParse(edit.Value.ToString(),out var value) || value<spec["minimum"]!.GetValue<long>() || value>spec["maximum"]!.GetValue<long>())throw new ArgumentException("Valor fuera de rango: "+name);
                }
                result[name]=edit.Value.DeepClone();
            }
        }
        if(edits.Keys.Any(Measured.Contains))result["automatic_parameters"]=new JsonArray(automatic.Order().Select(n=>(JsonNode?)JsonValue.Create(n)).ToArray());
        return result;
    }
}
