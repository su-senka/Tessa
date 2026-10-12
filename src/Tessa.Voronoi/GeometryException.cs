namespace Tessa.Voronoi;

public sealed class GeometryException : Exception
{
    // Status code returned by the native library, or 0 when the error is managed-side.
    public int Status { get; }

    public GeometryException(string message, int status = 0) : base(message)
    {
        Status = status;
    }

    public GeometryException(string message, Exception inner) : base(message, inner) { }
}
