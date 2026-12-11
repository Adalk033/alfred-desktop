using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
namespace Alfred.UI.Services;
public sealed class DownloadProgress
{
    public string? Phase { get; set; }
    public long BytesDownloaded {get;set;}public long TotalBytes {get;set;}
    public double Percentage=>TotalBytes>0 ? BytesDownloaded*100.0/TotalBytes : 0;
    public bool IsCompleted {get;set;}public bool IsCancelled {get;set;}public string? Error {get;set;}
}
public sealed class ModelDownloadService : IDisposable
{
    private AlfredApiClient? api;
    private CancellationTokenSource? poll;
    private readonly Dictionary<string,string> installed=[];
    private bool cancelRequested,disposed;
    public bool IsDownloading {get;private set;}
    public string ModelsDirectory=>"Catálogo del servidor · "+api?.Profile.ServerRoot.Host;
    public void Configure(AlfredApiClient client){api=client;}
    public async Task RefreshInstalledAsync()
    {
        var catalog=await (api ?? throw new IOException("Sin conexión.")).AdminAsync("api/v1/models");installed.Clear();
        foreach(var row in catalog["data"]!.AsArray())
            if(row?["installed"]?.GetValue<bool>()==true)installed[row["filename"]!.GetValue<string>()]=(row["public_id"] ?? row["id"])!.GetValue<string>();
    }
    public bool IsModelDownloaded(string fileName)=>installed.ContainsKey(Path.GetFileName(fileName));
    public async Task<string> ResolveModelIdAsync(string fileName)
    {await RefreshInstalledAsync();return installed.GetValueOrDefault(Path.GetFileName(fileName)) ?? throw new IOException("Modelo no registrado.");}
    private static string ModelId(string identity)=>"local/desktop-"+Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity)))[..24].ToLowerInvariant();
    public async Task<bool> DownloadModelAsync(HfGgufFile file,Action<DownloadProgress> onProgress)
    {
        if(IsDownloading || disposed || api==null)return false;
        IsDownloading=true;cancelRequested=false;poll=new CancellationTokenSource();string? jobId=null;
        try
        {
            var job=await api.AdminAsync("api/v1/models/download",HttpMethod.Post,new JsonObject {["id"]=ModelId(file.RepoId+"/"+file.Revision+"/"+file.FileName),["repo"]=file.RepoId,["filename"]=file.FileName,["revision"]=file.Revision});
            jobId=job["id"]!.GetValue<string>();
            while(true)
            {
                string state=job["state"]!.GetValue<string>();
                var progress=new DownloadProgress {Phase=job["phase"]?.GetValue<string>(),BytesDownloaded=job["bytes_downloaded"]?.GetValue<long>() ?? 0,TotalBytes=job["total_bytes"]?.GetValue<long>() ?? 0,
                    IsCompleted=state=="completed",IsCancelled=state=="cancelled",Error=state is "failed" or "paused" ? job["error_code"]?.GetValue<string>() ?? state : null};
                onProgress(progress);
                if(progress.IsCompleted){await RefreshInstalledAsync();return true;}
                if(progress.IsCancelled || progress.Error!=null)return false;
                await Task.Delay(500,poll.Token);job=await api.AdminAsync("api/v1/downloads/"+jobId,cancellationToken:poll.Token);
            }
        }
        catch(OperationCanceledException)
        {
            if(cancelRequested && jobId!=null)
            {
                try
                {
                    await api.AdminAsync("api/v1/downloads/"+jobId+"/cancel",HttpMethod.Post,new JsonObject());
                    var deadline=DateTime.UtcNow.AddSeconds(30);
                    while(DateTime.UtcNow<deadline)
                    {
                        var state=(await api.AdminAsync("api/v1/downloads/"+jobId))["state"]!.GetValue<string>();
                        if(state=="cancelled"){onProgress(new DownloadProgress {IsCancelled=true});return false;}
                        if(state=="completed"){onProgress(new DownloadProgress {IsCompleted=true});await RefreshInstalledAsync();return true;}
                        await Task.Delay(100);
                    }
                    onProgress(new DownloadProgress {Error="Cancelación pendiente; consulta el job en Server."});
                }catch(Exception error){onProgress(new DownloadProgress {Error=error.Message});}
            }
            return false; // Closing a page detaches polling; the durable server job continues.
        }
        catch(Exception error){onProgress(new DownloadProgress {Error=error.Message});return false;}
        finally{IsDownloading=false;poll?.Dispose();poll=null;}
    }
    public async Task<bool> ImportModelAsync(string path,Action<DownloadProgress> onProgress)
    {
        if(IsDownloading || api==null || disposed)return false;
        if(!api.Profile.IsLocal)throw new IOException("En remoto indica una ruta del servidor en el campo de importación.");
        IsDownloading=true;
        try
        {
            await api.ImportServerModelAsync(path);
            await RefreshInstalledAsync();onProgress(new DownloadProgress {IsCompleted=true});return true;
        }
        catch(Exception error){onProgress(new DownloadProgress {Error=error.Message});return false;}
        finally{IsDownloading=false;}
    }
    public void CancelDownload(){cancelRequested=true;poll?.Cancel();}
    public void Dispose(){disposed=true;poll?.Cancel();}
}
