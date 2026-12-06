// tessa_voro — voro++ computations behind the C interface in tessa_voro.h.
//
// The numerics are carried over unchanged from the former Feret / Feret_tiny command-line
// tools (feret_full.cpp, feret_bounded.cpp, feret_common.hpp), so the doubles produced here
// are bit-identical to what those tools computed before printing them.

#include "tessa_voro.h"

#include "voro++.hh"

#include <algorithm>
#include <atomic>
#include <cmath>
#include <cstdint>
#include <mutex>
#include <thread>
#include <exception>
#include <string>
#include <vector>

namespace {

struct point { double x, y, z; };

thread_local std::string last_error;

int fail(int code, std::string message) {
    last_error = std::move(message);
    return code;
}

// Parameter t such that a + t*b is the point on the line { a + t*b } closest to p.
inline double closest_point_on_line(point a, point b, point p) {
    double apx = p.x - a.x;
    double apy = p.y - a.y;
    double apz = p.z - a.z;

    double s2 = b.x * b.x + b.y * b.y + b.z * b.z;
    double s1 = apx * b.x + apy * b.y + apz * b.z;

    return s1 / s2;
}

int validate(int n, const double *xyz, const double *radii, const double *normals,
             double delta, const double *a, const double *b, const double *cell_volume) {
    if (n <= 0) return fail(TESSA_VORO_INVALID_ARGUMENT, "n must be positive");
    if (!xyz || !radii || !normals || !a || !b || !cell_volume)
        return fail(TESSA_VORO_INVALID_ARGUMENT, "required array argument is null");
    if (!(delta >= 0.0)) return fail(TESSA_VORO_INVALID_ARGUMENT, "delta must be >= 0");
    return TESSA_VORO_OK;
}

int load_normals(int n, const double *raw, std::vector<point> &normals) {
    normals.resize(n);
    for (int i = 0; i < n; i++) {
        double xx = raw[3 * i], yy = raw[3 * i + 1], zz = raw[3 * i + 2];
        double rr = std::sqrt(xx * xx + yy * yy + zz * zz);
        if (!(rr > 0.0))
            return fail(TESSA_VORO_INVALID_ARGUMENT,
                        "zero-length normal for generator " + std::to_string(i + 1));
        normals[i] = {xx / rr, yy / rr, zz / rr};
    }
    return TESSA_VORO_OK;
}

// Builds the Laguerre container exactly like the former tools did with
// pre_container_poly::import, with generator i inserted as particle i + 1.
struct laguerre {
    voro::container_poly *container = nullptr;
    ~laguerre() { delete container; }

