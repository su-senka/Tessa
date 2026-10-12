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
#define TESSA_VORO_ABI_VERSION 2

enum {
    TESSA_VORO_OK = 0,
    TESSA_VORO_INVALID_ARGUMENT = 1,
    TESSA_VORO_GENERATOR_MISMATCH = 2,
    TESSA_VORO_VORO_ERROR = 3,
    TESSA_VORO_INTERNAL_ERROR = 4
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

#ifdef __cplusplus
}
#endif

#endif /* TESSA_VORO_H */
