namespace Echo.Tests;

internal sealed record TestRegistration(Action<TestSuite> Run, string[] Groups);
