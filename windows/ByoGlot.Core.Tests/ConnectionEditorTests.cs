namespace ByoGlot.Core.Tests;

public class ConnectionEditorTests
{
    private const string Models = "{\"data\":[{\"id\":\"deepseek-flash\",\"effort\":{\"supported_levels\":[\"high\"]}}]}";
    private static ConnectionDraft Draft(string url = "https://api.deepseek.com", string key = "test-key", string? id = null, ProviderPreset preset = ProviderPreset.Deepseek) => new(id, preset, "Provider", url, key);

    [Theory]
    [InlineData("broken", ProviderPreset.Deepseek, "key", false, DraftProblem.BaseUrl)]
    [InlineData("http://models.example", ProviderPreset.Custom, "key", false, DraftProblem.InsecureRemote)]
    [InlineData("https://api.deepseek.com", ProviderPreset.Deepseek, "", false, DraftProblem.ApiKey)]
    [InlineData("https://api.deepseek.com", ProviderPreset.Deepseek, "", true, null)]
    [InlineData("http://localhost:11434/v1", ProviderPreset.Custom, "", false, null)]
    [InlineData("http://192.168.1.5:11434/v1", ProviderPreset.Ollama, "", false, null)]
    [InlineData("https://models.example/v1", ProviderPreset.Ollama, "", false, DraftProblem.ApiKey)]
    [InlineData("http://192.168.1.5:11434/v1", ProviderPreset.Custom, "", false, DraftProblem.ApiKey)]
    [InlineData("https://api.deepseek.com", ProviderPreset.Deepseek, "key", false, null)]
    public void ValidateTable(string url, ProviderPreset preset, string key, bool stored, DraftProblem? expected)
    {
        var editor = new ConnectionEditor(new InMemorySettingsRepository(AppSettings.Initial("en")), new InMemorySecretStore(), new RecordingTransport());
        Assert.Equal(expected, editor.Validate(Draft(url, key, preset: preset), stored));
    }

    [Fact]
    public async Task SaveChecksModelsStoresKeyAndActivates()
    {
        var repository = new InMemorySettingsRepository(AppSettings.Initial("en"));
        var secrets = new InMemorySecretStore();
        var transport = new RecordingTransport(RecordingTransport.JsonResponse(Models));
        var editor = new ConnectionEditor(repository, secrets, transport);
        var connection = await editor.SaveAsync(Draft(), true, CancellationToken.None);
        var state = await repository.ReadAsync();
        Assert.Equal(connection.Id, state.ActiveConnectionId);
        Assert.Equal(connection, Assert.Single(state.Connections));
        Assert.Equal("test-key", await secrets.GetAsync(connection.Id, "https://api.deepseek.com"));
        Assert.Equal("none", connection.SelectionModel?.Variant);
        Assert.Equal("https://api.deepseek.com/models", Assert.Single(transport.Calls).Request.Url);
        Assert.Contains("https://api.deepseek.com", state.ConsentedOrigins);
        Assert.True(await editor.KeyStateAsync(connection.Id));
        Assert.Single(await editor.ModelsAsync(connection.Id, CancellationToken.None));
    }

    [Fact]
    public async Task SavingAnExistingConnectionKeepsModelsAfterRenameAndKeyChange()
    {
        var initial = TranslationRunnerTests.Configured();
        var previous = Assert.Single(initial.Connections);
        var repository = new InMemorySettingsRepository(initial);
        var secrets = new InMemorySecretStore();
        await secrets.SetAsync("old-key", previous.Id, "https://api.deepseek.com");
        var transport = new RecordingTransport(RecordingTransport.JsonResponse(Models));
        var editor = new ConnectionEditor(repository, secrets, transport);
        var draft = Draft(key: "", id: previous.Id) with { Name = "Renamed provider" };

        var renamed = await editor.SaveAsync(draft, true, CancellationToken.None);
        Assert.Equal("Renamed provider", renamed.Name);
        Assert.Equal(previous.PageModel, renamed.PageModel);
        Assert.Equal(previous.SelectionModel, renamed.SelectionModel);
        Assert.Equal("high", renamed.SelectionModel?.Variant);

        var rekeyed = await editor.SaveAsync(draft with { ApiKey = "new-key" }, true, CancellationToken.None);
        Assert.Equal(previous.PageModel, rekeyed.PageModel);
        Assert.Equal(previous.SelectionModel, rekeyed.SelectionModel);
        Assert.Equal("new-key", await secrets.GetAsync(previous.Id, "https://api.deepseek.com"));
        Assert.Equal(rekeyed, Assert.Single((await repository.ReadAsync()).Connections));
    }

