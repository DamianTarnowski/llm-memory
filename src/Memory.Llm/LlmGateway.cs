using System.ClientModel;
using Anthropic.SDK;
using Memory.Llm.Providers;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;
using OpenAI;
using Ziarno;

namespace Memory.Llm;

internal sealed class LlmGateway(IOptions<LlmOptions> options, IZiarno? ziarno = null) : ILlmGateway, IDisposable
{
    private readonly LlmOptions _opts = options.Value;
    private readonly Lock _lock = new();
    private IChatClient? _chat;
    private IEmbeddingGenerator<string, Embedding<float>>? _embeddings;
    private bool _disposed;

    public IChatClient GetChat()
    {
        if (_chat is not null) return _chat;
        lock (_lock)
        {
            return _chat ??= CreateChat();
        }
    }

    public IChatClient GetChatFor(string operation)
    {
        // Never interpret a user-supplied query or caller label as a task name.
        if (_opts.ChatProvider != LlmProviderKind.Ziarno ||
            !_opts.Ziarno.Tasks.TryGetValue(operation, out var task))
            return GetChat();

        Require(task, $"Llm:Ziarno:Tasks:{operation}");
        return (ziarno ?? throw new InvalidOperationException("Ziarno is not registered.")).Chat(task);
    }

    public IEmbeddingGenerator<string, Embedding<float>> GetEmbeddings()
    {
        if (_embeddings is not null) return _embeddings;
        lock (_lock)
        {
            return _embeddings ??= CreateEmbeddings();
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_opts.ChatProvider != LlmProviderKind.Ziarno)
        {
            (_chat as IDisposable)?.Dispose();
        }
        if (_opts.EmbeddingProvider != LlmProviderKind.Ziarno)
        {
            (_embeddings as IDisposable)?.Dispose();
        }
    }

    private IChatClient CreateChat() => _opts.ChatProvider switch
    {
        LlmProviderKind.AzureOpenAI => CreateAzureOpenAiChat(),
        LlmProviderKind.OpenAI => CreateOpenAiChat(),
        LlmProviderKind.Anthropic => CreateAnthropicChat(),
        LlmProviderKind.GoogleVertex => CreateVertexChat(),
        LlmProviderKind.AwsBedrock => CreateBedrockChat(),
        LlmProviderKind.Ziarno => CreateZiarnoChat(),
        _ => throw new InvalidOperationException($"Unknown chat provider '{_opts.ChatProvider}'."),
    };

    private IEmbeddingGenerator<string, Embedding<float>> CreateEmbeddings() => _opts.EmbeddingProvider switch
    {
        LlmProviderKind.AzureOpenAI => CreateAzureOpenAiEmbeddings(),
        LlmProviderKind.OpenAI => CreateOpenAiEmbeddings(),
        LlmProviderKind.Ziarno => CreateZiarnoEmbeddings(),
        LlmProviderKind.AwsBedrock => throw new NotImplementedException(
            "AWS Bedrock embedding provider is not yet wired. Use OpenAI, AzureOpenAI, or Ziarno for embeddings, " +
            "or implement BedrockEmbeddingGenerator wrapping AmazonBedrockRuntimeClient.InvokeModelAsync."),
        LlmProviderKind.GoogleVertex => throw new NotImplementedException(
            "Google Vertex embedding provider is not yet wired. Use OpenAI, AzureOpenAI, or Ziarno for embeddings, " +
            "or implement VertexEmbeddingGenerator (POST to publishers/google/models/{model}:predict)."),
        LlmProviderKind.Anthropic => throw new NotSupportedException(
            "Anthropic does not provide embedding models — pick a different provider for EmbeddingProvider."),
        _ => throw new InvalidOperationException($"Unknown embedding provider '{_opts.EmbeddingProvider}'."),
    };

    private IChatClient CreateZiarnoChat()
    {
        var router = ziarno ?? throw new InvalidOperationException(
            "Llm:ChatProvider is set to Ziarno, but IZiarno is not registered in DI. Call AddMemoryLlm(configuration).");
        Require(_opts.Ziarno.ChatTask, "Llm:Ziarno:ChatTask");
        return router.Chat(_opts.Ziarno.ChatTask);
    }

