using Microsoft.Extensions.AI;

namespace Memory.Llm;

public interface ILlmGateway
{
    IChatClient GetChat();
    IChatClient GetChatFor(string operation) => GetChat();
    IEmbeddingGenerator<string, Embedding<float>> GetEmbeddings();
}

/// <summary>Stable operation names used for server-side task selection.</summary>
public static class MemoryOperations
{
    public const string Extract = "Extract";
    public const string Rerank = "Rerank";
    public const string Expand = "Expand";
    public const string Route = "Route";
    public const string Reflect = "Reflect";
    public const string Link = "Link";
    public const string Graph = "Graph";
    public const string Filter = "Filter";
    public const string Skills = "Skills";
    public const string DescribeImage = "DescribeImage";
    public const string Evaluate = "Evaluate";

    internal static readonly IReadOnlySet<string> All = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        Extract, Rerank, Expand, Route, Reflect, Link, Graph, Filter, Skills, DescribeImage, Evaluate,
    };
}
