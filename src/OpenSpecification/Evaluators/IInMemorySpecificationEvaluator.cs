using OpenSpecification.Paging;

namespace OpenSpecification;

/// <summary>
/// Evaluates specifications in memory.
/// </summary>
public interface IInMemorySpecificationEvaluator
{
    /// <summary>
    /// Evaluates the given specification on the provided enumerable source and returns the result.
    /// </summary>
    /// <typeparam name="T">The type of the entity.</typeparam>
    /// <typeparam name="TResult">The type of the result.</typeparam>
    /// <param name="source">The enumerable source.</param>
    /// <param name="specification">The specification to evaluate.</param>
    /// <returns>The evaluated enumerable result.</returns>
    /// <remarks>It applies the specification's <c>PostProcessingAction</c>, if any, to the evaluated rows, as <c>ListAsync</c> does.</remarks>
    IEnumerable<TResult> Evaluate<T, TResult>(IEnumerable<T> source, ISpecification<T, TResult> specification);

    /// <summary>
    /// Evaluates the given specification on the provided enumerable source and returns the result.
    /// </summary>
    /// <typeparam name="T">The type of the entity.</typeparam>
    /// <param name="source">The enumerable source.</param>
    /// <param name="specification">The specification to evaluate.</param>
    /// <returns>The evaluated enumerable result.</returns>
    /// <remarks>It applies the specification's <c>PostProcessingAction</c>, if any, to the evaluated rows, as <c>ListAsync</c> does.</remarks>
    IEnumerable<T> Evaluate<T>(IEnumerable<T> source, ISpecification<T> specification);

    /// <summary>
    /// Evaluates the projection specification against the source and returns the requested page and its pagination details.
    /// </summary>
    /// <typeparam name="T">The type of the entity.</typeparam>
    /// <typeparam name="TResult">The type of the projected result.</typeparam>
    /// <param name="source">The enumerable source.</param>
    /// <param name="specification">The specification to evaluate.</param>
    /// <param name="filter">The page and page size requested.</param>
    /// <returns>The page's projected items and pagination details.</returns>
    /// <remarks>Uses <see cref="PaginationSettings.Default"/> for the default page size and limit.</remarks>
    PagedResult<TResult> EvaluatePaged<T, TResult>(IEnumerable<T> source, ISpecification<T, TResult> specification, IPagingFilter filter);

    /// <summary>
    /// Evaluates the projection specification against the source and returns the requested page and its pagination details.
    /// </summary>
    /// <typeparam name="T">The type of the entity.</typeparam>
    /// <typeparam name="TResult">The type of the projected result.</typeparam>
    /// <param name="source">The enumerable source.</param>
    /// <param name="specification">The specification to evaluate.</param>
    /// <param name="filter">The page and page size requested.</param>
    /// <param name="settings">The default page size and the page size limit.</param>
    /// <returns>The page's projected items and pagination details.</returns>
    PagedResult<TResult> EvaluatePaged<T, TResult>(IEnumerable<T> source, ISpecification<T, TResult> specification, IPagingFilter filter, PaginationSettings settings);

    /// <summary>
    /// Evaluates the specification against the source and returns the requested page and its pagination details.
    /// </summary>
    /// <typeparam name="T">The type of the entity.</typeparam>
    /// <param name="source">The enumerable source.</param>
    /// <param name="specification">The specification to evaluate.</param>
    /// <param name="filter">The page and page size requested.</param>
    /// <returns>The page's items and pagination details.</returns>
    /// <remarks>Uses <see cref="PaginationSettings.Default"/> for the default page size and limit.</remarks>
    PagedResult<T> EvaluatePaged<T>(IEnumerable<T> source, ISpecification<T> specification, IPagingFilter filter);

    /// <summary>
    /// Evaluates the specification against the source and returns the requested page and its pagination details.
    /// </summary>
    /// <typeparam name="T">The type of the entity.</typeparam>
    /// <param name="source">The enumerable source.</param>
    /// <param name="specification">The specification to evaluate.</param>
    /// <param name="filter">The page and page size requested.</param>
    /// <param name="settings">The default page size and the page size limit.</param>
    /// <returns>The page's items and pagination details.</returns>
    PagedResult<T> EvaluatePaged<T>(IEnumerable<T> source, ISpecification<T> specification, IPagingFilter filter, PaginationSettings settings);
}
