namespace OpenSpecification;

/// <summary>
/// Exception thrown when an in-memory SQL <c>LIKE</c> search pattern is invalid.
/// </summary>
public class InvalidSearchPatternException : Exception
{
    private const string MESSAGE = "Invalid search pattern: ";

    /// <summary>
    /// Initializes a new instance of the <see cref="InvalidSearchPatternException"/> class with the invalid search pattern.
    /// </summary>
    /// <param name="searchPattern">The invalid search pattern.</param>
    public InvalidSearchPatternException(string searchPattern)
        : base($"{MESSAGE}{searchPattern}")
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="InvalidSearchPatternException"/> class with the invalid search pattern and inner exception.
    /// </summary>
    /// <param name="searchPattern">The invalid search pattern.</param>
    /// <param name="innerException">The exception that is the cause of the current exception.</param>
    public InvalidSearchPatternException(string searchPattern, Exception innerException)
        : base($"{MESSAGE}{searchPattern}", innerException)
    {
    }
}
