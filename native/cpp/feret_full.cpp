// feret_full.cpp
// Computes per-cell Feret projections and volume functions for a Laguerre
// tessellation. All I/O paths are passed on the command line.
//
// Usage:
//   Feret <con_path> <normals_path> <volume_function_out> <feret_out>
//
// con_path          : generator + radii file (id x y z r per line)
// normals_path      : normal vectors file (id nx ny nz per line)
// volume_function_out : output file for volume function approximation
// feret_out         : output file for Feret interval endpoints (a b per line)

#include "feret_common.hpp"

#include <iomanip>
#include <iostream>
#include <fstream>
#include <cmath>
#include <cstdlib>
#include <string>
#include <vector>

using namespace voro;

static const int    N_SAMPLES = 100;
static const double DELTA     = 0.5;
static const bool   PERIODIC  = false;

namespace {

bool load_normals(const char *path, std::vector<point> &normals) {
    std::ifstream file(path);
    if (!file) {
        std::cerr << "Cannot open normals file: " << path << "\n";
        return false;
    }

    int id;
    double xx, yy, zz;
    while (file >> id >> xx >> yy >> zz) {
        double rr = std::sqrt(xx * xx + yy * yy + zz * zz);
        if (rr <= 0.0) {
            std::cerr << "Encountered zero-length normal at id " << id << "\n";
            return false;
        }
        normals.push_back({xx / rr, yy / rr, zz / rr});
    }
    return true;
}

bool load_generators(const char *path, std::vector<point> &generators, std::vector<double> &radii) {
    std::ifstream file(path);
    if (!file) {
        std::cerr << "Cannot open container file: " << path << "\n";
        return false;
    }

    int id;
    double xx, yy, zz, rr;
    while (file >> id >> xx >> yy >> zz >> rr) {
        generators.push_back({xx, yy, zz});
        radii.push_back(rr);
    }
    return true;
}

} // namespace

int main(int argc, char *argv[]) {
    if (argc != 5) {
        std::cerr << "Usage: " << argv[0]
                  << " <con_path> <normals_path>"
                     " <volume_function_out> <feret_out>\n";
        return 1;
    }

    const char *conname    = argv[1];
    const char *nname      = argv[2];
    const char *vf_out     = argv[3];
    const char *feret_out  = argv[4];

    std::cout << std::fixed << std::showpoint << std::setprecision(6);

    // ---- Build Laguerre container ----------------------------------------
    int nx, ny, nz;
    pre_container_poly pconp(
        -DELTA, 1 + DELTA, -DELTA, 1 + DELTA, -DELTA, 1 + DELTA,
        PERIODIC, PERIODIC, PERIODIC);
    pconp.import(conname);
    pconp.guess_optimal(nx, ny, nz);

    container_poly conp(
        -DELTA, 1 + DELTA, -DELTA, 1 + DELTA, -DELTA, 1 + DELTA,
        nx, ny, nz, PERIODIC, PERIODIC, PERIODIC, 8);
    pconp.setup(conp);

    int n  = conp.total_particles();
    int en = empty_cells(conp);
    (void)en; // reported for diagnostic purposes; caller may inspect stderr

    // ---- Load normals -------------------------------------------------------
    std::vector<point> ns;
    if (!load_normals(nname, ns)) {
        return 1;
    }

    // ---- Load generators and radii -----------------------------------------
    std::vector<point> generators;
    std::vector<double> radii;
    if (!load_generators(conname, generators, radii)) {
        return 1;
    }

    if (ns.size() != generators.size()) {
        std::cerr << "Normals/generator count mismatch: "
                  << ns.size() << " normals for " << generators.size() << " generators\n";
        return 1;
    }

    if (static_cast<int>(generators.size()) != n) {
        std::cerr << "Generator count mismatch between parsed container and voro container: "
                  << generators.size() << " vs " << n << "\n";
        return 1;
    }

    // ---- Feret projection intervals -----------------------------------------
    std::vector<double> a(n), b(n), cvol(n);
    compute_line_segments(conp, ns, generators, a, b, cvol);

    // ---- Volume function approximation --------------------------------------
    std::vector<std::vector<double>> funE(n, std::vector<double>(N_SAMPLES + 1, 0.0));
    voronoicell_neighbor v, d;

    for (int j = 0; j < conp.nxyz; j++) {
        for (int i = 0; i < conp.co[j]; i++) {
            int idx = conp.id[j][i] - 1;
            funE[idx][0] = 0.0;
            for (int k = 1; k <= N_SAMPLES; k++) {
                conp.compute_cell(d, j, i);
                v = d;
                double cut_pos = a[idx] + (b[idx] - a[idx]) * double(k) / N_SAMPLES;
                v.plane(ns[idx].x, ns[idx].y, ns[idx].z, 2.0 * cut_pos);
                funE[idx][k] = v.volume();
            }
        }
    }

    // ---- Write outputs ------------------------------------------------------
    {
        std::ofstream out(vf_out);
        if (!out) { std::cerr << "Cannot write volume function: " << vf_out << "\n"; return 1; }
        for (int i = 0; i < n; i++) {
            for (int k = 0; k <= N_SAMPLES; k++) out << funE[i][k] << " ";
            out << "\n";
        }
    }

    {
        std::ofstream out(feret_out);
        if (!out) { std::cerr << "Cannot write feret output: " << feret_out << "\n"; return 1; }
        for (int j = 0; j < n; j++) out << a[j] << " " << b[j] << "\n";
    }

    return 0;
}

