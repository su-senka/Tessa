// feret_common.hpp
// Shared types and utility functions used by both Feret and Feret_tiny.
// Part of the tessa project. See src/cpp/CMakeLists.txt for build instructions.

#pragma once

#include "voro++.hh"
#include <cmath>
#include <vector>

typedef struct { double x, y, z; } point;


// Count Voronoi cells that cannot be computed (degenerate containers).
inline int empty_cells(voro::container_poly &con) {
    voro::voronoicell c;
    int ni = 0;

    for (int j = 0; j < con.nxyz; j++) {
        for (int i = 0; i < con.co[j]; i++) {
            if (!con.compute_cell(c, j, i)) {
                ni++;
            }
        }
    }
    return ni;
}


// Compute the scalar parameter t such that (a + t*b) is the closest point on
// the line { a + t*b | t in R } to point p.
inline double closest_point_on_line(point a, point b, point p) {
    double apx = p.x - a.x;
    double apy = p.y - a.y;
    double apz = p.z - a.z;

    double s2 = b.x * b.x + b.y * b.y + b.z * b.z;
    double s1 = apx * b.x + apy * b.y + apz * b.z;

    return s1 / s2;
}


// Compute per-cell Feret projection intervals [a[i], b[i]] and cell volumes.
// normals and generators are indexed by cell id (1-based in conp, 0-based here).
inline void compute_line_segments(
    voro::container_poly &conp,
    std::vector<point> &normals,
    std::vector<point> &generators,
    std::vector<double> &a,
    std::vector<double> &b,
    std::vector<double> &cvol
) {
    voro::voronoicell_neighbor c;
    std::vector<double> v;
    double ml;
    point gen, vec;

    for (int j = 0; j < conp.nxyz; j++) {
        for (int i = 0; i < conp.co[j]; i++) {
            if (!conp.compute_cell(c, j, i)) continue;

            int idx = conp.id[j][i] - 1;
            cvol[idx] = c.volume();
            gen = generators[idx];

            c.vertices(gen.x, gen.y, gen.z, v);

            vec = { v[0], v[1], v[2] };
            ml = closest_point_on_line(gen, normals[idx], vec);
            a[idx] = ml;
            b[idx] = ml;

            for (int k = 3; k < (int)v.size(); k += 3) {
                vec = { v[k], v[k + 1], v[k + 2] };
                ml = closest_point_on_line(gen, normals[idx], vec);
                if (ml < a[idx]) a[idx] = ml;
                if (ml > b[idx]) b[idx] = ml;
            }
        }
    }
}

