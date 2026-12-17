using Alfred.UI.Models;
using Alfred.UI.Services;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

static void Check(bool value, string message) { if (!value) throw new Exception(message); }
static byte[] Envelope(string value, byte[] key)
{
    byte[] nonce = RandomNumberGenerator.GetBytes(12), plaintext = Encoding.UTF8.GetBytes(value), ciphertext = new byte[plaintext.Length], tag = new byte[16];
    using var aes = new AesGcm(key, 16); aes.Encrypt(nonce, plaintext, ciphertext, tag); return [.. nonce, .. ciphertext, .. tag];
}
if (args is ["keys"]) { await KeyContract.Run(); return 0; }
ResourceDraftContract.Run();
var results = new List<object>();
var https = JsonNode.Parse("""{"active":{"enabled":true},"certificate":{"state":"valid","not_after_unix":1893456000,"renewal_due":true,"verified_ip_san":"127.0.0.1","sha256":"abc"}}""");
var certText = AlfredApiClient.DescribeCertificate(https);
Check(certText.Contains("2030-01-01") && certText.Contains("127.0.0.1") && certText.Contains("renovar pronto")
    && certText.Contains("abc") && AlfredApiClient.DescribeCertificate(null) == "", "TLS leaf diagnostics");
var allocation = JsonNode.Parse("""
    {"state":"loaded","resource_plan":{"allocation_verified":true,"effective":{"mtp_draft_tokens":3},
    "speculative_mode_effective":"mtp","speculative_metrics":{"draft_tokens_accepted":8,"draft_tokens_generated":10,"draft_acceptance_rate":0.8}}}
    """)!.AsObject();
Check(AlfredApiClient.DescribeAllocation(allocation).Contains("8 de 10"), "Draft counters");
var plan = allocation["resource_plan"]!.AsObject();
plan["context_selection_reason"] = "larger_current_fit";
plan["requested_context_length"] = 0;
plan["largest_estimated_candidate_length"] = 49152;
plan["calibration_candidate"] = new JsonObject { ["allocated_context_length"] = 16384 };
var detail = AlfredApiClient.DescribeAllocation(allocation);
Check(detail.Contains("estimado 49152") && detail.Contains("calibrada · 16384") &&
    detail.Contains("contexto de calibración sin datos") && detail.Contains("no implica calidad validada") && detail.Contains("automático"), "Context evidence");
allocation["state"] = "processing";
Check(AlfredApiClient.DescribeAllocation(allocation) == "", "Stale allocation when busy");
allocation["state"] = "calibrating";
Check(AlfredApiClient.DescribeAllocation(allocation) == "", "Experimental allocation exposed during calibration");
allocation["state"] = "loaded";
plan["flash_attention_active"] = null;
plan["prefix_checkpoint_capture_ms"] = 91.1;
plan["prefix_checkpoint_restore_ms"] = 38.3;
detail = AlfredApiClient.DescribeAllocation(allocation);
Check(detail.Contains("Flash Attention activa desconocida") && detail.Contains("91.1") && detail.Contains("38.3"), "Unknown FA and measured checkpoint costs");
var job = JsonNode.Parse("""
    {"state":"valid","workload":"long_document_retrieval","generation_budget":512,
    "last_run":{"state":"completed","workload":"short_chat","generation_budget":96,"completed":6,"warmups":1,"repetitions":5,"validation_status":"held_out_pass","isolation":"ephemeral_resources"},
    "record":{"allocated_context":98304,"verified_repetitions":5,"validation_status":"held_out_pass",
    "resource_inputs":{"n_threads":8,"n_threads_batch":8},"samples":[{"prompt_occupancy":0.01}]}}
    """)!.AsObject();
var jobText = AlfredApiClient.DescribeCalibration(job);
Check(jobText.Contains("5/5 medidas") && jobText.Contains("no valida toda la ventana") && jobText.Contains("98304")
    && jobText.Contains("preferencias conservadas") && jobText.Contains("Hilos lote 8")
    && jobText.Contains("presupuesto 512") && jobText.Contains("presupuesto 96"), "Calibration quality scope, selected budget and independent validation");
Check(!new ServerAdminSnapshot { State="calibrating",CanCalibrate=true,ActiveRequests=0,QueuedRequests=0 }.CanStartCalibration
    && new ServerAdminSnapshot { State="calibrating" }.IsBusy
    && !new ServerAdminSnapshot { State="idle",CanCalibrate=true,ActiveRequests=0,QueuedRequests=1 }.CanStartCalibration
    && !new ServerAdminSnapshot { State="idle",CanCalibrate=true }.CanStartCalibration,
    "Calibration admission must reject busy, queued and unknown scheduler states");
Check(HuggingFaceService.ParseLink("https://huggingface.co/org/repo/tree/v2") == ("org/repo", "v2", null), "tree revision");
foreach (var verb in new[] { "blob", "resolve" })
    Check(HuggingFaceService.ParseLink($"https://huggingface.co/org/repo/{verb}/main/sub/q.gguf?download=true")
        == ("org/repo", "main", "sub/q.gguf"), "GGUF link");
