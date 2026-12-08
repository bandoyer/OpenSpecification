namespace OpenSpecification;

/// <summary>
/// Exception thrown when the specification contains more than one order chain.
/// Messages thrown by the library name the offending specification type and how to fix it.
/// </summary>
public class DuplicateOrderChainException : Exception
{
    internal const string FIX = "Start the ordering with a single OrderBy() or OrderByDescending() and continue it with ThenBy() or ThenByDescending().";
    private const string MESSAGE = "The specification contains more than one order chain. " + FIX;

    /// <summary>
    /// Initializes a new instance of the <see cref="DuplicateOrderChainException"/> class with a default message that says how to fix the specification.
    /// </summary>
    public DuplicateOrderChainException()
        : base(MESSAGE)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="DuplicateOrderChainException"/> class with a specified message.
    /// </summary>
    /// <param name="message">The message that describes the error.</param>
    public DuplicateOrderChainException(string message)
        : base(message)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="DuplicateOrderChainException"/> class with a specified message and inner exception.
    /// </summary>
    /// <param name="message">The message that describes the error.</param>
    /// <param name="innerException">The exception that is the cause of the current exception.</param>
    public DuplicateOrderChainException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="DuplicateOrderChainException"/> class with the default message and a specified inner exception.
    /// </summary>
    /// <param name="innerException">The exception that is the cause of the current exception.</param>
    public DuplicateOrderChainException(Exception innerException)
        : base(MESSAGE, innerException)
    {
    }
}
