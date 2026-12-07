using System.Numerics;

namespace Tessa.Elasticity;

// In-place 3D discrete Fourier transform of an n × n × n complex array (n a power of two),
// index (i·n + j)·n + k. Forward: X(q) = Σ x(p) e^{−2πi q·p/n}; Inverse includes 1/n³.
// Radix-2 Cooley–Tukey along each axis, lines in parallel.
public sealed class Fft3
{
    private readonly int _n;
    private readonly int[] _reversed;
    private readonly Complex[] _twiddles; // e^{−2πi k/n}, k < n/2

    public Fft3(int n)
    {
        if (n < 2 || (n & (n - 1)) != 0) throw new ArgumentException("The grid size must be a power of two ≥ 2.", nameof(n));
        _n = n;
        int bits = System.Numerics.BitOperations.Log2((uint)n);
        _reversed = new int[n];
        for (int i = 0; i < n; i++)
        {
            int r = 0;
            for (int b = 0; b < bits; b++) r |= ((i >> b) & 1) << (bits - 1 - b);
            _reversed[i] = r;
        }
        _twiddles = new Complex[n / 2];
        for (int k = 0; k < n / 2; k++)
            _twiddles[k] = Complex.FromPolarCoordinates(1, -2 * Math.PI * k / n);
    }

    public int Size => _n;

    public void Forward(Complex[] data) => Transform(data, inverse: false);

    public void Inverse(Complex[] data)
    {
        Transform(data, inverse: true);
        double scale = 1.0 / ((long)_n * _n * _n);
        Parallel.For(0, _n, i =>
        {
            var span = data.AsSpan(i * _n * _n, _n * _n);
            for (int k = 0; k < span.Length; k++) span[k] *= scale;
        });
    }

    private void Transform(Complex[] data, bool inverse)
    {
        int n = _n;
        if (data.Length != n * n * n) throw new ArgumentException("Wrong array length.", nameof(data));
        // Axis strides: k (1), j (n), i (n²). Each line is gathered, transformed and scattered.
        foreach (int stride in new[] { 1, n, n * n })
        {
            Parallel.For(0, n * n, () => new Complex[n], (line, _, buffer) =>
            {
                int start = stride switch
                {
                    1 => line * n,
                    _ when stride == n => line / n * n * n + line % n,
                    _ => line,
                };
                for (int t = 0; t < n; t++) buffer[t] = data[start + t * stride];
                Line(buffer, inverse);
                for (int t = 0; t < n; t++) data[start + t * stride] = buffer[t];
                return buffer;
            }, _ => { });
        }
    }

    // In-place 1D transform of one line (unscaled).
    internal void Line(Complex[] a, bool inverse)
    {
        int n = _n;
        for (int i = 0; i < n; i++)
        {
            int r = _reversed[i];
            if (r > i) (a[i], a[r]) = (a[r], a[i]);
        }
        for (int size = 2; size <= n; size <<= 1)
        {
            int half = size >> 1, step = n / size;
            for (int start = 0; start < n; start += size)
            {
                for (int k = 0; k < half; k++)
                {
                    var w = _twiddles[k * step];
                    if (inverse) w = Complex.Conjugate(w);
                    var u = a[start + k];
                    var v = a[start + k + half] * w;
                    a[start + k] = u + v;
                    a[start + k + half] = u - v;
                }
            }
        }
    }
}
