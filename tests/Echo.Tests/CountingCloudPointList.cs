using System.Collections.ObjectModel;
using Echo.Models;

namespace Echo.Tests;

internal sealed class CountingCloudPointList : Collection<CloudPoint>
{
    public int Clears
    {
        get; private set;
    }

    protected override void ClearItems()
    {
        Clears++;
        base.ClearItems();
    }
}