    [Theory]
    [InlineData(ProviderPreset.Openai, null)]
    [InlineData(ProviderPreset.Mistral, "chat")]
    public async Task SaveUsesProviderDefaultAndKeepsModelChoices(ProviderPreset preset, string? expected)
    {
        var repository = new InMemorySettingsRepository(AppSettings.Initial("en"));
        var transport = new RecordingTransport(RecordingTransport.JsonResponse("""{"data":[{"id":"embed","capabilities":{"completion_chat":false}},{"id":"chat","capabilities":{"completion_chat":true}}]}"""));
        var editor = new ConnectionEditor(repository, new InMemorySecretStore(), transport);
        var saved = await editor.SaveAsync(Draft(preset: preset), true, CancellationToken.None);
        Assert.Equal(expected, saved.PageModel?.Id);
        Assert.Equal(expected, saved.SelectionModel?.Id);
        Assert.Equal(saved.Id, (await repository.ReadAsync()).ActiveConnectionId);
        Assert.Equal(2, (await editor.ModelsAsync(saved.Id, CancellationToken.None)).Count);
    }

    [Theory]
    [InlineData("https://api.deepseek.com")]
    [InlineData("http://192.168.1.5:11434/v1")]
    [InlineData("https://0x7f.0.0.1:11434/v1")]
    [InlineData("https://2130706433:11434/v1")]
    [InlineData("https://127.1:11434/v1")]
    [InlineData("https://012.0.0.1:11434/v1")]
    [InlineData("https://localhost.:11434/v1")]
    [InlineData("https://127.0.0.1.:11434/v1")]
    public async Task SaveWithoutConsentFails(string url)
    {
        var repository = new InMemorySettingsRepository(AppSettings.Initial("en"));
        var secrets = new InMemorySecretStore();
        var transport = new RecordingTransport();
        var editor = new ConnectionEditor(repository, secrets, transport);
        Assert.Equal(new RunnerError.ConsentNeeded(Origins.OriginOf(url)!), (await Assert.ThrowsAsync<RunnerException>(() => editor.SaveAsync(Draft(url), false, CancellationToken.None))).Error);
        Assert.Empty((await repository.ReadAsync()).Connections);
        Assert.Empty(transport.Calls);
    }

    [Fact]
    public async Task FailedModelCheckLeavesSettingsAndSecretsUnchanged()
    {
        var initial = TranslationRunnerTests.Configured();
        var repository = new InMemorySettingsRepository(initial);
        var secrets = new InMemorySecretStore();
        await secrets.SetAsync("old-key", "c", "https://api.deepseek.com");
        var transport = new RecordingTransport(RecordingTransport.JsonResponse("{}", 401));
        var editor = new ConnectionEditor(repository, secrets, transport);
        await Assert.ThrowsAsync<BackendException>(() => editor.SaveAsync(Draft("https://other.example", "new-key", "c"), true, CancellationToken.None));
        Assert.Same(initial, await repository.ReadAsync());
        Assert.Equal("old-key", await secrets.GetAsync("c", "https://api.deepseek.com"));
    }

    [Fact]
    public async Task EditingToAnotherOriginDropsOldKey()
    {
        var repository = new InMemorySettingsRepository(TranslationRunnerTests.Configured());
        var secrets = new InMemorySecretStore();
        await secrets.SetAsync("old-key", "c", "https://api.deepseek.com");
        var transport = new RecordingTransport(RecordingTransport.JsonResponse(Models));
        var editor = new ConnectionEditor(repository, secrets, transport);
        await editor.SaveAsync(Draft("http://localhost:11434/v1", "", "c", ProviderPreset.Custom), false, CancellationToken.None);
        Assert.False(await secrets.HasAsync("c"));
        Assert.False(Assert.Single(transport.Calls).Request.Headers.ContainsKey("authorization"));
        Assert.DoesNotContain("https://api.deepseek.com", (await repository.ReadAsync()).ConsentedOrigins);
    }

