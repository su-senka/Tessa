// feret_bounded.cpp
// Computes per-cell Feret projections for a small/inner-cell Laguerre
// tessellation with six bounding wall planes (non-periodic unit cube).
//
// Usage:
//   Feret_tiny <con_path> <normals_path> <feret_out>
//
// con_path    : generator + radii file (id x y z r per line)
// normals_path: normal vectors file (id nx ny nz per line)
// feret_out   : output file for Feret interval endpoints (a b per line)

#include "feret_common.hpp"

#include <iomanip>
#include <iostream>
#include <fstream>
#include <cmath>
#include <cstdlib>
#include <string>
#include <vector>

using namespace voro;

static const double DELTA    = 0.5;
static const bool   PERIODIC = false;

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
    if (argc != 4) {
        std::cerr << "Usage: " << argv[0]
                  << " <con_path> <normals_path> <feret_out>\n";
        return 1;
    }

    const char *conname   = argv[1];
    const char *nname     = argv[2];
    const char *feret_out = argv[3];

    std::cout << std::fixed << std::showpoint << std::setprecision(6);

    // ---- Build Laguerre container with bounding walls ---------------------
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

    // Unit-cube walls that clip the tessellation to [0,1]^3.
    wall_plane wp1( 1, 0, 0, 1); conp.add_wall(wp1);
    wall_plane wp2( 0, 1, 0, 1); conp.add_wall(wp2);
    wall_plane wp3( 0, 0, 1, 1); conp.add_wall(wp3);
    wall_plane wp4(-1, 0, 0, 0); conp.add_wall(wp4);
    wall_plane wp5( 0,-1, 0, 0); conp.add_wall(wp5);
    wall_plane wp6( 0, 0,-1, 0); conp.add_wall(wp6);

    int n  = conp.total_particles();
    int en = empty_cells(conp);
    std::cout << n << " " << en << "\n";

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

    // ---- Feret projection intervals -----------------------------------------
    std::vector<double> a(generators.size()), b(generators.size()), cvol(generators.size());
    compute_line_segments(conp, ns, generators, a, b, cvol);

    // ---- Write output -------------------------------------------------------
    {
        std::ofstream out(feret_out);
        if (!out) { std::cerr << "Cannot write feret output: " << feret_out << "\n"; return 1; }
        for (size_t j = 0; j < a.size(); j++) out << a[j] << " " << b[j] << "\n";
    }

    return 0;
}

