#define ACCELERATE_NEW_LAPACK
#include <Accelerate/Accelerate.h>

int echo_accelerate_factor(int dimension, double *matrix)
{
    const char triangle = 'L';
    const __LAPACK_int size = dimension;
    __LAPACK_int info = 0;
    dpotrf_(&triangle, &size, matrix, &size, &info);
    return info;
}

int echo_accelerate_solve(int dimension, const double *factor, double *solution)
{
    const char triangle = 'L';
    const __LAPACK_int size = dimension;
    const __LAPACK_int count = 1;
    __LAPACK_int info = 0;
    dpotrs_(&triangle, &size, &count, factor, &size, solution, &size, &info);
    return info;
}
