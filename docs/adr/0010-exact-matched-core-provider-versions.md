# Release Core and the EF Core provider together

`OpenSpecification.EntityFrameworkCore` uses `InternalsVisibleTo` to call internal members of `OpenSpecification`. Supporting older provider binaries forced Core to keep unused members and required rebuilding released providers to check their references.

The provider now declares an exact NuGet dependency on its matching Core version for every target framework. This lets both packages change shared internals together. We still validate the public API against the released baseline. The [package checks](../../tests/package-contents.sh) verify the dependency in the packed provider.

## Migration

Applications that reference both packages directly must upgrade them together. Provider 12.0.0 declared a minimum Core version. NuGet can therefore restore it with a newer Core even when the provider calls members that have been removed. This combination is unsupported and can fail at runtime.
