namespace Echo.Models;

public static class LodTriangleBudgets
{
    public static int[] Resolve(int depth, int faceLimit, IReadOnlyList<int>? configured = null)
    {
        if (depth is < 1 or > 4 || faceLimit < 1)
        {
            throw new EchoException("LOD requires depth 1–4 and a positive working mesh budget.", 2);
        }

        if (configured?.Count > 5)
        {
            throw new EchoException("LOD supports at most five level budgets.", 2);
        }

        var budgets = new int[depth + 1];
        for (var level = 0; level <= depth; level++)
        {
            var previous = level == 0 ? 1 : budgets[level - 1];
            budgets[level] = configured != null && level < configured.Count ? configured[level]
                : Math.Max(previous, faceLimit / (1 << (2 * (depth - level))));
            if (budgets[level] < previous || budgets[level] > faceLimit)
            {
                throw new EchoException($"LOD level {level} triangle budget must be between {previous:N0} and the working mesh budget of {faceLimit:N0}.", 2);
            }
        }

        return budgets;
    }
}
