using Echo.Models;

namespace Echo.Pipeline.Exporting;

public static class ModelLodBudgets
{
    public static void Validate(IReadOnlyList<int> triangleBudgets)
    {
        if (triangleBudgets.Count is < 1 or > 8)
        {
            throw new EchoException("Specify one to eight output triangle budgets, from coarsest to finest.", 2);
        }

        var previous = 0;
        foreach (var budget in triangleBudgets)
        {
            if (budget < 4 || budget <= previous)
            {
                throw new EchoException("Output triangle budgets must be at least 4 and strictly increase from coarsest to finest.", 2);
            }

            previous = budget;
        }
    }
}