    private IEmbeddingGenerator<string, Embedding<float>> CreateZiarnoEmbeddings()
    {
        var router = ziarno ?? throw new InvalidOperationException(
            "Llm:EmbeddingProvider is set to Ziarno, but IZiarno is not registered in DI. Call AddMemoryLlm(configuration).");
        Require(_opts.Ziarno.EmbeddingTask, "Llm:Ziarno:EmbeddingTask");
        return router.Embeddings(_opts.Ziarno.EmbeddingTask);
    }

    private IChatClient CreateAzureOpenAiChat()
    {
        var s = _opts.AzureOpenAi;
        Require(s.Endpoint, "Llm:AzureOpenAi:Endpoint");
        Require(s.ApiKey, "Llm:AzureOpenAi:ApiKey");
        Require(s.ChatDeployment, "Llm:AzureOpenAi:ChatDeployment");

        var client = BuildFoundryOpenAiClient(s.Endpoint, s.ApiKey);
        return client.GetChatClient(s.ChatDeployment).AsIChatClient();
    }

    private IChatClient CreateOpenAiChat()
    {
        var s = _opts.OpenAi;
        Require(s.ApiKey, "Llm:OpenAi:ApiKey");

        var client = new OpenAIClient(s.ApiKey);
        return client.GetChatClient(_opts.ChatModel).AsIChatClient();
    }

    private IEmbeddingGenerator<string, Embedding<float>> CreateAzureOpenAiEmbeddings()
    {
        var s = _opts.AzureOpenAi;
        Require(s.Endpoint, "Llm:AzureOpenAi:Endpoint");
        Require(s.ApiKey, "Llm:AzureOpenAi:ApiKey");
        Require(s.EmbeddingDeployment, "Llm:AzureOpenAi:EmbeddingDeployment");

        var client = BuildFoundryOpenAiClient(s.Endpoint, s.ApiKey);
        return client.GetEmbeddingClient(s.EmbeddingDeployment).AsIEmbeddingGenerator();
    }

    private static OpenAIClient BuildFoundryOpenAiClient(string endpoint, string apiKey)
    {
        var v1 = new Uri(endpoint.TrimEnd('/') + "/openai/v1");
        var options = new OpenAIClientOptions { Endpoint = v1 };
        return new OpenAIClient(new ApiKeyCredential(apiKey), options);
    }

    private IEmbeddingGenerator<string, Embedding<float>> CreateOpenAiEmbeddings()
    {
        var s = _opts.OpenAi;
        Require(s.ApiKey, "Llm:OpenAi:ApiKey");

        var client = new OpenAIClient(s.ApiKey);
        return client.GetEmbeddingClient(_opts.EmbeddingModel).AsIEmbeddingGenerator();
    }

    private IChatClient CreateAnthropicChat()
    {
        var s = _opts.Anthropic;
        Require(s.ApiKey, "Llm:Anthropic:ApiKey");

        var client = new AnthropicClient(s.ApiKey);
        return client.Messages;
    }

    private IChatClient CreateVertexChat()
    {
        var s = _opts.GoogleVertex;
        Require(s.ProjectId, "Llm:GoogleVertex:ProjectId");
        Require(s.AdcCredentialsPath, "Llm:GoogleVertex:AdcCredentialsPath");
        Require(s.ChatModelId, "Llm:GoogleVertex:ChatModelId");

        return new VertexChatClient(
            new VertexAccessTokenProvider(s.AdcCredentialsPath),
            s.ProjectId,
            s.Location,
            s.ChatModelId);
    }

    private IChatClient CreateBedrockChat()
    {
        var s = _opts.AwsBedrock;
        Require(s.Region, "Llm:AwsBedrock:Region");
        Require(s.ChatModelId, "Llm:AwsBedrock:ChatModelId");

        return new BedrockChatClient(s.Region, s.ChatModelId);
    }

    private static void Require(string value, string configKey)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new InvalidOperationException(
                $"LLM configuration is missing '{configKey}'. Set it in appsettings, user-secrets, or environment variables.");
        }
    }
}
