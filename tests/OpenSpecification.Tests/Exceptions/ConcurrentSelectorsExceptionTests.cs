namespace Tests.Exceptions;

public class ConcurrentSelectorsExceptionTests
{
    private const string DEFAULT_MESSAGE = "The specification defines more than one selector transform. Keep only one of Select(), SelectMany(), or GroupBy(...).Select(...) in the specification.";

    [Fact]
    public void ThrowWithDefaultConstructor()
    {
        var ex = new ConcurrentSelectorsException();

        ex.Message.Should().Be(DEFAULT_MESSAGE);
        ex.InnerException.Should().BeNull();
    }

    [Fact]
    public void ThrowWithInnerException()
    {
        var inner = new Exception("test");
        var ex = new ConcurrentSelectorsException(inner);

        ex.Message.Should().Be(DEFAULT_MESSAGE);
        ex.InnerException.Should().BeSameAs(inner);
    }

    [Fact]
    public void ThrowWithMessage()
    {
        var ex = new ConcurrentSelectorsException("custom");

        ex.Message.Should().Be("custom");
        ex.InnerException.Should().BeNull();
    }

    [Fact]
    public void ThrowWithMessageAndInnerException()
    {
        var inner = new Exception("test");
        var ex = new ConcurrentSelectorsException("custom", inner);

        ex.Message.Should().Be("custom");
        ex.InnerException.Should().BeSameAs(inner);
    }
}
