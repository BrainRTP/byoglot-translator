using System.Text.Json;
using System.Text.Json.Nodes;

namespace ByoGlot.Core.Tests;

public class ExportTests
{
    private static string Sample => File.ReadAllText(Path.Combine(ContractsFolder.Dir, "samples", "export-v1.json"));

    [Fact]
    public void SampleDecodesAndRoundTrips()
    {
        var file = ExportFile.Decode(Sample);
        var json = JsonSerializer.Serialize(file, CoreJson.Options);
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(Sample), JsonNode.Parse(json)));
        Assert.Equal(file.ExportedAt, ExportFile.Decode(json).ExportedAt);
    }

    [Theory]
    [InlineData(ProviderPreset.Openai)]
    [InlineData(ProviderPreset.Mistral)]
    public void ImportsNewProviderPresets(ProviderPreset preset)
    {
        var value = JsonNode.Parse(Sample)!;
        value["connections"] = JsonSerializer.SerializeToNode(new[] { new ExportConnection("new-provider", preset, preset.ToString(), Contracts.Presets[preset].BaseUrl) }, CoreJson.Options);
        var file = ExportFile.Decode(value.ToJsonString());
        var state = SettingsLogic.Merge(file, AppSettings.Initial("en"));
        Assert.Equal(preset, Assert.Single(state.Connections).Preset);
        Assert.Equal(file.Connections[0].BaseUrl, state.Connections[0].BaseUrl);
    }

    [Theory]
    [InlineData("format", "other")]
    [InlineData("version", 2)]
    public void OtherFormatsAndVersionsAreRejected(string key, object value)
    {
        var json = JsonNode.Parse(Sample)!;
        json[key] = JsonSerializer.SerializeToNode(value);
        Assert.Throws<JsonException>(() => ExportFile.Decode(json.ToJsonString()));
    }

    [Fact]
    public void ExportConnectionsHaveExactlyFourPortableFields()
    {
        var c = new Connection("c", ProviderPreset.Deepseek, "DeepSeek", "https://api.deepseek.com", new("deepseek", "model"));
        var settings = AppSettings.Initial("ru") with { Connections = [c], ConsentedOrigins = [c.BaseUrl], ActiveConnectionId = c.Id };
        var file = SettingsLogic.Export(settings, DateTimeOffset.UnixEpoch);
        var json = JsonSerializer.SerializeToNode(file, CoreJson.Options)!;
        Assert.Equal(new[] { "id", "preset", "name", "baseUrl" }, json["connections"]![0]!.AsObject().Select(p => p.Key));
        Assert.Equal("1970-01-01T00:00:00.000Z", file.ExportedAt);
    }

    [Fact]
    public void MergeDropsUnknownModelsKeepsOneBuiltinAndPreservesExistingConnections()
    {
        var file = ExportFile.Decode(Sample);
        var study = file.Templates.Single(t => t.Id == "study");
        file = file with { Templates = [.. file.Templates, study with { Id = "unknown", Builtin = true, Settings = study.Settings with { PageModel = new("custom", "bad", ConnectionId: "missing"), SelectionModel = new("custom", "bad", ConnectionId: "missing") } }] };
        var existing = new Connection("c1", ProviderPreset.Custom, "keep", "http://localhost");
        var into = AppSettings.Initial("en") with { Connections = [existing], ProfileOverrides = new Dictionary<string, ProfileOverride> { ["ru"] = new("old", "old", 0) }, SiteRules = [new("r1", "old", "old")] };
        var merged = SettingsLogic.Merge(file, into);
        Assert.Single(merged.Templates, t => t.Id == Contracts.BuiltinTemplate.Id);
        Assert.Single(merged.Templates, t => t.Builtin);
        Assert.False(merged.Templates.Single(t => t.Id == "unknown").Builtin);
        Assert.Null(merged.Templates.Single(t => t.Id == "unknown").Settings.PageModel);
        Assert.Null(merged.Templates.Single(t => t.Id == "unknown").Settings.SelectionModel);
        Assert.Equal(existing, Assert.Single(merged.Connections));
        Assert.Equal(file.Globals, merged.Globals);
        Assert.Equal("Keep technical terms clear.", merged.ProfileOverrides["ru"].Text);
        Assert.Equal("*.example.com", Assert.Single(merged.SiteRules).Pattern);
    }

    [Fact]
    public void InitialModelsPreferFavoriteAndFallBackToDefault()
    {
        var favorite = new ModelInfo("deepseek", "deepseek-flash", "Favorite", ["none", "low", "high"], 0, 0);
        var other = new ModelInfo("custom", "other", "Other", ["low", "high"], 0, 0);
        var chosen = SettingsLogic.PickInitialModels([other, favorite], other, "c");
        Assert.Equal(new("deepseek", "deepseek-flash", "none", "c"), chosen.Page);
        Assert.Equal(new("deepseek", "deepseek-flash", "none", "c"), chosen.Selection);
        chosen = SettingsLogic.PickInitialModels([other], other, "c");
        Assert.Equal("low", chosen.Page?.Variant);
        Assert.Equal("low", chosen.Selection?.Variant);
        Assert.Equal((null, null), SettingsLogic.PickInitialModels([], null, "c"));
    }

    [Theory]
    [InlineData("secret")]
    [InlineData("missing")]
    [InlineData("null")]
    [InlineData("enum")]
    public void InvalidPortableShapesAreRejected(string change)
    {
        var json = JsonNode.Parse(Sample)!;
        switch (change)
        {
            case "secret": json["connections"]![0]!["apiKey"] = "must-not-import"; break;
            case "missing": json["globals"]!.AsObject().Remove("targetLang"); break;
            case "null": json["templates"]![0]!["settings"]!["targetLang"] = null; break;
            case "enum": json["connections"]![0]!["preset"] = 0; break;
        }
        Assert.Throws<JsonException>(() => ExportFile.Decode(json.ToJsonString()));
    }
    [Theory]
    [InlineData("casing")]
    [InlineData("version")]
    [InlineData("savedAt")]
    public void ImportRejectsCoercionsAcceptedByWebJsonDefaults(string change)
    {
        var json = JsonNode.Parse(Sample)!;
        switch (change)
        {
            case "casing": json["FORMAT"] = json["format"]!.DeepClone(); json.AsObject().Remove("format"); break;
            case "version": json["version"] = "1"; break;
            case "savedAt": json["profileOverrides"]!["ru"]!["savedAt"] = "123"; break;
        }
        Assert.Throws<JsonException>(() => ExportFile.Decode(json.ToJsonString()));
    }

    [Theory]
    [InlineData("broken")]
    [InlineData("ftp://models.example.com")]
    [InlineData("http://user:password@models.example.com/v1")]
    public void MergeDropsInvalidImportedConnectionsAndTheirModels(string url)
    {
        var file = ExportFile.Decode(Sample);
        file = file with { Connections = [new("c1", ProviderPreset.Ollama, "Imported", url)] };
        var merged = SettingsLogic.Merge(file, AppSettings.Initial("en"));
        Assert.Empty(merged.Connections);
        Assert.Null(merged.Templates.Single(t => t.Id == "study").Settings.SelectionModel);
    }

    [Theory]
    [InlineData("http://models.example.com/v1")]
    [InlineData("http://127.1:11434/v1")]
    public async Task ImportPreservesExternalHttpForEditingButNeverSendsToIt(string url)
    {
        var repository = new InMemorySettingsRepository(AppSettings.Initial("en"));
        var secrets = new InMemorySecretStore();
        var transport = new RecordingTransport();
        var runner = new TranslationRunner(repository, secrets, transport);
        var editor = new ConnectionEditor(repository, secrets, transport);
        var state = new MainState(runner, repository);
        await state.ImportAsync(Sample.Replace("https://api.deepseek.com", url, StringComparison.Ordinal));

        var imported = await repository.ReadAsync();
        Assert.Equal(url, Assert.Single(imported.Connections).BaseUrl);
        Assert.Equal("c1", imported.Templates.Single(t => t.Id == "study").Settings.SelectionModel?.ConnectionId);
        Assert.Empty(imported.ConsentedOrigins);
        Assert.False(await secrets.HasAsync("c1"));

        var origin = Origins.OriginOf(url)!;
        await repository.UpdateAsync(s => s with { ActiveConnectionId = "c1", ConsentedOrigins = [origin] });
        await secrets.SetAsync("test-key", "c1", origin);
        var models = await Assert.ThrowsAsync<RunnerException>(() => editor.ModelsAsync("c1", CancellationToken.None));
        var translation = await Assert.ThrowsAsync<RunnerException>(() => runner.TranslateAsync(new("private text", 5000, TemplateId: "study"), CancellationToken.None));
        Assert.Equal(ErrorKind.Offline, Assert.IsType<RunnerError.Backend>(models.Error).Error.Kind);
        Assert.Equal(ErrorKind.Offline, Assert.IsType<RunnerError.Backend>(translation.Error).Error.Kind);
        Assert.Empty(transport.Calls);
    }

    [Theory]
    [InlineData("http://192.168.1.5:11434/v1", false)]
    [InlineData("https://models.example/v1", true)]
    [InlineData("https://0x7f.0.0.1:11434/v1", true)]
    [InlineData("https://2130706433:11434/v1", true)]
    [InlineData("https://127.1:11434/v1", true)]
    [InlineData("https://012.0.0.1:11434/v1", true)]
    [InlineData("https://localhost.:11434/v1", true)]
    [InlineData("https://127.0.0.1.:11434/v1", true)]
    public async Task ImportedConnectionsStayListedButModelsRequireConsentAndKeys(string url, bool keyMissing)
    {
        var file = ExportFile.Decode(Sample) with { Connections = [new("c1", ProviderPreset.Ollama, "Imported", url)] };
        var merged = SettingsLogic.Merge(file, AppSettings.Initial("en"));
        Assert.Equal(url, Assert.Single(merged.Connections).BaseUrl);
        Assert.Empty(merged.ConsentedOrigins);
        var repository = new InMemorySettingsRepository(merged);
        var transport = new RecordingTransport();
        var editor = new ConnectionEditor(repository, new InMemorySecretStore(), transport);
        Assert.Equal(new RunnerError.ConsentNeeded(Origins.OriginOf(url)!), (await Assert.ThrowsAsync<RunnerException>(() => editor.ModelsAsync("c1", CancellationToken.None))).Error);
        if (keyMissing)
        {
            await repository.UpdateAsync(s => s with { ConsentedOrigins = [Origins.OriginOf(url)!] });
            Assert.IsType<RunnerError.KeyMissing>((await Assert.ThrowsAsync<RunnerException>(() => editor.ModelsAsync("c1", CancellationToken.None))).Error);
        }
        Assert.Empty(transport.Calls);
        Assert.Equal(merged.Connections, (await repository.ReadAsync()).Connections);
    }

    [Fact]
    public void ExportKeepsUnicodeUnescaped()
    {
        var state = AppSettings.Initial("en") with { Templates = [new("ru", "Привет", false, new())] };
        Assert.Contains("Привет", JsonSerializer.Serialize(SettingsLogic.Export(state, DateTimeOffset.UnixEpoch), CoreJson.Options));
    }

}