foreach (var url in new[] { "https://huggingface.co@localhost/a/b", "https://huggingface.co/a/b/blob/main/../x.gguf",
                             "https://huggingface.co:8888/a/b", "https://huggingface.co/a/b/blob/main/x.exe" })
{
    try { HuggingFaceService.ParseLink(url); throw new Exception("Invalid URL accepted"); }
    catch (ArgumentException) { }
}
byte[] PdfFixture()
{
    string stream = "BT /F1 12 Tf 72 720 Td (Alfred client PDF fixture) Tj ET";
    string[] objects = ["<< /Type /Catalog /Pages 2 0 R >>","<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
        "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Resources << /Font << /F1 4 0 R >> >> /Contents 5 0 R >>",
        "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>","<< /Length "+stream.Length+" >>\nstream\n"+stream+"\nendstream"];
    var text = new StringBuilder("%PDF-1.4\n"); var offsets = new List<int>();
    for (int i = 0; i < objects.Length; ++i) { offsets.Add(text.Length); text.Append($"{i + 1} 0 obj\n{objects[i]}\nendobj\n"); }
    int xref = text.Length; text.Append("xref\n0 6\n0000000000 65535 f \n");
    foreach (int offset in offsets) text.Append(offset.ToString("D10") + " 00000 n \n");
    text.Append($"trailer\n<< /Size 6 /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n"); return Encoding.ASCII.GetBytes(text.ToString());
}
async Task Case(string name, Func<Task> action)
{
    try { await action(); results.Add(new { test = name, status = "PASS" }); }
    catch (Exception error) { results.Add(new { test = name, status = "FAIL", error = error.Message }); }
}
if (args.Length == 0 || args[0] == "unit")
{
    string root = Path.Combine(Path.GetTempPath(), "alfred-desktop-contract-" + Guid.NewGuid().ToString("N"));
    Environment.SetEnvironmentVariable("ALFRED_DESKTOP_DATA_DIR", root);
    Environment.SetEnvironmentVariable("ALFRED_API_KEY", null);
    await Case("user-dpapi-and-profile-secret-isolation", () =>
    {
        var first = new ConnectionProfile { Name = "first", BaseUrl = "http://127.0.0.1:8080/v1", Model = "local/fixture" };
        var second = new ConnectionProfile { Name = "second", BaseUrl = "https://example.invalid/v1" };
        first.SetKey("fixture-first-secret"); first.Save(); second.SetKey("fixture-second-secret"); second.Save();
        Check(first.GetKey() == "fixture-first-secret" && second.GetKey() == "fixture-second-secret", "Keys crossed profiles");
        var redirected = new ConnectionProfile { Id = first.Id, BaseUrl = "https://another.example.invalid/v1" };
        bool credentialDenied = false;
        try { _ = redirected.GetKey(); } catch (ArgumentException) { credentialDenied = true; }
        Check(credentialDenied, "Stored key followed a changed server URL");
        bool invalidDenied = false;
        try { new ConnectionProfile { Id = first.Id, Name = "", BaseUrl = first.BaseUrl }.SetKey("invalid-replacement"); }
        catch (ArgumentException) { invalidDenied = true; }
        Check(invalidDenied && first.GetKey() == "fixture-first-secret", "Invalid profile overwrote an existing credential");
        Check(!File.ReadAllText(Path.Combine(root, "profiles.json")).Contains("secret"), "Plaintext profile key");
        Check(first.ServerRoot.AbsolutePath == "/", "v1 normalization");
        bool denied = false; try { _ = new ConnectionProfile { BaseUrl = "http://192.0.2.1/v1" }.ServerRoot; } catch (ArgumentException) { denied = true; }
        Check(denied, "Remote cleartext allowed"); return Task.CompletedTask;
    });
    await Case("legacy-aes-gcm-history-memory-and-idempotent-import", () =>
    {
        string legacy = Path.Combine(root, "legacy"); OsSecrets.SecureDirectory(legacy); byte[] key = RandomNumberGenerator.GetBytes(32);
        string identity = new string('a', 64);
        var import = new JsonObject
        {
            ["schema_version"] = 1,
            ["tables"] = new JsonObject
            {
                ["conversation_threads"] = new JsonArray(new JsonObject { ["id"] = "legacy-thread", ["title"] = "legacy", ["revision"] = 7, ["created_at"] = "2026-01-01", ["updated_at"] = "2026-01-01" }),
                ["conversation_messages"] = new JsonArray(new JsonObject { ["id"] = 1, ["conversation_id"] = "legacy-thread", ["role"] = "user", ["content"] = Convert.ToBase64String(Envelope("private legacy message", key)), ["content_format"] = 2 }),
                ["memory"] = new JsonArray(new JsonObject { ["key"] = "fixture", ["value"] = Convert.ToBase64String(Envelope("private memory", key)), ["value_format"] = 2 })
            }
        };
        File.WriteAllBytes(Path.Combine(legacy, identity + ".key.dpapi"), OsSecrets.Protect(key));
        File.WriteAllBytes(Path.Combine(legacy, "import-" + identity + ".dpapi"), OsSecrets.Protect(Encoding.UTF8.GetBytes(import.ToJsonString())));
        var first = new ClientStore(); var second = new ClientStore();
        Check(first.Read(state => state.Conversations["legacy-thread"].Messages.Single().Content) == "private legacy message", "Legacy decrypt failed");
        Check(second.Read(state => state.Memory["fixture"]) == "private memory", "Memory not client-owned");
        Check(second.Read(state => state.Imported.Count) == 1, "Duplicate import"); return Task.CompletedTask;
    });
    await Case("local-history-revision-search-edit-delete-and-protection", async () =>
    {
        using var api = new AlfredApiClient(new ConnectionProfile()); var thread = await api.CreateConversationAsync("fixture title");
        Check(thread != null, "No conversation"); Check(await api.AddMessageAsync(thread!.Id, "user", "private fixture message"), "Add failed");
        var detail = await api.GetConversationAsync(thread.Id); Check(detail?.Revision == 1, "Revision did not advance");
        Check((await api.ReplaceConversationMessagesAsync(thread.Id, 0, [])).Status == 409, "Missing optimistic lock");
        Check((await api.SearchConversationsAsync("private fixture")).Any(item => item.Id == thread.Id), "Search failed");
        Check((await api.ReplaceConversationMessagesAsync(thread.Id, 1, [new HistoryMessage { Role = "user", Content = "edited" }])).Revision == 2, "Replacement revision failed");
        Check(!Encoding.UTF8.GetString(File.ReadAllBytes(Path.Combine(root, "client-store.dpapi"))).Contains("private"), "Plaintext history");
        Check(await api.DeleteConversationAsync(thread.Id), "Delete failed");
    });
    await Case("local-pdfium-document-extraction-without-server", () =>
    {
        var result = LocalPdfExtractor.Extract("fixture.pdf", PdfFixture(), true);
        Check(result?.Pages == 1 && result.Text.Contains("Alfred client PDF fixture") && result.Chunks.Count == 1, "PDF text lost");
        Check(result!.TotalTokens == null, "Fabricated local tokenizer count"); return Task.CompletedTask;
    });
    await Case("model-names-persist-and-stay-scoped-to-server-and-id", () =>
    {
        const string id = "local/stable-model-id";
        using var first = new AlfredApiClient(new ConnectionProfile { BaseUrl = "http://127.0.0.1:8080/v1", Model = id });
        int historyCount = new ClientStore().Read(state => state.Conversations.Count);
        first.SetModelDisplayName(id, "  Mi Inkling personal  ");
        using var reopened = new AlfredApiClient(new ConnectionProfile { BaseUrl = "http://127.0.0.1:8080/", Model = id });
        using var otherServer = new AlfredApiClient(new ConnectionProfile { BaseUrl = "http://127.0.0.1:8081/v1", Model = id });
        Check(reopened.GetModelDisplayName(id) == "Mi Inkling personal", "Name did not survive reopening/URL normalization");
        Check(otherServer.GetModelDisplayName(id, "Original.gguf") == "Original", "Name crossed server boundaries");
        Check(reopened.GetModelDisplayName("local/other-model", "Qwen.gguf") == "Qwen", "Name crossed model IDs");
        Check(first.Profile.Model == id && reopened.Profile.Model == id, "Rename changed selected ID");
        Check(new ClientStore().Read(state => state.Conversations.Count) == historyCount, "Rename changed history");
        Check(!Encoding.UTF8.GetString(File.ReadAllBytes(Path.Combine(root, "client-store.dpapi"))).Contains("Mi Inkling personal"), "Name stored outside DPAPI");
        return Task.CompletedTask;
    });
    await Case("invalid-model-name-preserves-alias-and-empty-restores-default", () =>
    {
        const string id = "local/name-validation";
        using var api = new AlfredApiClient(new ConnectionProfile());
        api.SetModelDisplayName(id, "Válido");
        foreach (string invalid in new[] { new string('x', 81), "Invalid\nName" })
        {
            bool rejected = false;
            try { api.SetModelDisplayName(id, invalid); } catch (ArgumentException) { rejected = true; }
            Check(rejected && api.GetModelDisplayName(id) == "Válido", "Invalid rename replaced a saved name");
        }
        api.SetModelDisplayName(id, " ");
        Check(api.GetModelDisplayNameOverride(id) == null, "Empty name did not restore default");
        Check(api.GetModelDisplayName(id, "Inkling-2-Mini-UD-IQ1_S.GGUF") == "Inkling-2-Mini-UD-IQ1_S", "Readable GGUF fallback missing");
        Check(api.GetModelDisplayName(id) == id, "Unknown filename fabricated a label");
        return Task.CompletedTask;
    });
    await Case("corrupt-legacy-encryption-preserves-store-atomically", () =>
    {
        string path = Path.Combine(root, "client-store.dpapi"), legacy = Path.Combine(root, "legacy"), id = new string('b', 64);
        string before = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
        byte[] key = RandomNumberGenerator.GetBytes(32), envelope = Envelope("invalid fixture", key); envelope[12] ^= 1;
        var import = new JsonObject { ["tables"] = new JsonObject { ["memory"] = new JsonArray(new JsonObject { ["key"] = "invalid", ["value_format"] = 2, ["value"] = Convert.ToBase64String(envelope) }) } };
        string file = Path.Combine(legacy, "import-" + id + ".dpapi");
        File.WriteAllBytes(file, OsSecrets.Protect(Encoding.UTF8.GetBytes(import.ToJsonString())));
        File.WriteAllBytes(Path.Combine(legacy, id + ".key.dpapi"), OsSecrets.Protect(key));
        bool denied = false; try { _ = new ClientStore(); } catch (CryptographicException) { denied = true; }
        Check(denied && before == Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))), "Failed import changed user data");
        File.Delete(file); return Task.CompletedTask;
    });
}
else if (args[0] == "inspect-migration")
{
    var store = new ClientStore();
    var summary = store.Read(state => new
    {
        imports = state.Imported.Count,
        conversations = state.Conversations.Count,
        messages = state.Conversations.Values.Sum(conversation => conversation.Messages.Count),
        memory = state.Memory.Count,
        settings = state.UserSettings.Count
    });
    Check(summary.imports > 0, "No imported snapshot"); Console.WriteLine(JsonSerializer.Serialize(summary)); return 0;
}
else if (args[0] == "prepare-ui")
{
    var profile = new ConnectionProfile
    {
        Name = "QA visual",
        BaseUrl = Environment.GetEnvironmentVariable("ALFRED_TEST_URL")!,
        Model = Environment.GetEnvironmentVariable("ALFRED_TEST_MODEL")!
    };
    profile.SetKey(Environment.GetEnvironmentVariable("ALFRED_TEST_DESKTOP_KEY")!); profile.Save();
    using var api = new AlfredApiClient(profile);
    var conversation = await api.CreateConversationAsync("Prueba de migración");
    await api.AddMessageAsync(conversation!.Id, "user", "Hola, esta conversación es una fixture de pruebas.");
    await api.AddMessageAsync(conversation.Id, "assistant", "Historial local de prueba conservado.");
    Console.WriteLine("Prepared isolated visual QA profile."); return 0;
}
else if (args[0] == "import-models")
{
    _ = Environment.GetEnvironmentVariable("ALFRED_DESKTOP_DATA_DIR") ?? throw new Exception("Isolated data directory required");
    string url = Environment.GetEnvironmentVariable("ALFRED_TEST_URL") ?? throw new Exception("Test URL required");
    string key = Environment.GetEnvironmentVariable("ALFRED_TEST_DESKTOP_KEY") ?? throw new Exception("Test key required");
    var paths = JsonSerializer.Deserialize<string[]>(Environment.GetEnvironmentVariable("ALFRED_TEST_MODEL_FILES")!)!;
    using var api = new AlfredApiClient(new ConnectionProfile { Name = "import-contract", BaseUrl = url, EphemeralKey = key });
    using var importer = new ModelDownloadService(); importer.Configure(api);
    for (int index = 0; index < paths.Length; index++)
    {
        string path = paths[index], id = "";
        await Case($"file-picker-service-import-and-resolve-{index}", async () =>
        {
            string? error = null; bool completed = false;
            bool success = await importer.ImportModelAsync(path, progress => { error = progress.Error ?? error; completed |= progress.IsCompleted; });
            Check(success && completed && error == null, error ?? "Import did not complete");
            id = await importer.ResolveModelIdAsync(Path.GetFileName(path));
            Check(await api.RefreshSessionAsync(), "Import session unavailable");
            var visible = (await api.ListModelsAsync(includeEstimates: true)).Single(model => model.Name == id);
            Check(visible.SizeBytes == new FileInfo(path).Length && visible.Estimate != null, "Catalog size or estimate missing");
            Check(!string.IsNullOrEmpty(visible.Architecture) && visible.FileCount == 1, "Artifact metadata missing");
        });
        await Case($"server-path-import-idempotent-{index}", async () =>
        {
            var before = await api.AdminAsync("api/v1/models");
            var registered = await api.ImportServerModelAsync("  " + path + "  ");
            Check(registered["public_id"]?.GetValue<string>() == id && registered["id"]!.GetValue<string>().StartsWith("local/desktop-"), "Both entry points must resolve the same model ID");
            var after = await api.AdminAsync("api/v1/models");
            Check(before["data"]!.AsArray().Count == after["data"]!.AsArray().Count, "Repeated import duplicated registry entries");
        });
        await Case($"rename-updates-catalog-label-without-changing-server-{index}", async () =>
        {
            var before = (await api.AdminAsync("api/v1/models"))["data"]!.AsArray().Single(row => row!["public_id"]!.GetValue<string>() == id)!.DeepClone();
            string label = "Mi modelo personalizado " + index;
            string selected = api.Profile.Model;
            api.SetModelDisplayName(id, label);
            using var reopened = new AlfredApiClient(new ConnectionProfile { BaseUrl = url, EphemeralKey = key });
            var catalog = await reopened.ListModelsAsync();
            var item = catalog.Single(model => model.Name == id);
            Check(item.DisplayName == label && item.Path == id, "Catalog replaced the stable ID or lost the saved name");
            Check(api.Profile.Model == selected, "Rename changed model selection");
            var after = (await api.AdminAsync("api/v1/models"))["data"]!.AsArray().Single(row => row!["public_id"]!.GetValue<string>() == id)!;
            Check(JsonNode.DeepEquals(before, after), "Cosmetic rename modified the Server registry");
            reopened.SetModelDisplayName(id, null);
            item = (await reopened.ListModelsAsync()).Single(model => model.Name == id);
            Check(item.DisplayName == Path.GetFileNameWithoutExtension(path), "Reset did not restore the GGUF filename");
        });
    }
    await Case("server-still-rejects-unapproved-import-root", async () =>
    {
        bool denied = false;
        try { await api.ImportServerModelAsync(Path.Combine(Path.GetTempPath(), "unapproved-import-root", "missing.gguf")); }
        catch (ServerApiException error) { denied = error.Status is 400 or 403; }
        Check(denied, "Import escaped Server path policy");
    });
}
else if (args[0] == "hybrid-admin")
{
    _ = Environment.GetEnvironmentVariable("ALFRED_DESKTOP_DATA_DIR") ?? throw new Exception("Isolated profile required");
    string url=Environment.GetEnvironmentVariable("ALFRED_TEST_URL")!,model=Environment.GetEnvironmentVariable("ALFRED_TEST_MODEL")!;
    using var api=new AlfredApiClient(new ConnectionProfile{BaseUrl=url,Model=model,EphemeralKey=Environment.GetEnvironmentVariable("ALFRED_TEST_DESKTOP_KEY")!});
    await Case("production-preview-does-not-save-draft",async()=>
    {
        var d=await api.ReadResourceDraftAsync() ?? throw new Exception("Configuration API missing");
        var before=d.Snapshot.DeepClone();
        d.Profile="auto";d.Set("n_ctx","manual",JsonValue.Create(8192));d.Set("n_ubatch","manual",JsonValue.Create(128));
        var patch=d.Patch().DeepClone();
        var plan=await api.PreviewResourceDraftAsync(d);
        Check(plan["scope"]!.ToString()=="draft" && plan["requested_context_length"]!.GetValue<int>()==8192 && !plan["preferences_persisted"]!.GetValue<bool>(),"Preview did not evaluate draft");
        Check(JsonNode.DeepEquals(before,(await api.ReadResourceDraftAsync())!.Snapshot) && JsonNode.DeepEquals(patch,d.Patch()),"Preview mutated preferences or draft");
        d.BoundModel="local/other";bool denied=false;
        try{await api.PreviewResourceDraftAsync(d);}catch(InvalidOperationException){denied=true;}Check(denied,"Cross-model preview accepted");
    });
    await Case("production-resource-draft-fixed-context-and-profile",async()=>
    {
        var d=await api.ReadResourceDraftAsync() ?? throw new Exception("Configuration API missing");
        d.Profile="auto";d.Set("n_ctx","manual",JsonValue.Create(98304));d.Set("n_batch","manual",JsonValue.Create(512));d.Set("n_ubatch","automatic",null);
        await api.SaveResourceDraftAsync(d);
        var read=await api.ReadResourceDraftAsync();Check(read!.Value("n_ctx")!.ToString()=="98304" && read.Mode("n_ubatch")=="automatic","Independent values lost");
        read.Profile="long_context";await api.SaveResourceDraftAsync(read);
        Check((await api.ReadResourceDraftAsync())!.Value("n_ctx")!.ToString()=="98304","Profile erased context");
    });
    await Case("production-conflict-preserves-draft-without-retry",async()=>
    {
        var first=(await api.ReadResourceDraftAsync())!;var second=(await api.ReadResourceDraftAsync())!;
        first.Set("n_batch","manual",JsonValue.Create(256));await api.SaveResourceDraftAsync(first);
        second.Set("n_ctx","manual",JsonValue.Create(32768));bool conflict=false;
        try{await api.SaveResourceDraftAsync(second);}catch(ServerApiException e){conflict=e.Status==409;}
        Check(conflict && second.HasChanges && second.Patch()["n_ctx"]!.ToString()=="32768","Conflict silently discarded or retried");
        Check((await api.ReadResourceDraftAsync())!.Value("n_ctx")!.ToString()=="98304","Stale draft mutated Server");
    });
    await Case("production-independent-reset-and-reopened-client",async()=>
    {
        var d=(await api.ReadResourceDraftAsync())!;d.Set("n_ctx","default",null);await api.SaveResourceDraftAsync(d);
        using var reopened=new AlfredApiClient(api.Profile);
        var read=(await reopened.ReadResourceDraftAsync())!;
        Check(read.Mode("n_ctx")=="default" && read.Value("n_batch")!.ToString()=="256" && read.Mode("n_ubatch")=="automatic","Reopened client lost independent preferences");
    });
    await Case("production-read-only-and-wrong-model-draft",async()=>
    {
        var d=(await api.ReadResourceDraftAsync())!;d.Set("n_ctx","manual",JsonValue.Create(8192));d.BoundModel="local/other";
        bool denied=false;try{await api.SaveResourceDraftAsync(d);}catch(InvalidOperationException){denied=true;}Check(denied,"Cross-model draft accepted");
        using var reader=new AlfredApiClient(new ConnectionProfile{BaseUrl=url,Model=model,EphemeralKey=Environment.GetEnvironmentVariable("ALFRED_TEST_READER_KEY")!});
        d=(await reader.ReadResourceDraftAsync())!;d.Set("n_ctx","manual",JsonValue.Create(8192));denied=false;
        try{await reader.SaveResourceDraftAsync(d);}catch(ServerApiException e){denied=e.Status==403;}Check(denied,"Read-only client wrote preferences");
    });
}
else if (args[0] == "calibration-admin")
{
    _ = Environment.GetEnvironmentVariable("ALFRED_DESKTOP_DATA_DIR") ?? throw new Exception("Isolated profile required");
    string url = Environment.GetEnvironmentVariable("ALFRED_TEST_URL")!;
    string model = Environment.GetEnvironmentVariable("ALFRED_TEST_MODEL")!;
    string id = Environment.GetEnvironmentVariable("ALFRED_TEST_ADMIN_ID")!;
    using var api = new AlfredApiClient(new ConnectionProfile { BaseUrl=url,Model=model,
        EphemeralKey=Environment.GetEnvironmentVariable("ALFRED_TEST_DESKTOP_KEY")! });
    var before = await api.AdminAsync("api/v1/models/" + id);
    await Case("isolated-calibration-capability-and-reader-permissions", async () =>
    {
        var state = await api.GetServerAdminSnapshotAsync();
        Check(state.CalibrationApi==3 && state.CalibrationAvailable && state.CanStartCalibration, "API 3 hidden or idle calibration unavailable");
        using var reader = new AlfredApiClient(new ConnectionProfile { BaseUrl=url,Model=model,
            EphemeralKey=Environment.GetEnvironmentVariable("ALFRED_TEST_READER_KEY")! });
        var readState = await reader.GetServerAdminSnapshotAsync();
        Check(readState.CalibrationAvailable && !readState.CanCalibrate && !readState.CanStartCalibration, "Read-only calibration grants widened");
        bool denied=false;
        try { await reader.CancelCalibrationAsync(id,default); } catch(ServerApiException e) { denied=e.Status==403; }
        Check(denied,"Read-only key could cancel calibration");
    });
    await Case("busy-calibration-hidden-allocation-and-cancellation", async () =>
    {
        var running=api.RunCalibrationAsync(id,default);
        try
        {
            bool observed=false;
            for(int attempt=0;attempt<200 && !running.IsCompleted;attempt++)
            {
                var state=await api.GetServerAdminSnapshotAsync();
                if(state.State=="calibrating")
                {
                    Check(state.IsBusy && !state.CanStartCalibration && state.AllocationDetail==""
                        && state.Models.All(m=>m.Loaded==null && !m.CanLoad && !m.CanUnload),"Candidate shown as production or conflicting action enabled");
                    observed=true;break;
                }
                await Task.Delay(10);
            }
            Check(observed,"Active isolated job not observed");
            await api.CancelCalibrationAsync(id,default);
            bool cancelled=false;
            try { await running; } catch(ServerApiException e) { cancelled=e.Status==409; }
            Check(cancelled,"Cancellation did not interrupt measurement");
        }
        finally { if(!running.IsCompleted) { try { await api.CancelCalibrationAsync(id,default);await running; } catch { } } }
        var result=await api.ReadCalibrationAsync(id,default);
        Check(result["last_run"]?["state"]?.ToString()=="cancelled","Job not cancelled");
        var after=await api.AdminAsync("api/v1/models/"+id);
        Check(JsonNode.DeepEquals(before["resources"],after["resources"]) && JsonNode.DeepEquals(before["revision"],after["revision"]),"Cancelled UI calibration changed preferences");
    });
    await Case("measurement-quality-scope-and-preferences-preserved", async () =>
    {
        await api.RunCalibrationAsync(id,default);
        var result=await api.ReadCalibrationAsync(id,default);
        Check(result["state"]?.ToString()=="valid" && result["record"]?["measurement_schema"]?.GetValue<int>()==6,"Verified record unavailable");
        var text=AlfredApiClient.DescribeCalibration(result);
        Check(text.Contains("5/5 medidas") && text.Contains("no valida toda la ventana") && text.Contains("Hilos lote"),"Measurement scope missing");
        var after=await api.AdminAsync("api/v1/models/"+id);
        Check(JsonNode.DeepEquals(before["resources"],after["resources"]) && JsonNode.DeepEquals(before["revision"],after["revision"]),"Measurement activated or changed preferences");
    });
}
else if (args[0] == "calibration-candidate")
{
    _ = Environment.GetEnvironmentVariable("ALFRED_DESKTOP_DATA_DIR") ?? throw new Exception("Isolated profile required");
    string url=Environment.GetEnvironmentVariable("ALFRED_TEST_URL")!,model=Environment.GetEnvironmentVariable("ALFRED_TEST_MODEL")!,id=Environment.GetEnvironmentVariable("ALFRED_TEST_ADMIN_ID")!;
    using var api=new AlfredApiClient(new ConnectionProfile{BaseUrl=url,Model=model,EphemeralKey=Environment.GetEnvironmentVariable("ALFRED_TEST_DESKTOP_KEY")!});
    await Case("production-calibration-task-budget-private-candidate",async()=>
    {
        var before=await api.AdminAsync("api/v1/models/"+id);
        var candidate=new JsonObject{["n_batch"]=128,["n_ubatch"]=64,["n_threads"]=2,["n_threads_batch"]=2};
        string task=Environment.GetEnvironmentVariable("ALFRED_TEST_CALIBRATION_WORKLOAD") ?? "code_analysis";
        await api.RunCalibrationAsync(id,task,256,candidate,default);
        var after=await api.AdminAsync("api/v1/models/"+id);var result=await api.ReadCalibrationAsync(id,default);
        Check(JsonNode.DeepEquals(before["resources"],after["resources"]) && JsonNode.DeepEquals(before["revision"],after["revision"]),"Private candidate changed preferences");
        var run=result["last_run"]!;
        Check(run["workload"]!.ToString()==task && run["generation_budget"]!.ToString()=="256" && run["validation_status"]!.ToString()=="held_out_pass","Task/budget/quality lost");
        Check(JsonNode.DeepEquals(run["candidate"],candidate),"Explicit candidate lost");
    });
}
else if (args[0] == "server-admin")
{
    _ = Environment.GetEnvironmentVariable("ALFRED_DESKTOP_DATA_DIR") ?? throw new Exception("Isolated profile required");
    string url = Environment.GetEnvironmentVariable("ALFRED_TEST_URL")!;
    string key = Environment.GetEnvironmentVariable("ALFRED_TEST_DESKTOP_KEY")!;
    string externalKey = Environment.GetEnvironmentVariable("ALFRED_TEST_EXTERNAL_KEY")!;
    const string selected = "local/admin-inkling", externalModel = "local/admin-qwen";
    using var api = new AlfredApiClient(new ConnectionProfile { BaseUrl = url, Model = selected, EphemeralKey = key });
    using var external = new AlfredApiClient(new ConnectionProfile { BaseUrl = url, Model = externalModel, EphemeralKey = externalKey });
    var initial = await api.GetServerAdminSnapshotAsync();
    var first = initial.Models.Single(model => model.Id == selected);
    var second = initial.Models.Single(model => model.Id == externalModel);
    await Case("server-view-finds-model-loaded-by-another-client", async () =>
    {
        var state = await api.GetServerAdminSnapshotAsync();
        Check(state.LoadedModelId == externalModel && state.LoadedModel?.AdminId == second.AdminId, "View followed Desktop selection instead of Server");
        Check(state.Models.Single(model => model.Id == externalModel).CanUnload && !state.Models.Single(model => model.Id == selected).CanUnload, "Wrong unload target");
        Check(state.Models.All(model => model.CanManage), "Admin model actions hidden");
        Check(api.Profile.Model == selected, "Monitoring changed chat selection");
    });
    await Case("monitoring-does-not-reset-shared-idle-policy", async () =>
    {
        await api.SetServerIdleTimeoutAsync(3600);
        for (int attempt = 0; attempt < 3; attempt++)
            Check((await api.GetServerAdminSnapshotAsync()).IdleTimeoutSeconds == 3600, "Refresh rewrote idle policy");
    });
    await Case("unloading-stale-model-does-not-release-another-client-model", async () =>
    {
        await api.UnloadServerModelAsync(first.AdminId);
        Check((await api.GetServerAdminSnapshotAsync()).LoadedModelId == externalModel, "Unload released the wrong model");
    });
    await Case("desktop-releases-global-model-without-changing-chat-selection", async () =>
    {
        await api.UnloadServerModelAsync(second.AdminId);
        var state = await api.GetServerAdminSnapshotAsync();
        Check(state.State == "idle" && state.LoadedModelId == null && state.LoadedModel == null, "Model still resident");
        Check(api.Profile.Model == selected, "Unload changed chat selection");
    });
    await Case("server-load-control-is-independent-of-chat-model", async () =>
    {
        await api.LoadServerModelAsync(second.AdminId);
        Check((await api.GetServerAdminSnapshotAsync()).LoadedModelId == externalModel, "Server did not load target model");
        Check(api.Profile.Model == selected, "Server load changed chat selection");
    });
    await Case("busy-server-is-not-displayed-as-unloaded-or-selected-chat-model", async () =>
    {
        var generation = external.AdminAsync("v1/chat/completions", HttpMethod.Post, new JsonObject
        {
            ["model"] = externalModel, ["messages"] = new JsonArray(new JsonObject { ["role"] = "user", ["content"] = "List the integers from 1 through 100, separated by spaces. Do not skip numbers." }),
            ["max_completion_tokens"] = 64, ["temperature"] = 0, ["seed"] = 0
        });
        try
        {
            bool observed = false;
            for (int attempt = 0; attempt < 100 && !generation.IsCompleted; attempt++)
            {
                if ((await api.AdminAsync("api/v1/system/status"))["state"]?.GetValue<string>() == "processing") { observed = true; break; }
                await Task.Delay(20);
            }
            Check(observed, "Did not observe the real external inference");
            var state = await api.GetServerAdminSnapshotAsync();
            Check(state.IsBusy && !state.IsIdle && state.LoadedModel == null, "Busy state fabricated a resident model");
            Check(state.Models.All(model => model.Loaded == null && !model.CanLoad && !model.CanUnload), "Busy model actions were enabled");
            Check(api.Profile.Model == selected, "External inference changed Desktop selection");
        }
        finally { await generation; }
    });
    await Case("read-only-admin-can-monitor-but-cannot-release-or-change-policy", async () =>
    {
        using var reader = new AlfredApiClient(new ConnectionProfile { BaseUrl = url, Model = selected,
            EphemeralKey = Environment.GetEnvironmentVariable("ALFRED_TEST_READER_KEY")! });
        var state = await reader.GetServerAdminSnapshotAsync();
        Check(!state.CanManageModels && !state.CanManageSystem && state.Models.All(model => !model.CanManage && !model.CanLoad && !model.CanUnload), "Read-only actions enabled");
        bool denied = false;
        try { await reader.UnloadServerModelAsync(second.AdminId); } catch (ServerApiException error) { denied = error.Status == 403; }
        Check(denied && (await api.GetServerAdminSnapshotAsync()).LoadedModelId == externalModel, "Read-only key released a model");
        denied = false;
        try { await reader.SetServerIdleTimeoutAsync(0); } catch (ServerApiException error) { denied = error.Status == 403; }
        Check(denied && (await api.GetServerAdminSnapshotAsync()).IdleTimeoutSeconds == 3600, "Read-only key changed policy");
    });
    await Case("inference-key-does-not-gain-global-server-access", async () =>
    {
        using var inference = new AlfredApiClient(new ConnectionProfile { BaseUrl = url,
            EphemeralKey = Environment.GetEnvironmentVariable("ALFRED_TEST_INFERENCE_KEY")! });
        bool denied = false;
        try { await inference.GetServerAdminSnapshotAsync(); } catch (UnauthorizedAccessException) { denied = true; }
        Check(denied, "Inference key read global state");
    });
    await Case("admin-model-path-and-idle-range-validation", async () =>
    {
        bool denied = false;
        try { await api.UnloadServerModelAsync("../../system/stop"); } catch (ArgumentException) { denied = true; }
        Check(denied && await api.IsHealthyAsync(), "Invalid admin ID was accepted");
        foreach (int seconds in new[] { -1, 86401 })
        {
            denied = false;
            try { await api.SetServerIdleTimeoutAsync(seconds); } catch (ArgumentOutOfRangeException) { denied = true; }
            Check(denied, "Invalid idle timeout accepted");
        }
        Check((await api.GetServerAdminSnapshotAsync()).IdleTimeoutSeconds == 3600, "Invalid policy changed Server");
    });
    await Case("closing-admin-client-preserves-shared-server", async () =>
    {
        using (var monitor = new BackendProcessManager(api)) { Check(await monitor.StartAsync(), "Monitor connection failed"); await monitor.StopAsync(); }
        Check(await api.IsHealthyAsync(), "Closing client stopped Server");
        await api.UnloadServerModelAsync(second.AdminId);
        Check((await api.GetServerAdminSnapshotAsync()).State == "idle" && api.Profile.Model == selected, "Final release changed chat selection");
    });
}
else if (args[0] == "live")
{
    string root = Environment.GetEnvironmentVariable("ALFRED_DESKTOP_DATA_DIR") ?? throw new Exception("Isolated data directory required");
    string url = Environment.GetEnvironmentVariable("ALFRED_TEST_URL") ?? throw new Exception("Test URL required");
    string key = Environment.GetEnvironmentVariable("ALFRED_TEST_DESKTOP_KEY") ?? throw new Exception("Desktop test key required");
    string model = Environment.GetEnvironmentVariable("ALFRED_TEST_MODEL") ?? throw new Exception("Test model required");
    var profile = new ConnectionProfile { Name = "isolated-live", BaseUrl = url, Model = model, TimeoutSeconds = 240 }; profile.SetKey(key); profile.Save();
    using var api = new AlfredApiClient(profile);
    await Case("same-production-client-auth-and-model-catalog", async () =>
    { Check(await api.RefreshSessionAsync(), "Session denied"); Check((await api.ListModelsAsync()).Any(item => item.Name == model), "Model missing"); });
    await Case("inference-key-sees-server-defaults-and-resources", async () =>
    {
        var catalog = await api.AdminAsync("v1/models/" + string.Join('/', model.Split('/').Select(Uri.EscapeDataString)));
        var config = await api.GetModelConfigAsync();
        Check(config?.NCtx == catalog["alfred"]!["configured_resources"]!["n_ctx"]!.GetValue<int>(), "Server context hidden behind admin scope");
        Check(config?.MaxTokens == catalog["alfred"]!["defaults"]!["max_tokens"]!.GetValue<int>(), "Server sampling defaults lost");
    });
    await Case("http-sse-parameters-history-and-real-usage", async () =>
    {
        int serverContext = (await api.GetModelConfigAsync())!.NCtx;
        await api.SetModelConfigAsync(new ModelConfig { Temperature = 0, TopP = 1, TopK = 0, MinP = 0, MaxTokens = 64, Seed = 0, ThinkingEnabled = false });
        var effective = await api.GetModelConfigAsync();
        Check(effective?.MaxTokens == 64 && effective.Seed == 0 && effective.NCtx == serverContext, "Client preferences overwrote server resources");
        await api.SetUserSettingAsync("assistant_name", "DesktopFixture");
        var thread = await api.CreateConversationAsync("cross-client"); string streamed = "";
        var result = await api.SendQueryStreamingAsync("Reply with a short greeting.", thread!.Id, null, _ => { }, part => streamed += part, CancellationToken.None, 0);
        Check(result.Status is "completed" or "truncated", result.ErrorCode + ": " + result.ErrorMessage);
        Check(result.Answer == streamed && result.UserTurnSaved == true, "Streaming/history mismatch");
        Check(result.Metrics.GetProperty("tokens_prompt").GetInt32() > 0, "No real tokenizer usage");
        var detail = await api.GetConversationAsync(thread.Id); Check(detail?.Messages.Count == 2 && detail.Revision == 2, "History not local");
        var count = await api.GetTokenBudgetAsync(thread.Id, "Next draft"); Check(count?.TokenizerDisponible == true, "Exact token preflight unavailable");
        Check(count!.TotalTokensUsados > 0, "No exact token count");
    });
    await Case("client-close-preserves-shared-server", async () =>
    { using (var monitor = new BackendProcessManager(api)) { Check(await monitor.StartAsync(), "Connection monitor failed"); await monitor.StopAsync(); } Check(await api.IsHealthyAsync(), "Client stopped shared server"); });
}
Console.WriteLine(JsonSerializer.Serialize(new { cases = results }, new JsonSerializerOptions { WriteIndented = true }));
return results.Any(item => JsonSerializer.Serialize(item).Contains("\"FAIL\"")) ? 1 : 0;
