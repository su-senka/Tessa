namespace Tessa.Solver;

// Mutable working state used only during simulated annealing; converted to
// immutable Lamella records once solving is complete (save_lamellae equivalent).
public sealed class AnnealingStateLamella
{
    public double Center { get; }
    public double Width { get; }

    public AnnealingStateLamella(double center, double width)
    {
        Center = center;
        Width = width;
    }
}
