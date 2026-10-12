# Twinning Normal Sign Flip (Cells 3 and 5)

## Observation

When comparing `n_css` (twinning normal in the sample frame) between the C# pipeline and the
legacy Python snapshot (`Lamella-2.2_`) using seed 42 on `examples/tiny`, cells 3 and 5 produce
sign-flipped normals:

```
cell 3:  C# [x,  y,  z]  vs  Python [-x, -y, -z]
cell 5:  C# [x,  y,  z]  vs  Python [-x, -y, -z]
```

All other cells agree exactly.

## Root Cause

The twin-equation solver computes the twinning plane normal `n1_a` (austenite frame) from the
eigendecomposition of the matrix `C = Uᵢ⁻ᵀ Uⱼᵀ Uⱼ Uᵢ⁻¹`:

```
n1_a = (√λ₂ − √λ₀) / √(λ₂ − λ₀) × (−√(1−λ₀)·UᵢᵀV[:,0] + k·√(λ₂−1)·UᵢᵀV[:,2])
```

`V[:,0]` and `V[:,2]` are real eigenvectors of `C` for eigenvalues `λ₀ < 1` and `λ₂ > 1`
respectively. Eigenvectors are only defined **up to sign** — both `v` and `−v` satisfy the
eigenvalue equation. Different linear algebra libraries make independent, implementation-defined
sign choices:

- Python uses **NumPy** (`numpy.linalg.eigh` / `eig`).
- C# uses **MathNet Numerics** (`Matrix.Evd()`).

For most cells both libraries happen to agree. For cells 3 and 5 they disagree on the sign of
`V[:,0]` or `V[:,2]`, causing `n1_a` to come out with opposite sign before any normalization.

### Why `FlipVector` does not fix it

After computing `n1_a` both implementations apply the same sign-normalization rule
(`flipvector` in Python, `FlipVector` in C#):

> Flip the vector if **all** non-zero components are negative.

For cells 3 and 5, the raw `n1_a` has **mixed signs** (some components positive, some negative),
so the "all negative" condition is never met. The sign difference from the eigendecomposition
passes through unchanged and propagates into `n_css = orimᵀ · n1`.

## Practical Impact

**None.** Both cells 3 and 5 have `n_lamellae = 0` for seed 42: the twinning propensity falls
below the Hall–Petch threshold, so no lamellae are placed and `n_css` is never used in any
downstream calculation. The physical result is identical between both implementations.

## How to Fix (if ever needed)

Replace the "all non-zero negative" rule with a stronger canonical-sign convention that is
insensitive to the eigenvector orientation chosen by the library, for example:

> The **first non-zero component** of the vector must be positive.

This pins the sign uniquely regardless of what the eigendecomposition returns, making
`n_css` identical across implementations.

Files to change:
- `src/Tessa.Crystallography/VectorMiller.cs` — `FlipVector` method
- `Lamella-2.2_/core/crystal.py` — `flipvector` function (lines ~137–145)
