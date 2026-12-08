namespace OpenSpecification;

/// <summary>
/// Exception thrown when <c>Take()</c> is used more than once in the same specification.
/// Messages thrown by the library name the offending specification type and how to fix it.
/// </summary>
public class DuplicateTakeException : Exception
{
    internal const string FIX = "Call Take() only once in the same specification.";
    private const string MESSAGE = "Duplicate use of Take(). " + FIX;

    /// <summary>
    /// Initializes a new instance of the <see cref="DuplicateTakeException"/> class with a default message that says how to fix the specification.
    /// </summary>
    public DuplicateTakeException()
        : base(MESSAGE)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="DuplicateTakeException"/> class with a specified message.
    /// </summary>
    /// <param name="message">The message that describes the error.</param>
    public DuplicateTakeException(string message)
        : base(message)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="DuplicateTakeException"/> class with a specified message and inner exception.
    /// </summary>
    /// <param name="message">The message that describes the error.</param>
    /// <param name="innerException">The exception that is the cause of the current exception.</param>
    public DuplicateTakeException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="DuplicateTakeException"/> class with the default message and a specified inner exception.
    /// </summary>
    /// <param name="innerException">The exception that is the cause of the current exception.</param>
    public DuplicateTakeException(Exception innerException)
        : base(MESSAGE, innerException)
    {
    }
}
