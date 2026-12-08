namespace OpenSpecification;

/// <summary>
/// Exception thrown when <c>Skip()</c> is used more than once in the same specification.
/// Messages thrown by the library name the offending specification type and how to fix it.
/// </summary>
public class DuplicateSkipException : Exception
{
    internal const string FIX = "Call Skip() only once in the same specification.";
    private const string MESSAGE = "Duplicate use of Skip(). " + FIX;

    /// <summary>
    /// Initializes a new instance of the <see cref="DuplicateSkipException"/> class with a default message that says how to fix the specification.
    /// </summary>
    public DuplicateSkipException()
        : base(MESSAGE)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="DuplicateSkipException"/> class with a specified message.
    /// </summary>
    /// <param name="message">The message that describes the error.</param>
    public DuplicateSkipException(string message)
        : base(message)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="DuplicateSkipException"/> class with a specified message and inner exception.
    /// </summary>
    /// <param name="message">The message that describes the error.</param>
    /// <param name="innerException">The exception that is the cause of the current exception.</param>
    public DuplicateSkipException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="DuplicateSkipException"/> class with the default message and a specified inner exception.
    /// </summary>
    /// <param name="innerException">The exception that is the cause of the current exception.</param>
    public DuplicateSkipException(Exception innerException)
        : base(MESSAGE, innerException)
    {
    }
}
