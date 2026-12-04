#include "include/EchoDracoDecodedMesh.h"
#include "draco/compression/decode.h"
#include "draco/core/decoder_buffer.h"
#include <cmath>
#include <memory>

int echo_draco_decode_mesh(const void *data, size_t length, uint32_t positionId, uint32_t uvId,
    uint32_t expectedVertices, uint32_t expectedIndices, EchoDracoDecodedMesh *result)
{
    if (result == nullptr)
    {
        return 1;
    }

    *result = {};
    if (data == nullptr || length == 0 || expectedVertices == 0 || expectedIndices == 0 || expectedIndices % 3 != 0)
    {
        return 1;
    }

    try
    {
        draco::DecoderBuffer buffer;
        buffer.Init(static_cast<const char *>(data), length);
        draco::Decoder decoder;
        auto decoded = decoder.DecodeMeshFromBuffer(&buffer);
        if (!decoded.ok())
        {
            return 1;
        }

        const auto &mesh = *decoded.value();
        const auto *position = mesh.GetAttributeByUniqueId(positionId);
        const auto *uv = mesh.GetAttributeByUniqueId(uvId);
        const bool validAttributes = position != nullptr && uv != nullptr
            && position->num_components() == 3 && uv->num_components() == 2;
        const bool validCounts = mesh.num_points() == expectedVertices && mesh.num_faces() == expectedIndices / 3;
        if (!validAttributes || !validCounts)
        {
            return 1;
        }

        auto positions = std::make_unique<float[]>(size_t(expectedVertices) * 3);
        auto uvs = std::make_unique<float[]>(size_t(expectedVertices) * 2);
        auto indices = std::make_unique<uint32_t[]>(expectedIndices);
        for (uint32_t index = 0; index < expectedVertices; ++index)
        {
            const draco::PointIndex point(index);
            const auto positionIndex = position->mapped_index(point);
            const auto uvIndex = uv->mapped_index(point);
            if (positionIndex.value() >= position->size() || uvIndex.value() >= uv->size())
            {
                return 1;
            }

            auto *p = positions.get() + size_t(index) * 3;
            auto *t = uvs.get() + size_t(index) * 2;
            if (!position->ConvertValue<float, 3>(positionIndex, p) || !uv->ConvertValue<float, 2>(uvIndex, t))
            {
                return 1;
            }

            const bool finitePosition = std::isfinite(p[0]) && std::isfinite(p[1]) && std::isfinite(p[2]);
            const bool finiteUv = std::isfinite(t[0]) && std::isfinite(t[1]);
            if (!finitePosition || !finiteUv)
            {
                return 1;
            }
        }

        for (uint32_t index = 0; index < expectedIndices / 3; ++index)
        {
            const auto &face = mesh.face(draco::FaceIndex(index));
            for (int corner = 0; corner < 3; ++corner)
            {
                const auto vertex = face[corner].value();
                if (vertex >= expectedVertices)
                {
                    return 1;
                }

                indices[size_t(index) * 3 + corner] = vertex;
            }
        }

        result->positions = positions.release();
        result->uvs = uvs.release();
        result->indices = indices.release();
        result->vertices = expectedVertices;
        result->indexCount = expectedIndices;
        return 0;
    }
    catch (...)
    {
        return 1;
    }
}

void echo_draco_release_mesh(EchoDracoDecodedMesh *result)
{
    if (result == nullptr)
    {
        return;
    }

    delete[] result->positions;
    delete[] result->uvs;
    delete[] result->indices;
    *result = {};
}
