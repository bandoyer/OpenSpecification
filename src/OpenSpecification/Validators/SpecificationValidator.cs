namespace OpenSpecification;

/// <summary>
/// Default <see cref="ISpecificationValidator"/> implementation that runs a list of partial <see cref="IValidator"/> instances against an entity.
/// </summary>
public class SpecificationValidator : ISpecificationValidator
{
    /// <summary>
    /// Gets the default singleton instance of <see cref="SpecificationValidator"/>.
    /// </summary>
    public static SpecificationValidator Default { get; } = new SpecificationValidator();

    /// <summary>
    /// Gets the list of partial validators evaluated against an entity.
    /// </summary>
    protected List<IValidator> Validators { get; }

    /// <summary>
    /// Initializes a new instance of the <see cref="SpecificationValidator"/> class with the default validators (<see cref="WhereValidator"/> and <see cref="SearchValidator"/>).
    /// </summary>
    public SpecificationValidator()
    {
        Validators =
        [
            WhereValidator.Instance,
            SearchValidator.Instance
        ];
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="SpecificationValidator"/> class with the specified partial validators.
    /// </summary>
    /// <param name="validators">The partial validators to run when validating an entity.</param>
    /// <exception cref="ArgumentNullException">If <paramref name="validators"/> is <see langword="null"/> or contains a <see langword="null"/> element.</exception>
    public SpecificationValidator(IEnumerable<IValidator> validators)
    {
        ArgumentNullException.ThrowIfNull(validators);
        var list = validators.ToList();
        for (var i = 0; i < list.Count; i++)
        {
            if (list[i] is null)
            {
                throw new ArgumentNullException(nameof(validators), "The validators collection cannot contain null elements.");
            }
        }

        Validators = list;
    }

    /// <inheritdoc/>
    public virtual bool IsValid<T>(T entity, ISpecification<T> specification)
    {
        ArgumentNullException.ThrowIfNull(specification);

        foreach (var partialValidator in Validators)
        {
            if (partialValidator.IsValid(entity, specification) == false) return false;
        }

        return true;
    }
}