    int build(int n, const double *xyz, const double *radii, double delta) {
        const bool periodic = false;
        voro::pre_container_poly pre(-delta, 1 + delta, -delta, 1 + delta, -delta, 1 + delta,
                                     periodic, periodic, periodic);
        for (int i = 0; i < n; i++)
            pre.put(i + 1, xyz[3 * i], xyz[3 * i + 1], xyz[3 * i + 2], radii[i]);

        int nx, ny, nz;
        pre.guess_optimal(nx, ny, nz);
        container = new voro::container_poly(-delta, 1 + delta, -delta, 1 + delta, -delta, 1 + delta,
                                             nx, ny, nz, periodic, periodic, periodic, 8);
        pre.setup(*container);

        int stored = container->total_particles();
        if (stored != n)
            return fail(TESSA_VORO_GENERATOR_MISMATCH,
                        std::to_string(n - stored) + " of " + std::to_string(n) +
                        " generators lie outside the box [-delta, 1 + delta]^3");
        return TESSA_VORO_OK;
    }
};

// Feret interval [a, b] and exact volume of cell idx.
void measure_cell(voro::voronoicell_neighbor &c, int idx, const std::vector<point> &normals,
                  const double *xyz, std::vector<double> &v,
                  double *a, double *b, double *cell_volume) {
    cell_volume[idx] = c.volume();
    point gen = {xyz[3 * idx], xyz[3 * idx + 1], xyz[3 * idx + 2]};

    c.vertices(gen.x, gen.y, gen.z, v);

    double ml = closest_point_on_line(gen, normals[idx], {v[0], v[1], v[2]});
    a[idx] = ml;
    b[idx] = ml;

    for (int k = 3; k < (int)v.size(); k += 3) {
        ml = closest_point_on_line(gen, normals[idx], {v[k], v[k + 1], v[k + 2]});
        if (ml < a[idx]) a[idx] = ml;
        if (ml > b[idx]) b[idx] = ml;
    }
}

// Feret interval [a, b] and exact volume of every computable cell.
void compute_line_segments(voro::container_poly &con, const std::vector<point> &normals,
                           const double *xyz, double *a, double *b, double *cell_volume) {
    voro::voronoicell_neighbor c;
    std::vector<double> v;

    for (int j = 0; j < con.nxyz; j++) {
        for (int i = 0; i < con.co[j]; i++) {
            if (!con.compute_cell(c, j, i)) continue;
            measure_cell(c, con.id[j][i] - 1, normals, xyz, v, a, b, cell_volume);
        }
    }
}

// Volume of each cell below `samples` equally spaced cuts along its normal. The cell is
// computed once and copied for each cut (the former tool recomputed it every time; the
// result is identical). (voro++'s copy assignment takes a non-const reference; cut_cell
// only reads `cell`.)
void cut_cell(voro::voronoicell_neighbor &cell, point normal, double a, double b,
              int samples, double *row) {
    voro::voronoicell_neighbor cut;
    row[0] = 0.0;
    for (int k = 1; k <= samples; k++) {
        cut = cell;
        double cut_pos = a + (b - a) * double(k) / samples;
        cut.plane(normal.x, normal.y, normal.z, 2.0 * cut_pos);
        row[k] = cut.volume();
    }
}

// compute_line_segments plus the volume functions, from a single computation of each cell.
//
// voro++ keeps per-particle state in the container while it computes a cell, so cells are
// computed (and measured) serially, a batch at a time; the cuts of a batch (most of the
// work) are spread over `threads` threads. Each value is produced by the same operations
// as in a serial loop, so the output does not depend on the thread count.
void compute_cells_and_volume_functions(voro::container_poly &con, const std::vector<point> &normals,
                                        const double *xyz, int samples, int threads,
                                        double *a, double *b, double *cell_volume,
                                        double *volume_function) {
    const int stride = samples + 1;
    const size_t batch_size = threads <= 1 ? 1 : (size_t)threads * 16;
    std::vector<double> v;

    std::vector<voro::voronoicell_neighbor> cells(batch_size);
    std::vector<int> ids(batch_size);
    size_t filled = 0;

    auto flush = [&] {
        if (filled == 0) return;
        auto work = [&](size_t i) {
            int idx = ids[i];
            cut_cell(cells[i], normals[idx], a[idx], b[idx], samples,
                     volume_function + (size_t)idx * stride);
        };
        if (threads <= 1 || filled == 1) {
            for (size_t i = 0; i < filled; i++) work(i);
        } else {
            std::atomic<size_t> next{0};
            std::exception_ptr error;
            std::mutex error_lock;
            auto worker = [&] {
                try {
                    for (size_t i; (i = next.fetch_add(1)) < filled;) work(i);
                } catch (...) {
                    std::lock_guard<std::mutex> guard(error_lock);
                    if (!error) error = std::current_exception();
                    next = filled;
                }
            };
            std::vector<std::thread> pool;
            int count = std::min<int>(threads, (int)filled) - 1;
            for (int t = 0; t < count; t++) pool.emplace_back(worker);
            worker();
            for (auto &t : pool) t.join();
            if (error) std::rethrow_exception(error);
        }
        filled = 0;
    };

    for (int j = 0; j < con.nxyz; j++) {
        for (int i = 0; i < con.co[j]; i++) {
            if (!con.compute_cell(cells[filled], j, i)) continue;
            int idx = con.id[j][i] - 1;
            measure_cell(cells[filled], idx, normals, xyz, v, a, b, cell_volume);
            ids[filled++] = idx;
            if (filled == batch_size) flush();
        }
    }
    flush();
}

int resolve_threads(int threads) {
    if (threads > 0) return threads;
    unsigned hw = std::thread::hardware_concurrency();
    return hw == 0 ? 1 : (int)hw;
}

template <typename F>
int guarded(F &&body) {
    try {
        return body();
    } catch (const voro::voro_fatal &e) {
        return fail(TESSA_VORO_VORO_ERROR, std::string("voro++: ") + e.what());
    } catch (const std::exception &e) {
        return fail(TESSA_VORO_INTERNAL_ERROR, e.what());
    } catch (...) {
        return fail(TESSA_VORO_INTERNAL_ERROR, "unknown error");
    }
}

void zero(double *p, size_t count) {
    for (size_t i = 0; i < count; i++) p[i] = 0.0;
}

// The six walls that clip a container to the unit cube [0, 1]^3. voro++ keeps pointers to
// the walls, so they must outlive every compute_cell call on the container.
struct unit_cube_walls {
    voro::wall_plane w1{ 1, 0, 0, 1}, w2{ 0, 1, 0, 1}, w3{ 0, 0, 1, 1};
    voro::wall_plane w4{-1, 0, 0, 0}, w5{ 0,-1, 0, 0}, w6{ 0, 0,-1, 0};
    void add_to(voro::container_poly &con) {
        con.add_wall(w1); con.add_wall(w2); con.add_wall(w3);
        con.add_wall(w4); con.add_wall(w5); con.add_wall(w6);
    }
};

// Volume of the part of `cell` (relative coordinates) with lower <= r . u <= upper, for a
// unit vector u. voro++'s plane(x, y, z, rsq) keeps r . (x, y, z) <= rsq / 2 and returns
// false when nothing is left.
double slab_volume_of(voro::voronoicell_neighbor &cell, point u, double lower, double upper) {
    voro::voronoicell_neighbor cut;
    cut = cell;
    if (!cut.plane(u.x, u.y, u.z, 2.0 * upper)) return 0.0;
    if (!cut.plane(-u.x, -u.y, -u.z, -2.0 * lower)) return 0.0;
    return cut.volume();
}

} // namespace

