#pragma once
#include <stddef.h>
#include <stdint.h>

#ifdef __cplusplus
extern "C" {
#endif

typedef struct EchoDracoDecodedMesh
{
    float *positions;
    float *uvs;
    uint32_t *indices;
    uint32_t vertices;
    uint32_t indexCount;
} EchoDracoDecodedMesh;

int echo_draco_decode_mesh(const void *data, size_t length, uint32_t positionId, uint32_t uvId,
    uint32_t expectedVertices, uint32_t expectedIndices, EchoDracoDecodedMesh *result);
void echo_draco_release_mesh(EchoDracoDecodedMesh *result);

#ifdef __cplusplus
}
#endif
