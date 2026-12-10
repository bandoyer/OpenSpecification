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
    /// <remarks>It applies the projection-level <c>PostProcessingAction</c>, if any, to the projected rows. An entity-level one (as <c>WithProjectionOf</c> can copy) runs on the entities before a <c>Select</c> or <c>SelectMany</c>; with <c>GroupBy</c> it throws <see cref="NotSupportedException"/>, as projected <c>ListAsync</c> does for any entity-level one.</remarks>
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
    /// <exception cref="ArgumentException">If the specification has a <c>Skip</c> above 0 or any <c>Take</c>, including post-projection <see cref="ISpecification{T, TResult}.ResultSkip"/>/<see cref="ISpecification{T, TResult}.ResultTake"/> or a group <c>Skip</c> or <c>Take</c> (analyzer rule OSPEC003): the filter sets the page.</exception>
    /// <exception cref="NotSupportedException">If the specification defines an entity-level or projection-level <c>PostProcessingAction</c>, before the source is enumerated (OSPEC004).</exception>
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
    /// <exception cref="ArgumentException">If the specification has a <c>Skip</c> above 0 or any <c>Take</c>, including post-projection <see cref="ISpecification{T, TResult}.ResultSkip"/>/<see cref="ISpecification{T, TResult}.ResultTake"/> or a group <c>Skip</c> or <c>Take</c> (analyzer rule OSPEC003): the filter sets the page.</exception>
    /// <exception cref="NotSupportedException">If the specification defines an entity-level or projection-level <c>PostProcessingAction</c>, before the source is enumerated (OSPEC004).</exception>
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
    /// <exception cref="ArgumentException">If the specification has a <c>Skip</c> above 0 or any <c>Take</c> (analyzer rule OSPEC003): the filter sets the page.</exception>
    /// <exception cref="NotSupportedException">If the specification defines an entity-level or projection-level <c>PostProcessingAction</c>, before the source is enumerated (OSPEC004).</exception>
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
    /// <exception cref="ArgumentException">If the specification has a <c>Skip</c> above 0 or any <c>Take</c> (analyzer rule OSPEC003): the filter sets the page.</exception>
    /// <exception cref="NotSupportedException">If the specification defines an entity-level or projection-level <c>PostProcessingAction</c>, before the source is enumerated (OSPEC004).</exception>
    PagedResult<T> EvaluatePaged<T>(IEnumerable<T> source, ISpecification<T> specification, IPagingFilter filter, PaginationSettings settings);
}
