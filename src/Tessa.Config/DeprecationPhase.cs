namespace Tessa.Config;

// Maps Python's Literal["N", "N+1", "N+2"] to valid C# identifiers.
// NPlusOne == "N+1", NPlusTwo == "N+2".
public enum DeprecationPhase
{
    N,
    NPlusOne,
    NPlusTwo
}
