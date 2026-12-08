namespace Tests.Exceptions;

public class DuplicateTakeExceptionTests
{
    private const string DEFAULT_MESSAGE = "Duplicate use of Take(). Call Take() only once in the same specification.";

    [Fact]
    public void ThrowWithDefaultConstructor()
    {
        var ex = new DuplicateTakeException();

        ex.Message.Should().Be(DEFAULT_MESSAGE);
        ex.InnerException.Should().BeNull();
    }

    [Fact]
    public void ThrowWithInnerException()
    {
        var inner = new Exception("test");
        var ex = new DuplicateTakeException(inner);

        ex.Message.Should().Be(DEFAULT_MESSAGE);
        ex.InnerException.Should().BeSameAs(inner);
    }

    [Fact]
    public void ThrowWithMessage()
    {
        var ex = new DuplicateTakeException("custom");

        ex.Message.Should().Be("custom");
        ex.InnerException.Should().BeNull();
    }

    [Fact]
    public void ThrowWithMessageAndInnerException()
    {
        var inner = new Exception("test");
        var ex = new DuplicateTakeException("custom", inner);

        ex.Message.Should().Be("custom");
        ex.InnerException.Should().BeSameAs(inner);
    }
}
