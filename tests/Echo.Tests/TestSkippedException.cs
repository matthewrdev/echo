namespace Echo.Tests;

internal sealed class TestSkippedException : Exception
{
    public TestSkippedException(string reason) : base(reason)
    {
    }
}
