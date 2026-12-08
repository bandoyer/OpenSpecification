namespace Tests.Exceptions;

public class SelectorNotFoundExceptionTests
{
    private const string DEFAULT_MESSAGE = "The specification must have a selector transform defined. Use Select(), SelectMany(), or GroupBy(...).Select(...) in the specification to define the projection.";

    [Fact]
    public void ThrowWithDefaultConstructor()
    {
        var ex = new SelectorNotFoundException();

        ex.Message.Should().Be(DEFAULT_MESSAGE);
        ex.InnerException.Should().BeNull();
    }

    [Fact]
    public void ThrowWithInnerException()
    {
        var inner = new Exception("test");
        var ex = new SelectorNotFoundException(inner);

        ex.Message.Should().Be(DEFAULT_MESSAGE);
        ex.InnerException.Should().BeSameAs(inner);
    }

    [Fact]
    public void ThrowWithMessage()
    {
        var ex = new SelectorNotFoundException("custom");

        ex.Message.Should().Be("custom");
        ex.InnerException.Should().BeNull();
    }

    [Fact]
    public void ThrowWithMessageAndInnerException()
    {
        var inner = new Exception("test");
        var ex = new SelectorNotFoundException("custom", inner);

        ex.Message.Should().Be("custom");
        ex.InnerException.Should().BeSameAs(inner);
    }
}
