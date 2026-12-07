// ACCEPT-CODES: CS0144, CS1061, CS1729, CS0029, CS0266, CS1662, CS0305
using System.Linq.Expressions;
using OpenSpecification;

namespace VerifyCompileFail;

static class LegacyOrderChecks
{
    public static void PublicConstructor()
    {
        Expression<Func<Store, object?>> expr = x => x.Id;
        _ = new OrderExpressionInfo<Store>(expr, OrderTypeEnum.OrderBy); // LEGACY_ORDER_CTOR
    }

    public static void KeySelectorFunc(ISpecification<Store> spec)
    {
        foreach (var order in spec.OrderExpressions)
        {
            Func<Store, object?> compiled = order.KeySelectorFunc; // LEGACY_KEY_SELECTOR_FUNC
            _ = compiled;
        }
    }

    public static void KeySelectorAsObjectExpression(ISpecification<Store> spec)
    {
        foreach (var order in spec.OrderExpressions)
        {
            Expression<Func<Store, object?>> keySelector = order.KeySelector; // LEGACY_OBJECT_KEY_SELECTOR
            _ = keySelector;
        }
    }

    public static void ExplicitSingleTypeArgument(Specification<Store> spec)
    {
        spec.Query.OrderBy<Store>(x => x.Id); // LEGACY_EXPLICIT_TYPE_ARGUMENT
    }
}
