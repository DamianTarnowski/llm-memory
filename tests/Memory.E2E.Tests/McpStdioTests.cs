using ModelContextProtocol.Client;

namespace Memory.E2E.Tests;

public sealed class McpStdioTests
{
    [Fact]
    public async Task BuiltServerListsEvidenceToolsAndRejectsAnInvalidBudgetBeforeSearching()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        // Launch the real executable from its own output. The test host shares the
        // ASP.NET runtime and does not copy every console-only dependency.
        var testOutput = new DirectoryInfo(AppContext.BaseDirectory);
        var configuration = testOutput.Parent!.Name;
        var root = Path.GetFullPath("../../../../../", AppContext.BaseDirectory);
        var server = Path.Combine(root, "src", "Memory.Mcp.Stdio", "bin", configuration, testOutput.Name, "Memory.Mcp.Stdio.dll");
        Assert.True(File.Exists(server), $"Build the solution before testing. Missing {server}.");
        var transport = new StdioClientTransport(new()
        {
            Name = "memory-e2e",
            Command = "dotnet",
            Arguments = [server],
            EnvironmentVariables = new Dictionary<string, string?>
            {
                ["MEMORY_Tenant__OrganizationId"] = Guid.NewGuid().ToString(),
                ["MEMORY_Tenant__UserId"] = Guid.NewGuid().ToString(),
                ["MEMORY_Tenant__ProjectId"] = Guid.NewGuid().ToString(),
                ["MEMORY_Storage__ConnectionString"] = "Host=127.0.0.1;Port=1;Database=unused;Timeout=1",
                ["MEMORY_EmbeddingBackfill__Enabled"] = "false",
                ["MEMORY_ReflectionSchedule__Enabled"] = "false",
            },
        });
        await using var client = await McpClient.CreateAsync(transport, cancellationToken: timeout.Token);
        var tools = await client.ListToolsAsync(cancellationToken: timeout.Token);
        Assert.Contains(tools, t => t.Name == "search_memory");
        Assert.Contains(tools, t => t.Name == "recall_evidence");
        Assert.Contains(tools, t => t.Name == "verify_memory_quote");
        var result = await client.CallToolAsync("recall_evidence",
            new Dictionary<string, object?> { ["query"] = "night ferry", ["maxBytes"] = 1 },
            cancellationToken: timeout.Token);
        Assert.True(result.IsError);
        var error = Assert.IsType<ModelContextProtocol.Protocol.TextContentBlock>(Assert.Single(result.Content));
        Assert.Contains("maxBytes", error.Text);
    }
}
