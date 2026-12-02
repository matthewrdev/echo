namespace Echo.Texturing.Charts;

internal record struct TextureChartTriangle(int A, int B, int C)
{
    public int this[int corner]
    {
        get => corner switch
        {
            0 => A,
            1 => B,
            2 => C,
            _ => throw new ArgumentOutOfRangeException(nameof(corner))
        };
        set
        {
            switch (corner)
            {
                case 0:
                    A = value;
                    break;
                case 1:
                    B = value;
                    break;
                case 2:
                    C = value;
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(corner));
            }
        }
    }
}
