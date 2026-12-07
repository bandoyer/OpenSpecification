// Compile-only probe for #133: Specification.For's configure parameter isn't nullable, so passing null warns CS8625
// under nullable, on both the entity and the projection overload.
using OpenSpecification;

static class InlineProbes
{
    static void PassNull()
    {
        _ = Specification.For<Country>(null); // PROBE inline-for-null: CS8625
        _ = Specification.For<Country, string>(null); // PROBE inline-for-projection-null: CS8625
    }
}
