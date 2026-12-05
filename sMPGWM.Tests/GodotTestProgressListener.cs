using NUnit.Framework.Interfaces;

namespace sMPGWM.Tests;

internal sealed class GodotTestProgressListener(string path) : ITestListener
{
    public void TestStarted(ITest test)
    {
        if (!test.IsSuite) File.WriteAllText(path, $"{DateTime.UtcNow:O} {test.FullName}");
    }

    public void TestFinished(ITestResult result) { }
    public void TestOutput(TestOutput output) { }
    public void SendMessage(TestMessage message) { }
}
