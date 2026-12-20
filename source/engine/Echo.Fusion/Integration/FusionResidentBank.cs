namespace Echo.Fusion;

internal readonly record struct FusionResidentBank(int Slot, int FirstView, int ViewCount, int SampleCount)
{
    public int MetadataSlot => Slot - 1;
}
