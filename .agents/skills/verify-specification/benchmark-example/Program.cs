// Shared executable benchmark comparison example for `verify benchmark compare`.
// Compares MergeBase.AsNoTrackingEvaluator against the branch's OpenSpecification.EntityFrameworkCore.AsNoTrackingEvaluator.
// Both SKILL.md and tests/benchmark.sh reference this folder so documentation and real dotnet verification share one source.
using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Columns;
using BenchmarkDotNet.Configs;
using BenchmarkDotNet.Running;
using OpenSpecification;

// Always include RatioSD so low-variance runs do not omit the column `verify benchmark compare` asserts on.
var config = DefaultConfig.Instance.AddColumn(BaselineRatioColumn.RatioStdDev);
BenchmarkSwitcher.FromAssembly(typeof(Workloads).Assembly).Run(args, config);

public sealed class Item
{
    public int Id { get; set; }
}

[MemoryDiagnoser]
[SimpleJob(launchCount: 1, warmupCount: 1, iterationCount: 3)]
[GroupBenchmarksBy(BenchmarkLogicalGroupRule.ByCategory)]
public class Workloads
{
    private readonly IQueryable<Item> _source = new[] { new Item { Id = 1 } }.AsQueryable();

    [Benchmark(Baseline = true), BenchmarkCategory("NoTracking")]
    public object MergeBase_NoTracking()
    {
        var spec = new Specification<Item>();
        spec.Query.AsNoTracking();
        return MergeBase.AsNoTrackingEvaluator.Instance.GetQuery(_source, spec);
    }

    [Benchmark, BenchmarkCategory("NoTracking")]
    public object Branch_NoTracking()
    {
        var spec = new Specification<Item>();
        spec.Query.AsNoTracking();
        return OpenSpecification.EntityFrameworkCore.AsNoTrackingEvaluator.Instance.GetQuery(_source, spec);
    }
}
