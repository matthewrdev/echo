namespace Echo.Texturing.Charts;

internal readonly record struct TextureChartLink(TextureEdge Edge, int FirstFace, int FirstCorner, int SecondFace, int SecondCorner);
