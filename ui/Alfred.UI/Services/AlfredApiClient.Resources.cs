using Alfred.UI.Models;
using System.Text.Json.Nodes;
namespace Alfred.UI.Services;
public sealed partial class AlfredApiClient
{
    public async Task<ResourceDraft?> ReadResourceDraftAsync(CancellationToken token=default)
    {
        var profile=Profile;string modelId=profile.Model,root=profile.ServerRoot.AbsoluteUri;
        var model=await Installed(modelId);
        var advertised=await AdminAsync(ServerModelRoute(model["admin_id"]!.ToString()),cancellationToken:token);
        if(advertised["configuration_api"]?.GetValue<int>() is not >=2)return null;
        JsonObject state;
        try {state=await AdminAsync(ServerModelRoute(model["admin_id"]!.ToString())+"/configuration",cancellationToken:token);}
        catch(ServerApiException error) when(error.Status==404){return null;}
        if(state["configuration_api"]?.GetValue<int>() is not >=2)return null;
        var discovery=await AdminAsync("v1/models/"+string.Join('/',modelId.Split('/').Select(Uri.EscapeDataString)),cancellationToken:token);
        state["discovery_context"]=discovery["alfred"]?["context"]?.DeepClone();
        state["native_context"]=advertised["metadata"]?["native_context_length"]?.DeepClone();
        if(!ReferenceEquals(profile,Profile) || root!=Profile.ServerRoot.AbsoluteUri || modelId!=Profile.Model)throw new OperationCanceledException("La conexión o modelo cambió",token);
        var capabilities=new JsonObject {["resource_parameters"]=state["parameters"]!.DeepClone(),["resource_defaults"]=state["defaults"]!.DeepClone()};
        return new ResourceDraft(state,capabilities){BoundModel=modelId,BoundServer=root};
    }
    public async Task SaveResourceDraftAsync(ResourceDraft draft,CancellationToken token=default)
    {
        if(draft.BoundModel!=Profile.Model || draft.BoundServer!=Profile.ServerRoot.AbsoluteUri)throw new InvalidOperationException("El borrador pertenece a otra conexión o modelo");
        if(!draft.HasChanges)return;
        await AdminAsync(ServerModelRoute(draft.Snapshot["admin_id"]!.ToString())+"/settings",HttpMethod.Patch,draft.Patch(),token);
    }
    public async Task<JsonObject> ReadSavedResourcePlanAsync(CancellationToken token=default)
    {
        var model=await Installed(Profile.Model);
        return await AdminAsync(ServerModelRoute(model["admin_id"]!.ToString())+"/plan",cancellationToken:token);
    }
    public async Task<JsonObject> PreviewResourceDraftAsync(ResourceDraft draft,CancellationToken token=default)
    {
        if(draft.BoundModel!=Profile.Model || draft.BoundServer!=Profile.ServerRoot.AbsoluteUri)throw new InvalidOperationException("El borrador pertenece a otra conexión o modelo");
        if(draft.Snapshot["draft_preview_api"]?.GetValue<int>() is not >=1)throw new InvalidOperationException("Este servidor no admite estimar borradores. Actualiza Alfred Server.");
        var patch=draft.Patch();
        var result=await AdminAsync(ServerModelRoute(draft.Snapshot["admin_id"]!.ToString())+"/configuration/preview",HttpMethod.Post,patch,token);
        if(draft.BoundModel!=Profile.Model || draft.BoundServer!=Profile.ServerRoot.AbsoluteUri || !JsonNode.DeepEquals(patch,draft.Patch()))throw new OperationCanceledException("El borrador cambió durante la estimación",token);
        return result;
    }
}
