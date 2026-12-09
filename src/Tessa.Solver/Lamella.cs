namespace Tessa.Solver;

// A lamella: the slab |n · (x − g) − Center| ≤ Width of its grain (n the grain's twinning
// normal, g its generator). Volume is the twinned volume as the solver measures it.
//
// Termination (LamellaOptions.TerminationShare): a lamella that ends inside its grain keeps
// only the part of the slab with Direction · (x − g) ≤ Offset, Direction a unit vector in the
// lamella's plane; its Volume is then the exact volume of that piece.
public sealed record Lamella(double Center, double Width, double Volume)
{
    public LamellaTermination? Termination { get; init; }
}

public sealed record LamellaTermination(IReadOnlyList<double> Direction, double Offset);