    [Fact]
    public async Task RemoveDeletesSecretAndClearsActiveId()
    {
        var repository = new InMemorySettingsRepository(TranslationRunnerTests.Configured());
        var secrets = new InMemorySecretStore();
        await secrets.SetAsync("key", "c", "https://api.deepseek.com");
        var editor = new ConnectionEditor(repository, secrets, new RecordingTransport());
        await editor.RemoveAsync("c");
        Assert.Null((await repository.ReadAsync()).ActiveConnectionId);
        Assert.Empty((await repository.ReadAsync()).Connections);
        Assert.Empty((await repository.ReadAsync()).ConsentedOrigins);
        Assert.False(await secrets.HasAsync("c"));
    }

    [Theory]
    [InlineData("https://api.deepseek.com")]
    [InlineData("https://other.example")]
    public async Task FailedRemovalPreservesTheKeyAtItsOriginalOrigin(string origin)
    {
        var secrets = new InMemorySecretStore();
        await secrets.SetAsync("old-key", "c", origin);
        var editor = new ConnectionEditor(new FailingSettings(TranslationRunnerTests.Configured()), secrets, new RecordingTransport());

        await Assert.ThrowsAsync<IOException>(() => editor.RemoveAsync("c"));

        Assert.Equal("old-key", await secrets.GetAsync("c", origin));
    }

    [Fact]
    public async Task FailedSecretDeletionRestoresTheConnectionAndConsent()
    {
        var initial = TranslationRunnerTests.Configured();
        initial = initial with { Connections = [initial.Connections[0], initial.Connections[0] with { Id = "second", BaseUrl = "https://other.example" }] };
        var repository = new InMemorySettingsRepository(initial);
        var editor = new ConnectionEditor(repository, new FailingSecrets(), new RecordingTransport());

        await Assert.ThrowsAsync<InvalidOperationException>(() => editor.RemoveAsync("c"));

        var state = await repository.ReadAsync();
        Assert.Equal(initial.Connections, state.Connections);
        Assert.Equal(initial.ActiveConnectionId, state.ActiveConnectionId);
        Assert.Equal(initial.ConsentedOrigins, state.ConsentedOrigins);
    }

