// ACCEPT-CODES: CS0144, CS0305
using System.Linq.Expressions;
using OpenSpecification;

namespace VerifyCompileFail;

static class LegacyIncludeChecks
{
    public static void NonGenericType(ISpecification<Store> spec)
    {
        IEnumerable<IncludeExpressionInfo> includes = spec.IncludeExpressions; // LEGACY_NONGENERIC_TYPE
        _ = includes;
    }

    public static void UntypedIncludeConstructor()
    {
        Expression<Func<Store, Company>> expr = x => x.Company;
        _ = new IncludeExpressionInfo(expr); // LEGACY_INCLUDE_CTOR
    }

    public static void UntypedThenIncludeConstructor()
    {
        Expression<Func<Company, Country>> expr = x => x.Country;
        _ = new IncludeExpressionInfo(expr, typeof(Company)); // LEGACY_THENINCLUDE_CTOR
    }

    public static void DirectAbstractGenericConstructor()
    {
        Expression<Func<Store, Company>> expr = x => x.Company;
        _ = new IncludeExpressionInfo<Store>(expr); // LEGACY_GENERIC_CTOR
    }
}
