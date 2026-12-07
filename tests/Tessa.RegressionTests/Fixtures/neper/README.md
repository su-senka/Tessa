# Neper tessellations

Written by Neper 4.10.2 (`OMP_NUM_THREADS=1`), for `NeperTessTests`:

```bash
neper -T -n 12 -id 9 -ori random -oricrysym cubic -oridescriptor rodrigues -o cube-rodrigues
neper -T -n 10 -id 4 -dim 2 -o square-2d
neper -T -n 4::3 -id 3 -o multiscale
neper -T -n 8 -id 5 -periodicity all -o periodic
neper -T -n 8 -id 6 -domain "cylinder(1,0.5)" -o cylinder
```
