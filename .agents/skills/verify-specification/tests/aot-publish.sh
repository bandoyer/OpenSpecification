#!/usr/bin/env bash
# Publishes and runs real NativeAOT (PublishAot=true) and trimmed JIT (PublishTrimmed=true, SelfContained=true)
# consumers against OpenSpecification and OpenSpecification.EntityFrameworkCore on net10.0 and net11.0,
# with TrimmerSingleWarn=false:
#   - core:           0 total IL* warnings on net10.0 & net11.0 (aot & trimmed), all runtime checks pass
#   - efcore-include: 0 total IL* warnings on net11.0; 0 OpenSpecification* / unexpected IL* warnings on net10.0
#                     (reporting upstream EF Core 10 internal warnings transparently), all runtime checks pass
#   - fullroot:       TrimmerRootAssembly on both OpenSpecification and OpenSpecification.EntityFrameworkCore,
#                     0 OpenSpecification*-origin IL* warnings on net10.0 & net11.0 (aot & trimmed)
#
# Usage: aot-publish.sh [--root <repo-or-tree>] [--tfm <tfm>]... [--mode <aot|trimmed|both>]
set -euo pipefail

export MSBUILDDISABLENODEREUSE=1
export DOTNET_CLI_USE_MSBUILD_SERVER=0
export UseSharedCompilation=false

HERE=$(cd "$(dirname "$(realpath "${BASH_SOURCE[0]}")")" && pwd)
ROOT=$(cd "$HERE/../../../.." && pwd)
MODES=()
TFMS=()

usage() {
  cat <<'EOF'
Usage:
  aot-publish.sh [--root <repo-or-tree>] [--tfm <tfm>]... [--mode <aot|trimmed|both>]
EOF
}

while [[ $# -gt 0 ]]; do
  case "$1" in
    -h|--help)
      usage
      exit 0
      ;;
    --root)
      [[ $# -ge 2 && -n $2 ]] || { echo "error: --root requires a path" >&2; exit 2; }
      ROOT=$(cd "$2" && pwd)
      shift 2
      ;;
    --tfm)
      [[ $# -ge 2 && -n $2 ]] || { echo "error: --tfm requires a target framework (e.g. net10.0 or net11.0)" >&2; exit 2; }
      TFMS+=("$2")
      shift 2
      ;;
    --mode)
      [[ $# -ge 2 && -n $2 ]] || { echo "error: --mode requires aot, trimmed, or both" >&2; exit 2; }
      case "$2" in
        aot) MODES=("aot") ;;
        trimmed) MODES=("trimmed") ;;
        both) MODES=("aot" "trimmed") ;;
        *) echo "error: unknown mode '$2' (expected aot, trimmed, or both)" >&2; exit 2 ;;
      esac
      shift 2
      ;;
    *)
      echo "error: unknown argument '$1'" >&2
      usage >&2
      exit 2
      ;;
  esac
done

