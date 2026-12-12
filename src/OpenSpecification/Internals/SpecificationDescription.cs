using System.Text;

namespace OpenSpecification;

// Writes Specification<T>.Describe()'s clauses: "Name" or "Name(n)", separated by ", ". At the top level the first
// clause follows the "<TypeName>:" prefix after a space; nested inside "GroupBy(...)" it follows the parenthesis.
internal sealed class SpecificationDescription(StringBuilder builder, bool nested = false)
{
    public StringBuilder Builder { get; } = builder;

    public bool HasClauses { get; private set; }

    public void Flag(string name, bool isSet)
    {
        if (!isSet) return;
        Separate();
        Builder.Append(name);
    }

    public void Count(string name, int count) => Count(name, count, count > 0);

    internal void Page(string name, int value) => Count(name, value, value >= 0);

    private void Count(string name, int value, bool isSet)
    {
        if (!isSet) return;
        Separate();
        Builder.Append(name).Append('(').Append(value).Append(')');
    }

    internal void Entity<T>(ISpecification<T> specification)
    {
        Flag("Distinct", specification.IsDistinct);
        Page("Skip", specification.Skip);
        Page("Take", specification.Take);
        Flag("PostProcessingAction(entity)", specification.PostProcessingAction is not null);
    }

    internal void Projection<T, TResult>(ISpecification<T, TResult> specification)
    {
        Page("Skip", specification.Skip);
        Page("Take", specification.Take);
        Flag("GroupBy", specification.IsGrouped);
        Flag("Select", specification.Selector is not null);
        Flag("SelectMany", specification.SelectorMany is not null);
        Flag("Distinct", specification.IsDistinct);
        var orders = specification.ResultOrderExpressions;
        Count("ResultOrderBy", orders is IReadOnlyCollection<OrderExpressionInfo<TResult>> known
            ? known.Count : orders?.Count() ?? 0);
        Page("ResultSkip", specification.ResultSkip);
        Page("ResultTake", specification.ResultTake);
        Flag("PostProcessingAction(entity)", ((ISpecification<T>)specification).PostProcessingAction is not null);
        Flag("PostProcessingAction(result)", specification.PostProcessingAction is not null);
    }

    private void Separate()
    {
        if (HasClauses)
        {
            Builder.Append(", ");
        }
        else if (!nested)
        {
            Builder.Append(' ');
        }

        HasClauses = true;
    }
}
