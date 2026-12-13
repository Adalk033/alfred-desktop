using Alfred.UI.Services;
using System.Text.Json.Nodes;

internal static class KeyContract
{
    private static void Require(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }

    private static ConnectionProfile Fixture(string suffix)
    {
        string value = Environment.GetEnvironmentVariable("ALFRED_TEST_URL_" + suffix)!;
        var profile = new ConnectionProfile { BaseUrl = value, Model = "local/qa", AutoStart = false };
        Require(profile.IsLocal, "Loopback required");
        profile.SetKey(Environment.GetEnvironmentVariable("ALFRED_TEST_KEY_" + suffix)!);
        return profile;
    }

    public static async Task Run()
    {
        Require(!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("ALFRED_DESKTOP_DATA_DIR")), "Isolated data required");
        var a = Fixture("A");
        var b = Fixture("B");
        Require(a.ServerRoot != b.ServerRoot, "Distinct servers required");
        using var api = new AlfredApiClient(a);
        const string route = "api/v1/keys";
        var issued = await api.AdminAsync(route, HttpMethod.Post, new JsonObject {
            ["name"]="Integration", ["scopes"]=new JsonArray("models:read","usage:read"),
            ["allowed_models"]=new JsonArray(), ["tokens_per_month"]=8000, ["tokens_per_request"]=512
        });
        string path = route + "/" + issued["id"];
        var catalog = (await api.AdminAsync(route))["data"]!.AsArray();
        Require(catalog.Count == 102 && catalog.All(i=>i!["key"]==null && i["verifier"]==null), "Catalog isolation");
        var limited = new ConnectionProfile { BaseUrl = a.BaseUrl, EphemeralKey = issued["key"]!.ToString() };
        api.ConfigureProfile(limited);
        Require(await api.RefreshSessionAsync() && !api.HasScope("keys:manage"), "Limited user scopes");
        try { await api.AdminAsync(route); throw new Exception("Limited user read keys"); }
        catch (ServerApiException ex) when (ex.Status == 403) {}
        api.ConfigureProfile(b);
        Require(!api.HasScope("models:read"), "Old scopes persisted");
        Require((await api.AdminAsync(route))["data"]!.AsArray().Count == 1, "Cross-server catalog");
        api.ConfigureProfile(new ConnectionProfile { BaseUrl=b.BaseUrl, EphemeralKey=limited.EphemeralKey });
        Require(!await api.RefreshSessionAsync(), "Cross-server authentication");
        api.ConfigureProfile(a);
        Require(await api.RefreshSessionAsync() && api.HasScope("keys:manage"), "Admin session missing");
        await api.AdminAsync(path,HttpMethod.Patch,new JsonObject { ["revision"]=1, ["suspended"]=true });
        using var child = new AlfredApiClient(limited);
        Require(!await child.RefreshSessionAsync(), "Suspension not applied");
        await api.AdminAsync(path,HttpMethod.Patch,new JsonObject { ["revision"]=2, ["suspended"]=false });
        Require(await child.RefreshSessionAsync(), "Reactivation failed");
        var next = await api.AdminAsync(path+"/rotate",HttpMethod.Post,new JsonObject());
        Require(!await child.RefreshSessionAsync() && next["tokens_per_month"]!.GetValue<int>()==8000, "Rotation failed");
        string nextPath=route+"/"+next["id"];
        child.ConfigureProfile(new ConnectionProfile { BaseUrl=a.BaseUrl, EphemeralKey=next["key"]!.ToString() });
        Require(await child.RefreshSessionAsync(), "Replacement invalid");
        Require((await child.AdminAsync(nextPath+"/quota"))["day"]!.GetValue<long>()==0,"Unexpected charges");
        await api.AdminAsync(nextPath+"/revoke",HttpMethod.Post,new JsonObject());
        Require(!await child.RefreshSessionAsync(), "Revocation failed");
        Require((await api.AdminAsync(path+"/audit"))["data"]!.AsArray().Count>=4, "Audit missing");
        Console.WriteLine("""{"status":"PASS","servers":2,"catalog_size":102,"cross_server_denied":true,"rotation_and_revocation":true}""");
    }
}
