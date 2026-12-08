namespace Tests.Exceptions;

public class DuplicateGroupByExceptionTests
{
    private const string DEFAULT_MESSAGE = "Duplicate use of GroupBy(). Call GroupBy() only once in the same specification, and use a composite key, such as GroupBy(x => new { x.A, x.B }), to group by several values.";

    [Fact]
    public void ThrowWithDefaultConstructor()
    {
        var ex = new DuplicateGroupByException();

        ex.Message.Should().Be(DEFAULT_MESSAGE);
        ex.InnerException.Should().BeNull();
    }

    [Fact]
    public void ThrowWithInnerException()
    {
        var inner = new Exception("test");
        var ex = new DuplicateGroupByException(inner);

        ex.Message.Should().Be(DEFAULT_MESSAGE);
        ex.InnerException.Should().BeSameAs(inner);
    }

    [Fact]
    public void ThrowWithMessage()
    {
        var ex = new DuplicateGroupByException("custom");

        ex.Message.Should().Be("custom");
        ex.InnerException.Should().BeNull();
    }

    [Fact]
    public void ThrowWithMessageAndInnerException()
    {
        var inner = new Exception("test");
        var ex = new DuplicateGroupByException("custom", inner);

        ex.Message.Should().Be("custom");
        ex.InnerException.Should().BeSameAs(inner);
    }
}
