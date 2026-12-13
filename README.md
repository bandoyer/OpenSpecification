# OpenSpecification

A .NET library for building query specifications.

OpenSpecification continues Ardalis.Specification under the MIT license. To move a project from Ardalis.Specification 9.x, follow the migration at the top of [CHANGELOG.md](CHANGELOG.md).

## Supported Platforms

- **v12 (`main`)**: `OpenSpecification` and `OpenSpecification.EntityFrameworkCore` target `net10.0` (EF Core 10) and `net11.0` (EF Core 11). If you reference both packages, keep their versions identical.
- **Entity Framework 6 & older targets**: `OpenSpecification.EntityFramework6`, `netstandard2.0`, `net8.0`, and `net9.0` are frozen on the `10.x` release line (`release/10.x`, `10.3.0`). EF6 consumers should stay on `OpenSpecification.EntityFramework6` 10.x.

## Give a Star! :star:
If you like or are using this project, please give it a star. Thanks!

## Documentation

### [Read the Documentation](https://bandoyer.github.io/OpenSpecification/)

## For coding agents

- [`docs/llms.txt`](docs/llms.txt), served at [bandoyer.github.io/OpenSpecification/llms.txt](https://bandoyer.github.io/OpenSpecification/llms.txt): a link map of the documentation.
- [`docs/llms-full.txt`](docs/llms-full.txt), served at [bandoyer.github.io/OpenSpecification/llms-full.txt](https://bandoyer.github.io/OpenSpecification/llms-full.txt): the full documentation inlined into one file (generated from `docs/llms.txt`, excluding `Optional`).
- [`skills/openspecification/SKILL.md`](skills/openspecification/SKILL.md): a drop-in skill for projects that consume the packages. Copy `skills/openspecification/` into the project's `.claude/skills/` or `.agents/skills/` folder.
- [`readme-nuget.md`](readme-nuget.md): the quick reference packed into each NuGet package.

## Releases

[CHANGELOG.md](CHANGELOG.md) lists each version's changes and breaking changes.

## Sample Usage

The Specification pattern pulls query-specific logic out of other places in the application where it currently exists.
- For applications with minimal abstraction that use EF Core directly, the specification will eliminate `Where`, `Include`, `Select`, and similar expressions from almost all places where they're being used.
- In applications that abstract database query logic behind a `Repository` abstraction, the specification will typically eliminate the need for many custom `Repository` implementation classes as well as custom query methods on `Repository` implementations. Instead of many different ways to filter and shape data using various methods, the same capability is achieved with a few core methods.

Example implementation in your repository using specifications

```csharp
public async Task<List<T>> ListAsync(
    ISpecification<T> specification,
    CancellationToken cancellationToken = default)
{
    var query = SpecificationEvaluator.Default
        .GetQuery(_dbContext.Set<T>(), specification);

    return await query.ToListAsync(cancellationToken);
}
```

Now, to use this method, the calling code simply instantiates and passes the appropriate specification.

```csharp
var spec = new CustomerByNameSpec("customerName");
var customers = await _repository.ListAsync(spec, cancellationToken);
```
Specifications should be defined in an easily-discovered location in the application, so developers can easily reuse them. The use of this pattern helps to eliminate many commonly duplicated lambda expressions in applications, reducing bugs associated with this duplication.

We're shipping a built-in repository implementation [RepositoryBase](src/OpenSpecification.EntityFrameworkCore/RepositoryBaseOfT.cs), ready to be consumed in your apps. You can use it as a reference and create your own custom repository implementation.

To unit-test a handler that takes `IRepositoryBase<T>` without a mock, give it an [`InMemoryRepository<T>`](docs/usage/test-handlers-with-inmemoryrepository.md) from the `OpenSpecification.Testing` namespace: it runs the handler's real specifications against entities held in memory.

## Reference

Please refer to the documentation for [related resources](docs/related-resources/).

Pluralsight resources:

- [Design Patterns Library - Specification](https://www.pluralsight.com/courses/patterns-library)
- [Domain-Driven Design Fundamentals](https://www.pluralsight.com/courses/domain-driven-design-fundamentals)
- [Specification Pattern in C#](https://www.pluralsight.com/courses/csharp-specification-pattern)
