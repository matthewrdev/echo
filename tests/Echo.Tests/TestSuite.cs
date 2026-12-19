namespace Echo.Tests;

internal sealed class TestSuite
{
    private int passed;
    private int failed;
    private int skipped;
    private int skippedGroups;

    public void SkipGroup(string reason)
    {
        skippedGroups++;
        Console.WriteLine("SKIP " + reason);
    }

    public void Run(string name, Action action)
    {
        try
        {
            action();
            passed++;
            Console.WriteLine("PASS " + name);
        }
        catch (TestSkippedException skip)
        {
            skipped++;
            Console.WriteLine($"SKIP {name}: {skip.Message}");
        }
        catch (Exception e)
        {
            failed++;
            Console.Error.WriteLine("FAIL " + name + "\n" + e);
        }
    }

    public int Finish()
    {
        Console.WriteLine($"{passed} passed, {failed} failed, {skipped} skipped, {skippedGroups} groups skipped");
        return failed == 0 ? 0 : 1;
    }
}
