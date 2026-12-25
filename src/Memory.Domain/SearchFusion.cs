namespace Memory.Domain;

/// <summary>
/// One vote per retrieval list. Ranks start at one. A missing rank contributes
/// zero. This evidence predates age weighting and any model-based reranking.
/// </summary>
public sealed record SearchFusion(
    int K, int? TextVectorRank, int? FullTextRank, int? GraphRank, int? ImageRank,
    double TextVectorWeight = 1, double FullTextWeight = 1, double GraphWeight = 1, double ImageWeight = 1)
{
    public const int DefaultK = 60;

    public double Contribution(int? rank, double weight = 1) => (double)Points(rank, weight);

    // Keep extra precision until all four terms have been added. At a weight
    // of 1.1, three votes at rank 45 and two at rank 10 must still tie.
    public double Score => (double)(
        Points(TextVectorRank, TextVectorWeight) +
        Points(FullTextRank, FullTextWeight) +
        Points(GraphRank, GraphWeight) +
        Points(ImageRank, ImageWeight));

    private decimal Points(int? rank, double weight) =>
        rank is > 0 && weight is > 0 and <= 2 && K >= 0
            ? (decimal)weight / ((long)K + rank.Value)
            : 0m;
}

/// <summary>Whole-note context selection, before a response is generated.</summary>
public sealed record SearchBudget(int Limit, int EstimatedTokens, int SkippedNotes);
