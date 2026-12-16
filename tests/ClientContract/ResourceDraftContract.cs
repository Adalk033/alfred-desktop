using Alfred.UI.Models;
using System.Text.Json.Nodes;
static class ResourceDraftContract
{
    public static void Run()
    {
        static void Check(bool v,string m){if(!v)throw new Exception(m);}
        var snapshot=JsonNode.Parse("""{"revision":7,"resources":{"load_profile":"auto","n_ctx":98304,"n_batch":512,"automatic_parameters":["n_threads","n_ubatch"]},"configuration":{}}""")!.AsObject();
        var schema=JsonNode.Parse("""{"resource_parameters":[{"name":"n_ctx","kind":"integer","minimum":512,"maximum":1048576,"automatic_value":0,"modes":["default","automatic","manual"]},{"name":"n_batch","kind":"integer","minimum":1,"maximum":8192,"modes":["default","automatic","manual"]},{"name":"n_ubatch","kind":"integer","minimum":0,"maximum":8192,"modes":["default","automatic","manual"]},{"name":"n_threads","kind":"integer","minimum":0,"maximum":8192,"modes":["default","automatic","manual"]}],"resource_defaults":{"load_profile":"balanced"}}""")!.AsObject();
        var d=new ResourceDraft(snapshot,schema);
        Check(!d.HasChanges && d.Mode("n_ctx")=="manual" && d.Mode("n_threads")=="automatic","Initial modes");
        d.Set("n_batch","manual",JsonValue.Create(256));var p=d.Patch();
        Check(!p.ContainsKey("n_ctx") && p["n_batch"]!.GetValue<int>()==256 && p["if_revision"]!.GetValue<int>()==7,"Only deliberate edits and CAS");
        Check(p["automatic_parameters"]!.AsArray().Count==2,"Unrelated automatic dimensions lost");
        d.Set("n_threads","default",null);p=d.Patch();
        Check(p.ContainsKey("n_threads") && p["n_threads"]==null && p["automatic_parameters"]!.AsArray().Count==1,"Individual reset");
        d.Set("n_ctx","automatic",null);Check(d.Patch()["n_ctx"]!.GetValue<int>()==0,"Automatic context sentinel");
        d.Profile="long_context";Check(!d.Patch().ContainsKey("n_gpu_layers") && d.Patch()["preserve_resource_overrides"]!.GetValue<bool>(),"Profile preserves overrides");
        d.Set("n_ctx","manual",JsonValue.Create(511));bool rejected=false;try{d.Patch();}catch(ArgumentException){rejected=true;}Check(rejected,"Invalid range accepted");
        d.ResetAll();p=d.Patch();Check(p["load_profile"]!.ToString()=="balanced" && p["n_ctx"]==null && p["automatic_parameters"]!.AsArray().Count==0,"Reset uses actual defaults");
        Check(snapshot["resources"]!["n_ctx"]!.GetValue<int>()==98304,"Draft mutated source snapshot");
    }
}
