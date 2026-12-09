namespace Echo.Meshing.Visibility;

/// <summary>Mean semantic evidence of the dense-cloud points around a position.</summary>
public readonly record struct CloudSemanticEvidence(long Points, double Vegetation, double Rock, bool MultipleViews)
{
    public bool IsVegetation
    {
        get
        {
            var supported = Points >= 4 && MultipleViews;
            var mostlyVegetation = Vegetation >= .6;
            var littleRock = Rock <= .25;
            return supported && mostlyVegetation && littleRock;
        }
    }
}
