namespace Tests.Exceptions;

public class DuplicateSkipExceptionTests
{
    private const string DEFAULT_MESSAGE = "Duplicate use of Skip(). Call Skip() only once in the same specification.";

    [Fact]
    public void ThrowWithDefaultConstructor()
    {
        var ex = new DuplicateSkipException();

        ex.Message.Should().Be(DEFAULT_MESSAGE);
        ex.InnerException.Should().BeNull();
    }

    [Fact]
    public void ThrowWithInnerException()
    {
        var inner = new Exception("test");
        var ex = new DuplicateSkipException(inner);

        ex.Message.Should().Be(DEFAULT_MESSAGE);
        ex.InnerException.Should().BeSameAs(inner);
    }

    [Fact]
    public void ThrowWithMessage()
    {
        var ex = new DuplicateSkipException("custom");

        ex.Message.Should().Be("custom");
        ex.InnerException.Should().BeNull();
    }

    [Fact]
    public void ThrowWithMessageAndInnerException()
    {
        var inner = new Exception("test");
        var ex = new DuplicateSkipException("custom", inner);

        ex.Message.Should().Be("custom");
        ex.InnerException.Should().BeSameAs(inner);
    }
}
