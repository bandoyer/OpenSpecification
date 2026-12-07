using System.Collections.Concurrent;

namespace OpenSpecification;

/// <summary>
/// Represents an evaluator that applies <c>Distinct()</c> for entity specifications.
/// Projection specifications apply <c>Distinct()</c> after projection in the specification evaluator.
/// </summary>
public class DistinctEvaluator : IEvaluator, IInMemoryEvaluator
{
    private static readonly ConcurrentDictionary<Type, bool> _projectionTypes = new();

    /// <summary>
    /// Gets the singleton instance of the <see cref="DistinctEvaluator"/> class.
    /// </summary>
    public static DistinctEvaluator Instance { get; } = new DistinctEvaluator();
    private DistinctEvaluator() { }

    /// <inheritdoc/>
    public bool AppliesTo(SpecificationEvaluationStage stage)
        => stage is SpecificationEvaluationStage.Full or SpecificationEvaluationStage.CriteriaOnly;

    /// <inheritdoc/>
    public IQueryable<T> GetQuery<T>(IQueryable<T> query, ISpecification<T> specification) where T : class
        => ShouldApplyEntityDistinct(specification) ? query.Distinct() : query;

    /// <inheritdoc/>
    public IEnumerable<T> Evaluate<T>(IEnumerable<T> query, ISpecification<T> specification)
        => ShouldApplyEntityDistinct(specification) ? query.Distinct() : query;

    internal static bool IsDistinctSpecification<T>(ISpecification<T> specification)
        => specification is IDistinctSpecification { IsDistinct: true };

    private static bool ShouldApplyEntityDistinct<T>(ISpecification<T> specification)
    {
        if (specification is Specification<T> spec)
        {
            return spec.IsDistinct && !spec.IsProjection;
        }

        return specification is IDistinctSpecification { IsDistinct: true }
            && !_projectionTypes.GetOrAdd(specification.GetType(), static type =>
                type.GetInterfaces().Any(static i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(ISpecification<,>)));
    }
}
