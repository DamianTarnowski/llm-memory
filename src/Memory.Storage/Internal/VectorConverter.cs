using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using Pgvector;
using Microsoft.EntityFrameworkCore.ChangeTracking;

namespace Memory.Storage.Internal;

internal sealed class FloatArrayVectorConverter()
    : ValueConverter<float[], Vector>(arr => new Vector(arr), v => v.ToArray())
{
    internal static readonly ValueComparer<float[]> Comparer = new(
        (left, right) => ReferenceEquals(left, right) || (left != null && right != null && left.SequenceEqual(right)),
        values => values.Aggregate(0, (hash, item) => HashCode.Combine(hash, item)),
        values => values.ToArray());
}
