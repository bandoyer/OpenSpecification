// Compile-failure check for #184: IncludeEvaluator.Instance is a read-only static property (no longer a mutable field).
// ACCEPT-CODES: CS0200
using OpenSpecification.EntityFrameworkCore;

namespace CoreApiPolishReadOnlyChecks;

public static class ReadOnlyIncludeEvaluatorInstanceChecks
{
    public static void TryAssignIncludeEvaluatorInstance()
    {
        IncludeEvaluator.Instance = null!; // READONLY_INCLUDEEVALUATOR_INSTANCE
    }
}
