using System.Text.RegularExpressions;
namespace Alfred.UI.Services;
public sealed class HfRepoResult {public string Id {get;set;}="";public int Downloads {get;set;}public int Likes {get;set;}}
public sealed class HfGgufFile
{
    public string RepoId {get;set;}="";public string FileName {get;set;}="";public long SizeBytes {get;set;}
    public double SizeGb=>Math.Round(SizeBytes/1073741824.0,2);public string Revision {get;set;}="";
    public string? Sha256 {get;set;}public string Quantization {get;set;}="";
}
// Catalog requests go only to the configured Alfred Server, including remote profiles.
public sealed class HuggingFaceService : IDisposable
{
    private AlfredApiClient? api;
    public void Configure(AlfredApiClient client){api=client;}
    public static string ParseModelId(string input)
    {
        input=input.Trim().TrimEnd('/');
        if(Uri.TryCreate(input,UriKind.Absolute,out var uri))
        {
            if(uri.Scheme!="https" || uri.Host!="huggingface.co")throw new ArgumentException("Usa un ID owner/repo de Hugging Face.");
            return string.Join('/',uri.AbsolutePath.Trim('/').Split('/').Take(2));
        }
        return input;
    }
    public async Task<List<HfRepoResult>> SearchGgufReposAsync(string modelInput,CancellationToken ct=default)
    {
        var result=await (api ?? throw new InvalidOperationException("Sin conexión.")).AdminAsync("api/v1/catalog/search?query="+Uri.EscapeDataString(ParseModelId(modelInput)),cancellationToken:ct);
        return result["data"]!.AsArray().Select(item=>new HfRepoResult {Id=item!["id"]!.GetValue<string>(),Downloads=item["downloads"]?.GetValue<int>() ?? 0,Likes=item["likes"]?.GetValue<int>() ?? 0}).ToList();
    }
    public async Task<List<HfGgufFile>> ListGgufFilesAsync(string repoId,CancellationToken ct=default)
    {
        var result=await (api ?? throw new InvalidOperationException("Sin conexión.")).AdminAsync("api/v1/catalog/files?repo="+Uri.EscapeDataString(ParseModelId(repoId)),cancellationToken:ct);
        return result["data"]!.AsArray().Select(item=>new HfGgufFile {RepoId=item!["repo"]!.GetValue<string>(),FileName=item["filename"]!.GetValue<string>(),
            SizeBytes=item["size_bytes"]?.GetValue<long>() ?? 0,Revision=item["revision"]!.GetValue<string>(),Sha256=item["sha256"]?.GetValue<string>(),
            Quantization=Regex.Match(item["filename"]!.GetValue<string>(),@"(?:IQ|Q|BF|F)\d[A-Z0-9_]*",RegexOptions.IgnoreCase).Value}).ToList();
    }
    public void Dispose(){}
}