extern "C" {

int tessa_voro_abi_version(void) { return TESSA_VORO_ABI_VERSION; }

const char *tessa_voro_last_error(void) { return last_error.c_str(); }

int tessa_feret_full(int n, const double *xyz, const double *radii, const double *normals,
                     double delta, int samples, int threads,
                     double *a, double *b, double *cell_volume, double *volume_function) {
    return guarded([&] {
        last_error.clear();
        if (int rc = validate(n, xyz, radii, normals, delta, a, b, cell_volume)) return rc;
        if (samples < 1) return fail(TESSA_VORO_INVALID_ARGUMENT, "samples must be >= 1");

        std::vector<point> unit_normals;
        if (int rc = load_normals(n, normals, unit_normals)) return rc;

        zero(a, n); zero(b, n); zero(cell_volume, n);
        if (volume_function) zero(volume_function, (size_t)n * (samples + 1));

        laguerre tess;
        if (int rc = tess.build(n, xyz, radii, delta)) return rc;

        if (volume_function)
            compute_cells_and_volume_functions(*tess.container, unit_normals, xyz, samples,
                                               resolve_threads(threads), a, b, cell_volume,
                                               volume_function);
        else
            compute_line_segments(*tess.container, unit_normals, xyz, a, b, cell_volume);
        return (int)TESSA_VORO_OK;
    });
}

int tessa_feret_bounded(int n, const double *xyz, const double *radii, const double *normals,
                        double delta, double *a, double *b, double *cell_volume) {
    return guarded([&] {
        last_error.clear();
        if (int rc = validate(n, xyz, radii, normals, delta, a, b, cell_volume)) return rc;

        std::vector<point> unit_normals;
        if (int rc = load_normals(n, normals, unit_normals)) return rc;

        zero(a, n); zero(b, n); zero(cell_volume, n);

        laguerre tess;
        if (int rc = tess.build(n, xyz, radii, delta)) return rc;

        // Unit-cube walls that clip the tessellation to [0, 1]^3.
        voro::wall_plane wp1( 1, 0, 0, 1); tess.container->add_wall(wp1);
        voro::wall_plane wp2( 0, 1, 0, 1); tess.container->add_wall(wp2);
        voro::wall_plane wp3( 0, 0, 1, 1); tess.container->add_wall(wp3);
        voro::wall_plane wp4(-1, 0, 0, 0); tess.container->add_wall(wp4);
        voro::wall_plane wp5( 0,-1, 0, 0); tess.container->add_wall(wp5);
        voro::wall_plane wp6( 0, 0,-1, 0); tess.container->add_wall(wp6);

        compute_line_segments(*tess.container, unit_normals, xyz, a, b, cell_volume);
        return (int)TESSA_VORO_OK;
    });
}

int tessa_laguerre_cells(int n, const double *xyz, const double *radii, double delta,
                         double *volume, int *offsets, int capacity, int *neighbors,
                         double *areas, int *needed) {
    return guarded([&] {
        last_error.clear();
        if (n <= 0) return fail(TESSA_VORO_INVALID_ARGUMENT, "n must be positive");
        if (!xyz || !radii || !volume || !offsets || !needed || (capacity > 0 && (!neighbors || !areas)))
            return fail(TESSA_VORO_INVALID_ARGUMENT, "required array argument is null");
        if (!(delta >= 0.0)) return fail(TESSA_VORO_INVALID_ARGUMENT, "delta must be >= 0");

        laguerre tess;
        if (int rc = tess.build(n, xyz, radii, delta)) return rc;
        voro::container_poly &con = *tess.container;

        // Faces per cell, in generator order, collected before anything is written.
        std::vector<std::vector<int>> cell_neighbors(n);
        std::vector<std::vector<double>> cell_areas(n);
        zero(volume, n);
        voro::voronoicell_neighbor c;
        for (int j = 0; j < con.nxyz; j++) {
            for (int i = 0; i < con.co[j]; i++) {
                if (!con.compute_cell(c, j, i)) continue;
                int idx = con.id[j][i] - 1;
                volume[idx] = c.volume();
                c.neighbors(cell_neighbors[idx]);
                c.face_areas(cell_areas[idx]);
                // Particle ids are 1-based; walls of the box have negative ids.
                for (int &k : cell_neighbors[idx]) k = k > 0 ? k - 1 : -1;
            }
        }

        size_t total = 0;
        for (auto &faces : cell_neighbors) total += faces.size();
        if (total > (size_t)INT32_MAX)
            return fail(TESSA_VORO_INTERNAL_ERROR, "too many faces");
        *needed = (int)total;
        if ((int)total > capacity)
            return fail(TESSA_VORO_BUFFER_TOO_SMALL,
                        "face buffer holds " + std::to_string(capacity) + " faces, " +
                        std::to_string(total) + " needed");

        int k = 0;
        for (int i = 0; i < n; i++) {
            offsets[i] = k;
            for (size_t f = 0; f < cell_neighbors[i].size(); f++, k++) {
                neighbors[k] = cell_neighbors[i][f];
                areas[k] = cell_areas[i][f];
            }
        }
        offsets[n] = k;
        return (int)TESSA_VORO_OK;
    });
}

int tessa_slab_volumes(int n, const double *xyz, const double *radii, const double *normals,
                       double delta, int clip_to_unit_cube,
                       const int *slab_offsets, const double *slabs,
                       double *cell_volume, double *slab_volume) {
    return guarded([&] {
        last_error.clear();
        if (n <= 0) return fail(TESSA_VORO_INVALID_ARGUMENT, "n must be positive");
        if (!xyz || !radii || !normals || !slab_offsets || !cell_volume)
            return fail(TESSA_VORO_INVALID_ARGUMENT, "required array argument is null");
        if (!(delta >= 0.0)) return fail(TESSA_VORO_INVALID_ARGUMENT, "delta must be >= 0");
        if (slab_offsets[0] != 0)
            return fail(TESSA_VORO_INVALID_ARGUMENT, "slab_offsets[0] must be 0");
        for (int i = 0; i < n; i++)
            if (slab_offsets[i + 1] < slab_offsets[i])
                return fail(TESSA_VORO_INVALID_ARGUMENT, "slab_offsets must be non-decreasing");
        const int m = slab_offsets[n];
        if (m > 0 && (!slabs || !slab_volume))
            return fail(TESSA_VORO_INVALID_ARGUMENT, "required array argument is null");
        for (int j = 0; j < m; j++)
            if (!(slabs[2 * j] <= slabs[2 * j + 1]))
                return fail(TESSA_VORO_INVALID_ARGUMENT,
                            "slab " + std::to_string(j) + ": lower bound is not <= upper bound");

        std::vector<point> unit_normals;
        if (int rc = load_normals(n, normals, unit_normals)) return rc;

        zero(cell_volume, n);
        if (m > 0) zero(slab_volume, m);

        laguerre tess;
        if (int rc = tess.build(n, xyz, radii, delta)) return rc;
        unit_cube_walls walls;
        if (clip_to_unit_cube) walls.add_to(*tess.container);

        voro::container_poly &con = *tess.container;
        voro::voronoicell_neighbor c;
        for (int jb = 0; jb < con.nxyz; jb++) {
            for (int ib = 0; ib < con.co[jb]; ib++) {
                if (!con.compute_cell(c, jb, ib)) continue;
                const int idx = con.id[jb][ib] - 1;
                cell_volume[idx] = c.volume();
                for (int j = slab_offsets[idx]; j < slab_offsets[idx + 1]; j++)
                    slab_volume[j] = slab_volume_of(c, unit_normals[idx], slabs[2 * j], slabs[2 * j + 1]);
            }
        }
        return (int)TESSA_VORO_OK;
    });
}

int tessa_cell_polyhedra(int n, const double *xyz, const double *radii, double delta,
                         const int *capacities, int *needed,
                         int *vertex_offsets, double *vertices,
                         int *face_offsets, int *face_neighbors,
                         int *index_offsets, int *face_vertices) {
    return guarded([&] {
        last_error.clear();
        if (n <= 0) return fail(TESSA_VORO_INVALID_ARGUMENT, "n must be positive");
        if (!xyz || !radii || !capacities || !needed || !vertex_offsets || !face_offsets || !index_offsets)
            return fail(TESSA_VORO_INVALID_ARGUMENT, "required array argument is null");
        if ((capacities[0] > 0 && !vertices) || (capacities[1] > 0 && !face_neighbors) ||
            (capacities[2] > 0 && !face_vertices))
            return fail(TESSA_VORO_INVALID_ARGUMENT, "required array argument is null");
        if (!(delta > 0.0)) return fail(TESSA_VORO_INVALID_ARGUMENT, "delta must be > 0");

        laguerre tess;
        if (int rc = tess.build(n, xyz, radii, delta)) return rc;
        voro::container_poly &con = *tess.container;

        // The cube walls carry their own ids; voro++ gives the box walls -1 .. -6.
        const int base = -100;
        voro::wall_plane x0{-1, 0, 0, 0, base - 1}, x1{1, 0, 0, 1, base - 2};
        voro::wall_plane y0{0, -1, 0, 0, base - 3}, y1{0, 1, 0, 1, base - 4};
        voro::wall_plane z0{0, 0, -1, 0, base - 5}, z1{0, 0, 1, 1, base - 6};
        con.add_wall(x0); con.add_wall(x1); con.add_wall(y0);
        con.add_wall(y1); con.add_wall(z0); con.add_wall(z1);

        std::vector<std::vector<double>> cell_vertices(n);
        std::vector<std::vector<int>> cell_neighbors(n), cell_faces(n);
        voro::voronoicell_neighbor c;
        for (int j = 0; j < con.nxyz; j++) {
            for (int i = 0; i < con.co[j]; i++) {
                if (!con.compute_cell(c, j, i)) continue;
                const int idx = con.id[j][i] - 1;
                const double *p = con.p[j] + con.ps * i;
                c.vertices(p[0], p[1], p[2], cell_vertices[idx]);
                c.face_vertices(cell_faces[idx]);
                c.neighbors(cell_neighbors[idx]);
                for (int &k : cell_neighbors[idx]) {
                    if (k > 0) k -= 1;
                    else if (k <= base - 1 && k >= base - 6) k = k - base;
                    else return fail(TESSA_VORO_INTERNAL_ERROR,
                                     "cell " + std::to_string(idx) + " touches the box boundary");
                }
            }
        }

        size_t nv = 0, nf = 0, ni = 0;
        for (int i = 0; i < n; i++) {
            nv += cell_vertices[i].size() / 3;
            nf += cell_neighbors[i].size();
            ni += cell_faces[i].size();
        }
        if (3 * nv > (size_t)INT32_MAX || ni > (size_t)INT32_MAX)
            return fail(TESSA_VORO_INTERNAL_ERROR, "too many vertices or faces");
        needed[0] = (int)nv; needed[1] = (int)nf; needed[2] = (int)ni;
        if ((int)nv > capacities[0] || (int)nf > capacities[1] || (int)ni > capacities[2])
            return fail(TESSA_VORO_BUFFER_TOO_SMALL, "polyhedron buffers are too small");

        int kv = 0, kf = 0, ki = 0;
        for (int i = 0; i < n; i++) {
            vertex_offsets[i] = kv; face_offsets[i] = kf; index_offsets[i] = ki;
            for (size_t m = 0; m < cell_vertices[i].size(); m++) vertices[3 * (size_t)kv + m] = cell_vertices[i][m];
            kv += (int)(cell_vertices[i].size() / 3);
            for (int k : cell_neighbors[i]) face_neighbors[kf++] = k;
            for (int k : cell_faces[i]) face_vertices[ki++] = k;
        }
        vertex_offsets[n] = kv; face_offsets[n] = kf; index_offsets[n] = ki;
        return (int)TESSA_VORO_OK;
    });
}

} // extern "C"
