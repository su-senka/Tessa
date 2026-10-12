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

**Small, but not zero.** Cells 3 and 5 grow no lamellae for seed 42, so their normal never
enters the placement itself. The sign still matters elsewhere:

- The Feret interval along a negated normal is mirrored: `[a, b]` becomes `[-b, -a]`.
- `Cell.Volume` is not the exact cell volume but the volume-function sample at 99 % of the
  Feret interval (the 101st sample is dropped when the file is read — inherited from the
  original code). Cutting at 99 % from the other side gives a slightly different value:
  cell 3 has 0.754508 (C#) vs 0.754536 (Python), cell 5 has 1.14331 vs 1.14332.
- The Hall–Petch twinning threshold is normalised by the smallest and largest cell volume, so
  this shifts the threshold of **every** cell by up to ~5·10⁻⁶ in the tiny example.

For this run, the lamellae, volume fractions, Schmid factors and strains are identical between
both implementations (`tests/Tessa.RegressionTests/LegacyParityTests.cs` checks exactly this).
In a larger tessellation, a threshold shift of this size could flip a grain that sits right at
its threshold.

## How to Fix (if ever needed)

Replace the "all non-zero negative" rule with a stronger canonical-sign convention that is
insensitive to the eigenvector orientation chosen by the library, for example:

> The **first non-zero component** of the vector must be positive.

This pins the sign uniquely regardless of what the eigendecomposition returns, making
`n_css` identical across implementations.

Files to change:
- `src/Tessa.Crystallography/VectorMiller.cs` — `FlipVector` method

Changing the sign convention changes simulation results, so it is planned as an opt-in
"corrected model" option (recorded with each run) rather than a silent change of the default.
Using the exact cell volume instead of the 99 % sample removes the volume part of the effect.
