namespace Echo.SceneSemantics;

/// <summary>Running semantic totals for one grid cell while the cloud streams past.</summary>
public struct CloudSemanticCell
{
    public CloudSemanticCell()
    {
        FirstView = -1;
    }

    public int Count
    {
        get; private set;
    }

    public double Vegetation
    {
        get; private set;
    }

    public double Rock
    {
        get; private set;
    }

    public int FirstView
    {
        get; private set;
    }

    /// <summary>True once points from two different photographs have landed in the cell.</summary>
    public bool MultipleViews
    {
        get; private set;
    }

    public void Add(double vegetation, double rock, int view)
    {
        Count++;
        Vegetation += vegetation;
        Rock += rock;
        AddView(view);
    }

    public void Merge(CloudSemanticCell other)
    {
        if (other.Count == 0)
        {
            return;
        }

        Count += other.Count;
        Vegetation += other.Vegetation;
        Rock += other.Rock;
        AddView(other.FirstView);
        MultipleViews |= other.MultipleViews;
    }

    private void AddView(int view)
    {
        if (FirstView < 0)
        {
            FirstView = view;
            return;
        }

        MultipleViews |= FirstView != view;
    }
}
