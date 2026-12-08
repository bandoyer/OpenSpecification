namespace Tests.Exceptions;

public class DuplicateOrderChainExceptionTests
{
    private const string DEFAULT_MESSAGE = "The specification contains more than one order chain. Start the ordering with a single OrderBy() or OrderByDescending() and continue it with ThenBy() or ThenByDescending().";

    [Fact]
    public void ThrowWithDefaultConstructor()
    {
        var ex = new DuplicateOrderChainException();

        ex.Message.Should().Be(DEFAULT_MESSAGE);
        ex.InnerException.Should().BeNull();
    }

    [Fact]
    public void ThrowWithInnerException()
    {
        var inner = new Exception("test");
        var ex = new DuplicateOrderChainException(inner);

        ex.Message.Should().Be(DEFAULT_MESSAGE);
        ex.InnerException.Should().BeSameAs(inner);
    }

    [Fact]
    public void ThrowWithMessage()
    {
        var ex = new DuplicateOrderChainException("custom");

        ex.Message.Should().Be("custom");
        ex.InnerException.Should().BeNull();
    }

    [Fact]
    public void ThrowWithMessageAndInnerException()
    {
        var inner = new Exception("test");
        var ex = new DuplicateOrderChainException("custom", inner);

        ex.Message.Should().Be("custom");
        ex.InnerException.Should().BeSameAs(inner);
    }
}