[[ ${#TFMS[@]} -gt 0 ]] || TFMS=("net10.0" "net11.0")
[[ ${#MODES[@]} -gt 0 ]] || MODES=("aot" "trimmed")

CORE_PROJ="$ROOT/src/OpenSpecification/OpenSpecification.csproj"
EFCORE_PROJ="$ROOT/src/OpenSpecification.EntityFrameworkCore/OpenSpecification.EntityFrameworkCore.csproj"
[[ -f $CORE_PROJ ]] || { echo "FAIL: missing $CORE_PROJ" >&2; exit 1; }
[[ -f $EFCORE_PROJ ]] || { echo "FAIL: missing $EFCORE_PROJ" >&2; exit 1; }

case "$(uname -m)" in
  x86_64) RID="linux-x64" ;;
  aarch64|arm64) RID="linux-arm64" ;;
  *) echo "FAIL: unsupported architecture $(uname -m)" >&2; exit 1 ;;
esac

WORK=$(mktemp -d "${TMPDIR:-/tmp}/verify-aot-publish.XXXXXX")
trap 'rm -rf -- "$WORK"' EXIT

write_core_program() {
  cat > "$1/Program.cs" <<'CS'
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using OpenSpecification;
using OpenSpecification.Paging;
using OpenSpecification.Testing;

public sealed class Item
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Tag { get; set; } = string.Empty;
}

public sealed class OtherEntity
{
    public int Id { get; set; }
}

public sealed class UpperKey
{
    public int ID { get; set; }
    public string Tag { get; set; } = string.Empty;
}

public sealed class NamedKey
{
    public int NamedKeyId { get; set; }
    public string Label { get; set; } = string.Empty;
}

public sealed class EmptySub : Specification<Item> { }

public sealed class SubSpec : Specification<Item>
{
    public SubSpec()
    {
        Query.Where(x => x.Id > 0);
    }
}

public sealed class ProjSub : Specification<Item, string>
{
    public ProjSub()
    {
        Query.Select(x => x.Name).OrderBy(x => x).Skip(1).Take(2);
    }
}

public sealed class DistinctProjSpec : Specification<Item, string>
{
    public DistinctProjSpec()
    {
        Query.Select(x => x.Tag).Distinct().OrderBy(x => x);
    }
}

public sealed class GroupedDistinctSpec : Specification<Item, string>
{
    public GroupedDistinctSpec()
    {
        Query.GroupBy(x => x.Tag)
            .Having(g => g.Count() >= 1)
            .Select(g => g.Key.Substring(0, 1))
            .Distinct()
            .OrderBy(x => x);
    }
}

public sealed class GroupedSelectorCounterSpec : Specification<Item, string>
{
    public int SelectorCalls;

    public GroupedSelectorCounterSpec()
    {
        Query.GroupBy(x => x.Tag)
            .Having(g => g.Count() >= 1)
            .Select(g => CountAndReturn(g.Key));
    }

    private string CountAndReturn(string key)
    {
        SelectorCalls++;
        return key;
    }
}

public sealed class ReimplItemsSpec : Specification<Item>, ISpecification<Item>
{
    Dictionary<string, object> ISpecification<Item>.Items => throw new InvalidOperationException("Read legacy Items");
}

public sealed class CountOnly<TItem>(int count) : ICollection<TItem>
{
    public int Count => count;
    public bool IsReadOnly => true;
    public IEnumerator<TItem> GetEnumerator() => throw new InvalidOperationException("ENUMERATED");
    IEnumerator IEnumerable.GetEnumerator() => throw new InvalidOperationException("ENUMERATED");
    public void Add(TItem item) => throw new NotSupportedException();
    public void Clear() => throw new NotSupportedException();
    public bool Contains(TItem item) => throw new NotSupportedException();
    public void CopyTo(TItem[] array, int arrayIndex) => throw new InvalidOperationException("COPIED");
    public bool Remove(TItem item) => throw new NotSupportedException();
}

public sealed class ReadOnlyCountOnly<TItem>(int count) : IReadOnlyCollection<TItem>
{
    public int Count => count;
    public IEnumerator<TItem> GetEnumerator() => throw new InvalidOperationException("ENUMERATED");
    IEnumerator IEnumerable.GetEnumerator() => throw new InvalidOperationException("ENUMERATED");
}

public sealed class BuilderOrderSpec : Specification<Item>, ISpecification<Item>
{
    public int OrderCalls { get; private set; }

    public BuilderOrderSpec()
    {
        Query.Where(x => x.Id > 1).OrderBy(x => x.Name);
    }

    IEnumerable<OrderExpressionInfo<Item>> ISpecification<Item>.OrderExpressions
    {
        get
        {
            OrderCalls++;
            return [OrderExpressionInfo<Item>.Create(x => x.Id, OrderTypeEnum.OrderByDescending)];
        }
    }
}

public class CustomSpec<T> : ISpecification<T>
{
    public Dictionary<string, object> Items { get; set; } = new();
    public IEnumerable<WhereExpressionInfo<T>> WhereExpressions { get; set; } = [];
    public IEnumerable<OrderExpressionInfo<T>> OrderExpressions { get; set; } = [];
    public IEnumerable<IncludeExpressionInfo<T>> IncludeExpressions { get; set; } = [];
    public IEnumerable<string> IncludeStrings { get; set; } = [];
    public IEnumerable<SearchExpressionInfo<T>> SearchCriterias { get; set; } = [];
    public int Take { get; set; } = -1;
    public int Skip { get; set; } = -1;
    public Func<IEnumerable<T>, IEnumerable<T>>? PostProcessingAction { get; set; }
    public IEnumerable<string> QueryTags { get; set; } = [];
    public bool AsTracking { get; set; }
    public bool AsNoTracking { get; set; }
    public bool AsSplitQuery { get; set; }
    public bool AsNoTrackingWithIdentityResolution { get; set; }
    public bool IgnoreQueryFilters { get; set; }
    public bool IgnoreAutoIncludes { get; set; }
    public IEnumerable<string> IgnoredQueryFilters { get; set; } = [];
    public bool IsDistinct { get; set; }
    public IEnumerable<T> Evaluate(IEnumerable<T> entities) => InMemorySpecificationEvaluator.Default.Evaluate(entities, this);
    public bool IsSatisfiedBy(T entity) => true;
    public PagedResult<T> EvaluatePaged(IEnumerable<T> entities, IPagingFilter filter) => InMemorySpecificationEvaluator.Default.EvaluatePaged(entities, this, filter);
    public PagedResult<T> EvaluatePaged(IEnumerable<T> entities, IPagingFilter filter, PaginationSettings settings) => InMemorySpecificationEvaluator.Default.EvaluatePaged(entities, this, filter, settings);
}

public class CustomSpec<T, TResult> : CustomSpec<T>, ISpecification<T, TResult>
{
    public Expression<Func<T, TResult>>? Selector { get; set; }
    public Expression<Func<T, IEnumerable<TResult>>>? SelectorMany { get; set; }
    public new Func<IEnumerable<TResult>, IEnumerable<TResult>>? PostProcessingAction { get; set; }
    public IEnumerable<OrderExpressionInfo<TResult>> ResultOrderExpressions { get; set; } = [];
    public int ResultSkip { get; set; } = -1;
    public int ResultTake { get; set; } = -1;
    public bool IsGrouped { get; set; }
    public new IEnumerable<TResult> Evaluate(IEnumerable<T> entities) => InMemorySpecificationEvaluator.Default.Evaluate(entities, this);
    public new PagedResult<TResult> EvaluatePaged(IEnumerable<T> entities, IPagingFilter filter) => InMemorySpecificationEvaluator.Default.EvaluatePaged(entities, this, filter);
    public new PagedResult<TResult> EvaluatePaged(IEnumerable<T> entities, IPagingFilter filter, PaginationSettings settings) => InMemorySpecificationEvaluator.Default.EvaluatePaged(entities, this, filter, settings);
}

public sealed class HybridSpec : Specification<Item>, ISpecification<Item, string>
{
    public Func<IEnumerable<string>, IEnumerable<string>>? ProjectedPostAction { get; set; }
    Expression<Func<Item, string>>? ISpecification<Item, string>.Selector => x => x.Tag;
    Expression<Func<Item, IEnumerable<string>>>? ISpecification<Item, string>.SelectorMany => null;
    Func<IEnumerable<string>, IEnumerable<string>>? ISpecification<Item, string>.PostProcessingAction => ProjectedPostAction;
    IEnumerable<OrderExpressionInfo<string>> ISpecification<Item, string>.ResultOrderExpressions => new ReadOnlyCountOnly<OrderExpressionInfo<string>>(2);
    int ISpecification<Item, string>.ResultSkip => -1;
    int ISpecification<Item, string>.ResultTake => -1;
    bool ISpecification<Item, string>.IsGrouped => false;
    IEnumerable<string> ISpecification<Item, string>.Evaluate(IEnumerable<Item> entities) => InMemorySpecificationEvaluator.Default.Evaluate(entities, this);
    PagedResult<string> ISpecification<Item, string>.EvaluatePaged(IEnumerable<Item> entities, IPagingFilter filter) => InMemorySpecificationEvaluator.Default.EvaluatePaged(entities, this, filter);
    PagedResult<string> ISpecification<Item, string>.EvaluatePaged(IEnumerable<Item> entities, IPagingFilter filter, PaginationSettings settings) => InMemorySpecificationEvaluator.Default.EvaluatePaged(entities, this, filter, settings);
}

public sealed class HybridDistinctSpec : Specification<Item>, ISpecification<Item, string>
{
    public HybridDistinctSpec()
    {
        Query.Distinct();
    }

    Expression<Func<Item, string>>? ISpecification<Item, string>.Selector => x => x.Tag;
    Expression<Func<Item, IEnumerable<string>>>? ISpecification<Item, string>.SelectorMany => null;
    Func<IEnumerable<string>, IEnumerable<string>>? ISpecification<Item, string>.PostProcessingAction => null;
    IEnumerable<OrderExpressionInfo<string>> ISpecification<Item, string>.ResultOrderExpressions => [];
    int ISpecification<Item, string>.ResultSkip => -1;
    int ISpecification<Item, string>.ResultTake => -1;
    bool ISpecification<Item, string>.IsGrouped => false;
    IEnumerable<string> ISpecification<Item, string>.Evaluate(IEnumerable<Item> entities) => InMemorySpecificationEvaluator.Default.Evaluate(entities, this);
    PagedResult<string> ISpecification<Item, string>.EvaluatePaged(IEnumerable<Item> entities, IPagingFilter filter) => InMemorySpecificationEvaluator.Default.EvaluatePaged(entities, this, filter);
    PagedResult<string> ISpecification<Item, string>.EvaluatePaged(IEnumerable<Item> entities, IPagingFilter filter, PaginationSettings settings) => InMemorySpecificationEvaluator.Default.EvaluatePaged(entities, this, filter, settings);
}

public sealed class CrossEntityCustomSpec : CustomSpec<Item>, ISpecification<OtherEntity, string>
{
    Dictionary<string, object> ISpecification<OtherEntity>.Items => new();
    IEnumerable<WhereExpressionInfo<OtherEntity>> ISpecification<OtherEntity>.WhereExpressions => [];
    IEnumerable<OrderExpressionInfo<OtherEntity>> ISpecification<OtherEntity>.OrderExpressions => [];
    IEnumerable<IncludeExpressionInfo<OtherEntity>> ISpecification<OtherEntity>.IncludeExpressions => [];
    IEnumerable<string> ISpecification<OtherEntity>.IncludeStrings => [];
    IEnumerable<SearchExpressionInfo<OtherEntity>> ISpecification<OtherEntity>.SearchCriterias => [];
    int ISpecification<OtherEntity>.Take => -1;
    int ISpecification<OtherEntity>.Skip => -1;
    Func<IEnumerable<OtherEntity>, IEnumerable<OtherEntity>>? ISpecification<OtherEntity>.PostProcessingAction => null;
    IEnumerable<string> ISpecification<OtherEntity>.QueryTags => [];
    bool ISpecification<OtherEntity>.AsTracking => false;
    bool ISpecification<OtherEntity>.AsNoTracking => false;
    bool ISpecification<OtherEntity>.AsSplitQuery => false;
    bool ISpecification<OtherEntity>.AsNoTrackingWithIdentityResolution => false;
    bool ISpecification<OtherEntity>.IgnoreQueryFilters => false;
    bool ISpecification<OtherEntity>.IgnoreAutoIncludes => false;
    IEnumerable<string> ISpecification<OtherEntity>.IgnoredQueryFilters => [];
    bool ISpecification<OtherEntity>.IsDistinct => false;
    IEnumerable<OtherEntity> ISpecification<OtherEntity>.Evaluate(IEnumerable<OtherEntity> entities) => entities;
    bool ISpecification<OtherEntity>.IsSatisfiedBy(OtherEntity entity) => true;
    PagedResult<OtherEntity> ISpecification<OtherEntity>.EvaluatePaged(IEnumerable<OtherEntity> entities, IPagingFilter filter) => throw new NotImplementedException();
    PagedResult<OtherEntity> ISpecification<OtherEntity>.EvaluatePaged(IEnumerable<OtherEntity> entities, IPagingFilter filter, PaginationSettings settings) => throw new NotImplementedException();

    Expression<Func<OtherEntity, string>>? ISpecification<OtherEntity, string>.Selector => x => x.Id.ToString();
    Expression<Func<OtherEntity, IEnumerable<string>>>? ISpecification<OtherEntity, string>.SelectorMany => null;
    Func<IEnumerable<string>, IEnumerable<string>>? ISpecification<OtherEntity, string>.PostProcessingAction => null;
    IEnumerable<OrderExpressionInfo<string>> ISpecification<OtherEntity, string>.ResultOrderExpressions => [];
    int ISpecification<OtherEntity, string>.ResultSkip => -1;
    int ISpecification<OtherEntity, string>.ResultTake => -1;
    bool ISpecification<OtherEntity, string>.IsGrouped => false;
    IEnumerable<string> ISpecification<OtherEntity, string>.Evaluate(IEnumerable<OtherEntity> entities) => [];
    PagedResult<string> ISpecification<OtherEntity, string>.EvaluatePaged(IEnumerable<OtherEntity> entities, IPagingFilter filter) => throw new NotImplementedException();
    PagedResult<string> ISpecification<OtherEntity, string>.EvaluatePaged(IEnumerable<OtherEntity> entities, IPagingFilter filter, PaginationSettings settings) => throw new NotImplementedException();
}

public static class Program
{
    private static int _failures;

    private static void Check(string name, bool condition, string detail = "")
    {
        if (!condition)
        {
            _failures++;
            Console.WriteLine($"FAIL {name}: {detail}");
        }
        else
        {
            Console.WriteLine($"ok   {name}");
        }
    }

    private static void CheckEqual(string name, string expected, Func<string> actualFn)
    {
        string actual;
        try
        {
            actual = actualFn();
        }
        catch (Exception ex)
        {
            actual = $"THREW {ex.GetType().FullName}: {ex.Message}";
        }

        Check(name, actual == expected, $"got '{actual}', expected '{expected}'");
    }

    private static async Task CheckThrowsAsync<TException>(string name, Func<Task> action) where TException : Exception
    {
        try
        {
            await action();
            Check(name, false, $"did not throw {typeof(TException).Name}");
        }
        catch (TException)
        {
            Check(name, true);
        }
        catch (Exception ex)
        {
            Check(name, false, $"threw {ex.GetType().Name} instead of {typeof(TException).Name}: {ex.Message}");
        }
    }

    public static async Task<int> Main()
    {
        // 1. Assembly metadata
        var coreMeta = typeof(Specification<>).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .ToDictionary(a => a.Key, a => a.Value, StringComparer.Ordinal);
        Check("OpenSpecification IsTrimmable+IsAotCompatible",
            coreMeta.GetValueOrDefault("IsTrimmable") == "True" && coreMeta.GetValueOrDefault("IsAotCompatible") == "True");

        // 2. Describe() across ordinary, projected, explicit-Items, hybrid, and custom count-only specs
        CheckEqual("exact Specification<Item>.Describe()", "Specification<Item>: (empty)", () => new Specification<Item>().Describe());
        CheckEqual("empty subclass Describe() + non-allocating HasItems", "EmptySub: (empty)|False|False", () =>
        {
            var s = new EmptySub();
            var d = s.Describe();
            return $"{d}|{s.HasItems}|{s.TryGetItem("k", out _)}";
        });
        CheckEqual("ordinary subclass Describe()", "SubSpec: Where(1)", () => new SubSpec().Describe());
        CheckEqual("ordinary subclass Describe() via ISpecification<Item>", "SubSpec: Where(1)", () => ((ISpecification<Item>)new SubSpec()).Describe());
        CheckEqual("projected subclass Describe()", "ProjSub: Select, ResultOrderBy(1), ResultSkip(1), ResultTake(2)", () => new ProjSub().Describe());
        CheckEqual("Describe() reads only built-in items", "ReimplItemsSpec: (empty)|False|ReimplItemsSpec: Items(1)", () =>
        {
            var s = new ReimplItemsSpec();
            var empty = s.Describe();
            var hadItems = s.HasItems;
            s.Items["tenant"] = 1;
            return $"{empty}|{hadItems}|{((ISpecification<Item>)s).Describe()}";
        });
        CheckEqual("hybrid Describe()", "HybridSpec: Select, ResultOrderBy(2)", () => new HybridSpec().Describe());
        CheckEqual("custom entity CountOnly Describe()", "CustomSpec<Item>: Where(2), TagWith(1), Items(2)", () =>
            ((ISpecification<Item>)new CustomSpec<Item>
            {
                WhereExpressions = new CountOnly<WhereExpressionInfo<Item>>(2),
                QueryTags = new CountOnly<string>(1),
                Items = new() { ["a"] = 1, ["b"] = 2 },
            }).Describe());
        CheckEqual("custom projected ReadOnlyCountOnly Describe() zero-enum", "CustomSpec<Item, String>: Select, ResultOrderBy(2)", () =>
            ((ISpecification<Item>)new CustomSpec<Item, string>
            {
                Selector = x => x.Name,
                ResultOrderExpressions = new ReadOnlyCountOnly<OrderExpressionInfo<string>>(2),
            }).Describe());
        CheckEqual("custom projected value-type TResult ReadOnlyCountOnly Describe() zero-enum", "CustomSpec<Item, Int32>: Select, ResultOrderBy(3)", () =>
            ((ISpecification<Item>)new CustomSpec<Item, int>
            {
                Selector = x => x.Id,
                ResultOrderExpressions = new ReadOnlyCountOnly<OrderExpressionInfo<int>>(3),
            }).Describe());
        CheckEqual("custom projected deferred IEnumerable Describe() exact count", "CustomSpec<Item, String>: Select, ResultOrderBy(2)", () =>
            ((ISpecification<Item>)new CustomSpec<Item, string>
            {
                Selector = x => x.Name,
                ResultOrderExpressions = new[] { OrderTypeEnum.OrderBy, OrderTypeEnum.ThenBy }
                    .Select(t => OrderExpressionInfo<string>.Create(s => s, t)),
            }).Describe());

        // 3. PostProcessingGuard + BulkSpecificationGuard
        var seed = new[]
        {
            new Item { Id = 1, Name = "alpha", Tag = "aa" },
            new Item { Id = 2, Name = "beta", Tag = "ab" },
            new Item { Id = 3, Name = "gamma", Tag = "ba" },
            new Item { Id = 4, Name = "delta", Tag = "aa" },
        };
        var repo = new InMemoryRepository<Item>(seed);

        var entityPostSpec = new Specification<Item>();
        entityPostSpec.Query.PostProcessingAction(xs => xs);
        await CheckThrowsAsync<NotSupportedException>("PostProcessingGuard CountAsync entity", () => repo.CountAsync(entityPostSpec));

        var projPostSpec = new Specification<Item, string>();
        projPostSpec.Query.Select(x => x.Name).PostProcessingAction(xs => xs);
        await CheckThrowsAsync<NotSupportedException>("PostProcessingGuard CountAsync upcast projection", () => repo.CountAsync((ISpecification<Item>)projPostSpec));

        var hybridPostSpec = new HybridSpec { ProjectedPostAction = xs => xs };
        await CheckThrowsAsync<NotSupportedException>("PostProcessingGuard CountAsync hybrid projection", () => repo.CountAsync((ISpecification<Item>)hybridPostSpec));

        await CheckThrowsAsync<NotSupportedException>("BulkSpecificationGuard DeleteRangeAsync named projection", () => repo.DeleteRangeAsync((ISpecification<Item>)new ProjSub()));
        await CheckThrowsAsync<NotSupportedException>("BulkSpecificationGuard DeleteRangeAsync custom projection", () => repo.DeleteRangeAsync((ISpecification<Item>)new CustomSpec<Item, string> { Selector = x => x.Name }));
        await CheckThrowsAsync<NotSupportedException>("BulkSpecificationGuard DeleteRangeAsync hybrid projection", () => repo.DeleteRangeAsync((ISpecification<Item>)new HybridSpec()));
        Check("BulkSpecificationGuard 0 deletions after rejections", await repo.CountAsync() == 4);

        var crossEntityDelete = new CrossEntityCustomSpec
        {
            WhereExpressions = [new WhereExpressionInfo<Item>(x => x.Id == 4)],
        };
        var deleted = await repo.DeleteRangeAsync(crossEntityDelete);
        Check("BulkSpecificationGuard allows cross-entity spec", deleted == 1 && await repo.CountAsync() == 3);

        // 4. DistinctEvaluator (entity cross-entity, named projection, hybrid projection)
        var duplicateRef = new Item { Id = 10, Name = "dup", Tag = "aa" };
        var crossDistinct = new CrossEntityCustomSpec { IsDistinct = true };
        var distinctEntities = InMemorySpecificationEvaluator.Default.Evaluate([duplicateRef, duplicateRef], crossDistinct).ToList();
        Check("DistinctEvaluator cross-entity entity Distinct", distinctEntities.Count == 1);

        var distinctNamed = InMemorySpecificationEvaluator.Default.Evaluate(seed, new DistinctProjSpec()).ToList();
        Check("DistinctEvaluator named projection Distinct", string.Join(",", distinctNamed) == "aa,ab,ba");

        var distinctHybrid = InMemorySpecificationEvaluator.Default.Evaluate(seed, (ISpecification<Item, string>)new HybridDistinctSpec()).ToList();
        Check("DistinctEvaluator hybrid projection Distinct", distinctHybrid.Count == 3);

        // 5. InMemorySpecificationEvaluator + InMemoryRepository<T> (grouped Count/Any/Paged + convention keys + cancellation)
        var groupedRepo = new InMemoryRepository<Item>(seed);
        var groupedDistinct = new GroupedDistinctSpec();
        var groupedCount = await groupedRepo.CountAsync(groupedDistinct);
        var groupedAny = await groupedRepo.AnyAsync(groupedDistinct);
        var groupedPage = await groupedRepo.PagedListAsync(groupedDistinct, new PagingFilter { Page = 1, PageSize = 10 });
        Check("InMemorySpecificationEvaluator grouped distinct Count/Any/Paged",
            groupedCount == 2 && groupedAny && groupedPage.Pagination.TotalItems == 2 && string.Join(",", groupedPage.Items) == "a,b");

        var counterSpec = new GroupedSelectorCounterSpec();
        var rawGroupCount = await groupedRepo.CountAsync(counterSpec);
        var rawGroupAny = await groupedRepo.AnyAsync(counterSpec);
        Check("InMemorySpecificationEvaluator grouped Count/Any skips selector",
            rawGroupCount == 3 && rawGroupAny && counterSpec.SelectorCalls == 0);

        var upperRepo = new InMemoryRepository<UpperKey>([new UpperKey { ID = 1, Tag = "one" }, new UpperKey { ID = 2, Tag = "two" }]);
        Check("InMemoryRepository case-insensitive ID key", (await upperRepo.GetByIdAsync(2))?.Tag == "two");

        var namedRepo = new InMemoryRepository<NamedKey>([new NamedKey { NamedKeyId = 7, Label = "seven" }]);
        Check("InMemoryRepository TypeNameId key", (await namedRepo.GetByIdAsync(7))?.Label == "seven");

        var canceled = new CancellationToken(true);
        await CheckThrowsAsync<OperationCanceledException>("InMemoryRepository CountAsync observes cancellation", () => groupedRepo.CountAsync(new SubSpec(), canceled));
        await CheckThrowsAsync<OperationCanceledException>("InMemoryRepository PagedListAsync observes cancellation", () => groupedRepo.PagedListAsync(new SubSpec(), new PagingFilter(), canceled));

        // 6. Builder order differs from both the input order and the legacy getter's descending IDs.
        var builtIn = new BuilderOrderSpec();
        var count = await groupedRepo.CountAsync(builtIn);
        var ordered = await groupedRepo.ListAsync(builtIn);
        Check("Named specification uses builder ordering without reading the legacy getter",
            count == 3 && ordered.Select(x => x.Id).SequenceEqual([2, 4, 3]) && builtIn.OrderCalls == 0,
            $"count={count}, ids=[{string.Join(",", ordered.Select(x => x.Id))}], getter calls={builtIn.OrderCalls}");

        var customOrder = new CustomSpec<Item>
        {
            OrderExpressions = [OrderExpressionInfo<Item>.Create(x => x.Id, OrderTypeEnum.OrderByDescending)]
        };
        var customRows = await groupedRepo.ListAsync(customOrder);
        Check("Direct custom specification supplies ordering", customRows.Select(x => x.Id).SequenceEqual([4, 3, 2, 1]));

        Console.WriteLine(_failures == 0 ? "aot-publish: ALL PASS" : $"aot-publish: {_failures} FAILED");
        return _failures == 0 ? 0 : 1;
    }
}
CS
}

write_efcore_include_program() {
  cat > "$1/Program.cs" <<'CS'
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using Microsoft.EntityFrameworkCore.Query;
using OpenSpecification;
using OpenSpecification.EntityFrameworkCore;
using OpenSpecification.Paging;

public sealed class Brand { public int Id { get; set; } }
public sealed class Toy { public int Id { get; set; } public Brand? Brand { get; set; } }
public sealed class Pet { public int Id { get; set; } public Toy? Toy { get; set; } }
public sealed class Owner { public int Id { get; set; } public List<Pet> Pets { get; set; } = []; public Toy? FavoriteToy { get; set; } }

public sealed class OwnerIncludesSpec : Specification<Owner>
{
    public OwnerIncludesSpec()
    {
        Query.Include(x => x.Pets).ThenInclude(p => p.Toy);
        Query.Include(x => x.FavoriteToy).ThenInclude(t => t!.Brand);
    }
}

public sealed class CustomIncludeSpec : ISpecification<Owner>
{
    public Dictionary<string, object> Items { get; } = new();
    public IEnumerable<WhereExpressionInfo<Owner>> WhereExpressions => [];
    public IEnumerable<OrderExpressionInfo<Owner>> OrderExpressions => [];
    public IEnumerable<IncludeExpressionInfo<Owner>> IncludeExpressions { get; init; } = [];
    public IEnumerable<string> IncludeStrings => [];
    public IEnumerable<SearchExpressionInfo<Owner>> SearchCriterias => [];
    public int Take => -1;
    public int Skip => -1;
    public Func<IEnumerable<Owner>, IEnumerable<Owner>>? PostProcessingAction => null;
    public IEnumerable<string> QueryTags => [];
    public bool AsTracking => false;
    public bool AsNoTracking => false;
    public bool AsSplitQuery => false;
    public bool AsNoTrackingWithIdentityResolution => false;
    public bool IgnoreQueryFilters => false;
    public bool IgnoreAutoIncludes => false;
    public IEnumerable<string> IgnoredQueryFilters => [];
    public bool IsDistinct => false;
    public IEnumerable<Owner> Evaluate(IEnumerable<Owner> entities) => entities;
    public bool IsSatisfiedBy(Owner entity) => true;
    public PagedResult<Owner> EvaluatePaged(IEnumerable<Owner> entities, IPagingFilter filter) => throw new NotImplementedException();
    public PagedResult<Owner> EvaluatePaged(IEnumerable<Owner> entities, IPagingFilter filter, PaginationSettings settings) => throw new NotImplementedException();
}

// Minimal AOT-clean IQueryable<T> stub avoiding Queryable.AsQueryable() (which carries IL2026/IL3050).
public sealed class StubQueryProvider : IQueryProvider
{
    public IQueryable CreateQuery(Expression expression) => throw new NotSupportedException();
    public IQueryable<TElement> CreateQuery<TElement>(Expression expression) => new StubQueryable<TElement>(this, expression);
    public object? Execute(Expression expression) => throw new NotSupportedException();
    public TResult Execute<TResult>(Expression expression) => throw new NotSupportedException();
}

public sealed class StubQueryable<T> : IQueryable<T>
{
    public StubQueryable(IQueryProvider provider, Expression? expression = null)
    {
        Provider = provider;
        Expression = expression ?? Expression.Constant(this);
    }

    public Type ElementType => typeof(T);
    public Expression Expression { get; }
    public IQueryProvider Provider { get; }
    public IEnumerator<T> GetEnumerator() => Enumerable.Empty<T>().GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

public static class Program
{
    private static int _failures;

    private static void Check(string name, bool condition, string detail = "")
    {
        if (!condition)
        {
            _failures++;
            Console.WriteLine($"FAIL {name}: {detail}");
        }
        else
        {
            Console.WriteLine($"ok   {name}");
        }
    }

    public static int Main()
    {
        var efMeta = typeof(IncludeEvaluator).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .ToDictionary(a => a.Key, a => a.Value, StringComparer.Ordinal);
        Check("OpenSpecification.EntityFrameworkCore IsTrimmable",
            efMeta.GetValueOrDefault("IsTrimmable") == "True");

        var stub = new StubQueryable<Owner>(new StubQueryProvider());
        var included = IncludeEvaluator.Instance.GetQuery(stub, new OwnerIncludesSpec());
        Check("IncludeEvaluator fluent Include/ThenInclude/ThenIncludeAfterEnumerable", included is IIncludableQueryable<Owner, Brand?>);

        var customIncludeSpec = new CustomIncludeSpec
        {
            IncludeExpressions =
            [
                IncludeExpressionInfo<Owner>.Include(x => x.Pets),
                IncludeExpressionInfo<Owner>.ThenIncludeAfterEnumerable<Pet, Toy?>(p => p.Toy),
                IncludeExpressionInfo<Owner>.ThenInclude<Toy?, Brand?>(t => t!.Brand),
            ],
        };
        var customIncluded = IncludeEvaluator.Instance.GetQuery(stub, customIncludeSpec);
        Check("IncludeEvaluator custom ISpecification typed factories", customIncluded is IIncludableQueryable<Owner, Brand?>);

        var orphanIncludeSpec = new CustomIncludeSpec
        {
            IncludeExpressions =
            [
                IncludeExpressionInfo<Owner>.ThenInclude<Pet, Toy?>(p => p.Toy),
            ],
        };
        var threwInvalidCast = false;
        try
        {
            IncludeEvaluator.Instance.GetQuery(stub, orphanIncludeSpec);
        }
        catch (InvalidCastException ex)
        {
            threwInvalidCast = ex.GetType() == typeof(InvalidCastException)
                && ex.Message.Contains("Specification 'CustomIncludeSpec'", StringComparison.Ordinal);
        }
        Check("IncludeEvaluator orphan ThenInclude throws actionable InvalidCastException", threwInvalidCast);

        Console.WriteLine(_failures == 0 ? "aot-publish: ALL PASS" : $"aot-publish: {_failures} FAILED");
        return _failures == 0 ? 0 : 1;
    }
}
CS
}

write_fullroot_program() {
  cat > "$1/Program.cs" <<'CS'
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using OpenSpecification;
using OpenSpecification.EntityFrameworkCore;

public static class Program
{
    public static int Main()
    {
        var coreMeta = typeof(Specification<>).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .ToDictionary(a => a.Key, a => a.Value, StringComparer.Ordinal);
        var efMeta = typeof(RepositoryBase<>).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .ToDictionary(a => a.Key, a => a.Value, StringComparer.Ordinal);
        if (coreMeta.GetValueOrDefault("IsTrimmable") != "True"
            || coreMeta.GetValueOrDefault("IsAotCompatible") != "True"
            || efMeta.GetValueOrDefault("IsTrimmable") != "True")
        {
            Console.WriteLine("aot-publish: 1 FAILED (missing assembly metadata)");
            return 1;
        }

        Console.WriteLine("aot-publish: ALL PASS");
        return 0;
    }
}
CS
}

write_csproj() {
  local dir=$1 tfm=$2 mode=$3 probe=$4 mode_props refs roots=""
  if [[ $mode == aot ]]; then
    mode_props="    <PublishAot>true</PublishAot>"
  else
    mode_props=$'    <PublishTrimmed>true</PublishTrimmed>\n    <SelfContained>true</SelfContained>'
  fi
  if [[ $probe == core ]]; then
    refs="    <ProjectReference Include=\"$CORE_PROJ\" />"
  else
    refs=$'    <ProjectReference Include="'"$CORE_PROJ"$'" />\n    <ProjectReference Include="'"$EFCORE_PROJ"$'" />'
  fi
  if [[ $probe == fullroot ]]; then
    roots=$'\n    <TrimmerRootAssembly Include="OpenSpecification" />\n    <TrimmerRootAssembly Include="OpenSpecification.EntityFrameworkCore" />'
  fi
  cat > "$dir/AotProbe.csproj" <<XML
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>$tfm</TargetFramework>
    <Nullable>enable</Nullable>
    <TrimmerSingleWarn>false</TrimmerSingleWarn>
$mode_props
  </PropertyGroup>
  <ItemGroup>
$refs$roots
  </ItemGroup>
</Project>
XML
}

classify_il_warnings() {
  local allow_origin_re=$1 raw=$2
  local line body prefix origin
  local trailing_proj_re='^(.*)[[:space:]]\[[^]]*\]$'
  local diag_re='^(.*):[[:space:]]*((Trim|AOT)[[:space:]]+analysis[[:space:]]+)?warning[[:space:]]+IL[0-9]{4}:[[:space:]]*([^:( ]+)'
  local tool_prefix_re='^[[:space:]]*(ILLink|ILC)[[:space:]]*$'
  upstream_count=0
  unexpected=""
  while IFS= read -r line; do
    [[ -n $line ]] || continue
    body=${line#*:}
    if [[ $body =~ $trailing_proj_re ]]; then
      body=${BASH_REMATCH[1]}
    fi
    if [[ $body =~ $diag_re ]]; then
      prefix=${BASH_REMATCH[1]}
      origin=${BASH_REMATCH[4]}
      if [[ $prefix =~ $tool_prefix_re && $origin =~ $allow_origin_re ]]; then
        upstream_count=$((upstream_count + 1))
        continue
      fi
    fi
    unexpected+="${unexpected:+$'\n'}$line"
  done <<< "$raw"
}

run_case() {
  local probe=$1 tfm=$2 mode=$3
  local case_dir="$WORK/${probe}-${tfm}-${mode}"
  local out_dir="$case_dir/published"
  local pub_log="$case_dir/publish.log"
  local run_log="$case_dir/run.log"
  local il_warnings unexpected upstream_count summary
  mkdir -p "$case_dir"
  write_csproj "$case_dir" "$tfm" "$mode" "$probe"
  case "$probe" in
    core) write_core_program "$case_dir" ;;
    efcore-include) write_efcore_include_program "$case_dir" ;;
    fullroot) write_fullroot_program "$case_dir" ;;
  esac

  if ! dotnet publish "$case_dir/AotProbe.csproj" -c Release -r "$RID" -o "$out_dir" \
    --disable-build-servers -p:UseSharedCompilation=false -nologo -tl:off > "$pub_log" 2>&1; then
    echo "FAIL $probe $tfm $mode: dotnet publish failed"
    cat "$pub_log"
    failed=1
    return
  fi

  il_warnings=$(grep -nE 'warning IL[0-9]{4}|(Trim|AOT) analysis warning' "$pub_log" || true)
  summary="0 IL warnings"
  if [[ $probe == fullroot ]]; then
    # Fail-closed origin allowlist: strip trailing [project], require ILLink/ILC tool prefix (no local source path),
    # and allow only recognized upstream EF Core / System dependency origins. Any unknown or library origin fails.
    classify_il_warnings '^(Microsoft\.EntityFrameworkCore|System\.(SharedTypeExtensions|Reflection))\.' "$il_warnings"
    if [[ -n $unexpected ]]; then
      echo "FAIL $probe $tfm $mode: publish emitted OpenSpecification* or unknown-origin IL trim/AOT warnings:"
      echo "$unexpected"
      failed=1
      return
    fi
    if (( upstream_count > 0 )); then
      summary="0 OpenSpecification* IL warnings ($upstream_count upstream dependency IL warnings)"
    fi
  elif [[ $probe == efcore-include && $tfm == net10.0 && -n $il_warnings ]]; then
    # EF Core 10.0.x itself (upstream Microsoft.EntityFrameworkCore.dll, fixed in later EF Core 10.0.x/11) emits
    # internal warnings when referenced by a trimmed/AOT consumer (QueryableMethods..cctor IL2026,
    # UpdateSettersBuilder.BuildSettersExpression IL3050, and in 10.0.0/10.0.1 EntityFrameworkQueryableExtensions.ExecuteUpdateAsync<TSource> IL2037).
    # Allow only those upstream origins; fail on any other.
    classify_il_warnings '^Microsoft\.EntityFrameworkCore\.(Query\.(QueryableMethods\.\.cctor|UpdateSettersBuilder\.BuildSettersExpression)|EntityFrameworkQueryableExtensions\.ExecuteUpdateAsync<TSource>)$' "$il_warnings"
    if [[ -n $unexpected ]]; then
      echo "FAIL $probe $tfm $mode: publish emitted unexpected IL trim/AOT warnings:"
      echo "$unexpected"
      failed=1
      return
    fi
    if (( upstream_count > 0 )); then
      summary="0 OpenSpecification* IL warnings ($upstream_count upstream EF Core 10 IL warnings)"
    fi
  elif [[ -n $il_warnings ]]; then
    echo "FAIL $probe $tfm $mode: publish emitted IL trim/AOT warnings:"
    echo "$il_warnings"
    failed=1
    return
  fi

  if ! "$out_dir/AotProbe" > "$run_log" 2>&1; then
    echo "FAIL $probe $tfm $mode: published binary exited nonzero:"
    cat "$run_log"
    failed=1
    return
  fi

  if ! grep -qx 'aot-publish: ALL PASS' "$run_log"; then
    echo "FAIL $probe $tfm $mode: published binary did not report 'aot-publish: ALL PASS':"
    cat "$run_log"
    failed=1
    return
  fi

  echo "ok $probe $tfm $mode ($RID): $summary, all runtime checks passed"
}

failed=0
for probe in core efcore-include fullroot; do
  for tfm in "${TFMS[@]}"; do
    for mode in "${MODES[@]}"; do
      run_case "$probe" "$tfm" "$mode"
    done
  done
done

exit $failed
