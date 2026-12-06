/*
 * tessa_voro — C interface to the voro++ computations used by Tessa.
 *
 * All arrays are caller-allocated, contiguous and row-major. Functions return
 * TESSA_VORO_OK on success; on failure they return an error code and
 * tessa_voro_last_error() describes the problem (thread-local, valid until the
 * next call on the same thread).
 */
#ifndef TESSA_VORO_H
#define TESSA_VORO_H

#if defined(_WIN32)
#  if defined(TESSA_VORO_BUILDING)
#    define TESSA_VORO_API __declspec(dllexport)
#  else
#    define TESSA_VORO_API __declspec(dllimport)
#  endif
#else
#  define TESSA_VORO_API __attribute__((visibility("default")))
#endif

#ifdef __cplusplus
extern "C" {
#endif

/* Bumped whenever a signature or the meaning of an argument changes. */
#define TESSA_VORO_ABI_VERSION 5

enum {
    TESSA_VORO_OK = 0,
    TESSA_VORO_INVALID_ARGUMENT = 1,
    TESSA_VORO_GENERATOR_MISMATCH = 2,
    TESSA_VORO_VORO_ERROR = 3,
    TESSA_VORO_INTERNAL_ERROR = 4,
    TESSA_VORO_BUFFER_TOO_SMALL = 5
};

TESSA_VORO_API int tessa_voro_abi_version(void);

TESSA_VORO_API const char *tessa_voro_last_error(void);

/*
 * Feret intervals and volume functions of a Laguerre tessellation.
 *
 * The tessellation of the n weighted generators is built in the non-periodic box
 * [-delta, 1 + delta]^3. For every cell i, each vertex p is projected onto the line
 * through the generator g_i along the unit twinning normal u_i (normals[i] is
 * normalised internally): t = (p - g_i) . u_i. Then
 *
 *   a[i], b[i]           minimum and maximum of t over the cell's vertices,
 *   cell_volume[i]       exact volume of the cell,
 *   volume_function[i*(samples+1) + k]
 *                        volume of the part of the cell with t <= a + (b - a) k / samples,
 *                        for k = 0..samples (k = 0 is 0 by definition).
 *
 * xyz is n x 3, radii is n, normals is n x 3. Generator i has voro++ id i + 1; every
 * generator must lie inside the box. volume_function may be NULL to skip it.
 * Cells that voro++ cannot compute are reported with a = b = 0 and zero volumes.
 *
 * The volume functions are computed on `threads` threads (<= 0: one per hardware
 * thread). The results are identical for every thread count.
 */
TESSA_VORO_API int tessa_feret_full(
    int n, const double *xyz, const double *radii, const double *normals,
    double delta, int samples, int threads,
    double *a, double *b, double *cell_volume, double *volume_function);

/*
 * Same as tessa_feret_full without the volume function, with the cells clipped to
 * the unit cube [0, 1]^3 by six wall planes. Cells entirely outside the cube
 * report a = b = 0 and a zero volume.
 */
TESSA_VORO_API int tessa_feret_bounded(
    int n, const double *xyz, const double *radii, const double *normals,
    double delta,
    double *a, double *b, double *cell_volume);

/*
 * Exact volumes of slabs of the cells (ABI 4).
 *
 * The tessellation is built as in tessa_feret_full; with clip_to_unit_cube != 0 it is
 * clipped to [0, 1]^3 as in tessa_feret_bounded. Slab j of cell i is the part of the cell
 * with  lower <= (p - g_i) . u_i <= upper,  where (lower, upper) = (slabs[2j], slabs[2j+1])
 * and t = (p - g_i) . u_i is measured exactly as for a and b (u_i is normals[i] normalised).
 * The slabs of cell i are j = slab_offsets[i] .. slab_offsets[i+1] - 1; slab_offsets has
 * n + 1 non-decreasing entries starting at 0.
 *
 *   cell_volume[i]   exact volume of cell i (of its part inside the cube when clipping),
 *   slab_volume[j]   exact volume of the part of the cell inside slab j.
 *
 * Slabs may overlap and need not lie inside the cell; an empty intersection has volume 0.
 * Cells that voro++ cannot compute, or that lie outside the cube, report zero volumes.
 * slabs and slab_volume may be NULL when there are no slabs.
 */
TESSA_VORO_API int tessa_slab_volumes(
    int n, const double *xyz, const double *radii, const double *normals,
    double delta, int clip_to_unit_cube,
    const int *slab_offsets, const double *slabs,
    double *cell_volume, double *slab_volume);

/*
 * Cells of the Laguerre tessellation of the box [-delta, 1 + delta]^3 (built as in
 * tessa_feret_full) with their neighbours.
 *
 *   volume[i]                      volume of cell i (0 if the cell is empty),
 *   offsets[i] .. offsets[i+1]-1   the faces of cell i in neighbors/areas,
 *   neighbors[k]                   0-based index of the cell across face k, or -1 if the
 *                                  face lies on the box boundary,
 *   areas[k]                       area of face k.
 *
 * offsets has n + 1 entries; neighbors and areas have `capacity` entries. If the faces do
 * not fit, nothing is written to them, *needed is set to the number of faces and
 * TESSA_VORO_BUFFER_TOO_SMALL is returned. *needed is also set on success.
 */
TESSA_VORO_API int tessa_laguerre_cells(
    int n, const double *xyz, const double *radii, double delta,
    double *volume, int *offsets, int capacity, int *neighbors, double *areas, int *needed);

/*
 * The cells of the Laguerre tessellation (built as in tessa_feret_full) clipped to the
 * unit cube [0, 1]^3, as polyhedra (ABI 5).
 *
 *   vertex_offsets[i] .. vertex_offsets[i+1]-1   the vertices of cell i, as rows of
 *                                                vertices (absolute coordinates),
 *   face_offsets[i] .. face_offsets[i+1]-1       the faces of cell i,
 *   face_neighbors[k]                            across face k: the 0-based index of the
 *                                                neighbouring cell, or a cube wall
 *                                                (TESSA_VORO_WALL_X0 .. _Z1),
 *   index_offsets[i] .. index_offsets[i+1]-1     the faces of cell i in face_vertices, in
 *                                                voro++'s format: for each face its number
 *                                                of vertices, then their 0-based indices
 *                                                among the cell's vertices, in order around
 *                                                the face.
 *
 * Faces are listed in the same order in face_neighbors and face_vertices. The offset arrays
 * have n + 1 entries. Cells outside the cube have no vertices or faces. capacities[0..2]
 * give the sizes of vertices (in rows), face_neighbors and face_vertices; if any is too
 * small, nothing is written to them, needed[0..2] receives the sizes required and
 * TESSA_VORO_BUFFER_TOO_SMALL is returned. needed is also set on success. delta must be
 * positive, so that the box boundary lies outside the cube.
 */
enum {
    TESSA_VORO_WALL_X0 = -1, TESSA_VORO_WALL_X1 = -2,
    TESSA_VORO_WALL_Y0 = -3, TESSA_VORO_WALL_Y1 = -4,
    TESSA_VORO_WALL_Z0 = -5, TESSA_VORO_WALL_Z1 = -6
};

TESSA_VORO_API int tessa_cell_polyhedra(
    int n, const double *xyz, const double *radii, double delta,
    const int *capacities, int *needed,
    int *vertex_offsets, double *vertices,
    int *face_offsets, int *face_neighbors,
    int *index_offsets, int *face_vertices);

#ifdef __cplusplus
}
#endif

#endif /* TESSA_VORO_H */