    [Fact]
    public async Task RemovalWaitsForAnInFlightSave()
    {
        var repository = new InMemorySettingsRepository(TranslationRunnerTests.Configured());
        var secrets = new InMemorySecretStore();
        var response = new TaskCompletionSource<HttpResponseData>();
        var editor = new ConnectionEditor(repository, secrets, new RecordingTransport { Handler = (_, _) => response.Task });

        var save = editor.SaveAsync(Draft(id: "c"), true, CancellationToken.None);
        var remove = editor.RemoveAsync("c");
        response.SetResult(RecordingTransport.JsonResponse(Models));
        await Task.WhenAll(save, remove);

        Assert.Empty((await repository.ReadAsync()).Connections);
        Assert.False(await secrets.HasAsync("c"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OriginConsentLastsUntilItsFinalConnectionIsRemovedOrMoved(bool move)
    {
        var initial = TranslationRunnerTests.Configured();
        var repository = new InMemorySettingsRepository(initial with { Connections = [initial.Connections[0], initial.Connections[0] with { Id = "shared" }] });
        var editor = new ConnectionEditor(repository, new InMemorySecretStore(), new RecordingTransport(RecordingTransport.JsonResponse(Models)));
        if (move) await editor.SaveAsync(Draft("https://other.example", "key", "c"), true, CancellationToken.None);
        else await editor.RemoveAsync("c");
        Assert.Contains("https://api.deepseek.com", (await repository.ReadAsync()).ConsentedOrigins);
        await editor.RemoveAsync("shared");
        Assert.DoesNotContain("https://api.deepseek.com", (await repository.ReadAsync()).ConsentedOrigins);
        await Assert.ThrowsAsync<RunnerException>(() => editor.SaveAsync(Draft(), false, CancellationToken.None));
    }

    [Theory]
    [InlineData("localhost", true, false)]
    [InlineData("LOCALHOST", true, false)]
    [InlineData("localhost.evil.com", false, false)]
    [InlineData("localhost.", false, false)]
    [InlineData("127.0.0.1", true, false)]
    [InlineData("127.99.3.2", true, false)]
    [InlineData("127.0.0.1.evil.com", false, false)]
    [InlineData("127.0.0.1.", false, false)]
    [InlineData("0x7f.0.0.1", false, false)]
    [InlineData("2130706433", false, false)]
    [InlineData("127.1", false, false)]
    [InlineData("012.0.0.1", false, false)]
    [InlineData("010.1.2.3", false, false)]
    [InlineData("::1", true, false)]
    [InlineData("[::1]", true, false)]
    [InlineData("[::ffff:127.0.0.1]", false, false)]
    [InlineData("fc00::1", false, true)]
    [InlineData("fdff::1", false, true)]
    [InlineData("fe80::1", false, true)]
    [InlineData("febf::1", false, true)]
    [InlineData("fec0::1", false, false)]
    [InlineData("2001:db8::1", false, false)]
    [InlineData("10.2.3.4", false, true)]
    [InlineData("172.15.255.255", false, false)]
    [InlineData("172.16.0.1", false, true)]
    [InlineData("172.31.255.255", false, true)]
    [InlineData("172.32.0.1", false, false)]
    [InlineData("192.168.1.1", false, true)]
    [InlineData("169.254.1.2", false, true)]
    [InlineData("model.local", false, true)]
    [InlineData("MODEL.LOCAL", false, true)]
    [InlineData("model.local.", false, false)]
    [InlineData("192.168.1.1.", false, false)]
    [InlineData("model.local.example", false, false)]
    [InlineData("8.8.8.8", false, false)]
    public void HostClassesPreserveTheCleartextAllowlist(string host, bool loopback, bool lan)
    {
        Assert.Equal(loopback, Origins.IsLoopbackHost(host));
        Assert.Equal(lan, Origins.IsLanHost(host));
        var urlHost = host.Contains(':') && !host.StartsWith('[') ? "[" + host + "]" : host;
        var url = "http://" + urlHost + ":11434/v1?test=1#fragment";
        Assert.Equal(urlHost, Origins.HostOf(url));
        Assert.Equal(loopback || lan, Origins.IsAllowedEndpoint(url));
        Assert.True(Origins.IsAllowedEndpoint(url.Replace("http:", "https:", StringComparison.Ordinal)));
        Assert.Equal(!loopback, ProviderEffort.NeedsKey(ProviderPreset.Custom, url));
        Assert.Equal(!loopback && !lan, ProviderEffort.NeedsKey(ProviderPreset.Ollama, url));
        Assert.Equal(!loopback && !lan, ProviderEffort.NeedsKey(ProviderPreset.Lmstudio, url));
    }

    [Fact]
    public void DraftToStringDoesNotExposeKey() => Assert.DoesNotContain("test-key", Draft().ToString());
    [Theory]
    [InlineData(" https://api.deepseek.com/v1 ", "https://api.deepseek.com/v1")]
    [InlineData("https://api.deepseek.com/v1/?a=b#fragment", "https://api.deepseek.com/v1")]
    [InlineData("https://0x7f.0.0.1:11434/v1", "https://0x7f.0.0.1:11434/v1")]
    [InlineData("https://2130706433/v1", "https://2130706433/v1")]
    [InlineData("https://127.1/v1", "https://127.1/v1")]
    [InlineData("https://012.0.0.1/v1", "https://012.0.0.1/v1")]
    [InlineData("https://LOCALHOST.:443/v1/", "https://localhost./v1")]
    [InlineData("https://127.0.0.1./v1", "https://127.0.0.1./v1")]
    [InlineData("https://[::1]:443/v1/", "https://[::1]/v1")]
    public async Task SaveNormalizesTheEndpointBeforeCheckingAndStoring(string url, string expected)
    {
        var repository = new InMemorySettingsRepository(AppSettings.Initial("en"));
        var transport = new RecordingTransport(RecordingTransport.JsonResponse(Models));
        var editor = new ConnectionEditor(repository, new InMemorySecretStore(), transport);
        var connection = await editor.SaveAsync(Draft(url), true, CancellationToken.None);
        Assert.Equal(expected, connection.BaseUrl);
        Assert.Equal(expected + "/models", Assert.Single(transport.Calls).Request.Url);
        Assert.Equal(expected, Assert.Single((await repository.ReadAsync()).Connections).BaseUrl);
    }

    [Fact]
    public async Task ModelsRefusesConsentedPublicCleartextBeforeTransport()
    {
        var transport = new RecordingTransport();
        var editor = new ConnectionEditor(new InMemorySettingsRepository(TranslationRunnerTests.Configured("http://models.example.com/v1", ProviderPreset.Ollama)), new InMemorySecretStore(), transport);
        var error = Assert.IsType<RunnerError.Backend>((await Assert.ThrowsAsync<RunnerException>(() => editor.ModelsAsync("c", CancellationToken.None))).Error);
        Assert.Equal(ErrorKind.Offline, error.Error.Kind);
        Assert.Empty(transport.Calls);
    }

    [Fact]
    public async Task LanModelsWaitForConsentAndKeepTheStoredConnection()
    {
        var initial = TranslationRunnerTests.Configured("http://192.168.1.5:11434/v1", ProviderPreset.Ollama, false);
        var repository = new InMemorySettingsRepository(initial);
        var transport = new RecordingTransport(RecordingTransport.JsonResponse(Models));
        var editor = new ConnectionEditor(repository, new InMemorySecretStore(), transport);
        Assert.Equal(new RunnerError.ConsentNeeded("http://192.168.1.5:11434"), (await Assert.ThrowsAsync<RunnerException>(() => editor.ModelsAsync("c", CancellationToken.None))).Error);
        Assert.Empty(transport.Calls);
        Assert.Same(initial, await repository.ReadAsync());
        await repository.UpdateAsync(s => s with { ConsentedOrigins = ["http://192.168.1.5:11434"] });
        Assert.Single(await editor.ModelsAsync("c", CancellationToken.None));
        Assert.False(Assert.Single(transport.Calls).Request.Headers.ContainsKey("authorization"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CancelledModelChecksSurfaceAsOperationCanceled(bool save)
    {
        var initial = TranslationRunnerTests.Configured();
        var repository = new InMemorySettingsRepository(initial);
        var secrets = new InMemorySecretStore();
        await secrets.SetAsync("old-key", "c", "https://api.deepseek.com");
        using var cts = new CancellationTokenSource();
        var transport = new RecordingTransport { Handler = (_, ct) => { cts.Cancel(); throw new OperationCanceledException(ct); } };
        var editor = new ConnectionEditor(repository, secrets, transport);
        if (save) await Assert.ThrowsAnyAsync<OperationCanceledException>(() => editor.SaveAsync(Draft(id: "c"), true, cts.Token));
        else await Assert.ThrowsAnyAsync<OperationCanceledException>(() => editor.ModelsAsync("c", cts.Token));
        Assert.Same(initial, await repository.ReadAsync());
        Assert.Equal("old-key", await secrets.GetAsync("c", "https://api.deepseek.com"));
    }

    private sealed class FailingSettings(AppSettings initial) : ISettingsRepository
    {
        public Task<AppSettings> ReadAsync() => Task.FromResult(initial);
        public Task<AppSettings> UpdateAsync(Func<AppSettings, AppSettings> change) => throw new IOException();
    }

    [Fact]
    public async Task SettingsFailureRestoresThePreviousOriginAndKey()
    {
        var secrets = new InMemorySecretStore();
        await secrets.SetAsync("old-key", "c", "https://api.deepseek.com");
        var editor = new ConnectionEditor(new FailingSettings(TranslationRunnerTests.Configured()), secrets, new RecordingTransport(RecordingTransport.JsonResponse(Models)));
        await Assert.ThrowsAsync<IOException>(() => editor.SaveAsync(Draft("https://other.example", "new-key", "c"), true, CancellationToken.None));
        Assert.Equal("old-key", await secrets.GetAsync("c", "https://api.deepseek.com"));
    }

    private sealed class FailingSecrets : ISecretStore
    {
        public Task SetAsync(string secret, string connectionId, string origin) => throw new IOException();
        public Task<string?> GetAsync(string connectionId, string origin) => Task.FromResult<string?>("old-key");
        public Task<bool> HasAsync(string connectionId) => Task.FromResult(true);
        public Task DeleteAsync(string connectionId) => throw new InvalidOperationException("Must not delete before replacement");
    }

    [Fact]
    public async Task FailedKeyReplacementDoesNotDeleteThePreviousKey()
    {
        var initial = TranslationRunnerTests.Configured();
        var repository = new InMemorySettingsRepository(initial);
        var editor = new ConnectionEditor(repository, new FailingSecrets(), new RecordingTransport(RecordingTransport.JsonResponse(Models)));
        await Assert.ThrowsAsync<IOException>(() => editor.SaveAsync(Draft("https://other.example", "new-key", "c"), true, CancellationToken.None));
        Assert.Same(initial, await repository.ReadAsync());
    }

}
