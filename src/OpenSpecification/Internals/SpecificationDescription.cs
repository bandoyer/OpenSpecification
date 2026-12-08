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

    public void Count(string name, int value, bool isSet)
    {
        if (!isSet) return;
        Separate();
        Builder.Append(name).Append('(').Append(value).Append(')');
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
