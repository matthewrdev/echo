namespace Echo.Models;

// Publication policy only; reconstruction settings and checkpoint identities
// are independent of how often the user chooses to see results.
public enum RunOutputMode
{
    Full,
    Stages,
    Final
}
