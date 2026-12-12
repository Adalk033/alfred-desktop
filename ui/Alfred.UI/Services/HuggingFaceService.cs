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
    public static (string Repo, string? Revision, string? File) ParseLink(string input)
    {
        input = input.Trim();
        if (!Uri.TryCreate(input, UriKind.Absolute, out var uri)) return (input, null, null);
        var invalid = new ArgumentException("Usa un enlace HTTPS de Hugging Face a un repositorio, revisión o archivo GGUF.");
        if (uri.Scheme != "https" || uri.Host != "huggingface.co" || !uri.IsDefaultPort ||
            uri.UserInfo.Length != 0 || input.Contains('\\') || input.Contains('%') || input.Contains("/../") ||
            input.Contains("/./")) throw invalid;
        var parts = uri.AbsolutePath.Trim('/').Split('/');
        if (parts.Length < 2 || parts.Any(p => !Regex.IsMatch(p, @"^[A-Za-z0-9_.-]+$") || p is "." or ".."))
            throw invalid;
        string repo = parts[0] + "/" + parts[1];
        if (parts.Length == 2) return (repo, null, null);
        if (parts.Length == 4 && parts[2] == "tree") return (repo, parts[3], null);
        if (parts.Length >= 5 && parts[2] is "blob" or "resolve" &&
            parts[^1].EndsWith(".gguf", StringComparison.OrdinalIgnoreCase))
            return (repo, parts[3], string.Join("/", parts.Skip(4)));
        throw invalid;
    }
    public static string ParseModelId(string input) => ParseLink(input).Repo;
    public async Task<List<HfRepoResult>> SearchGgufReposAsync(string modelInput,CancellationToken ct=default)
    {
        var result=await (api ?? throw new InvalidOperationException("Sin conexión.")).AdminAsync("api/v1/catalog/search?query="+Uri.EscapeDataString(ParseModelId(modelInput)),cancellationToken:ct);
        return result["data"]!.AsArray().Select(item=>new HfRepoResult {Id=item!["id"]!.GetValue<string>(),Downloads=item["downloads"]?.GetValue<int>() ?? 0,Likes=item["likes"]?.GetValue<int>() ?? 0}).ToList();
    }
    public async Task<List<HfGgufFile>> ListGgufFilesAsync(string repoId,CancellationToken ct=default)
    {
        var link = ParseLink(repoId);
        string route = "api/v1/catalog/files?repo=" + Uri.EscapeDataString(link.Repo);
        if (link.Revision != null) route += "&revision=" + Uri.EscapeDataString(link.Revision);
        var result = await (api ?? throw new InvalidOperationException("Sin conexión.")).AdminAsync(route,cancellationToken:ct);
        return result["data"]!.AsArray().Where(item => link.File == null || item!["filename"]!.GetValue<string>() == link.File)
            .Select(item=>new HfGgufFile {RepoId=item!["repo"]!.GetValue<string>(),FileName=item["filename"]!.GetValue<string>(),
            SizeBytes=item["size_bytes"]?.GetValue<long>() ?? 0,Revision=item["revision"]!.GetValue<string>(),Sha256=item["sha256"]?.GetValue<string>(),
            Quantization=Regex.Match(item["filename"]!.GetValue<string>(),@"(?:IQ|Q|BF|F)\d[A-Z0-9_]*",RegexOptions.IgnoreCase).Value}).ToList();
    }
    public void Dispose(){}
}
