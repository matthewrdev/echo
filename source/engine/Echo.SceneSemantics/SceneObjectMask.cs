namespace Echo.SceneSemantics;

/// <summary>Row-major ADE20K mask. Zero is background, one is a person, two is a vehicle.</summary>
public sealed record SceneObjectMask(int Width, int Height, byte[] Labels);
