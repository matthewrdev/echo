namespace Echo.SceneSemantics;

public static class SceneObjectClassification
{
    public static SceneObjectMask Decode(int width, int height, ReadOnlySpan<float> logits)
    {
        var cells = checked(width * height);
        var valid = width > 0 && height > 0;
        if (!valid || logits.Length != checked(cells * 150))
        {
            throw new ArgumentException("Invalid ADE20K output dimensions.", nameof(logits));
        }

        // ADE20K zero-based indices from huggingface/label-files/ade20k-id2label.json.
        // Require 60% posterior support across the road vehicle classes or for person.
        var labels = new byte[cells];
        for (var cell = 0; cell < cells; cell++)
        {
            var maximum = float.NegativeInfinity;
            for (var label = 0; label < 150; label++)
            {
                maximum = Math.Max(maximum, logits[label * cells + cell]);
            }

            double total = 0;
            double person = 0;
            double vehicle = 0;
            for (var label = 0; label < 150; label++)
            {
                var weight = Math.Exp(logits[label * cells + cell] - maximum);
                total += weight;
                if (label == 12)
                {
                    person = weight;
                }
                else if (label is 20 or 80 or 83 or 102 or 127)
                {
                    vehicle += weight;
                }
            }

            if (double.IsFinite(total) && total > 0)
            {
                labels[cell] = person >= 0.6 * total ? (byte)1 : vehicle >= 0.6 * total ? (byte)2 : (byte)0;
            }
        }

        return new SceneObjectMask(width, height, labels);
    }
}
