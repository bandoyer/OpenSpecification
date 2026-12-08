namespace OpenSpecification;

/// <summary>
/// Exception thrown when <c>GroupBy()</c> is used more than once in the same specification.
/// Messages thrown by the library name the offending specification type and how to fix it.
/// </summary>
public class DuplicateGroupByException : Exception
{
    internal const string FIX = "Call GroupBy() only once in the same specification, and use a composite key, such as GroupBy(x => new { x.A, x.B }), to group by several values.";
    private const string MESSAGE = "Duplicate use of GroupBy(). " + FIX;

    /// <summary>
    /// Initializes a new instance of the <see cref="DuplicateGroupByException"/> class with a default message that says how to fix the specification.
    /// </summary>
    public DuplicateGroupByException()
        : base(MESSAGE)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="DuplicateGroupByException"/> class with a specified message.
    /// </summary>
    /// <param name="message">The message that describes the error.</param>
    public DuplicateGroupByException(string message)
        : base(message)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="DuplicateGroupByException"/> class with a specified message and inner exception.
    /// </summary>
    /// <param name="message">The message that describes the error.</param>
    /// <param name="innerException">The exception that is the cause of the current exception.</param>
    public DuplicateGroupByException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="DuplicateGroupByException"/> class with the default message and a specified inner exception.
    /// </summary>
    /// <param name="innerException">The exception that is the cause of the current exception.</param>
    public DuplicateGroupByException(Exception innerException)
        : base(MESSAGE, innerException)
    {
    }
}
